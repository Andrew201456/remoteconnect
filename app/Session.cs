using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal sealed record Packet(string Type, string? PublicKey = null, string? Challenge = null,
    string? Signature = null, string? EphemeralKey = null, string? Image = null, int X = 0, int Y = 0,
    int Button = 0, int Key = 0, int Delta = 0, bool BinaryFrames = false, bool DeltaFrames = false, bool StreamV2 = false, int Quality = 0, bool StreamV3 = false, bool StreamV4 = false, bool ClipboardText = false, bool MultiMonitor = false, int Monitor = 0, int MonitorEpoch = 0, MonitorInfo[]? Monitors = null, bool CursorSync = false, int CursorKind = 0, bool VideoH264 = false);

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
    readonly byte[] readBuffer = new byte[65536];
    public CancellationToken Token { get; }
    public string Room { get; }
    public string Challenge { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public bool Host { get; }
    public string? PeerKey, PeerChallenge, PeerId;
    public string? ListenerNonce;
    public bool Authenticated;
    public bool BinaryFrames;
    public bool DeltaFrames, StreamV2, StreamV3, StreamV4, ClipboardText, MultiMonitor, CursorSync, VideoH264;
    int disposed, closing;
    public Session(string room, bool host)
    {
        Host = host;
        Room = room;
        Token = cancel.Token;
        Socket.Options.CollectHttpResponseDetails=true;
        Socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(20);
        Socket.Options.KeepAliveTimeout=TimeSpan.FromSeconds(15);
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
    public Task SendAsync(Packet p) => SendPayloadAsync(JsonSerializer.SerializeToUtf8Bytes(p));
    public async Task SendClipboardAsync(string text)
    {
        if(!Authenticated||!ClipboardText)throw new InvalidOperationException();
        foreach(var part in ClipboardWire.Split(text))await SendPayloadAsync(part).ConfigureAwait(false);
    }
    public Task SendFrameAsync(byte[] jpeg)
    {
        var payload = new byte[jpeg.Length + 1];
        payload[0] = 0xF1;
        jpeg.CopyTo(payload, 1);
        return SendPayloadAsync(payload);
    }
    public Task SendPatchAsync(CapturedFrame frame,bool more)
    {
        if(frame.VideoGeneration>0){
            if(!VideoH264)throw new InvalidOperationException("Video not negotiated.");
            return SendImageAsync(VideoWire.Pack(frame.Jpeg,frame.Region.Size,frame.VideoGeneration,more));
        }
        if (frame.Full) {
            if(!StreamV2)return SendFrameAsync(frame.Jpeg);
            var full=new byte[frame.Jpeg.Length+1];full[0]=0xF1;frame.Jpeg.CopyTo(full,1);
            return SendImageAsync(full);
        }
        var r = frame.Region;
        var payload = new byte[9 + frame.Jpeg.Length];
        payload[0] = more ? (byte)0xF3 : (byte)0xF2;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(1), (ushort)r.X);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(3), (ushort)r.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(5), (ushort)r.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(7), (ushort)r.Height);
        frame.Jpeg.CopyTo(payload, 9);
        return SendImageAsync(payload);
    }
    async Task SendImageAsync(byte[] payload)
    {
        foreach(var part in ImageParts.Split(payload))await SendPayloadAsync(part).ConfigureAwait(false);
    }
    async Task SendPayloadAsync(byte[] plain)
    {
        if(Volatile.Read(ref closing)!=0)throw new OperationCanceledException();
        await sending.WaitAsync(Token).ConfigureAwait(false);
        try
        {
            if(Volatile.Read(ref closing)!=0)throw new OperationCanceledException();
            if (plain.Length > 500_000) throw new InvalidDataException("Packet too large.");
            var b = new byte[36 + plain.Length];
            BinaryPrimitives.WriteInt64BigEndian(b, ++sent);
            RandomNumberGenerator.Fill(b.AsSpan(8, 12));
            using var aes = new AesGcm(sendKey ?? throw new CryptographicException(), 16);
            aes.Encrypt(b.AsSpan(8, 12), plain, b.AsSpan(36), b.AsSpan(20, 16), b.AsSpan(0, 8));
            await Socket.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Binary, true, Token).ConfigureAwait(false);
        }
        finally { sending.Release(); }
    }
    public async Task<(WebSocketMessageType Type, byte[] Data)?> ReceiveAsync()
    {
        var buffer = readBuffer;
        var result=await Socket.ReceiveAsync(new ArraySegment<byte>(buffer),Token).ConfigureAwait(false);
        if(result.MessageType==WebSocketMessageType.Close)return null;
        // Small input, cursor and ACK packets do not need a MemoryStream allocation.
        if(result.EndOfMessage)return (result.MessageType,buffer.AsSpan(0,result.Count).ToArray());
        using var ms=new MemoryStream(Math.Min(524288,Math.Max(65536,result.Count*2)));
        ms.Write(buffer,0,result.Count);
        do{
            result=await Socket.ReceiveAsync(new ArraySegment<byte>(buffer),Token).ConfigureAwait(false);
            if(result.MessageType==WebSocketMessageType.Close)return null;
            if(ms.Length+result.Count>524288)throw new InvalidDataException("Packet too large.");
            ms.Write(buffer,0,result.Count);
        }while(!result.EndOfMessage);
        return (result.MessageType,ms.ToArray());
    }
    public Packet Open(byte[] b) => JsonSerializer.Deserialize<Packet>(OpenPayload(b)) ?? throw new InvalidDataException();
    public byte[] OpenPayload(byte[] b)
    {
        if (b.Length < 37) throw new InvalidDataException();
        long seq = BinaryPrimitives.ReadInt64BigEndian(b);
        if (seq != received + 1) throw new CryptographicException("Invalid packet sequence.");
        var plain = new byte[b.Length - 36];
        using var aes = new AesGcm(receiveKey ?? throw new CryptographicException(), 16);
        aes.Decrypt(b.AsSpan(8, 12), b.AsSpan(36), b.AsSpan(20, 16), plain, b.AsSpan(0, 8));
        received = seq;
        return plain;
    }
    public async Task CloseGracefullyAsync()
    {
        if(Interlocked.Exchange(ref closing,1)!=0)return;
        try{
            using var timeout=new CancellationTokenSource(900);
            await sending.WaitAsync(timeout.Token).ConfigureAwait(false);
            try{if(Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"Session ended",timeout.Token).ConfigureAwait(false);}
            finally{sending.Release();}
        }catch{}finally{Dispose();}
    }
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        cancel.Cancel();
        Socket.Abort();
        Socket.Dispose();
        ephemeral.Dispose();
        if (sendKey != null) CryptographicOperations.ZeroMemory(sendKey);
        if (receiveKey != null) CryptographicOperations.ZeroMemory(receiveKey);
        // Pending operations may still unwind; do not dispose synchronization primitives here.
    }
}
