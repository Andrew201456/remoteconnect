using System.Diagnostics;

// One decoded frame waiting for presentation. The UI never gates receive/ACK.
internal sealed class LatestDesktopFrame : IDisposable
{
    readonly object gate=new();
    (Bitmap Image,int Bytes,int Epoch,long ReadyAt,int DesktopEpoch)? frame;
    DesktopControlState desktop = new(0, false);
    internal DesktopControlState Desktop => Volatile.Read(ref desktop);
    int replaced;
    bool closed;
    internal int TakeReplacedCount()=>Interlocked.Exchange(ref replaced,0);
    internal Action? FrameAvailable;
    CursorSnapshot? cursor;
    internal volatile LiveVideoConfig? VideoConfig;
    internal volatile KeyboardLayoutSnapshot? KeyboardLayoutState;
    internal volatile LiveHostStats? HostStats;
    internal volatile LiveViewerStats? ViewerStats;
    internal long HostStatsAt,IdleAt;
    internal long InputRttMs=-1,InputRttMaxMs=-1,InputEchoAt;
    internal void RecordInputEcho(long stamp,long now){
        if(stamp<=0||stamp>now)return;
        double elapsed=Stopwatch.GetElapsedTime(stamp,now).TotalMilliseconds;
        if(elapsed>30000)return;
        long ms=(long)Math.Round(elapsed);
        Interlocked.Exchange(ref InputRttMs,ms);
        long max=Interlocked.Read(ref InputRttMaxMs);
        if(ms>max)Interlocked.Exchange(ref InputRttMaxMs,ms);
        Interlocked.Exchange(ref InputEchoAt,Environment.TickCount64);
    }
    internal string? SystemActionResult,ReviewResult;
    internal WindowsCheckReport? CheckReport;
    internal int CheckPending;
    internal CursorSnapshot? CursorState=>Volatile.Read(ref cursor);
    internal void SetCursor(int kind,int epoch)
    {
        Volatile.Write(ref cursor,new CursorSnapshot(kind,epoch));
        FrameAvailable?.Invoke();
    }
    internal void SetDesktop(DesktopControlState next)
    {
        lock (gate) {
            if (closed) return;
            Volatile.Write(ref desktop, next);
            frame?.Image.Dispose();
            frame = null;
            Volatile.Write(ref cursor, null);
            KeyboardLayoutState=null;
        }
        FrameAvailable?.Invoke();
    }

    internal void Publish(Bitmap image,int bytes,int epoch=0)
    {
        lock(gate) {
            if(closed){image.Dispose();return;}
            if(frame is { } queued){
                queued.Image.Dispose();
                Interlocked.Increment(ref replaced);
            }
            frame=(image,bytes,epoch,Stopwatch.GetTimestamp(),desktop.Epoch);
        }
        // Never invoke a presentation callback while holding the frame lock.
        FrameAvailable?.Invoke();
    }
    internal (Bitmap Image,int Bytes,int Epoch,long ReadyAt,int DesktopEpoch)? Take(out DesktopControlState state)
    {
        lock(gate){
            state=desktop;
            var result=frame;
            frame=null;
            return result;
        }
    }
    public void Dispose()
    {
        lock(gate){closed=true;frame?.Image.Dispose();frame=null;FrameAvailable=null;}
    }
}
