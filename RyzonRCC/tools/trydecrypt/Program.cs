// Development tool: tries standard key derivations and AEAD ciphers on request 2's encrypted field, using the server's
// own X25519 private key. A combination counts only if the AEAD tag verifies. Input lines: "<sharedHex> <clientPubHex> <serverPubHex> <packetHex>".
using System.Security.Cryptography;

static byte[] H(string s) => Convert.FromHexString(s);
var hits = 0;
foreach (var line in File.ReadAllLines(args[0]))
{
    var p = line.Split(' ');
    byte[] shared = H(p[0]), cpub = H(p[1]), spub = H(p[2]), pkt = H(p[3]);
    var blob = pkt[57..84];
    var after = pkt[96..112];
    var keys = new Dictionary<string, byte[]>
    {
        ["raw"] = shared,
        ["sha256"] = SHA256.HashData(shared),
        ["sha512/32"] = SHA512.HashData(shared)[..32],
        ["sha256(s|c|S)"] = SHA256.HashData([.. shared, .. cpub, .. spub]),
        ["sha256(c|S|s)"] = SHA256.HashData([.. cpub, .. spub, .. shared]),
        ["sha256(s|S|c)"] = SHA256.HashData([.. shared, .. spub, .. cpub]),
        ["hkdf"] = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32),
        ["hkdf(salt=c|S)"] = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, [.. cpub, .. spub]),
        ["hkdf(info=c|S)"] = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, null, [.. cpub, .. spub]),
    };
    var nonces = new Dictionary<string, byte[]>
    {
        ["zero"] = new byte[12], ["after[0..12]"] = after[..12], ["after[4..16]"] = after[4..],
        ["hdr17..29"] = pkt[17..29], ["cpub[0..12]"] = cpub[..12],
    };
    var aads = new Dictionary<string, byte[]> { ["none"] = [], ["pkt0..57"] = pkt[..57], ["hdr17..23"] = pkt[17..23], ["cpub"] = cpub, ["pkt0..23"] = pkt[..23] };
    foreach (var (kn, key) in keys)
    foreach (var (nn, nonce) in nonces)
    foreach (var (an, aad) in aads)
    foreach (var tagFirst in new[] { false, true })
    {
        var tag = tagFirst ? blob[..16] : blob[^16..];
        var ct = tagFirst ? blob[16..] : blob[..^16];
        var plain = new byte[ct.Length];
        foreach (var cipher in new[] { "aesgcm", "chacha" })
        {
            try
            {
                if (cipher == "aesgcm") { using var g = new AesGcm(key, 16); g.Decrypt(nonce, ct, tag, plain, aad); }
                else { using var c = new ChaCha20Poly1305(key); c.Decrypt(nonce, ct, tag, plain, aad); }
                hits++;
                Console.WriteLine($"HIT {cipher} key={kn} nonce={nn} aad={an} tagFirst={tagFirst}: {Convert.ToHexString(plain)}");
            }
            catch (CryptographicException) { }
        }
    }
}
Console.WriteLine(hits == 0 ? "no combination verified" : $"{hits} verified");
