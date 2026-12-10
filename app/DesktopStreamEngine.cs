// FlameDesk's original frame-level stream scheduler. It deliberately does not
// estimate path capacity from application ACK latency alone. The codec and
// encrypted record protocol remain independent and interchangeable.
internal sealed class DesktopStreamEngine
{
    internal const string Name="FlameStream 1.1";
    internal static long ClockMs=> (long)System.Diagnostics.Stopwatch.GetElapsedTime(0).TotalMilliseconds;
    int requestedKbps,wireCeiling,wireKbps,badFrames;
    long nextFrameAt,nextChange;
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
        if(captureCostMs>30)available=Math.Min(available,30);
        return Math.Max(1,Math.Min(target,available));
    }

    internal bool CanCapture(long now,bool sending,bool transportBackedUp)=>
        !sending&&!transportBackedUp&&now>=Volatile.Read(ref nextFrameAt);

    // Start the next capture just before its send deadline, hiding capture
    // and encode time. Never queue more than one prepared frame, and do
    // not prepare ahead of a stalled write or a backed-up transport.
    internal bool CanPrepare(long now,bool sending,long sendingAgeMs,bool transportBackedUp,int captureCostMs)
    {
        if(transportBackedUp||sending&&sendingAgeMs>16)return false;
        int lead=Math.Clamp(captureCostMs,2,12);
        return now+lead>=Volatile.Read(ref nextFrameAt);
    }

    internal long SendWaitMs(long now)=>Math.Max(0,Volatile.Read(ref nextFrameAt)-now);

    // Called after a complete batch was accepted by the transport. Credit
    // time already spent sending; do not insert an additional packet delay.
    // No idle credit accumulates, and the next capture is always fresh.
    internal void FrameSent(long now,int bytes,double sendMs,bool backedUp,long excessAckMs)
    {
        if(wireKbps<=0)return;
        double expectedMs=bytes*8d/wireKbps;
        nextFrameAt=now+(long)Math.Ceiling(Math.Max(0,expectedMs-sendMs));
        bool congested=sendMs>Math.Max(100,expectedMs*1.5+30)||
            backedUp&&excessAckMs>200;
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
