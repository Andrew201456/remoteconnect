using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Threading.Channels;
using System.Text;
using SIPSorcery.Net;

// Reliable ordered SCTP over DTLS/ICE UDP preserves the existing authenticated
// record sequence. The application still encrypts every record with its session key.
// No TURN credentials or unauthenticated remote-access listener are introduced.
internal sealed class RtcDesktopTransport : IDisposable
{
    internal const int MaxRecord=500036,ChunkSize=16384;
    // Keep the reliable ordered channel short. A large SCTP backlog delays
    // input, clipboard receipts and newer frames behind older screen data.
    internal const int MaxBufferedBytes=48*1024;
    readonly RTCPeerConnection peer;
    readonly TaskCompletionSource<bool> opened=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource<bool> videoOpened=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly RtcReceiveQueue incoming=new(),videoIncoming=new();
    readonly bool splitVideo;
    volatile bool receiveVideo;
    readonly object gate=new();
    readonly RtcRecordAssembler assembler=new(),videoAssembler=new();
    RTCDataChannel? channel,videoChannel;
    int disposed,failed;
    internal bool HasVideoLane=>splitVideo;
    internal bool VideoBackpressured=>videoChannel is { } dc&&dc.bufferedAmount>MaxBufferedBytes;
    internal void EnableVideoReceive()=>receiveVideo=true;
    internal RtcDesktopTransport(bool stun=true,bool splitVideo=false){
        this.splitVideo=splitVideo;
        peer=new RTCPeerConnection(new RTCConfiguration{
            iceServers=stun?new List<RTCIceServer>{new(){urls="stun:stun.cloudflare.com:3478"}}:new List<RTCIceServer>()
        });
        peer.ondatachannel+=Attach;
        peer.onconnectionstatechange+=state=>{
            if(state==RTCPeerConnectionState.failed)Fail("peer-failed");
            else if(state==RTCPeerConnectionState.closed)Fail("peer-closed");
        };
    }
    void Fail(string reason){
        if(Interlocked.Exchange(ref failed,1)!=0)return;
        if(reason!="disposed")StreamTrace.Write($"WebRTC transport ended reason={reason}");
        opened.TrySetResult(false);
        videoOpened.TrySetResult(false);
        incoming.Complete();videoIncoming.Complete();
    }
    void Attach(RTCDataChannel next){
        bool video=next.label=="flamedesk-video-v1"&&splitVideo;
        if(video?Interlocked.CompareExchange(ref videoChannel,next,null)!=null:
            next.label!="flamesupport-records"||Interlocked.CompareExchange(ref channel,next,null)!=null){
            next.close();return;
        }
        var ready=video?videoOpened:opened;
        var assembly=video?videoAssembler:assembler;
        var queue=video?videoIncoming:incoming;
        next.onopen+=()=>ready.TrySetResult(true);
        next.onclose+=()=>Fail("data-channel-closed");
        next.onerror+=_=>Fail("data-channel-error");
        next.onmessage+=(_,_,bytes)=>{
            lock(gate){
                if(Volatile.Read(ref failed)!=0)return;
                try{
                    var record=assembly.Add(bytes);
                    if(record!=null&&!queue.TryWrite(record))Fail("receive-backlog-limit");
                }catch(InvalidDataException){Fail("invalid-record");}
            }
        };
        if(next.readyState==RTCDataChannelState.open)ready.TrySetResult(true);
    }
    async Task GatherAsync(CancellationToken token){
        long until=Environment.TickCount64+1800;
        while(peer.iceGatheringState!=RTCIceGatheringState.complete&&Environment.TickCount64<until)
            await Task.Delay(20,token).ConfigureAwait(false);
    }
    internal async Task<string> OfferAsync(CancellationToken token){
        Attach(await peer.createDataChannel("flamesupport-records",new RTCDataChannelInit{ordered=true}).WaitAsync(token).ConfigureAwait(false));
        if(splitVideo)Attach(await peer.createDataChannel("flamedesk-video-v1",new RTCDataChannelInit{ordered=true}).WaitAsync(token).ConfigureAwait(false));
        await GatherAsync(token).ConfigureAwait(false);
        var offer=peer.createOffer();
        await peer.setLocalDescription(offer).WaitAsync(token).ConfigureAwait(false);
        return offer.sdp;
    }
    internal async Task<string> AnswerAsync(string sdp,CancellationToken token){
        if(peer.setRemoteDescription(new RTCSessionDescriptionInit{type=RTCSdpType.offer,sdp=sdp})!=SetDescriptionResultEnum.OK)
            throw new InvalidDataException("WebRTC offer rejected.");
        await GatherAsync(token).ConfigureAwait(false);
        var answer=peer.createAnswer();
        await peer.setLocalDescription(answer).WaitAsync(token).ConfigureAwait(false);
        return answer.sdp;
    }
    internal void AcceptAnswer(string sdp){
        if(peer.setRemoteDescription(new RTCSessionDescriptionInit{type=RTCSdpType.answer,sdp=sdp})!=SetDescriptionResultEnum.OK)
            throw new InvalidDataException("WebRTC answer rejected.");
    }
    internal static byte[] PathProof(byte[] key)=>HMACSHA256.HashData(key,"FlameSupport/WebRTC/path-proof/v1"u8);
    internal async Task<bool> VerifyPathAsync(byte[] sendKey,byte[] receiveKey,CancellationToken token){
        if(!await opened.Task.WaitAsync(token).ConfigureAwait(false))return false;
        if(splitVideo&&!await videoOpened.Task.WaitAsync(token).ConfigureAwait(false))return false;
        await SendAsync(PathProof(sendKey),token).ConfigureAwait(false);
        var proof=await incoming.ReadAsync(token).ConfigureAwait(false);
        if(proof==null||!CryptographicOperations.FixedTimeEquals(proof,PathProof(receiveKey)))return false;
        if(!splitVideo)return true;
        await SendAsync(VideoPathProof(sendKey),token,video:true).ConfigureAwait(false);
        var videoProof=await videoIncoming.ReadAsync(token).ConfigureAwait(false);
        return videoProof!=null&&CryptographicOperations.FixedTimeEquals(videoProof,VideoPathProof(receiveKey));
    }
    internal static byte[] VideoPathProof(byte[] key)=>HMACSHA256.HashData(key,"FlameDesk/WebRTC/video-path/v1"u8);
    internal async Task SendAsync(ReadOnlyMemory<byte> record,CancellationToken token,bool video=false){
        if(record.Length<32||record.Length>MaxRecord)throw new InvalidDataException("Invalid WebRTC record.");
        var dc=(video?videoChannel:channel)??throw new IOException("WebRTC channel unavailable.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(10000);
        for(int offset=0;offset<record.Length;){
            while(dc.bufferedAmount>MaxBufferedBytes){
                if(Volatile.Read(ref failed)!=0||dc.readyState!=RTCDataChannelState.open)throw new IOException("WebRTC closed.");
                // Short asynchronous waits keep a full video lane from
                // introducing a coarse scheduler tick after each drain.
                await Task.Delay(2,deadline.Token).ConfigureAwait(false);
            }
            deadline.Token.ThrowIfCancellationRequested();
            if(Volatile.Read(ref failed)!=0||dc.readyState!=RTCDataChannelState.open)throw new IOException("WebRTC closed.");
            int count=Math.Min(ChunkSize,record.Length-offset);
            byte[] part=new byte[count+4];
            BinaryPrimitives.WriteInt32BigEndian(part,offset==0?record.Length:0);
            record.Slice(offset,count).CopyTo(part.AsMemory(4));
            dc.send(part);
            offset+=count;
        }
    }
    internal async Task<byte[]?> ReadAsync(CancellationToken token)
    {
        if(!receiveVideo)return await incoming.ReadAsync(token).ConfigureAwait(false);
        while(true){
            token.ThrowIfCancellationRequested();
            // The video lane maintains its own FIFO. Control records do not
            // wait behind all previously received screen records.
            if(incoming.TryRead(out var control))return control;
            if(videoIncoming.TryRead(out var frame))return frame;
            using var wake=CancellationTokenSource.CreateLinkedTokenSource(token);
            var controlReady=incoming.WaitAsync(wake.Token);
            var videoReady=videoIncoming.WaitAsync(wake.Token);
            var first=await Task.WhenAny(controlReady,videoReady).ConfigureAwait(false);
            bool ready=await first.ConfigureAwait(false);
            wake.Cancel();
            if(!ready)return null;
        }
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        Fail("disposed");
        // Both readers are complete. Native peer cleanup cannot hold the next
        // connection (or the WinForms message loop) hostage.
        _=Task.Run(()=>{
            try{peer.Dispose();}catch(Exception ex){StreamTrace.Write("WebRTC close: "+ex.GetType().Name);}
        });
    }
}

// SCTP callbacks cannot wait for the UI or decoder. Buffer bursts in order,
// with separate bounds for many small records and a few large video records.
internal sealed class RtcReceiveQueue
{
    internal const int RecordLimit = 96, ByteLimit = 4 * 1024 * 1024;
    readonly Channel<byte[]> channel=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(RecordLimit){
        SingleReader=true,FullMode=BoundedChannelFullMode.Wait});
    int bytes;

