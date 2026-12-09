using System.Diagnostics;

// One screen sender per session. Control records bypass this budget.
internal sealed class ScreenUploadBudget(bool lan)
{
    internal const int RecordBytes=8*1024;
    internal const int MinimumKbps=192;
    const int InternetMaximumKbps=2000,LanMaximumKbps=6000;
    readonly object feedback=new();
    int kbps=lan?1000:512;
    long nextWriteAt;
    long sampleStarted=-1,acknowledgedBytes,holdGrowthUntil,nextReduction;

    internal int Kbps=>Volatile.Read(ref kbps);
    internal int EncoderBitrate(int requested)=>Math.Min(requested,Kbps*850);

    internal void Acknowledge(long now,int bytes,long excessDelay)
    {
        lock(feedback){
            if(excessDelay>=100){
                Reduce(now,excessDelay>=260);
                return;
            }
            if(excessDelay>35)holdGrowthUntil=Math.Max(holdGrowthUntil,now+3000);
            if(sampleStarted<0)sampleStarted=now;
            acknowledgedBytes+=bytes;
            long elapsed=now-sampleStarted;
            if(elapsed<4000)return;
            // Increase slowly and only when screen data is filling the current budget.
            if(now>=holdGrowthUntil&&acknowledgedBytes*8>=elapsed*kbps*7L/10){
                int ceiling=lan?LanMaximumKbps:InternetMaximumKbps;
                Volatile.Write(ref kbps,Math.Min(ceiling,kbps+Math.Max(96,kbps/8)));
            }
            sampleStarted=now;
            acknowledgedBytes=0;
        }
    }

    internal void ObserveAckWait(long now,long age,long baseline)
    {
        if(age<Math.Max(650,baseline+250))return;
        lock(feedback)Reduce(now,age>=Math.Max(1000,baseline+500));
    }

    void Reduce(long now,bool severe)
    {
        holdGrowthUntil=now+8000;
        sampleStarted=-1;
        acknowledgedBytes=0;
        if(now<nextReduction)return;
        nextReduction=now+900;
        Volatile.Write(ref kbps,Math.Max(MinimumKbps,severe?kbps/2:kbps*3/4));
    }

    internal long Remaining(long now)=>Math.Max(0,nextWriteAt-now);

    internal void RecordWritten(int bytes,long now)
    {
        // Start from the real write time so idle time or a late wake cannot buy a burst.
        long bitsPerSecond=Kbps*1000L;
        nextWriteAt=now+((bytes+36L)*8*Stopwatch.Frequency+bitsPerSecond-1)/bitsPerSecond;
    }

    internal async ValueTask WaitForRecordAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        long wait;
        while((wait=Remaining(Stopwatch.GetTimestamp()))>0){
            int milliseconds=(int)((wait*1000+Stopwatch.Frequency-1)/Stopwatch.Frequency);
            await Task.Delay(milliseconds,token).ConfigureAwait(false);
        }
    }
}
