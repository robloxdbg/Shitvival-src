using System.Buffers.Binary;
using System.Net;

namespace RyzonRCC.Transport;

/// <summary>
/// RakNet 4 reliability layer + session framing over Roblox's encrypted UDP datagrams.
/// Handles ACK/NACK, reliable/ordered/sequenced frames, split-packet reassembly,
/// ID_CONNECTION_REQUEST (0x09) -> ID_CONNECTION_REQUEST_ACCEPTED (0x10),
/// ID_NEW_INCOMING_CONNECTION (0x13), and Roblox ping/pong (0x00->0x03, 0x51..0x53->0x54..0x56).
/// </summary>
public sealed class RakNetPeer : IDisposable
{
    public const byte IdConnectedPing = 0x00;
    public const byte IdConnectedPong = 0x03;
    public const byte IdConnectionRequest = 0x09;
    public const byte IdConnectionRequestAccepted = 0x10;
    public const byte IdNewIncomingConnection = 0x13;
    public const byte IdDisconnectionNotification = 0x15;

    public IPEndPoint EndPoint { get; }
    public ulong ClientGuid { get; }
    public ushort Mtu { get; }
    public bool Connected { get; private set; }
    public bool Disconnected { get; private set; }
    public DateTime LastActivityUtc { get; private set; } = DateTime.UtcNow;

    readonly SessionCrypto _crypto;
    readonly Func<byte[], Task> _sendRaw;
    readonly SemaphoreSlim _sendLock = new(1, 1);

    uint _sendDatagramSeq;
    uint _sendReliableIndex;
    readonly uint[] _sendOrderingIndex = new uint[32];
    ushort _sendSplitId;

    readonly HashSet<uint> _receivedReliable = new();
    readonly Dictionary<ushort, SplitAssembly> _splits = new();
    readonly List<uint> _pendingAcks = new();
    readonly Dictionary<uint, SentDatagram> _sentWindow = new();
    readonly object _windowGate = new();

    sealed class SplitAssembly(int count)
    {
        public readonly byte[]?[] Parts = new byte[count][];
        public int Received;
    }

    sealed class SentDatagram(uint seq, byte[] framePayload)
    {
        public uint Seq = seq;
        public readonly byte[] FramePayload = framePayload; // everything after 4-byte datagram header
        public DateTime SentAt = DateTime.UtcNow;
        public int Resends;
    }

    public RakNetPeer(IPEndPoint ep, ulong clientGuid, ushort mtu, SessionCrypto crypto, Func<byte[], Task> sendRaw)
    {
        EndPoint = ep;
        ClientGuid = clientGuid;
        Mtu = mtu;
        _crypto = crypto;
        _sendRaw = sendRaw;
    }