    internal bool TryWrite(byte[] record){
        if(Interlocked.Add(ref bytes,record.Length)<=ByteLimit&&channel.Writer.TryWrite(record))return true;
        Interlocked.Add(ref bytes,-record.Length);
        return false;
    }

    internal bool TryRead(out byte[]? record){
        if(!channel.Reader.TryRead(out record))return false;
        Interlocked.Add(ref bytes,-record.Length);return true;
    }
    internal Task<bool> WaitAsync(CancellationToken token)=>channel.Reader.WaitToReadAsync(token).AsTask();
    internal async Task<byte[]?> ReadAsync(CancellationToken token){
        try{
            var record=await channel.Reader.ReadAsync(token).ConfigureAwait(false);
            Interlocked.Add(ref bytes,-record.Length);
            return record;
        }catch(ChannelClosedException){return null;}
    }

    internal void Complete()=>channel.Writer.TryComplete();
}

internal sealed class RtcRecordAssembler
{
    byte[]? pending;
    int written;
    internal byte[]? Add(byte[] part){
        if(part.Length<5||part.Length>RtcDesktopTransport.ChunkSize+4)throw new InvalidDataException();
        int size=BinaryPrimitives.ReadInt32BigEndian(part);
        if(pending==null){
            if(size<32||size>RtcDesktopTransport.MaxRecord)throw new InvalidDataException();
            pending=new byte[size];written=0;
        }else if(size!=0)throw new InvalidDataException();
        int count=part.Length-4;
        if(count!=Math.Min(RtcDesktopTransport.ChunkSize,pending.Length-written))throw new InvalidDataException();
        Buffer.BlockCopy(part,4,pending,written,count);written+=count;
        if(written!=pending.Length)return null;
        var complete=pending;pending=null;written=0;return complete;
    }
}

