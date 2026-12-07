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
    internal volatile bool VideoActive;
    CursorSnapshot? cursor;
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
    internal static async Task RunHostAsync(Session s,Rectangle[] displays,int initialMode,Func<Packet,Rectangle,Task> input,Func<string,Task> clipboard)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(s.Token);
        var token=stop.Token;
        var flow=new DesktopFrameWindow();
        int mode=initialMode,videoEnabled=s.VideoH264?1:0,videoRestart=0;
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
                }else if(packet.Type=="videoFallback"&&s.VideoH264){
                    if(packet.Quality!=VideoWire.RetryFps)Interlocked.Exchange(ref videoEnabled,0);
                    else if(!requestedVideoRestart){
                        requestedVideoRestart=true;
                        Interlocked.Exchange(ref videoRestart,1);
                    }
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
            using var capture=new FastCapture();
            using var video=new MfDesktopCapture();
            bool usedVideo=false;
            var pacer=new CapturePacer();
            using var captureWait=new CaptureWait(token);
            bool videoAt60=true;
            long lastFrame=0,lastKeyframe=0,lastAdapt=Environment.TickCount64;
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
                long now=Environment.TickCount64;
                if(flow.Expired(now))throw new IOException("Δεν επιβεβαιώνονται τα frames.");
                if(s.CursorSync&&cursorOutgoing==null&&now-lastCursorPoll>=25){
                    lastCursorPoll=now;var cursorSelection=Volatile.Read(ref selection);
                    int kind=RemoteCursor.ReadKind();
                    if(kind!=lastCursor||cursorSelection.Epoch!=lastCursorEpoch){
                        lastCursor=kind;lastCursorEpoch=cursorSelection.Epoch;
                        cursorOutgoing=s.SendAsync(new Packet("cursor",CursorKind:kind,MonitorEpoch:cursorSelection.Epoch));
                    }
                }
                int selected=Volatile.Read(ref mode);
                if(selected!=previousMode){previousMode=selected;adaptive=1;lastFrame=0;}
                if(selected==0&&now-lastAdapt>=1800&&flow.Delay>0){
                    if(flow.Delay>260||cost>75)adaptive=Math.Max(0,adaptive-1);
                    else if(flow.Delay<160&&cost<45)adaptive=Math.Min(2,adaptive+1);
                    lastAdapt=now;
                }
                bool useVideo=Volatile.Read(ref videoEnabled)!=0;
                if(usedVideo&&!useVideo){video.Reset();lastFrame=0;}
                usedVideo=useVideo;
                if(useVideo&&Interlocked.Exchange(ref videoRestart,0)!=0){
                    StreamTrace.Write("H264 host retry at 30 FPS requested by viewer");
                    videoAt60=false;
                    video.Reset();lastFrame=0;
                }
                var current=Volatile.Read(ref selection);
                Rectangle desktop=displays[current.Index];
                var profile=StreamProfile.SelectV3(selected,adaptive,desktop.Size);
                profile=profile with {ByteBudget=profile.CongestionBudget(flow.Delay)};
                var videoSpec=useVideo?VideoSpec.Select(selected,adaptive,flow.Delay,desktop.Size):default;
                if(useVideo&&!videoAt60)videoSpec=videoSpec with {Fps=30};
                int maximum=useVideo?videoSpec.Fps:CapturePacer.MaxFps(selected);
                int fps=pacer.TargetFps(maximum,now,flow.Delay,cost);
                long period=(Stopwatch.Frequency+fps-1)/fps;
                if(!useVideo)period=Math.Max(period,(long)profile.Interval*Stopwatch.Frequency/1000);
                if(!flow.CanCapture||!flow.CanPrepare(outgoing is {IsCompleted:false})){
                    await captureWait.WaitAsync().ConfigureAwait(false);continue;
                }
                long captureStarted=Stopwatch.GetTimestamp();
                if(!pacer.TryStart(captureStarted,period)){
                    await captureWait.WaitAsync(pacer.Remaining(captureStarted)).ConfigureAwait(false);continue;
                }
                bool switched=current.Epoch!=sentEpoch;
                bool keyframe=switched||lastFrame==0||now-lastKeyframe>=5000;
                List<CapturedFrame>? frames=null;
                if(useVideo){
                    try{
                        frames=video.Capture(desktop,videoSpec,current.Epoch);
                    }catch(Exception ex) when(videoSpec.Fps>30){
                        StreamTrace.Write("H264 retry at 30 FPS: "+ex.GetType().Name+" "+ex.Message);
                        videoAt60=false;
                        video.Reset();lastFrame=0;
                        continue;
                    }catch(Exception ex){
                        StreamTrace.Write("H264 capture fallback: "+ex.GetType().Name+" "+ex.Message);
                        Interlocked.Exchange(ref videoEnabled,0);usedVideo=false;useVideo=false;
                        video.Reset();lastFrame=0;keyframe=true;
                    }
                }
                if(!useVideo)frames=capture.Capture(desktop,profile,s.StreamV4,true,keyframe||(!s.StreamV4&&StreamProfile.NeedsRefresh(now,lastFrame)));
                cost=(int)Math.Min(500,Stopwatch.GetElapsedTime(captureStarted).TotalMilliseconds);
                if(frames==null)continue;
                token.ThrowIfCancellationRequested();
                var timing=useVideo?video.Timing:capture.Timing;
                long readyAt=Stopwatch.GetTimestamp();
                // At most one prepared batch plus the batch being written to the socket.
                // All batches are sent in capture order, so patch dependencies stay intact.
                if(outgoing!=null)await outgoing.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                while(!flow.CanCapture){if(flow.Expired(Environment.TickCount64))throw new IOException("Frame acknowledgment timeout.");await captureWait.WaitAsync().ConfigureAwait(false);}
                int size=frames.Sum(f=>f.Jpeg.Length);lastFrame=Environment.TickCount64;
                if(frames[0].Full)lastKeyframe=lastFrame;
                long sendStarted=Stopwatch.GetTimestamp();
                flow.Add(lastFrame,size,sendStarted);
                sentEpoch=current.Epoch;
                outgoing=Transmit(frames,size,timing,readyAt,sendStarted,switched,current);
            }
            if(outgoing!=null)await outgoing.ConfigureAwait(false);
            if(cursorOutgoing!=null)await cursorOutgoing.ConfigureAwait(false);
            async Task Transmit(List<CapturedFrame> frames,int size,CaptureTiming timing,long readyAt,long started,
                bool switched,MonitorSelection current)
            {
                if(switched&&s.MultiMonitor)await s.SendAsync(new Packet("monitorChanged",Monitor:current.Index,MonitorEpoch:current.Epoch)).ConfigureAwait(false);
                for(int i=0;i<frames.Count;i++)
                    await s.SendPatchAsync(frames[i],i+1<frames.Count).WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
                double sendMs=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                string codec=frames[0].VideoGeneration>0?"h264-mf-sync":"jpeg";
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
                if(now-reportAt>=1000)Report(now);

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

    internal static async Task RunViewerAsync(Session s,LatestDesktopFrame slot,Func<string,Task> clipboard,Func<MonitorInfo[],Task> monitors)
    {
        using var parts=new ImageParts();
        using var canvas=new DesktopCanvas();
        using var video=new MfVideoDecoder();
        bool videoFailed=false,retriedVideo=false;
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
        bool expectFull=false,listed=false;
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
            if(data[0]==(byte)'{'&&(s.MultiMonitor||s.CursorSync)){
                var packet=System.Text.Json.JsonSerializer.Deserialize<Packet>(data)??throw new InvalidDataException();
                if(packet.Type=="cursor"&&s.CursorSync&&RemoteCursor.Valid(packet.CursorKind)){
                    slot.SetCursor(packet.CursorKind,packet.MonitorEpoch);
                }else if(packet.Type=="monitors"&&s.MultiMonitor&&!listed&&MonitorInfo.Valid(packet.Monitors)){
                    listed=true;await monitors(packet.Monitors!).ConfigureAwait(false);
                }else if(packet.Type=="monitorChanged"&&s.MultiMonitor&&listed&&packet.MonitorEpoch>=epoch){
                    epoch=packet.MonitorEpoch;expectFull=true;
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
            if(expectFull&&data[0]!=0xF1&&!(s.VideoH264&&VideoWire.IsVideo(data[0])))throw new InvalidDataException("Monitor switch requires full frame.");
            expectFull=false;
            long decodeStarted=Stopwatch.GetTimestamp();
            batchReceiveMs+=Stopwatch.GetElapsedTime(receivedAt,decodeStarted).TotalMilliseconds;
            if(VideoWire.IsVideo(data[0])){
                if(!s.VideoH264)throw new InvalidDataException("Video not negotiated.");
                if(!videoFailed){
                    int generation=0;
                    try{
                        generation=VideoWire.Read(data).Generation;
                        if(generation!=rejectedGeneration){
                            var image=video.Decode(data);
                            batchDecodeMs+=Stopwatch.GetElapsedTime(decodeStarted).TotalMilliseconds;
                            if(image!=null){missingVideo=0;slot.VideoActive=true;slot.Publish(image,data.Length,epoch);}
                            else if(++missingVideo>=12)throw new IOException("H264 decoder produced no frame.");
                        }
                    }catch(Exception ex){
                        slot.VideoActive=false;video.Dispose();
                        bool retry=!retriedVideo&&generation>0;
                        retriedVideo=true;
                        videoFailed=!retry;
                        rejectedGeneration=generation;
                        missingVideo=0;
                        StreamTrace.Write($"H264 viewer {(retry?"retry at 30 FPS":"fallback")}: {ex.GetType().Name} {ex.Message}");
                        // Older hosts treat the same request as ordinary JPEG fallback.
                        await s.SendAsync(new Packet("videoFallback",Quality:retry?VideoWire.RetryFps:0)).ConfigureAwait(false);
                    }
                }
                // One ACK per ordered batch, even when an encoder outputs several access units.
                if(data[0]==VideoWire.MoreMarker)continue;
            }else{
                var frame=canvas.Apply(data,s.StreamV4);
                batchDecodeMs+=Stopwatch.GetElapsedTime(decodeStarted).TotalMilliseconds;
                if(frame==null)continue;
                slot.VideoActive=false;slot.Publish(frame.Value.Image,frame.Value.Bytes,epoch);
            }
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
                StreamTrace.Write($"pipeline viewer codec={(VideoWire.IsVideo(data[0])?"h264":"jpeg")} count={receive.Count} window_ms={now-lastLog} "+
                    $"receive_ms={receive.Take()} decode_ms={decode.Take()} arrival_gap_ms={arrivalGap.Take()} "+
                    $"replaced_frames={slot.TakeReplacedCount()} process_cpu_pct={cpu.Sample()}");
                lastLog=now;
            }
        }
        if(pendingAck!=null)await pendingAck.ConfigureAwait(false);
    }
}