    async Task SendEncryptedLockedAsync(byte[] plain)
    {
        await _sendLock.WaitAsync();
        try
        {
            var enc = _crypto.Encrypt(plain);
            await _sendRaw(enc);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task OnEncryptedDatagramAsync(byte[] raw, Func<byte[], Task> onAppPacket)
    {
        var plain = _crypto.Decrypt(raw);
        if (plain is null)
        {
            Log.Warn($"[{EndPoint}] data-plane decrypt failed len={raw.Length}");
            return;
        }
        if (plain.Length == 0) return;
        LastActivityUtc = DateTime.UtcNow;

        byte flags = plain[0];
        if ((flags & 0x80) == 0)
        {
            Log.Warn($"[{EndPoint}] non-valid RakNet datagram flags=0x{flags:x2} len={plain.Length}");
            return;
        }
        if ((flags & 0x40) != 0)
        {
            HandleAck(plain);
            return;
        }
        if ((flags & 0x20) != 0)
        {
            await HandleNakAsync(plain);
            return;
        }

        if (plain.Length < 4) return;
        uint seq = ReadU24LE(plain.AsSpan(1, 3));
        _pendingAcks.Add(seq);
        await FlushAcksAsync();

        int pos = 4;
        while (pos < plain.Length)
        {
            if (pos + 3 > plain.Length) break;
            byte frameHdr = plain[pos++];
            int reliability = (frameHdr >> 5) & 0x7;
            bool isSplit = (frameHdr & 0x10) != 0;
            int bitLen = BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(pos, 2));
            pos += 2;
            int byteLen = (bitLen + 7) >> 3;

            uint reliableIdx = 0;
            if (reliability is 2 or 3 or 4 or 6 or 7)
            {
                if (pos + 3 > plain.Length) break;
                reliableIdx = ReadU24LE(plain.AsSpan(pos, 3));
                pos += 3;
            }
            if (reliability is 1 or 4)
            {
                if (pos + 3 > plain.Length) break;
                pos += 3;
            }
            if (reliability is 1 or 3 or 4 or 7)
            {
                if (pos + 4 > plain.Length) break;
                pos += 4;
            }

            int splitCount = 0;
            ushort splitId = 0;
            int splitIdx = 0;
            if (isSplit)
            {
                if (pos + 10 > plain.Length) break;
                splitCount = (int)BinaryPrimitives.ReadUInt32BigEndian(plain.AsSpan(pos, 4));
                splitId = BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(pos + 4, 2));
                splitIdx = (int)BinaryPrimitives.ReadUInt32BigEndian(plain.AsSpan(pos + 6, 4));
                pos += 10;
            }

            if (pos + byteLen > plain.Length)
            {
                Log.Warn($"[{EndPoint}] truncated frame byteLen={byteLen} rem={plain.Length - pos}");
                break;
            }
            var body = plain.AsSpan(pos, byteLen).ToArray();
            pos += byteLen;

            if (reliability is 2 or 3 or 4 or 6 or 7)
            {
                if (!_receivedReliable.Add(reliableIdx)) continue;
            }

            byte[]? message = body;
            if (isSplit)
            {
                if (splitCount <= 0 || splitCount > 8192 || splitIdx < 0 || splitIdx >= splitCount) continue;
                if (!_splits.TryGetValue(splitId, out var asm))
                    _splits[splitId] = asm = new SplitAssembly(splitCount);
                if (asm.Parts[splitIdx] is null)
                {
                    asm.Parts[splitIdx] = body;
                    asm.Received++;
                }
                if (asm.Received < asm.Parts.Length) continue;
                _splits.Remove(splitId);
                int total = asm.Parts.Sum(p => p!.Length);
                message = new byte[total];
                int off = 0;
                foreach (var p in asm.Parts) { p!.CopyTo(message, off); off += p.Length; }
            }

            if (message.Length > 0)
                await DispatchMessageAsync(message, onAppPacket);
        }
    }

    async Task DispatchMessageAsync(byte[] msg, Func<byte[], Task> onAppPacket)
    {
        byte id = msg[0];
        switch (id)
        {
            case IdConnectionRequest:
            {
                if (msg.Length < 18) return;
                ulong cGuid = BinaryPrimitives.ReadUInt64BigEndian(msg.AsSpan(1, 8));
                ulong reqTime = BinaryPrimitives.ReadUInt64BigEndian(msg.AsSpan(9, 8));
                Log.Info($"[{EndPoint}] <- ID_CONNECTION_REQUEST guid={cGuid:x16} time={reqTime}");
                await SendConnectionRequestAcceptedAsync(reqTime);
                break;
            }
            case IdNewIncomingConnection:
            {
                Connected = true;
                Log.Info($"[{EndPoint}] <- ID_NEW_INCOMING_CONNECTION (RakNet connected!)");
                await onAppPacket(msg);
                break;
            }
            case IdConnectedPing:
            case 0x51:
            case 0x52:
            case 0x53:
            {
                if (msg.Length < 9) return;
                byte pongId = id == IdConnectedPing ? IdConnectedPong : (byte)(id + 3);
                ulong pingTime = BinaryPrimitives.ReadUInt64BigEndian(msg.AsSpan(1, 8));
                int pongLen = Math.Max(25, msg.Length);
                var pong = new byte[pongLen];
                pong[0] = pongId;
                BinaryPrimitives.WriteUInt64BigEndian(pong.AsSpan(1, 8), pingTime);
                BinaryPrimitives.WriteUInt64BigEndian(pong.AsSpan(9, 8), (ulong)Environment.TickCount64);
                BinaryPrimitives.WriteUInt64BigEndian(pong.AsSpan(17, 8), (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                await SendUnreliableAsync(pong);
                break;
            }
            case IdDisconnectionNotification:
            {
                Disconnected = true;
                // the 0.712 client can put a reason after the id; logged so a join the client abandons shows why
                Log.Info($"[{EndPoint}] <- ID_DISCONNECTION_NOTIFICATION ({msg.Length}B{(msg.Length > 1 ? " " + Convert.ToHexString(msg.AsSpan(1, Math.Min(msg.Length - 1, 96))) + " \"" + new string(msg.Skip(1).Take(96).Select(b => b is >= 32 and < 127 ? (char)b : (char)46).ToArray()) + "\"" : "")})");
                await onAppPacket(msg);
                break;
            }
            default:
            {
                await onAppPacket(msg);
                break;
            }
        }
    }

