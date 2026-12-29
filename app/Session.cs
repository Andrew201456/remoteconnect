using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record Packet(string Type, string? PublicKey = null, string? Challenge = null,
    string? Signature = null, string? EphemeralKey = null, int X = 0, int Y = 0,
    int Button = 0, int Key = 0, int Delta = 0, bool BinaryFrames = false, bool DeltaFrames = false, bool StreamV2 = false, int Quality = 0, bool StreamV3 = false, bool StreamV4 = false, bool ClipboardText = false, bool MultiMonitor = false, int Monitor = 0, int MonitorEpoch = 0, MonitorInfo[]? Monitors = null, bool CursorSync = false, int CursorKind = 0, bool VideoH264 = false, bool Avc444 = false, bool LiveTuning = false, bool LiveAudio = false,
    bool WindowsEncoder = false,bool FfmpegEncoder = false,LiveStreamOptions? StreamOptions = null,
    LiveVideoConfig? VideoConfig = null,LiveHostStats? StreamStats = null,int HardwareEncoders = 0,
    bool DesktopStatus = false, DesktopControlState? DesktopState = null, int DesktopEpoch = 0,
    bool LanTransport = false, string[]? LanAddresses = null, int LanPort = 0,bool SystemActions=false,string? SystemActionError=null,long InputStamp=0,bool RtcTransport=false,string? RtcSignal=null,bool RtcMore=false,bool DirtyTiles=false,string? HostComputer=null,string? HostUser=null,int HostWindowsSession=-1,
    bool ClipboardImages=false, ClipboardImageReceipt? ClipboardImageResult=null, bool ClipboardFiles=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool RemoteUpdates=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    int UpdateRequestId=0,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    RemoteUpdateProgress? UpdateProgress=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    string? AppVersion=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool ClipboardFileOptIn=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool AudioOptIn=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool IdleProbe=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool RtcVideoLane=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool ClipboardPaste=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool KeyboardLayoutSync=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    uint KeyboardLayout=0,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool PauseNoticeUpdates=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    bool ClickFeedback=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool Conversation=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? ChatText=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool? InstallationMode=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool InstallationRequest=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] int ClickFailure=0,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool RestoreFocus=false);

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