internal sealed class DesktopCanvas : IDisposable
{
    Bitmap? canvas;
    int batchBytes;
    internal (Bitmap Image,int Bytes)? Apply(byte[] data,bool patches)
    {
        if(data.Length<2)throw new InvalidDataException();
        if(data[0]==0xF1){
            using var stream=new MemoryStream(data,1,data.Length-1,false);
            using var source=Image.FromStream(stream,false,true);
            if(source.Width<1||source.Height<1||source.Width>1920||source.Height>1200)throw new InvalidDataException("Invalid desktop size.");
            var next=new Bitmap(source);
            if(!patches)return (next,data.Length);
            canvas?.Dispose();canvas=next;batchBytes=0;
            return ((Bitmap)canvas.Clone(),data.Length);
        }
        if(!patches||canvas==null||data.Length<10||data[0] is not (0xF2 or 0xF3))throw new InvalidDataException("Unexpected desktop frame.");
        int x=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1));
        int y=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(3));
        int w=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(5));
        int h=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(7));
        if(w<1||h<1||x+w>canvas.Width||y+h>canvas.Height)throw new InvalidDataException("Invalid patch.");
        using(var stream=new MemoryStream(data,9,data.Length-9,false))
        using(var source=Image.FromStream(stream,false,true)){
            if(source.Width!=w||source.Height!=h)throw new InvalidDataException("Invalid patch size.");
            using var g=Graphics.FromImage(canvas);g.DrawImageUnscaled(source,x,y);
        }
        batchBytes+=data.Length;
        if(batchBytes>8*1024*1024)throw new InvalidDataException("Patch batch too large.");
        if(data[0]==0xF3)return null;
        int bytes=batchBytes;batchBytes=0;
        return ((Bitmap)canvas.Clone(),bytes);
    }
    public void Dispose(){canvas?.Dispose();canvas=null;}
}

internal sealed record MonitorSelection(int Index,int Epoch);
internal sealed record MonitorInfo(int Index,int Width,int Height)
{
    internal static bool Valid(MonitorInfo[]? items)=>items is {Length:>=1 and <=16} && items.Select((m,i)=>m!=null&&m.Index==i&&m.Width>0&&m.Height>0).All(x=>x);
}