    async Task SendConnectionRequestAcceptedAsync(ulong requestTime)
    {
        // Match Studio's 104-byte ID_CONNECTION_REQUEST_ACCEPTED layout:
        // ID(1) + clientAddr(7) + systemIndex(2) + 10*internalAddr(70) + reqTime(8) + pongTime(8) + extra(8)
        var buf = new byte[1 + 7 + 2 + 10 * 7 + 8 + 8 + 8];
        int p = 0;
        buf[p++] = IdConnectionRequestAccepted;
        Offline.WriteSystemAddress(buf.AsSpan(p, 7), EndPoint); p += 7;
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(p, 2), 0); p += 2;
        var zeroEp = new IPEndPoint(IPAddress.Loopback, 0);
        for (int i = 0; i < 10; i++) { Offline.WriteSystemAddress(buf.AsSpan(p, 7), zeroEp); p += 7; }
        BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(p, 8), requestTime); p += 8;
        BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(p, 8), (ulong)Environment.TickCount64); p += 8;
        BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(p, 8), (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Log.Info($"[{EndPoint}] -> ID_CONNECTION_REQUEST_ACCEPTED ({buf.Length}B)");
        await SendReliableOrderedAsync(buf, channel: 0);
    }

    public async Task SendUnreliableAsync(ReadOnlyMemory<byte> payload)
    {
        await _sendLock.WaitAsync();
        try
        {
            var dgram = BuildUnreliable(payload.Span);
            await _sendRaw(_crypto.Encrypt(dgram));
        }
        finally
        {
            _sendLock.Release();
        }
    }

    byte[] BuildUnreliable(ReadOnlySpan<byte> span)
    {
        var dgram = new byte[4 + 3 + span.Length];
        uint seq = _sendDatagramSeq++;
        dgram[0] = 0x80;
        WriteU24LE(dgram.AsSpan(1, 3), seq);
        dgram[4] = 0x00; // UNRELIABLE
        BinaryPrimitives.WriteUInt16BigEndian(dgram.AsSpan(5, 2), (ushort)(span.Length * 8));
        span.CopyTo(dgram.AsSpan(7));
        return dgram;
    }

    static readonly object DumpGate = new();
    readonly bool _dumpPackets = RyzonRCC.Protocol.DebugFlags.On("RYZON_DUMP_PACKETS");

    public async Task SendReliableOrderedAsync(ReadOnlyMemory<byte> payload, byte channel = 0)
    {
        if (_dumpPackets)
        {
            lock (DumpGate)
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "packet-dump.txt"),
                    Convert.ToHexString(payload.Span) + Environment.NewLine);
        }
        int maxPayload = Math.Max(400, Mtu - 96);
        uint orderIdx;
        await _sendLock.WaitAsync();
        try { orderIdx = _sendOrderingIndex[channel & 31]++; }
        finally { _sendLock.Release(); }

        if (payload.Length <= maxPayload)
        {
            await SendFrameAsync(payload, reliability: 3, orderIdx, channel, split: null);
            return;
        }

        ushort splitId;
        await _sendLock.WaitAsync();
        try { splitId = _sendSplitId++; }
        finally { _sendLock.Release(); }

        int count = (payload.Length + maxPayload - 1) / maxPayload;
        for (int i = 0; i < count; i++)
        {
            await PaceWindowAsync();
            int off = i * maxPayload;
            int len = Math.Min(maxPayload, payload.Length - off);
            await SendFrameAsync(payload.Slice(off, len), reliability: 3, orderIdx, channel, (count, splitId, i));
        }
    }

    async Task PaceWindowAsync()
    {
        for (int tries = 0; tries < 200; tries++)
        {
            int count;
            lock (_windowGate) count = _sentWindow.Count;
            if (count < 48 || Disconnected) return;
            await Task.Delay(2);
        }
    }

    async Task SendFrameAsync(ReadOnlyMemory<byte> bodyMem, int reliability, uint orderIdx, byte channel, (int Count, ushort Id, int Index)? split)
    {
        await _sendLock.WaitAsync();
        try
        {
            var (seq, frame, dgram) = BuildReliableFrame(bodyMem.Span, reliability, orderIdx, channel, split);
            lock (_windowGate) _sentWindow[seq] = new SentDatagram(seq, frame);
            await _sendRaw(_crypto.Encrypt(dgram));
        }
        finally
        {
            _sendLock.Release();
        }
    }

    (uint Seq, byte[] Frame, byte[] Dgram) BuildReliableFrame(ReadOnlySpan<byte> body, int reliability, uint orderIdx, byte channel, (int Count, ushort Id, int Index)? split)
    {
        int hdrSize = 1 + 2 + 3 + 4 + (split.HasValue ? 10 : 0);
        var frame = new byte[hdrSize + body.Length];
        int p = 0;
        frame[p++] = (byte)((reliability << 5) | (split.HasValue ? 0x10 : 0));
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(p, 2), (ushort)(body.Length * 8)); p += 2;
        uint relIdx = _sendReliableIndex++;
        WriteU24LE(frame.AsSpan(p, 3), relIdx); p += 3;
        WriteU24LE(frame.AsSpan(p, 3), orderIdx); p += 3;
        frame[p++] = channel;
        if (split is var (cnt, id, idx))
        {
            BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(p, 4), (uint)cnt); p += 4;
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(p, 2), id); p += 2;
            BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(p, 4), (uint)idx); p += 4;
        }
        body.CopyTo(frame.AsSpan(p));

        uint seq = _sendDatagramSeq++;
        var dgram = new byte[4 + frame.Length];
        dgram[0] = 0x80;
        WriteU24LE(dgram.AsSpan(1, 3), seq);
        frame.CopyTo(dgram.AsSpan(4));
        return (seq, frame, dgram);
    }

    public async Task TickRetransmitAsync()
    {
        if (Disconnected) return;
        List<SentDatagram>? due = null;
        var now = DateTime.UtcNow;
        lock (_windowGate)
        {
            foreach (var sd in _sentWindow.Values)
            {
                if ((now - sd.SentAt).TotalMilliseconds >= 250 && sd.Resends < 20)
                {
                    due ??= new List<SentDatagram>();
                    due.Add(sd);
                }
            }
        }
        if (due is null) return;

        foreach (var sd in due)
        {
            await _sendLock.WaitAsync();
            try
            {
                uint oldSeq = sd.Seq;
                uint newSeq = _sendDatagramSeq++;
                var dgram = new byte[4 + sd.FramePayload.Length];
                dgram[0] = 0x80;
                WriteU24LE(dgram.AsSpan(1, 3), newSeq);
                sd.FramePayload.CopyTo(dgram.AsSpan(4));
                lock (_windowGate)
                {
                    if (!_sentWindow.Remove(oldSeq)) continue;
                    sd.Seq = newSeq;
                    sd.SentAt = DateTime.UtcNow;
                    sd.Resends++;
                    _sentWindow[newSeq] = sd;
                }
                await _sendRaw(_crypto.Encrypt(dgram));
            }
            finally
            {
                _sendLock.Release();
            }
        }
    }

    async Task FlushAcksAsync()
    {
        if (_pendingAcks.Count == 0) return;
        _pendingAcks.Sort();
        var ranges = new List<(uint Min, uint Max)>();
        uint min = _pendingAcks[0], max = _pendingAcks[0];
        for (int i = 1; i < _pendingAcks.Count; i++)
        {
            uint v = _pendingAcks[i];
            if (v == max) continue;
            if (v == max + 1) max = v;
            else { ranges.Add((min, max)); min = max = v; }
        }
        ranges.Add((min, max));
        _pendingAcks.Clear();

        using var ms = new MemoryStream();
        ms.WriteByte(0xC0);
        ms.WriteByte((byte)(ranges.Count >> 8));
        ms.WriteByte((byte)(ranges.Count & 0xFF));
        var tmp = new byte[3];
        foreach (var (a, b) in ranges)
        {
            ms.WriteByte(a == b ? (byte)1 : (byte)0);
            WriteU24LE(tmp, a); ms.Write(tmp);
            if (a != b) { WriteU24LE(tmp, b); ms.Write(tmp); }
        }
        await SendEncryptedLockedAsync(ms.ToArray());
    }

    void HandleAck(ReadOnlySpan<byte> plain)
    {
        if (plain.Length < 3) return;
        int count = BinaryPrimitives.ReadUInt16BigEndian(plain.Slice(1, 2));
        int pos = 3;
        lock (_windowGate)
        {
            for (int i = 0; i < count && pos < plain.Length; i++)
            {
                bool single = plain[pos++] != 0;
                if (pos + 3 > plain.Length) break;
                uint a = ReadU24LE(plain.Slice(pos, 3)); pos += 3;
                uint b = a;
                if (!single)
                {
                    if (pos + 3 > plain.Length) break;
                    b = ReadU24LE(plain.Slice(pos, 3)); pos += 3;
                }
                for (uint s = a; s <= b; s++) _sentWindow.Remove(s);
            }
        }
    }

    async Task HandleNakAsync(byte[] plain)
    {
        if (plain.Length < 3) return;
        int count = BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(1, 2));
        int pos = 3;
        var toResend = new List<SentDatagram>();
        lock (_windowGate)
        {
            for (int i = 0; i < count && pos < plain.Length; i++)
            {
                bool single = plain[pos++] != 0;
                if (pos + 3 > plain.Length) break;
                uint a = ReadU24LE(plain.AsSpan(pos, 3)); pos += 3;
                uint b = a;
                if (!single)
                {
                    if (pos + 3 > plain.Length) break;
                    b = ReadU24LE(plain.AsSpan(pos, 3)); pos += 3;
                }
                for (uint s = a; s <= b; s++)
                {
                    if (_sentWindow.TryGetValue(s, out var sd)) toResend.Add(sd);
                }
            }
        }
        foreach (var sd in toResend)
        {
            await _sendLock.WaitAsync();
            try
            {
                uint oldSeq = sd.Seq;
                uint newSeq = _sendDatagramSeq++;
                var dgram = new byte[4 + sd.FramePayload.Length];
                dgram[0] = 0x80;
                WriteU24LE(dgram.AsSpan(1, 3), newSeq);
                sd.FramePayload.CopyTo(dgram.AsSpan(4));
                lock (_windowGate)
                {
                    _sentWindow.Remove(oldSeq);
                    sd.Seq = newSeq;
                    sd.SentAt = DateTime.UtcNow;
                    _sentWindow[newSeq] = sd;
                }
                await _sendRaw(_crypto.Encrypt(dgram));
            }
            finally
            {
                _sendLock.Release();
            }
        }
    }

    static uint ReadU24LE(ReadOnlySpan<byte> s) => (uint)(s[0] | (s[1] << 8) | (s[2] << 16));
    static void WriteU24LE(Span<byte> s, uint v) { s[0] = (byte)v; s[1] = (byte)(v >> 8); s[2] = (byte)(v >> 16); }

    public void Dispose()
    {
        _crypto.Dispose();
        _sendLock.Dispose();
    }
}
