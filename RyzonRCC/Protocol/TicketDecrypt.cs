using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RyzonRCC.Protocol;

public sealed record JoinInfo(long UserId, string UserName, string DisplayName, int AccountAge, long CharacterAppearanceId);

/// <summary>
/// Decrypts Roblox 0.712 c2s 0x90 (ID_SUBMIT_TICKET) using DataBlockEncryptor
/// (AES-128 reverse-CBC with key[i] = (i * 7) ^ 0xFE) and extracts player join info.
/// </summary>
public static class TicketDecrypt
{
    static readonly byte[] Key = BuildKey();

    static byte[] BuildKey()
    {
        var k = new byte[16];
        for (int i = 0; i < 16; i++) k[i] = (byte)((i * 7) ^ 0xFE);
        return k;
    }

    public static JoinInfo? ParsePacket90(ReadOnlySpan<byte> msg)
    {
        if (msg.Length < 33 || msg[0] != 0x90) return null;
        var body = msg[1..];
        if ((body.Length & 15) != 0) return null;

        // AES-128 ECB decrypt each block, then reverse-CBC XOR with next ciphertext block
        var dec = new byte[body.Length];
        using (var aes = Aes.Create())
        {
            aes.Key = Key;
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            using var xform = aes.CreateDecryptor();
            xform.TransformBlock(body.ToArray(), 0, body.Length, dec, 0);
        }

        var pt = new byte[body.Length];
        ReadOnlySpan<byte> nextCt = stackalloc byte[16];
        for (int off = body.Length - 16; off >= 0; off -= 16)
        {
            for (int j = 0; j < 16; j++)
                pt[off + j] = (byte)(dec[off + j] ^ nextCt[j]);
            nextCt = body.Slice(off, 16);
        }

        int padLen = pt[5] & 0xF;
        int start = 6 + padLen;
        if (start >= pt.Length) return null;

        // The ticket JSON sits between random padding bytes, which can themselves contain '{' or '}'. So try
        // each '{' in turn and read exactly one JSON value from it (trailing bytes are ignored); the ticket is
        // the first object that parses and has a UserId.
        var payload = pt.AsSpan(start);
        Exception? lastError = null;
        for (int i = payload.IndexOf((byte)'{'); i >= 0; )
        {
            var info = TryParseJson(payload[i..], ref lastError);
            if (info is not null) return info;
            int next = payload[(i + 1)..].IndexOf((byte)'{');
            i = next < 0 ? -1 : i + 1 + next;
        }
        Log.Warn($"Ticket JSON parse error: {lastError?.Message ?? "no JSON object found"}");
        return null;
    }

    static JoinInfo? TryParseJson(ReadOnlySpan<byte> json, ref Exception? lastError)
    {
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { AllowTrailingCommas = true });
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("UserId", out _)) return null;
            long userId = root.TryGetProperty("UserId", out var u) ? u.GetInt64() : 1;
            string userName = root.TryGetProperty("UserName", out var un) ? (un.GetString() ?? $"Player{userId}") : $"Player{userId}";
            string displayName = root.TryGetProperty("DisplayName", out var dn) ? (dn.GetString() ?? userName) : userName;
            int age = root.TryGetProperty("AccountAge", out var ag) ? ag.GetInt32() : 1;
            long charAppId = root.TryGetProperty("CharacterAppearanceId", out var ca) ? ca.GetInt64() : userId;
            return new JoinInfo(userId, userName, displayName, age, charAppId);
        }
        catch (Exception ex)
        {
            lastError = ex;
            return null;
        }
    }
}
