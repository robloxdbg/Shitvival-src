using System.Collections.Concurrent;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

/// <summary>
/// Authoritative TextChatService manager shared across all connected peers.
/// Handles TextSource replication across peers, channel/ownership validation,
/// rate limiting, and verified 0.712 ServerToClientMessageReplicateSignal broadcasts.
/// </summary>
public sealed class ChatManager
{
    public const int StatusUnknown = 1;
    public const int StatusSuccess = 2;
    public const int StatusSending = 3;
    public const int StatusTextFilterFailed = 4;
    public const int StatusFloodchecked = 5;
    public const int StatusInvalidPrivacySettings = 6;
    public const int StatusInvalidTextChannelPermissions = 7;
    public const int StatusMessageTooLong = 8;

    const int MaxMessageLength = 200;
    const int MaxMessagesPerWindow = 6;
    static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(5);

    public sealed class Participant
    {
        public required byte PeerId { get; init; }
        public required long UserId { get; init; }
        public required string UserName { get; init; }
        public required string DisplayName { get; init; }
        public required uint PlayerId { get; init; }
        public required uint GeneralTextSourceId { get; init; }
        public required uint SystemTextSourceId { get; init; }
        public required Func<byte[], Task> SendAsync { get; init; }

        readonly object _rateLock = new();
        readonly Queue<DateTime> _recentSends = new();

        public bool TryConsumeRateLimit()
        {
            var now = DateTime.UtcNow;
            lock (_rateLock)
            {
                while (_recentSends.Count > 0 && now - _recentSends.Peek() > RateWindow)
                    _recentSends.Dequeue();
                if (_recentSends.Count >= MaxMessagesPerWindow)
                    return false;
                _recentSends.Enqueue(now);
                return true;
            }
        }
    }

    readonly NetSchema _schema;
    readonly PlaceWorld _world;
    readonly ConcurrentDictionary<byte, Participant> _participants = new();

    public ChatManager(NetSchema schema, PlaceWorld world)
    {
        _schema = schema;
        _world = world;
    }

    /// <summary>
    /// Registers a newly joined player, sends them existing players' TextSources,
    /// and replicates the new player's TextSources to all other connected peers.
    /// </summary>
    public async Task RegisterAsync(Participant newcomer)
    {
        var existing = _participants.Values.Where(p => p.PeerId != newcomer.PeerId).ToList();
        _participants[newcomer.PeerId] = newcomer;

        if (!_schema.TryGet("TextSource", out var tsCls))
            return;

        // Send existing players' TextSources to the newcomer
        if (existing.Count > 0)
        {
            var toNewcomer = BuildTextSourcesPacket(tsCls, existing);
            if (toNewcomer is not null)
            {
                try { await newcomer.SendAsync(toNewcomer); }
                catch (ObjectDisposedException) { _participants.TryRemove(newcomer.PeerId, out _); }   // left while we were sending
                catch (Exception ex) { Log.Warn($"ChatManager: failed sending existing TextSources to {newcomer.UserName}: {ex.Message}"); }
            }

            // Broadcast newcomer's TextSources to existing players
            var toExisting = BuildTextSourcesPacket(tsCls, [newcomer]);
            if (toExisting is not null)
            {
                foreach (var peer in existing)
                {
                    try { await peer.SendAsync(toExisting); }
                    catch (ObjectDisposedException) { _participants.TryRemove(peer.PeerId, out _); }   // left while we were sending
                    catch (Exception ex) { Log.Warn($"ChatManager: failed replicating TextSource to {peer.UserName}: {ex.Message}"); }
                }
            }
        }
    }

    /// <summary>
    /// Unregisters a disconnected player and removes their TextSources on remaining peers.
    /// </summary>
    public async Task UnregisterAsync(byte peerId)
    {
        if (!_participants.TryRemove(peerId, out var gone))
            return;

        var remaining = _participants.Values.ToList();
        if (remaining.Count == 0)
            return;

        var delPkt = BuildDeleteTextSourcesPacket(gone.GeneralTextSourceId, gone.SystemTextSourceId);
        if (delPkt is null)
            return;

        foreach (var peer in remaining)
        {
            try { await peer.SendAsync(delPkt); }
            catch (ObjectDisposedException) { _participants.TryRemove(peer.PeerId, out _); }   // left while we were sending
            catch (Exception ex) { Log.Warn($"ChatManager: failed deleting TextSource on {peer.UserName}: {ex.Message}"); }
        }
    }

