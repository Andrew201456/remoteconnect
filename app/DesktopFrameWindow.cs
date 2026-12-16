// Bounds transport backlog by both count and bytes. Only one producer captures.
internal sealed class DesktopFrameWindow
{
    readonly object gate=new();
    internal sealed class PendingFrame(int bytes,long? tailAt,long sentAt)
    {
        internal int Bytes {get;}=bytes;
        internal long? TailAt=tailAt;
        internal long SentAt=sentAt;
        internal bool CrossedPause;
    }
    readonly Queue<PendingFrame> queue=new();
    int bytes;
    long delay,baseDelay;
    int samples;
    const int AckTimeoutMs=10000;
    bool desktopPaused;
    long ackGraceUntil;
    const int MaxInFlight=12,MaxBytes=420000;
    // ACK includes network transit plus decode. Compare against the fastest observed
    // ACK rather than treating a stable long route as congestion.
    internal long BaseDelay {get{lock(gate)return baseDelay;}}
    internal long ExcessDelay {get{lock(gate)return Math.Max(0,delay-baseDelay);}}
    internal long CongestionDelay {get{lock(gate)return samples==0?0:60+Math.Max(0,delay-baseDelay)*2;}}
    internal static int FlightLimit(long baseline,int fps,long excess,bool response){
        int target=Math.Clamp((int)((Math.Clamp(baseline,0,500)*Math.Clamp(fps,1,60)+999)/1000)+2,4,MaxInFlight);
        if(response&&excess>=70)target=Math.Max(3,target-2);
        return target;
    }
    // Small desktop patches are latency-bound, not bandwidth-bound. Permit
    // more of them in flight without allowing a large stale image queue.
    internal bool CanCapture {get{lock(gate)return WindowAllows(queue.Count,bytes,delay);}}
    internal static bool WindowAllows(int count,int bytes,long delay)=>bytes<420000&&
        (bytes<96000?count<6:count<4&&(delay<220||count<2));
    internal bool CanCaptureFor(bool response,int fps,long now){lock(gate){
        // Stop feeding an already stalled receiver before the count limit fills.
        // Timing begins at the last record so intentional pacing does not trip this.
        if(response&&AckAgeUnderLock(now)>Math.Max(180,baseDelay+120))return false;
        long excess=Math.Max(0,delay-baseDelay);
        int limit=FlightLimit(baseDelay,fps,excess,response);
        int budget=response&&excess>=70?180000:MaxBytes;
        return queue.Count<limit&&bytes<budget;
    }}
    internal static bool ResponseWindowAllows(bool response,int count,int bytes,long delay)=>!response||delay<140||(count<3&&bytes<180000);
    internal int Pending {get{lock(gate)return queue.Count;}}
    internal bool CanPrepare(bool sending,bool response=false){lock(gate)return !sending||
        (Math.Max(0,delay-baseDelay)<(response?50:80)&&bytes<180000); }
    internal long Delay {get{lock(gate)return delay;}}
    internal PendingFrame Add(long at,int size,long sentAt=0,bool paced=false)
    {
        lock(gate){
            if(queue.Count>=MaxInFlight||bytes>=MaxBytes)throw new InvalidOperationException("Frame window full.");
            var frame=new PendingFrame(size,paced?null:at,sentAt);
            queue.Enqueue(frame);bytes+=size;
            return frame;
        }
    }
    internal void MarkTail(PendingFrame frame,long at,long stamp)
    {
        lock(gate){frame.TailAt=at;frame.SentAt=stamp;}
    }
    internal long Ack(long now)=>Ack(now,out _);
    internal long Ack(long now,out long sentAt)=>Ack(now,out sentAt,out _);
    internal long Ack(long now,out long sentAt,out int receivedBytes)
    {
        lock(gate){
            if(!queue.TryPeek(out var frame)||frame.TailAt is not long tail)
                throw new InvalidDataException("Unexpected frame acknowledgment.");
            queue.Dequeue();bytes-=frame.Bytes;
            sentAt=frame.SentAt;
            // Retire the entry in order, but don't treat lock time as network RTT.
            if(frame.CrossedPause){receivedBytes=0;return 0;}
            receivedBytes=frame.Bytes;
            long sample=Math.Max(0,now-tail);
            baseDelay=samples==0?Math.Max(1,sample):Math.Min(baseDelay,Math.Max(1,sample));
            delay=samples==0?sample:(delay*3+sample)/4;
            samples=Math.Min(1000,samples+1);
            return sample;
        }
    }
    internal void SetDesktopAvailable(bool available,long now)
    {
        lock(gate){
            // Keep the FIFO for old ACKs, which can still arrive after resume.
            if(!available)foreach(var pending in queue)pending.CrossedPause=true;
            if(available&&desktopPaused)ackGraceUntil=now+AckTimeoutMs;
            desktopPaused=!available;
        }
    }

    internal bool Expired(long now)
    {
        return AckAge(now)>AckTimeoutMs;
    }

    internal long AckAge(long now)
    {
        lock(gate)return AckAgeUnderLock(now);
    }

    long AckAgeUnderLock(long now)=>!desktopPaused&&now>=ackGraceUntil&&queue.TryPeek(out var oldest)&&oldest.TailAt is long tail
        ?Math.Max(0,now-tail):0;
}
