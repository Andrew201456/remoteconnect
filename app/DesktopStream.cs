using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// One decoded frame waiting for presentation. The UI never gates receive/ACK.
internal sealed class LatestDesktopFrame : IDisposable
{
    readonly object gate=new();
    (Bitmap Image,int Bytes,int Epoch,long ReadyAt)? frame;
    int replaced;
    bool closed;
    internal int TakeReplacedCount()=>Interlocked.Exchange(ref replaced,0);
    internal Action? FrameAvailable;
    CursorSnapshot? cursor;
    internal volatile LiveVideoConfig? VideoConfig;
    internal volatile LiveHostStats? HostStats;
    internal volatile LiveViewerStats? ViewerStats;
    internal long HostStatsAt,IdleAt;
    internal CursorSnapshot? CursorState=>Volatile.Read(ref cursor);
    internal void SetCursor(int kind,int epoch)=>Volatile.Write(ref cursor,new CursorSnapshot(kind,epoch));
    internal void Publish(Bitmap image,int bytes,int epoch=0)
    {
        lock(gate) {
            if(closed){image.Dispose();return;}
            if(frame is { } queued){
                queued.Image.Dispose();
                Interlocked.Increment(ref replaced);
            }
            frame=(image,bytes,epoch,Stopwatch.GetTimestamp());
        }
        // Never invoke a presentation callback while holding the frame lock.
        FrameAvailable?.Invoke();
    }
    internal (Bitmap Image,int Bytes,int Epoch,long ReadyAt)? Take()
    {
        lock(gate){var result=frame;frame=null;return result;}
    }
    public void Dispose()
    {
        lock(gate){closed=true;frame?.Image.Dispose();frame=null;FrameAvailable=null;}
    }
}

// Bounds transport backlog by both count and bytes. Only one producer captures.
internal sealed class DesktopFrameWindow
{
    readonly object gate=new();
    readonly Queue<(long At,int Bytes,long SentAt)> queue=new();
    int bytes;
    long delay;
    // Small desktop patches are latency-bound, not bandwidth-bound. Permit
    // more of them in flight without allowing a large stale image queue.
    internal bool CanCapture {get{lock(gate)return WindowAllows(queue.Count,bytes,delay);}}
    internal static bool WindowAllows(int count,int bytes,long delay)=>bytes<420000&&
        (bytes<96000?count<6:count<4&&(delay<220||count<2));
    internal int Pending {get{lock(gate)return queue.Count;}}
    internal bool CanPrepare(bool sending){lock(gate)return !sending||delay<120||bytes<96000;}
    internal long Delay {get{lock(gate)return delay;}}
    internal void Add(long at,int size,long sentAt=0)
    {
        lock(gate){
            if(queue.Count>=6||bytes>=420000)throw new InvalidOperationException("Frame window full.");
            queue.Enqueue((at,size,sentAt));bytes+=size;
        }
    }
    internal long Ack(long now)=>Ack(now,out _);
    internal long Ack(long now,out long sentAt)
    {
        lock(gate){
            if(queue.Count==0)throw new InvalidDataException("Unexpected frame acknowledgment.");
            var frame=queue.Dequeue();bytes-=frame.Bytes;
            sentAt=frame.SentAt;
            long sample=Math.Max(0,now-frame.At);
            delay=delay==0?sample:(delay*3+sample)/4;
            return sample;
        }
    }
    internal bool Expired(long now)
    {
        lock(gate)return queue.TryPeek(out var oldest)&&now-oldest.At>10000;
    }
}

internal sealed class CapturePacer
{
    long deadline,interval;
    long slowUntil;

    internal static int MaxFps(int mode)=>mode==3?30:60;

    internal int TargetFps(int maximum,long now,long acknowledgmentDelay,int captureMs)
    {
        if(acknowledgmentDelay>=180||captureMs>22)slowUntil=now+1200;
        return now<slowUntil?Math.Min(maximum,30):maximum;
    }

    internal long Remaining(long now)=>Math.Max(0,deadline-now);