    /// <summary>
    /// Handles ClientToServerMessageReplicateSignalV2 and ClientToServerMessageReplicateSignalV3.
    /// Verified 0.712 argument order:
    ///   args[0] = text (string)
    ///   args[1] = metadata (string)
    ///   args[2] = messageId (string)
    ///   args[3] = textSource (Ref)  -- ignored for authority; server uses participant.GeneralTextSourceId
    ///   args[4] = textChannel (Ref) -- validated against RBXGeneral
    ///   args[5] = verified (bool, V3 only)
    ///   args[6] = isEscapedFlagEnabled (bool, V3 only)
    /// </summary>
    public void HandleClientChatMessage(byte peerId, string endpointLabel, object?[] args)
    {
        if (args.Length < 5)
            return;

        if (!_participants.TryGetValue(peerId, out var sender))
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Ignoring message from unregistered peer {peerId}");
            return;
        }

        string text = args[0] as string ?? "";
        string metadata = args[1] as string ?? "";
        string messageId = args[2] as string ?? "";
        uint requestedChannelId = args[4] is ValueTuple<byte, uint> ch ? ch.Item2 : 0u;
        if (requestedChannelId == 0)
            requestedChannelId = _world.RbxGeneralChannelId;

        long unixTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string safeLogText = SanitizeForLog(text);

