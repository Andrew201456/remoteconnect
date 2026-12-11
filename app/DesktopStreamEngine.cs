// FlameDesk's original frame-level stream scheduler. It deliberately does not
// estimate path capacity from application ACK latency alone. The codec and
// encrypted record protocol remain independent and interchangeable.
internal sealed class DesktopStreamEngine
{
    internal const string Name="FlameStream 1.2";
    // Credit at most one frame interval, never build up an unlimited idle burst.
    internal const int BurstCreditMs=16;
    internal static long ClockMs=> (long)System.Diagnostics.Stopwatch.GetElapsedTime(0).TotalMilliseconds;
    int requestedKbps,wireCeiling,wireKbps,badFrames;
    long nextFrameAt,nextChange;
    double pacingDeadline;
    int captureFps=60;
    internal int Kbps=>Volatile.Read(ref wireKbps);

    internal void Configure(int requestedBitrate,long now)
    {
        int requested=Math.Clamp(requestedBitrate/1000,400,8000);
        if(requested==requestedKbps)return;
        requestedKbps=requested;
        // Allow framing/encryption overhead outside the codec target.
        wireCeiling=(requested*100+84)/85;
        wireKbps=wireCeiling;
        badFrames=0;
        nextChange=now+800;
        nextFrameAt=now;
        pacingDeadline=now;
        captureFps=60;
    }

    internal VideoSpec FitEncoder(VideoSpec requested)
    {
        int bitrate=Math.Min(Math.Min(requested.Bitrate,requestedKbps*1000),Math.Max(400,Kbps)*850);
        // Keep the nominal codec cadence and tuning stable. The capture
        // scheduler adjusts cadence without repeatedly opening the encoder.
        return requested with {Bitrate=bitrate};
    }

    internal int CaptureFps(int target,int captureCostMs)
    {
        int rate=Kbps;
        int available=rate<1800?30:rate<2800?45:60;
        // Avoid jumping between 30 and 60 after a single expensive keyframe.
        int wanted=Math.Max(1,Math.Min(target,available));
        if(captureCostMs>30)captureFps=Math.Min(captureFps,30);
        else if(captureCostMs<=20)captureFps=wanted;
        return Math.Min(wanted,captureFps);
    }

    internal bool CanCapture(long now,bool sending,bool transportBackedUp)=>
        !sending&&!transportBackedUp&&now>=Volatile.Read(ref nextFrameAt);

    // Start the next capture just before its send deadline, hiding capture
    // and encode time. Never queue more than one prepared frame, and do
    // not prepare ahead of a stalled write or a backed-up transport.
    internal bool CanPrepare(long now,bool sending,long sendingAgeMs,bool transportBackedUp,int captureCostMs)
    {
        if(transportBackedUp||sending&&sendingAgeMs>16)return false;
        int lead=Math.Clamp(captureCostMs+2,3,16);
        return now+lead>=Volatile.Read(ref nextFrameAt);
    }

    internal long SendWaitMs(long now)=>Math.Max(0,Volatile.Read(ref nextFrameAt)-now);

    // Called after a complete batch was accepted by the transport. Credit
    // time already spent sending; do not insert an additional packet delay.
    // A bounded one-frame credit absorbs short idle gaps and capture jitter.
    // Charge all bytes, including consecutive large frames, against the same clock.
    internal void FrameSent(long now,int bytes,double sendMs,bool backedUp,long excessAckMs)
    {
        if(wireKbps<=0)return;
        double expectedMs=bytes*8d/wireKbps;
        bool congested=sendMs>Math.Max(100,expectedMs*1.5+30)||
            backedUp&&excessAckMs>200;
        // Anchor to the beginning of the write; elapsed write/capture time
        // is not charged twice. Under pressure, remove idle credit entirely.
        double start=now-Math.Max(0,sendMs);
        double credit=congested||backedUp?0:BurstCreditMs;
        pacingDeadline=Math.Max(pacingDeadline,start-credit)+expectedMs;
        if(congested||backedUp)pacingDeadline=Math.Max(pacingDeadline,now);
        Volatile.Write(ref nextFrameAt,(long)Math.Ceiling(Math.Max(now,pacingDeadline)));
        if(congested)badFrames=Math.Min(8,badFrames+1);
        else badFrames=Math.Max(0,badFrames-1);
        if(now<nextChange)return;
        if(badFrames>=3){
            int reduced=Math.Max(Math.Min(1200,wireCeiling),wireKbps*4/5);
            if(reduced!=wireKbps){
                wireKbps=reduced;
                StreamTrace.Write($"FlameStream transport pressure: {wireKbps} kbps");
            }
            nextChange=now+800;
            badFrames=0;
        }else if(!congested&&!backedUp&&badFrames==0&&wireKbps<wireCeiling){
            wireKbps=Math.Min(wireCeiling,wireKbps+Math.Max(400,wireKbps/3));
            nextChange=now+800;
        }
    }
}