    internal bool TryStart(long now,long period)
    {
        if(interval!=period){
            interval=period;
            deadline=0;
        }
        if(now<deadline)return false;
        // Keep the cadence through short scheduler delays, but never burst frames
        // after congestion or a slow capture.
        deadline=deadline==0||now-deadline>=period
            ?now+period
            :Math.Max(deadline+period,now+period*3/4);
        return true;
    }
}

// The capture pump runs in the background. A per-session timer avoids rounding
// a 60 FPS deadline up to the next coarse Windows scheduler tick.
internal sealed class CaptureWait : WaitHandle
{
    const uint HighResolution=0x2;
    const uint SynchronizeAndModify=0x00100002;
    static readonly TimeSpan PollInterval=TimeSpan.FromMilliseconds(2);
    static readonly TimeSpan MaxWait=TimeSpan.FromMilliseconds(8);
    readonly CancellationToken token;
    readonly WaitHandle[] handles;

    internal CaptureWait(CancellationToken token)
    {
        this.token=token;
        SafeWaitHandle=CreateWaitableTimerExW(0,null,HighResolution,SynchronizeAndModify);
        handles=[token.WaitHandle,this];
    }

    internal Task WaitAsync(long remaining=0)
    {
        token.ThrowIfCancellationRequested();
        TimeSpan delay=remaining>0?Stopwatch.GetElapsedTime(0,remaining):PollInterval;
        long due=-Math.Clamp(delay.Ticks,1,MaxWait.Ticks);
        if(SafeWaitHandle.IsInvalid||
            !SetWaitableTimer(SafeWaitHandle,ref due,0,0,0,false))
            return Task.Delay(PollInterval,token);
        WaitAny(handles);
        token.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes,string? name,uint flags,uint access);