        // Validate target channel (only RBXGeneral allows client sending; RBXSystem is read-only)
        if (_world.RbxGeneralChannelId == 0 || requestedChannelId != _world.RbxGeneralChannelId)
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Rejected message from {sender.UserName} to unauthorized channel 0x{requestedChannelId:x}");
            SendStatusToSender(sender, text, metadata, messageId, requestedChannelId, unixTs, StatusInvalidTextChannelPermissions);
            return;
        }

        if (text.Length > MaxMessageLength)
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Rejected oversized message ({text.Length} chars) from {sender.UserName}");
            SendStatusToSender(sender, text[..MaxMessageLength], metadata, messageId, _world.RbxGeneralChannelId, unixTs, StatusMessageTooLong);
            return;
        }

        if (!sender.TryConsumeRateLimit())
        {
            Log.Warn($"[{endpointLabel}] [CHAT] Floodchecked message from {sender.UserName}");
            SendStatusToSender(sender, text, metadata, messageId, _world.RbxGeneralChannelId, unixTs, StatusFloodchecked);
            return;
        }

        text = ChatFilter.Apply(text);   // what everyone (the sender included) sees
        Log.Info($"[{endpointLabel}] [CHAT] {sender.UserName}: {safeLogText} (msgId={SanitizeForLog(messageId)}, ch=0x{_world.RbxGeneralChannelId:x}, src=0x{sender.GeneralTextSourceId:x})");

        var pkt = BuildServerToClientMessagePacket(
            text: text,
            prefixText: "",
            metadata: metadata,
            messageId: messageId,
            textSourceId: sender.GeneralTextSourceId,
            textChannelId: _world.RbxGeneralChannelId,
            unixTimestamp: unixTs,
            status: StatusSuccess);

        if (pkt is null)
            return;

        foreach (var peer in _participants.Values)
        {
            _ = SendSafeAsync(peer, pkt);
        }
    }

    void SendStatusToSender(Participant sender, string text, string metadata, string messageId, uint channelId, long unixTs, int status)
    {
        var pkt = BuildServerToClientMessagePacket(
            text: text,
            prefixText: "",
            metadata: metadata,
            messageId: messageId,
            textSourceId: sender.GeneralTextSourceId,
            textChannelId: channelId,
            unixTimestamp: unixTs,
            status: status);
        if (pkt is not null)
            _ = SendSafeAsync(sender, pkt);
    }

    static async Task SendSafeAsync(Participant peer, byte[] pkt)
    {
        try { await peer.SendAsync(pkt); }
        catch (ObjectDisposedException) { }   // left while we were sending
        catch (Exception ex) { Log.Warn($"ChatManager: send to {peer.UserName} failed: {ex.Message}"); }
    }

    /// <summary>
    /// Builds 0x83 EventInvocation for TextChatService.ServerToClientMessageReplicateSignal.
    /// Verified 0.712 argument order:
    ///   (text, prefixText, metadata, messageId, textSource, textChannel, timestamp, status)
    /// </summary>
    public byte[]? BuildServerToClientMessagePacket(
        string text,
        string prefixText,
        string metadata,
        string messageId,
        uint textSourceId,
        uint textChannelId,
        long unixTimestamp,
        int status)
    {
        if (!_world.ServiceIds.TryGetValue("TextChatService", out uint tcsId) ||
            !_schema.TryGet("TextChatService", out var tcsCls))
            return null;

        ushort eventId = tcsCls.GlobalEventIdx("ServerToClientMessageReplicateSignal");
        var w = new NetWriter(256);
        w.WriteU8(0x83);
        w.WriteU8(0x07);
        w.WriteRef(tcsId);
        w.WriteU16LE(eventId);
        w.WriteString(text);
        w.WriteString(prefixText);
        w.WriteString(metadata);
        w.WriteString(messageId);
        w.WriteRef(textSourceId);
        w.WriteRef(textChannelId);
        w.WriteU64LE((ulong)(unixTimestamp * 1000));   // DateTime: Unix milliseconds
        w.WriteVarInt((ulong)(uint)status);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    byte[]? BuildTextSourcesPacket(SchemaClass tsCls, IEnumerable<Participant> participants)
    {
        if (_world.RbxGeneralChannelId == 0 && _world.RbxSystemChannelId == 0)
            return null;

        var w = new NetWriter(256);
        w.WriteU8(0x83);
        int count = 0;

        foreach (var p in participants)
        {
            if (_world.RbxGeneralChannelId != 0 && p.GeneralTextSourceId != 0)
            {
                WriteTextSourceInstance(w, tsCls, p.GeneralTextSourceId, _world.RbxGeneralChannelId, canSend: true, p.UserId, p.UserName);
                count++;
            }
            if (_world.RbxSystemChannelId != 0 && p.SystemTextSourceId != 0)
            {
                WriteTextSourceInstance(w, tsCls, p.SystemTextSourceId, _world.RbxSystemChannelId, canSend: false, p.UserId, p.UserName);
                count++;
            }
        }

        if (count == 0) return null;
        w.WriteU8(0x00);
        return w.ToArray();
    }

    static void WriteTextSourceInstance(
        NetWriter w, SchemaClass tsCls, uint id, uint channelId, bool canSend, long userId, string userName)
    {
        w.WriteU8(0x02);
        w.WriteRef(id);
        w.WriteU16LE(tsCls.Id);
        w.WriteU8(0xFF); // no pre-props

        var props = new List<(SchemaProp Prop, object Val)>(3);
        if (tsCls.PropByName.TryGetValue("CanSend", out var pCanSend)) props.Add((pCanSend, canSend));
        if (tsCls.PropByName.TryGetValue("UserIdReplicated", out var pUid)) props.Add((pUid, userId));
        if (tsCls.PropByName.TryGetValue("Name", out var pName)) props.Add((pName, userName));
        props.Sort((a, b) => a.Prop.LocalIndex.CompareTo(b.Prop.LocalIndex));

        foreach (var (sp, val) in props)
        {
            w.WriteU8(sp.LocalIndex);
            switch (sp.Type)
            {
                case PropType.Bool:
                    w.WriteBool((bool)val);
                    break;
                case PropType.Int64:
                    w.WriteZigZag64((long)val);
                    break;
                case PropType.CachedName:
                    w.WriteCachedName((string)val);
                    break;
                case PropType.String:
                    w.WriteString((string)val);
                    break;
            }
        }

        w.WriteU8(0xFF);
        w.WriteRef(channelId);
    }

    static byte[]? BuildDeleteTextSourcesPacket(uint generalTsId, uint systemTsId)
    {
        if (generalTsId == 0 && systemTsId == 0) return null;
        var w = new NetWriter(32);
        w.WriteU8(0x83);
        if (generalTsId != 0)
        {
            w.WriteU8(0x01);
            w.WriteRef(generalTsId);
        }
        if (systemTsId != 0)
        {
            w.WriteU8(0x01);
            w.WriteRef(systemTsId);
        }
        w.WriteU8(0x00);
        return w.ToArray();
    }

    static string SanitizeForLog(string s) =>
        s.Replace('\r', ' ').Replace('\n', ' ');
}
