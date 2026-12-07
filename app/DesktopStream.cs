using System.Net.WebSockets;

// One decoded frame waiting for presentation. The UI never gates receive/ACK.
internal sealed class LatestDesktopFrame : IDisposable
{
    readonly object gate=new();
    (Bitmap Image,int Bytes)? frame;
    bool closed;
    internal void Publish(Bitmap image,int bytes)
    {
        lock(gate) {
            if(closed){image.Dispose();return;}
            frame?.Image.Dispose();
            frame=(image,bytes);
        }
    }
    internal (Bitmap Image,int Bytes)? Take()
    {
        lock(gate){var result=frame;frame=null;return result;}
    }
    public void Dispose()
    {
        lock(gate){closed=true;frame?.Image.Dispose();frame=null;}
    }
}

// Bounds transport backlog by both count and bytes. Only one producer captures.
internal sealed class DesktopFrameWindow
{
    readonly object gate=new();
    readonly Queue<(long At,int Bytes)> queue=new();
    int bytes;
    long delay;
    internal bool CanCapture {get{lock(gate)return queue.Count<4&&bytes<700000;}}
    internal int Pending {get{lock(gate)return queue.Count;}}
    internal long Delay {get{lock(gate)return delay;}}
    internal void Add(long at,int size)
    {
        lock(gate){
            if(queue.Count>=4||bytes>=700000)throw new InvalidOperationException("Frame window full.");
            queue.Enqueue((at,size));bytes+=size;
        }
    }
    internal long Ack(long now)
    {
        lock(gate){
            if(queue.Count==0)throw new InvalidDataException("Unexpected frame acknowledgment.");
            var frame=queue.Dequeue();bytes-=frame.Bytes;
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

internal static class DesktopStream
{
    // All capture, encoding, socket I/O and ACK bookkeeping happen on background threads.
    internal static async Task RunHostAsync(Session s,Rectangle desktop,int initialMode,Func<Packet,Task> input)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(s.Token);
        var token=stop.Token;
        var flow=new DesktopFrameWindow();
        int mode=initialMode;
        async Task Read()
        {
            long lastLog=0;
            while(!token.IsCancellationRequested){
                var message=await s.ReceiveAsync().ConfigureAwait(false);
                if(message==null)return;
                if(message.Value.Type!=WebSocketMessageType.Binary)throw new InvalidDataException();
                var packet=s.Open(message.Value.Data);
                if(packet.Type=="frameAck"){
                    long now=Environment.TickCount64,sample=flow.Ack(now);
                    if(now-lastLog>=1000){lastLog=now;StreamTrace.Write($"v3 ack={sample}ms pending={flow.Pending}");}
                }else if(packet.Type=="quality") Interlocked.Exchange(ref mode,Math.Clamp(packet.Quality,0,3));
                else await input(packet).ConfigureAwait(false);
            }
        }
        async Task Send()
        {
            using var capture=new FastCapture();
            long lastFrame=0,lastCapture=0,lastLog=0,lastAdapt=Environment.TickCount64;
            int adaptive=1,cost=0,previousMode=initialMode;
            StreamTrace.Write("v3 background host started");
            while(!token.IsCancellationRequested){
                long now=Environment.TickCount64;
                if(flow.Expired(now))throw new IOException("Δεν επιβεβαιώνονται τα frames.");
                int selected=Volatile.Read(ref mode);
                if(selected!=previousMode){previousMode=selected;adaptive=1;lastFrame=0;}
                if(selected==0&&now-lastAdapt>=2500&&flow.Delay>0){
                    if(flow.Delay>320||cost>100)adaptive=Math.Max(0,adaptive-1);
                    else if(flow.Delay<160&&cost<45)adaptive=Math.Min(2,adaptive+1);
                    lastAdapt=now;
                }
                var profile=StreamProfile.SelectV3(selected,adaptive);
                if(!flow.CanCapture||now-lastCapture<Math.Max(profile.Interval,cost+2)){
                    await Task.Delay(5,token).ConfigureAwait(false);continue;
                }
                lastCapture=now;
                var frames=capture.Capture(desktop,profile,false,true,StreamProfile.NeedsRefresh(now,lastFrame));
                cost=(int)Math.Min(500,Environment.TickCount64-now);
                if(frames==null){await Task.Delay(5,token).ConfigureAwait(false);continue;}
                token.ThrowIfCancellationRequested();
                var frame=frames[0];lastFrame=Environment.TickCount64;
                flow.Add(lastFrame,frame.Jpeg.Length);
                await s.SendPatchAsync(frame,false).WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
                if(now-lastLog>=1000){lastLog=now;StreamTrace.Write($"v3 capture={cost}ms send={Environment.TickCount64-lastFrame}ms bytes={frame.Jpeg.Length} pending={flow.Pending}");}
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

    internal static async Task RunViewerAsync(Session s,LatestDesktopFrame slot)
    {
        using var parts=new ImageParts();
        long lastLog=Environment.TickCount64;
        int count=0;
        StreamTrace.Write("v3 background viewer started");
        while(!s.Token.IsCancellationRequested){
            var message=await s.ReceiveAsync().ConfigureAwait(false);
            if(message==null)return;
            if(message.Value.Type!=WebSocketMessageType.Binary)throw new InvalidDataException();
            byte[]? data=s.OpenPayload(message.Value.Data);
            if(data[0] is 0xF4 or 0xF5){data=parts.Add(data);if(data==null)continue;}
            if(data.Length<2||data[0]!=0xF1)throw new InvalidDataException("Unexpected desktop frame.");
            long start=Environment.TickCount64;
            using(var stream=new MemoryStream(data,1,data.Length-1,false))
            using(var source=Image.FromStream(stream,false,true)){
                if(source.Width<1||source.Height<1||source.Width>1920||source.Height>1200)throw new InvalidDataException("Invalid desktop size.");
                slot.Publish(new Bitmap(source),data.Length);
            }
            // ACK is sent even if the viewer window is minimized or not repainting.
            await s.SendAsync(new Packet("frameAck")).ConfigureAwait(false);
            count++;
            long now=Environment.TickCount64;
            if(now-lastLog>=1000){StreamTrace.Write($"v3 received fps={count*1000.0/(now-lastLog):F1} decode+ack={now-start}ms");lastLog=now;count=0;}
        }
    }
}