    [DllImport("kernel32.dll",ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long due,int period,nint callback,nint state,
        [MarshalAs(UnmanagedType.Bool)] bool resume);
}

internal static class DesktopStream
{
    // All capture, encoding, socket I/O and ACK bookkeeping happen on background threads.
    internal static async Task RunHostAsync(Session s,Rectangle[] displays,int initialMode,Func<Packet,Rectangle,Task> input,Func<string,Task> clipboard,Func<bool,Task> audioStatus)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(s.Token);
        var token=stop.Token;
        var flow=new DesktopFrameWindow();
        int mode=initialMode,videoRestart=0;
        var options=new LiveStreamOptions();
        var selection=new MonitorSelection(0,0);
        if(s.MultiMonitor)await s.SendAsync(new Packet("monitors",Monitors:displays.Select((r,i)=>new MonitorInfo(i,r.Width,r.Height)).ToArray())).ConfigureAwait(false);
        async Task Read()
        {
            long lastLog=Environment.TickCount64;
            TimingSamples acknowledgments=default;
            using var clip=new ClipboardWire();
            bool requestedVideoRestart=false;
            while(!token.IsCancellationRequested){
                var message=await s.ReceiveAsync().ConfigureAwait(false);
                if(message==null)return;
                if(message.Value.Type!=WebSocketMessageType.Binary)throw new InvalidDataException();
                var payload=s.OpenPayload(message.Value.Data);
                if(payload[0]==ClipboardWire.Marker){
                    if(!s.ClipboardText)throw new InvalidDataException();
                    var text=clip.Add(payload);if(text!=null)await clipboard(text).ConfigureAwait(false);
                    continue;
                }
                var packet=System.Text.Json.JsonSerializer.Deserialize<Packet>(payload)??throw new InvalidDataException();
                if(packet.Type=="frameAck"){
                    long now=Environment.TickCount64;
                    flow.Ack(now,out long sentAt);
                    acknowledgments.Add(Stopwatch.GetElapsedTime(sentAt).TotalMilliseconds);
                    if(now-lastLog>=1000){
                        lastLog=now;
                        StreamTrace.Write($"pipeline host ack count={acknowledgments.Count} ack_rtt_ms={acknowledgments.Take()} pending={flow.Pending}");
                    }
                }else if(packet.Type=="videoDefaults"&&s.LiveTuning){
                    Interlocked.Exchange(ref videoRestart,2);
                }else if(packet.Type=="videoFallback"){
                    if(packet.Quality!=VideoWire.RetryFps)throw new IOException("Το άλλο PC δεν μπόρεσε να αποκωδικοποιήσει το H.264.");
                    if(!requestedVideoRestart||s.LiveTuning){
                        requestedVideoRestart=true;
                        Interlocked.Exchange(ref videoRestart,1);
                    }
                }
                else if(packet.Type=="streamOptions"&&s.LiveTuning&&packet.StreamOptions is { } requested){
                    var next=requested.Normalize();
                    Volatile.Write(ref options,next with {Audio=s.LiveAudio&&next.Audio});
                }
                else if(packet.Type=="quality") Interlocked.Exchange(ref mode,Math.Clamp(packet.Quality,0,3));
                else if(packet.Type=="monitorSelect" && s.MultiMonitor){
                    var current=Volatile.Read(ref selection);
                    if(packet.Monitor>=0&&packet.Monitor<displays.Length&&packet.MonitorEpoch>current.Epoch){
                        await input(new Packet("release"),displays[current.Index]).ConfigureAwait(false);
                        Volatile.Write(ref selection,new MonitorSelection(packet.Monitor,packet.MonitorEpoch));
                    }
                }else {
                    var current=Volatile.Read(ref selection);
                    if(!s.MultiMonitor||packet.Type=="release"||packet.MonitorEpoch==current.Epoch)
                        await input(packet,displays[current.Index]).ConfigureAwait(false);
                }
            }
        }
        async Task Send()
        {
            using var video=new MfDesktopCapture();
            using var audio=s.LiveAudio?new RemoteAudioCapture():null;
            var userVideo=new LiveStreamOptions();
            var activeVideo=userVideo;
            bool audioWanted=false,audioActive=false,restored=false;
            Task? audioOutgoing=null;
            long nextAudio=0,lastStats=0,lastVideo=0,lastIdle=0;
            int sentGeneration=0;
            var pacer=new CapturePacer();
            using var captureWait=new CaptureWait(token);
            bool videoAt60=true;
            long lastAdapt=Environment.TickCount64;
            long reportAt=lastAdapt;
            long sentBytes=0;
            TimingSamples setup=default,copy=default,prepare=default,encode=default,queue=default,send=default;
            using var cpu=new StreamCpuMeter();
            cpu.Sample();
            string? lastBackend=null;
            int adaptive=1,cost=0,previousMode=initialMode;
            Task? outgoing=null,cursorOutgoing=null;
            int sentEpoch=-1;
            int lastCursor=-1,lastCursorEpoch=-1;
            long lastCursorPoll=0;
            StreamTrace.Write("v3 background host started");
            while(!token.IsCancellationRequested){
                if(outgoing is {IsCompleted:true}){await outgoing.ConfigureAwait(false);outgoing=null;}
                if(cursorOutgoing is {IsCompleted:true}){await cursorOutgoing.ConfigureAwait(false);cursorOutgoing=null;}
                if(audioOutgoing is {IsCompleted:true}){await audioOutgoing.ConfigureAwait(false);audioOutgoing=null;}
                long now=Environment.TickCount64;
                var requested=Volatile.Read(ref options);
                if(audio!=null){
                    if(audioWanted!=requested.Audio){audioWanted=requested.Audio;audio.SetEnabled(audioWanted);}
                    bool transmitting=audioWanted&&audio.IsActive;
                    if(transmitting!=audioActive){audioActive=transmitting;await audioStatus(audioActive).ConfigureAwait(false);}
                    long audioClock=Stopwatch.GetTimestamp();
                    if(audioOutgoing==null&&audioClock>=nextAudio&&audio.Take() is { } packet){
                        nextAudio=Math.Max(nextAudio+Stopwatch.Frequency/50,audioClock-Stopwatch.Frequency/100);
                        audioOutgoing=s.SendAudioAsync(packet);
                    }
                }
                var videoOnly=requested.Audio?requested with {Audio=false}:requested;
                if(videoOnly!=userVideo){
                    if(activeVideo.BitrateKbps!=videoOnly.BitrateKbps||activeVideo.Adaptive!=videoOnly.Adaptive)video.Reset();
                    userVideo=activeVideo=videoOnly;
                    restored=false;videoAt60=true;
                }
                if(flow.Expired(now))throw new IOException("Δεν επιβεβαιώνονται τα frames.");
                if(s.CursorSync&&cursorOutgoing==null&&now-lastCursorPoll>=25){
                    lastCursorPoll=now;var cursorSelection=Volatile.Read(ref selection);
                    int kind=RemoteCursor.ReadKind();
                    if(kind!=lastCursor||cursorSelection.Epoch!=lastCursorEpoch){
                        lastCursor=kind;lastCursorEpoch=cursorSelection.Epoch;
                        cursorOutgoing=s.SendAsync(new Packet("cursor",CursorKind:kind,MonitorEpoch:cursorSelection.Epoch));
                    }
                }
                if(s.LiveTuning&&lastVideo!=0&&outgoing==null&&cursorOutgoing==null&&flow.Pending==0&&
                    now-lastVideo>=1500&&now-lastIdle>=1500){
                    lastIdle=now;
                    cursorOutgoing=s.SendAsync(new Packet("streamIdle"));
                }
                int selected=Volatile.Read(ref mode);
                if(selected!=previousMode){previousMode=selected;adaptive=1;}
                if(selected==0&&activeVideo.Adaptive&&now-lastAdapt>=1800&&flow.Delay>0){
                    if(flow.Delay>260||cost>75)adaptive=Math.Max(0,adaptive-1);
                    else if(flow.Delay<160&&cost<45)adaptive=Math.Min(2,adaptive+1);
                    lastAdapt=now;
                }
                int restart=Interlocked.Exchange(ref videoRestart,0);
                if(restart!=0){
                    if(restart==2){activeVideo=new LiveStreamOptions();restored=true;}
                    StreamTrace.Write(restart==2?"H264 viewer requested default settings":"H264 host retry at 30 FPS requested by viewer");
                    videoAt60=false;
                    video.Reset();
                }
                var current=Volatile.Read(ref selection);
                Rectangle desktop=displays[current.Index];
                var (backend,chroma444)=s.LiveTuning
                    ?activeVideo.SelectEncoder(s.WindowsEncoder,s.FfmpegEncoder,s.Avc444,s.HardwareEncoders)
                    :(s.UseFfmpeg?H264Backend.X264:H264Backend.Windows,s.Avc444);
                var videoSpec=activeVideo.SelectVideo(selected,adaptive,flow.Delay,desktop.Size,backend==H264Backend.X264,!videoAt60);
                int fps=activeVideo.Adaptive?pacer.TargetFps(videoSpec.Fps,now,flow.Delay,cost):videoSpec.Fps;
                long period=(Stopwatch.Frequency+fps-1)/fps;
                if(!flow.CanCapture||!flow.CanPrepare(outgoing is {IsCompleted:false})){
                    await captureWait.WaitAsync().ConfigureAwait(false);continue;
                }
                long captureStarted=Stopwatch.GetTimestamp();
                if(!pacer.TryStart(captureStarted,period)){
                    await captureWait.WaitAsync(pacer.Remaining(captureStarted)).ConfigureAwait(false);continue;
                }
                bool switched=current.Epoch!=sentEpoch;
                List<VideoFrame>? frames;
                try{
                    frames=video.Capture(desktop,videoSpec,current.Epoch,backend,chroma444);
                }catch(Exception ex) when(videoSpec.Fps>VideoWire.RetryFps){
                    StreamTrace.Write("H264 retry at 30 FPS: "+ex.GetType().Name+" "+ex.Message);
                    videoAt60=false;
                    video.Reset();
                    continue;
                }catch(Exception ex) when(s.LiveTuning&&!restored&&activeVideo!=new LiveStreamOptions()){
                    StreamTrace.Write("H264 test settings failed: "+ex.GetType().Name+" "+ex.Message);
                    activeVideo=new LiveStreamOptions();
                    restored=true;videoAt60=false;
                    video.Reset();
                    continue;
                }catch(Exception ex){
                    StreamTrace.Write("H264 capture failed: "+ex.GetType().Name+" "+ex.Message);
                    try {
                        await s.SendAsync(new Packet("videoError")).WaitAsync(TimeSpan.FromSeconds(1),token).ConfigureAwait(false);
                    }catch(Exception sendError){
                        StreamTrace.Write("H264 error notification: "+sendError.GetType().Name);
                    }
                    throw new IOException("Αποτυχία κωδικοποίησης H.264 σε αυτό το PC.",ex);
                }
                cost=(int)Math.Min(500,Stopwatch.GetElapsedTime(captureStarted).TotalMilliseconds);
                if(frames==null)continue;
                token.ThrowIfCancellationRequested();
                var timing=video.Timing;
                long readyAt=Stopwatch.GetTimestamp();
                // At most one prepared batch plus the batch being written to the socket.
                // All batches are sent in capture order, so patch dependencies stay intact.
                if(outgoing!=null)await outgoing.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                while(!flow.CanCapture){if(flow.Expired(Environment.TickCount64))throw new IOException("Frame acknowledgment timeout.");await captureWait.WaitAsync().ConfigureAwait(false);}
                int size=frames.Sum(f=>f.Bytes.Length);
                long sendStarted=Stopwatch.GetTimestamp();
                lastVideo=Environment.TickCount64;
                flow.Add(lastVideo,size,sendStarted);
                sentEpoch=current.Epoch;
                var config=new LiveVideoConfig(frames[0].Generation,backend!=H264Backend.Windows,chroma444,backend);
                outgoing=Transmit(frames,size,timing,readyAt,sendStarted,switched,current,config,videoSpec,fps,audioActive,restored);
            }
            if(outgoing!=null)await outgoing.ConfigureAwait(false);
            if(cursorOutgoing!=null)await cursorOutgoing.ConfigureAwait(false);
            if(audioOutgoing!=null)await audioOutgoing.ConfigureAwait(false);
            async Task Transmit(List<VideoFrame> frames,int size,CaptureTiming timing,long readyAt,long started,
                bool switched,MonitorSelection current,LiveVideoConfig config,VideoSpec spec,int fps,bool audioOn,bool reverted)
            {
                if(switched&&s.MultiMonitor)await s.SendAsync(new Packet("monitorChanged",Monitor:current.Index,MonitorEpoch:current.Epoch)).ConfigureAwait(false);
                if(s.LiveTuning&&config.Generation!=sentGeneration){
                    await s.SendAsync(new Packet("videoConfig",VideoConfig:config)).ConfigureAwait(false);
                    sentGeneration=config.Generation;
                }
                for(int i=0;i<frames.Count;i++)
                    await s.SendVideoAsync(frames[i],i+1<frames.Count).WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
                double sendMs=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                string codec=$"{(config.Chroma444?"h264-444":"h264-420")}/{H264Backends.Name(config.Encoder)}";
                string backend=$"{timing.Backend}/{codec}";
                if(lastBackend!=null&&backend!=lastBackend)Report(Environment.TickCount64);
                lastBackend=backend;
                setup.Add(timing.SetupMs);
                copy.Add(timing.CaptureMs);
                prepare.Add(timing.PrepareMs);
                encode.Add(timing.EncodeMs);
                queue.Add(Stopwatch.GetElapsedTime(readyAt,started).TotalMilliseconds);
                send.Add(sendMs);
                sentBytes+=size;
                long now=Environment.TickCount64;
                if(now-reportAt>=1000){
                    if(s.LiveTuning&&now-lastStats>=1000){
                        lastStats=now;
                        int kbps=(int)Math.Min(int.MaxValue,sentBytes*8/Math.Max(1,now-reportAt));
                        var stats=new LiveHostStats(timing.Backend,spec.Width,spec.Height,fps,spec.Bitrate/1000,kbps,
                            flow.Delay,flow.Pending,copy.Mean,prepare.Mean,encode.Mean,queue.Mean,send.Mean,audioOn,reverted);
                        await s.SendAsync(new Packet("streamStats",StreamStats:stats)).ConfigureAwait(false);
                    }
                    Report(now);
                }
            }

            void Report(long now)
            {
                if(send.Count>0){
                    StreamTrace.Write($"pipeline host path={lastBackend} count={send.Count} window_ms={now-reportAt} bytes={sentBytes} "+
                        $"setup_ms={setup.Take()} capture_ms={copy.Take()} prep_ms={prepare.Take()} encode_ms={encode.Take()} "+
                        $"send_queue_ms={queue.Take()} send_ms={send.Take()} pending={flow.Pending} process_cpu_pct={cpu.Sample()}");
                    sentBytes=0;
                }
                reportAt=now;
            }
        }
        var reader=Read();
        var sender=Task.Run(Send,token);
        var first=await Task.WhenAny(reader,sender).ConfigureAwait(false);
        stop.Cancel();
        try{s.Socket.Abort();}catch{}
        try{await first.ConfigureAwait(false);}
        finally{try{await Task.WhenAll(reader,sender).ConfigureAwait(false);}catch{}}
    }