internal sealed partial class Session
{
    const int MaxRtcSignal=48*1024,SignalChunk=1600;
    async Task SendRtcSignalAsync(string type,string? sdp){
        string signal=sdp==null?"":Convert.ToBase64String(Encoding.UTF8.GetBytes(sdp));
        if(signal.Length>MaxRtcSignal)signal="";
        for(int offset=0;;){
            int count=Math.Min(SignalChunk,signal.Length-offset);
            bool more=offset+count<signal.Length;
            await SendAsync(new Packet(type,RtcSignal:signal.Substring(offset,count),RtcMore:more)).ConfigureAwait(false);
            if(!more)return;
            offset+=count;
        }
    }
    async Task<string?> ReadRtcSignalAsync(string type){
        var builder=new StringBuilder();
        while(true){
            var packet=await ReadLanPacketAsync(type).ConfigureAwait(false);
            if(packet.RtcSignal==null||packet.RtcSignal.Length>SignalChunk||
               builder.Length+packet.RtcSignal.Length>MaxRtcSignal||
               (packet.RtcMore&&packet.RtcSignal.Length!=SignalChunk))throw new InvalidDataException("Invalid WebRTC signal.");
            builder.Append(packet.RtcSignal);
            if(!packet.RtcMore)break;
        }
        return builder.Length==0?null:Encoding.UTF8.GetString(Convert.FromBase64String(builder.ToString()));
    }
    void InstallRtc(RtcDesktopTransport candidate){
        Token.ThrowIfCancellationRequested();rtcTransport=candidate;
        if(Token.IsCancellationRequested){candidate.Dispose();Token.ThrowIfCancellationRequested();}
    }
    internal async Task NegotiateRtcAsync(){
        if(!Authenticated||!RtcCapable||IsDirect||sendKey==null||receiveKey==null)throw new InvalidOperationException();
        RtcDesktopTransport? candidate=null;
        bool verified=false;
        try{
            if(Host){
                string? offer=null;
                try{
                    using var setup=CancellationTokenSource.CreateLinkedTokenSource(Token);setup.CancelAfter(2500);
                    candidate=new RtcDesktopTransport(splitVideo:RtcVideoLane);
                    offer=await candidate.OfferAsync(setup.Token).ConfigureAwait(false);
                }catch(Exception ex) when(!Token.IsCancellationRequested){StreamTrace.Write("WebRTC offer: "+ex.GetType().Name);}
                await SendRtcSignalAsync("rtcOffer",offer).ConfigureAwait(false);
                string? answer=await ReadRtcSignalAsync("rtcAnswer").ConfigureAwait(false);
                if(candidate!=null&&offer!=null&&answer!=null){
                    try{
                        candidate.AcceptAnswer(answer);
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(Token);timeout.CancelAfter(4500);
                        verified=await candidate.VerifyPathAsync(sendKey,receiveKey,timeout.Token).ConfigureAwait(false);
                    }catch(Exception ex) when(!Token.IsCancellationRequested){StreamTrace.Write("WebRTC path: "+ex.GetType().Name);}
                }
                var result=await ReadLanPacketAsync("rtcResult").ConfigureAwait(false);
                bool use=verified&&result.RtcTransport;
                await SendAsync(new Packet("rtcCommit",RtcTransport:use)).ConfigureAwait(false);
                if(use){InstallRtc(candidate!);candidate=null;}
            }else{
                string? offer=await ReadRtcSignalAsync("rtcOffer").ConfigureAwait(false);
                string? answer=null;
                if(offer!=null){
                    try{
                        using var setup=CancellationTokenSource.CreateLinkedTokenSource(Token);setup.CancelAfter(2500);
                        candidate=new RtcDesktopTransport(splitVideo:RtcVideoLane);
                        answer=await candidate.AnswerAsync(offer,setup.Token).ConfigureAwait(false);
                    }catch(Exception ex) when(!Token.IsCancellationRequested){StreamTrace.Write("WebRTC answer: "+ex.GetType().Name);}
                }
                await SendRtcSignalAsync("rtcAnswer",answer).ConfigureAwait(false);
                if(candidate!=null&&answer!=null){
                    try{
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(Token);timeout.CancelAfter(4500);
                        verified=await candidate.VerifyPathAsync(sendKey,receiveKey,timeout.Token).ConfigureAwait(false);
                    }catch(Exception ex) when(!Token.IsCancellationRequested){StreamTrace.Write("WebRTC path: "+ex.GetType().Name);}
                }
                await SendAsync(new Packet("rtcResult",RtcTransport:verified)).ConfigureAwait(false);
                var commit=await ReadLanPacketAsync("rtcCommit").ConfigureAwait(false);
                if(commit.RtcTransport){
                    if(!verified||candidate==null)throw new IOException("WebRTC path agreement failed.");
                    InstallRtc(candidate);candidate=null;
                }
            }
            if(!IsDirect)StreamTrace.Write("WebRTC unavailable; retaining encrypted Cloudflare relay");
        }finally{candidate?.Dispose();}
    }
}
