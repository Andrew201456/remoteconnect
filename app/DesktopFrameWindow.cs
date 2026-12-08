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
    internal bool CanCaptureFor(bool response){lock(gate)return WindowAllows(queue.Count,bytes,delay)&&ResponseWindowAllows(response,queue.Count,bytes,delay);}
    internal static bool ResponseWindowAllows(bool response,int count,int bytes,long delay)=>!response||delay<140||(count<3&&bytes<180000);
    internal int Pending {get{lock(gate)return queue.Count;}}
    internal bool CanPrepare(bool sending,bool response=false){lock(gate)return !sending||(!response&&(delay<120||bytes<96000))||(response&&delay<100&&queue.Count<2); }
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