    internal static async Task RunViewerAsync(Session s,LatestDesktopFrame slot,Func<string,Task> clipboard,Func<MonitorInfo[],Task> monitors,RemoteAudioPlayback? audio)
    {
        using var parts=new ImageParts();
        using var video=new MfVideoDecoder();
        Avc444Decoder? avc=null;
        try{
            bool retriedVideo=false,retriedDefaults=false;
            int missingVideo=0,rejectedGeneration=-1;
            using var clip=new ClipboardWire();
            long lastLog=Environment.TickCount64;
            int epoch=0;
            TimingSamples receive=default,decode=default,arrivalGap=default;
            double batchReceiveMs=0,batchDecodeMs=0;
            long lastArrival=0;
            using var cpu=new StreamCpuMeter();
            cpu.Sample();
            Task? pendingAck=null;
            bool listed=false,chroma444=s.Avc444;
            int configuredGeneration=0;
            StreamTrace.Write("v3 background viewer started");
            while(!s.Token.IsCancellationRequested){
                if(pendingAck is {IsCompleted:true}){await pendingAck.ConfigureAwait(false);pendingAck=null;}
                var message=await s.ReceiveAsync().ConfigureAwait(false);
                if(message==null){if(pendingAck!=null)await pendingAck.ConfigureAwait(false);return;}
                long receivedAt=Stopwatch.GetTimestamp();
                if(message.Value.Type!=WebSocketMessageType.Binary)throw new InvalidDataException();
                byte[]? data=s.OpenPayload(message.Value.Data);
                if(data[0]==ClipboardWire.Marker){
                    if(!s.ClipboardText)throw new InvalidDataException();
                    var text=clip.Add(data);if(text!=null)await clipboard(text).ConfigureAwait(false);
                    continue;
                }
                if(data[0]==RemoteAudioWire.Marker){
                    if(!s.LiveAudio||audio==null||!RemoteAudioWire.IsFrame(data))throw new InvalidDataException("Invalid audio frame.");
                    audio.Accept(data);
                    continue;
                }
                if(data[0]==(byte)'{'){
                    var packet=System.Text.Json.JsonSerializer.Deserialize<Packet>(data)??throw new InvalidDataException();
                    if(packet.Type=="videoError")throw new IOException("Αποτυχία κωδικοποίησης H.264 στο άλλο PC.");
                    if(packet.Type=="cursor"&&s.CursorSync&&RemoteCursor.Valid(packet.CursorKind)){
                        slot.SetCursor(packet.CursorKind,packet.MonitorEpoch);
                    }else if(packet.Type=="streamStats"&&s.LiveTuning&&packet.StreamStats is { } stats){
                        slot.HostStats=stats;
                        Interlocked.Exchange(ref slot.HostStatsAt,Environment.TickCount64);
                    }else if(packet.Type=="streamIdle"&&s.LiveTuning){
                        Interlocked.Exchange(ref slot.IdleAt,Environment.TickCount64);
                    }else if(packet.Type=="videoConfig"&&s.LiveTuning&&packet.VideoConfig is { } config&&
                        config.Generation>configuredGeneration&&(!config.Chroma444||s.Avc444)){
                        configuredGeneration=config.Generation;
                        if(config.Chroma444!=chroma444){avc?.Dispose();avc=null;chroma444=config.Chroma444;}
                        slot.VideoConfig=config;
                    }else if(packet.Type=="monitors"&&s.MultiMonitor&&!listed&&MonitorInfo.Valid(packet.Monitors)){
                        listed=true;await monitors(packet.Monitors!).ConfigureAwait(false);
                    }else if(packet.Type=="monitorChanged"&&s.MultiMonitor&&listed&&packet.MonitorEpoch>=epoch){
                        epoch=packet.MonitorEpoch;
                    }else throw new InvalidDataException("Invalid monitor control.");
                    continue;
                }
                if(data[0] is 0xF4 or 0xF5){
                    data=parts.Add(data);
                    if(data==null){
                        batchReceiveMs+=Stopwatch.GetElapsedTime(receivedAt).TotalMilliseconds;
                        continue;
                    }
                }
                if(!VideoWire.IsVideo(data[0]))throw new InvalidDataException("Το άλλο PC δεν στέλνει H.264. Ενημέρωσε το FlameSupport και στα δύο PC.");
                long decodeStarted=Stopwatch.GetTimestamp();
                batchReceiveMs+=Stopwatch.GetElapsedTime(receivedAt,decodeStarted).TotalMilliseconds;
                int generation=VideoWire.Read(data).Generation;
                if(s.LiveTuning&&generation!=configuredGeneration)throw new InvalidDataException("Missing video configuration.");
                if(generation!=rejectedGeneration){
                    try{
                        var image=s.UseFfmpeg?(avc??=new Avc444Decoder(chroma444)).Decode(data):video.Decode(data);
                        batchDecodeMs+=Stopwatch.GetElapsedTime(decodeStarted).TotalMilliseconds;
                        if(image!=null){missingVideo=0;retriedVideo=retriedDefaults=false;slot.Publish(image,data.Length,epoch);}
                        else if(++missingVideo>=12)throw new IOException("H264 decoder produced no frame.");
                    }catch(Exception ex){
                        StreamTrace.Write($"H264 viewer decode failure: {ex.GetType().Name} {ex.Message}");
                        bool useDefaults=retriedVideo&&s.LiveTuning&&!retriedDefaults;
                        if(retriedVideo&&!useDefaults)throw new IOException("Αποτυχία αποκωδικοποίησης H.264 σε αυτό το PC.",ex);
                        retriedVideo=true;
                        retriedDefaults|=useDefaults;
                        rejectedGeneration=generation;
                        missingVideo=0;
                        video.Dispose();
                        avc?.Dispose();avc=null;
                        await s.SendAsync(useDefaults?new Packet("videoDefaults"):new Packet("videoFallback",Quality:VideoWire.RetryFps)).ConfigureAwait(false);
                    }
                }
                if(data[0]==VideoWire.MoreMarker)continue;
                // ACK is sent even if the viewer window is minimized or not repainting.
                if(pendingAck!=null)await pendingAck.ConfigureAwait(false);
                pendingAck=s.SendAsync(new Packet("frameAck"));
                receive.Add(batchReceiveMs);
                decode.Add(batchDecodeMs);
                batchReceiveMs=batchDecodeMs=0;
                if(lastArrival!=0)arrivalGap.Add(Stopwatch.GetElapsedTime(lastArrival,receivedAt).TotalMilliseconds);
                lastArrival=receivedAt;
                long now=Environment.TickCount64;
                if(now-lastLog>=1000){
                    int dropped=slot.TakeReplacedCount();
                    slot.ViewerStats=new LiveViewerStats(receive.Mean,decode.Mean,dropped);
                    StreamTrace.Write($"pipeline viewer codec=h264 count={receive.Count} window_ms={now-lastLog} "+
                        $"receive_ms={receive.Take()} decode_ms={decode.Take()} arrival_gap_ms={arrivalGap.Take()} "+
                        $"replaced_frames={dropped} process_cpu_pct={cpu.Sample()}");
                    lastLog=now;
                }
            }
            if(pendingAck!=null)await pendingAck.ConfigureAwait(false);
        }finally{avc?.Dispose();}
    }
}

internal sealed record MonitorSelection(int Index,int Epoch);
internal sealed record MonitorInfo(int Index,int Width,int Height)
{
    internal static bool Valid(MonitorInfo[]? items)=>items is {Length:>=1 and <=16} && items.Select((m,i)=>m!=null&&m.Index==i&&m.Width>0&&m.Height>0).All(x=>x);
}
