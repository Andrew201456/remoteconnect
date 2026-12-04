using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal sealed record Packet(string Type, string? PublicKey = null, string? Challenge = null,
    string? Signature = null, string? EphemeralKey = null, string? Image = null, int X = 0, int Y = 0,
    int Button = 0, int Key = 0, int Delta = 0);

internal sealed class Identity : IDisposable
{
    readonly ECDsa key;
    public string PublicKey { get; }
    public string Id { get; }
    public Identity()
    {
        const string name = "RemoteConnect.DeviceIdentity.v1";
        using var cng = CngKey.Exists(name) ? CngKey.Open(name) :
            CngKey.Create(CngAlgorithm.ECDsaP256, name, new CngKeyCreationParameters
            { ExportPolicy = CngExportPolicies.None, KeyUsage = CngKeyUsages.Signing });
        key = new ECDsaCng(cng);
        var bytes = key.ExportSubjectPublicKeyInfo();
        PublicKey = Convert.ToBase64String(bytes);
        Id = Fingerprint(bytes);
    }
    public static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    public string Sign(byte[] transcript) => Convert.ToBase64String(key.SignData(transcript, HashAlgorithmName.SHA256));
    public static bool Verify(byte[] publicKey, byte[] transcript, string signature)
    {
        using var k = ECDsa.Create();
        k.ImportSubjectPublicKeyInfo(publicKey, out int used);
        return used == publicKey.Length && k.KeySize == 256 &&
            k.VerifyData(transcript, Convert.FromBase64String(signature), HashAlgorithmName.SHA256);
    }
    public void Dispose() => key.Dispose();
}

internal sealed class Session : IDisposable
{
    public readonly ClientWebSocket Socket = new();
    readonly CancellationTokenSource cancel = new();
    readonly SemaphoreSlim sending = new(1, 1);
    byte[]? sendKey, receiveKey;
    readonly ECDiffieHellman ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    public string EphemeralKey => Convert.ToBase64String(ephemeral.ExportSubjectPublicKeyInfo());
    public string? PeerEphemeral;
    public bool KeysReady => sendKey != null;
    long sent, received;
    public CancellationToken Token { get; }
    public string Room { get; }
    public string Challenge { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public bool Host { get; }
    public string? PeerKey, PeerChallenge, PeerId;
    public bool Authenticated;
    public Session(string room, bool host)
    {
        Host = host;
        Room = room;
        Token = cancel.Token;
    }
    public byte[] Transcript(bool signerIsHost, string ownPublicKey)
    {
        if (PeerKey == null || PeerChallenge == null || PeerEphemeral == null) throw new InvalidOperationException();
        return Encoding.UTF8.GetBytes(string.Join("|", "RemoteConnect/v2", Room,
            Host ? Challenge : PeerChallenge, Host ? PeerChallenge : Challenge,
            Host ? ownPublicKey : PeerKey, Host ? PeerKey : ownPublicKey,
            Host ? EphemeralKey : PeerEphemeral, Host ? PeerEphemeral : EphemeralKey,
            signerIsHost ? "host" : "viewer"));
    }
    public void EstablishKeys(string password, string ownPublicKey)
    {
        if (PeerEphemeral == null || KeysReady) throw new CryptographicException();
        var salt = SHA256.HashData(Transcript(true, ownPublicKey));
        using var remote = ECDiffieHellman.Create();
        var bytes = Convert.FromBase64String(PeerEphemeral);
        remote.ImportSubjectPublicKeyInfo(bytes, out int used);
        if (used != bytes.Length || remote.KeySize != 256) throw new CryptographicException();
        var shared = ephemeral.DeriveKeyFromHash(remote.PublicKey, HashAlgorithmName.SHA256);
        var pass = Rfc2898DeriveBytes.Pbkdf2(password, salt, 300_000, HashAlgorithmName.SHA256, 32);
        var material = new byte[64]; shared.CopyTo(material, 0); pass.CopyTo(material, 32);
        var master = HKDF.DeriveKey(HashAlgorithmName.SHA256, material, 32, salt, "RemoteConnect/v2/session"u8.ToArray());
        var hostKey = HMACSHA256.HashData(master, "RemoteConnect/host/v2"u8);
        var viewKey = HMACSHA256.HashData(master, "RemoteConnect/viewer/v2"u8);
        sendKey = Host ? hostKey : viewKey;
        receiveKey = Host ? viewKey : hostKey;
        foreach (var b in new[] { shared, pass, material, master }) CryptographicOperations.ZeroMemory(b);
        ephemeral.Dispose();
    }
    public async Task SendHandshakeAsync(Packet packet)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(packet);
        if (bytes.Length > 4096) throw new InvalidDataException();
        await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Binary, true, Token);
    }
    public async Task SendAsync(Packet p)
    {
        await sending.WaitAsync(Token);
        try
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(p);
            if (plain.Length > 500_000) throw new InvalidDataException("Packet too large.");
            var b = new byte[36 + plain.Length];
            BinaryPrimitives.WriteInt64BigEndian(b, ++sent);
            RandomNumberGenerator.Fill(b.AsSpan(8, 12));
            using var aes = new AesGcm(sendKey ?? throw new CryptographicException(), 16);
            aes.Encrypt(b.AsSpan(8, 12), plain, b.AsSpan(36), b.AsSpan(20, 16), b.AsSpan(0, 8));
            await Socket.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Binary, true, Token);
        }
        finally { sending.Release(); }
    }
    public async Task<(WebSocketMessageType Type, byte[] Data)?> ReceiveAsync()
    {
        var buffer = new byte[16384];
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await Socket.ReceiveAsync(new ArraySegment<byte>(buffer), Token);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, result.Count);
            if (ms.Length > 524288) throw new InvalidDataException("Packet too large.");
        } while (!result.EndOfMessage);
        return (result.MessageType, ms.ToArray());
    }
    public Packet Open(byte[] b)
    {
        if (b.Length < 37) throw new InvalidDataException();
        long seq = BinaryPrimitives.ReadInt64BigEndian(b);
        if (seq != received + 1) throw new CryptographicException("Invalid packet sequence.");
        var plain = new byte[b.Length - 36];
        using var aes = new AesGcm(receiveKey ?? throw new CryptographicException(), 16);
        aes.Decrypt(b.AsSpan(8, 12), b.AsSpan(36), b.AsSpan(20, 16), plain, b.AsSpan(0, 8));
        received = seq;
        return JsonSerializer.Deserialize<Packet>(plain) ?? throw new InvalidDataException();
    }
    public void Dispose()
    {
        cancel.Cancel();
        Socket.Abort();
        Socket.Dispose();
        ephemeral.Dispose();
        if (sendKey != null) CryptographicOperations.ZeroMemory(sendKey);
        if (receiveKey != null) CryptographicOperations.ZeroMemory(receiveKey);
        // Pending operations may still unwind; do not dispose synchronization primitives here.
    }
}