internal sealed partial class Session : IDisposable
{
    public readonly ClientWebSocket Socket = new();
    readonly CancellationTokenSource cancel = new();
    TcpClient? directClient;
    RtcDesktopTransport? rtcTransport;
    internal bool UsingRtc=>rtcTransport!=null;
    internal bool IsDirect => directClient != null || rtcTransport != null;
    internal bool IsDirectLan => directClient != null;
    internal bool RtcCapable,DirtyTiles,ClipboardImages,ClipboardFileOptIn,RtcVideoLane;
    internal bool HasRtcVideoLane=>rtcTransport?.HasVideoLane==true;
    internal bool RtcVideoBackpressured=>rtcTransport?.VideoBackpressured==true;
    internal void EnableRtcVideoReceive(){if(!Host&&HasRtcVideoLane)rtcTransport!.EnableVideoReceive();}
    internal volatile bool ClipboardFiles;
    internal string? HostComputer,HostUser;
    internal Version? HostVersion;
    internal bool? HostInstallationMode;
    internal bool CanAskForInstallation,AskedForInstallation;
    internal bool PendingInstallPreference,SkipInstallPreference;
    internal Action? OnInstallationRequest;
    internal int LastClickFailure;
    internal bool ConsumeInstallationRequest(Packet p){
        if(p.Type!="askInstallation")return false;
        if(Host&&Authenticated&&CanAskForInstallation&&!Token.IsCancellationRequested)
            OnInstallationRequest?.Invoke();
        return true;
    }
    internal int HostWindowsSession=-1;
    internal string HostDescription=>HostComputer==null||HostUser==null?"":$"{HostComputer} / {HostUser} (Windows session {HostWindowsSession})";
    internal string TransportLabel=>rtcTransport!=null?"WebRTC P2P (UDP)":directClient!=null?"Direct LAN":"Cloudflare relay";
    internal bool LanCapable;
    readonly SemaphoreSlim sending = new(1, 1),videoSending=new(1,1);
    byte[]? sendKey, receiveKey;
    byte[]? authBinding,viewerAuthDigest;
    readonly ECDiffieHellman ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    public string EphemeralKey => Convert.ToBase64String(ephemeral.ExportSubjectPublicKeyInfo());
    public string? PeerEphemeral;
    public bool KeysReady => sendKey != null;
    long sent, received,videoSent,videoReceived;
    readonly byte[] readBuffer = new byte[65536];
    public CancellationToken Token { get; }
    public string Room { get; }
    public string Challenge { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public bool Host { get; }
    public string? PeerKey, PeerChallenge, PeerId;
    public string? ListenerNonce;
    public bool Authenticated;
    public bool BinaryFrames;
    public bool DeltaFrames, StreamV2, StreamV3, StreamV4, ClipboardText, MultiMonitor, CursorSync, VideoH264, Avc444, UseFfmpeg;
    public volatile bool LiveAudio;
    internal bool AudioOptIn,IdleProbe;
    internal bool CanEnableAudio => LiveTuning && (LiveAudio || AudioOptIn);
    internal bool GrantSessionAudio(bool localHost)
    {
        if(!Authenticated || Host!=localHost || !LiveTuning || !AudioOptIn || LiveAudio)return false;
        LiveAudio=true;
        return true;
    }
    public bool LiveTuning,WindowsEncoder,FfmpegEncoder,DesktopStatus,SystemActions,RemoteUpdates,KeyboardLayoutSync,PauseNoticeUpdates,ClickFeedback;
    public int HardwareEncoders;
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
        authBinding=salt;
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
    static bool IsVideoControl(string type)=>type is "monitors" or "monitorChanged" or "desktopState" or "videoConfig" or "cursor" or "streamIdle";
    public Task SendAsync(Packet p) => SendPayloadAsync(JsonSerializer.SerializeToUtf8Bytes(p),
        videoLane:Host&&HasRtcVideoLane&&IsVideoControl(p.Type));
    public async Task SendClipboardAsync(string text)
    {
        if(!Authenticated||!ClipboardText)throw new InvalidOperationException();
        foreach(var part in ClipboardWire.Split(text))await SendPayloadAsync(part).ConfigureAwait(false);
    }
    public Task SendAudioAsync(byte[] payload)
    {
        if(!Authenticated||!LiveAudio)throw new InvalidOperationException("Audio not negotiated.");
        return SendPayloadAsync(payload);
    }
    internal async Task SendVideoAsync(VideoFrame frame,bool more,ScreenUploadBudget upload,CancellationToken token,
        Action? markTail=null,bool framePaced=false)
    {
        if(framePaced&&(!Host||!HasRtcVideoLane))throw new InvalidOperationException("Frame pacing requires the independent video lane.");
        if(!VideoH264||!Authenticated)throw new InvalidOperationException("Video not negotiated.");
        if(frame.IsTilePatch&&(!DirtyTiles||more||frame.Bytes.Length>ScreenUploadBudget.RecordBytes))
            throw new InvalidOperationException("Invalid tile update.");
        var image=frame.IsTilePatch?frame.Bytes:VideoWire.Pack(frame.Bytes,frame.Size,frame.Generation,more);
        int recordLimit=framePaced?RtcDesktopTransport.ChunkSize-36:ScreenUploadBudget.RecordBytes;
        foreach(var part in ImageParts.Split(image,recordLimit)){
            if(!framePaced)await upload.WaitForRecordAsync(token).ConfigureAwait(false);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            await SendPayloadAsync(part,deadline.Token,part[0]==0xF4?null:markTail,
                videoLane:Host&&HasRtcVideoLane).ConfigureAwait(false);
            if(!framePaced)upload.RecordWritten(part.Length,Stopwatch.GetTimestamp());
        }
    }
    async Task SendPayloadAsync(byte[] plain,CancellationToken cancellation=default,Action? beforeWrite=null,bool videoLane=false)
    {
        if(Volatile.Read(ref closing)!=0)throw new OperationCanceledException();
        var token=cancellation.CanBeCanceled?cancellation:Token;
        var sendLock=videoLane?videoSending:sending;
        await sendLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if(Volatile.Read(ref closing)!=0)throw new OperationCanceledException();
            if (plain.Length > 500_000) throw new InvalidDataException("Packet too large.");
            int length=36+plain.Length;
            // Only one sender owns this buffer. Return it after the asynchronous write
            // completes and transmit exactly the authenticated record, never the pool capacity.
            var b=ArrayPool<byte>.Shared.Rent(length);
            try{
                // Separate authenticated sequences allow independent SCTP
                // delivery without weakening replay protection or record ordering.
                BinaryPrimitives.WriteInt64BigEndian(b, videoLane?-checked(++videoSent):checked(++sent));
                RandomNumberGenerator.Fill(b.AsSpan(8,12));
                using var aes=new AesGcm(sendKey??throw new CryptographicException(),16);
                aes.Encrypt(b.AsSpan(8,12),plain,b.AsSpan(36,plain.Length),b.AsSpan(20,16),b.AsSpan(0,8));
                if(!videoLane&&!Host&&!Authenticated&&sent==1)viewerAuthDigest=SHA256.HashData(b.AsSpan(0,length));
                beforeWrite?.Invoke();
                if(rtcTransport is { } rtc)
                    await rtc.SendAsync(b.AsMemory(0,length),token,video:videoLane).ConfigureAwait(false);
                else if(directClient is { } direct)
                    await DirectLanTransport.WriteRecordAsync(direct.GetStream(),b.AsMemory(0,length),token).ConfigureAwait(false);
                else await Socket.SendAsync(new ArraySegment<byte>(b,0,length),WebSocketMessageType.Binary,true,token).ConfigureAwait(false);
            }finally{ArrayPool<byte>.Shared.Return(b);}
        }
        finally { sendLock.Release(); }
    }
    public async Task<(WebSocketMessageType Type, byte[] Data)?> ReceiveAsync(CancellationToken cancellation=default)
    {
        var readToken=cancellation.CanBeCanceled?cancellation:Token;
        if(rtcTransport is { } rtc){
            var bytes=await rtc.ReadAsync(readToken).ConfigureAwait(false);
            return bytes==null?null:(WebSocketMessageType.Binary,bytes);
        }
        if(directClient is { } direct){
            var bytes=await DirectLanTransport.ReadRecordAsync(direct.GetStream(),readToken).ConfigureAwait(false);
            return bytes==null?null:(WebSocketMessageType.Binary,bytes);
        }
        var buffer = readBuffer;
        var result=await Socket.ReceiveAsync(new ArraySegment<byte>(buffer),readToken).ConfigureAwait(false);
        if(result.MessageType==WebSocketMessageType.Close)return null;
        // Small input, cursor and ACK packets do not need a MemoryStream allocation.
        if(result.EndOfMessage)return (result.MessageType,buffer.AsSpan(0,result.Count).ToArray());
        using var ms=new MemoryStream(Math.Min(524288,Math.Max(65536,result.Count*2)));
        ms.Write(buffer,0,result.Count);
        do{
            result=await Socket.ReceiveAsync(new ArraySegment<byte>(buffer),readToken).ConfigureAwait(false);
            if(result.MessageType==WebSocketMessageType.Close)return null;
            if(ms.Length+result.Count>524288)throw new InvalidDataException("Packet too large.");
            ms.Write(buffer,0,result.Count);
        }while(!result.EndOfMessage);
        return (result.MessageType,ms.ToArray());
    }
    // A rejection proves only the host identity and binds the exact failed auth record.
    // Never return ciphertext or a password-derived verifier when password verification fails.
    internal static byte[] PasswordRejectionProof(byte[] binding,byte[] recordDigest)
    {
        if(binding.Length!=32||recordDigest.Length!=32)throw new CryptographicException();
        ReadOnlySpan<byte> domain="RemoteConnect/v2/password-rejected/"u8;
        byte[] proof=new byte[domain.Length+64];
        domain.CopyTo(proof);binding.CopyTo(proof,domain.Length);recordDigest.CopyTo(proof,domain.Length+32);
        return proof;
    }
    internal bool CanRejectPassword(byte[] record)=>Host&&!Authenticated&&KeysReady&&authBinding!=null&&received==0&&
        record.Length is >=37 and <=4096&&BinaryPrimitives.ReadInt64BigEndian(record)==1;
    internal Task SendPasswordRejectionAsync(Identity identity,byte[] record)
    {
        if(!CanRejectPassword(record))throw new InvalidOperationException();
        return SendHandshakeAsync(new Packet("passwordRejected",Signature:identity.Sign(PasswordRejectionProof(authBinding!,SHA256.HashData(record)))));
    }
    internal bool IsSignedPasswordRejection(byte[] record)
    {
        if(Host||Authenticated||!KeysReady||authBinding==null||viewerAuthDigest==null||PeerKey==null||
            record.Length is <37 or >4096||record[0]!=(byte)'{')return false;
        try{
            var packet=JsonSerializer.Deserialize<Packet>(record);
            return packet is {Type:"passwordRejected",Signature:not null}&&
                Identity.Verify(Convert.FromBase64String(PeerKey),PasswordRejectionProof(authBinding,viewerAuthDigest),packet.Signature);
        }catch(Exception ex) when(ex is JsonException or CryptographicException or FormatException or ArgumentException){return false;}
    }
    public Packet Open(byte[] b) => JsonSerializer.Deserialize<Packet>(OpenPayload(b)) ?? throw new InvalidDataException();
    public byte[] OpenPayload(byte[] b)
    {
        if (b.Length < 37) throw new InvalidDataException();
        long seq = BinaryPrimitives.ReadInt64BigEndian(b);
        bool videoLane=seq<0;
        if(videoLane?Host||!Authenticated||!HasRtcVideoLane||seq!=-checked(videoReceived+1):seq!=checked(received+1))
            throw new CryptographicException("Invalid packet sequence.");
        var plain = new byte[b.Length - 36];
        using var aes = new AesGcm(receiveKey ?? throw new CryptographicException(), 16);
        aes.Decrypt(b.AsSpan(8, 12), b.AsSpan(36), b.AsSpan(20, 16), plain, b.AsSpan(0, 8));
        if(videoLane){
            bool valid=plain[0] is 0xF4 or 0xF5||VideoWire.IsVideo(plain[0])||plain[0]==DirtyTileWire.Marker||
                plain[0]==(byte)'{'&&IsVideoControl(JsonSerializer.Deserialize<Packet>(plain)?.Type??"");
            if(!valid)throw new InvalidDataException("Invalid video lane payload.");
            videoReceived++;
        }else received = seq;
        return plain;
    }
    static async Task ObserveCancellationAsync(Task callbacks){
        try{await callbacks.ConfigureAwait(false);}
        catch(Exception ex){StreamTrace.Write("Session cancellation: "+ex.GetType().Name);}
    }
    public async Task CloseGracefullyAsync()
    {
        if(Interlocked.Exchange(ref closing,1)!=0)return;
        if(Socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived)){
            Dispose();return;
        }
        // Do not run network shutdown or wait on SCTP callbacks on the UI thread.
        var shutdown=Task.Run(CloseRelayAsync);
        try{await shutdown.WaitAsync(TimeSpan.FromMilliseconds(1250)).ConfigureAwait(false);}
        catch(TimeoutException){
            StreamTrace.Write("Relay close deadline reached");
            Dispose();
        }
    }
    async Task CloseRelayAsync()
    {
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
        // Signal cancellation immediately but keep callback work off the UI.
        _=ObserveCancellationAsync(cancel.CancelAsync());
        try{Socket.Abort();}catch(Exception ex){StreamTrace.Write("Relay abort: "+ex.GetType().Name);}
        Socket.Dispose();
        directClient?.Dispose();
        rtcTransport?.Dispose();
        ephemeral.Dispose();
        if (sendKey != null) CryptographicOperations.ZeroMemory(sendKey);
        if (receiveKey != null) CryptographicOperations.ZeroMemory(receiveKey);
        // Pending operations may still unwind; do not dispose synchronization primitives here.
    }
}
