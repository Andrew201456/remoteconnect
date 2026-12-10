using System.Diagnostics;

// One screen sender per session. Control records bypass this budget.
internal sealed class ScreenUploadBudget(bool lan)
{
    internal const int RecordBytes=8*1024;
    internal const int MinimumKbps=192;
    const int InternetStartingKbps=512,LanStartingKbps=1000,InternetMaximumKbps=2000,LanMaximumKbps=6000;
    readonly object feedback=new();
    int kbps=lan?LanStartingKbps:InternetStartingKbps;
    long nextWriteAt;
    long sampleStarted=-1,acknowledgedBytes,holdGrowthUntil,nextReduction;
    int encoderCadence,candidateCadence,cleanAcks,sampleAcks,delayedAcks;
    long candidateSince,cadenceChangedAt;

    internal int Kbps=>Volatile.Read(ref kbps);
    internal int EncoderBitrate(int requested)=>Math.Min(requested,Kbps*850);

    internal VideoSpec FitEncoder(VideoSpec requested,long now)
    {
        int bitrate=EncoderBitrate(requested.Bitrate);
        // Use the bits available per pixel. Small canvases can stay fluid on the same link.
        long fullHdRate=(long)bitrate*1920*1080/((long)requested.Width*requested.Height);
        int desired=fullHdRate switch {
            <300_000 when requested.Tuning!=EncoderTuning.Speed=>10,
            <700_000=>15,
            <1_250_000=>24,
            <2_200_000=>30,
            <4_000_000=>45,
            _=>60
        };
        if(desired!=candidateCadence){
            candidateCadence=desired;
            candidateSince=now;
        }
        bool reducing=desired<encoderCadence;
        // Changing the nominal cadence restarts the codec and sends a new keyframe.
        if(encoderCadence==0||(desired!=encoderCadence&&now-candidateSince>=(reducing?1500:5000)&&
            now-cadenceChangedAt>=(reducing?3000:6000))){
            encoderCadence=desired;
            cadenceChangedAt=now;
        }
        var tuning=requested.Tuning==EncoderTuning.Default||
            (requested.Tuning==EncoderTuning.Balanced&&encoderCadence<=30)
            ?EncoderTuning.Detail:requested.Tuning;
        return requested with {Bitrate=bitrate,Fps=Math.Min(requested.Fps,encoderCadence),Tuning=tuning};
    }

    internal void Acknowledge(long now,int bytes,long excessDelay)
    {
        lock(feedback){
            // A frame ACK includes decoder/presentation scheduling. Do not treat
            // an isolated slow frame as proof that the network has lost capacity.
            delayedAcks=excessDelay>=100?Math.Min(3,delayedAcks+1):0;
            if(excessDelay>=1000||delayedAcks>=3){
                Reduce(now,excessDelay>=260);
                return;
            }
            if(sampleStarted<0)sampleStarted=now;
            sampleAcks++;
            if(excessDelay<=35)cleanAcks++;
            acknowledgedBytes+=bytes;
            long elapsed=now-sampleStarted;
            int startingRate=lan?LanStartingKbps:InternetStartingKbps;
            if(elapsed<(kbps<startingRate?2000:4000))return;
            bool healthy=cleanAcks>=4&&cleanAcks*4L>=sampleAcks*3L;
            bool fillingBudget=acknowledgedBytes*8>=elapsed*kbps*7L/10;
            if(now>=holdGrowthUntil&&healthy){
                if(kbps<startingRate){
                    // Probe back to the initial rate even on a quiet desktop.
                    Volatile.Write(ref kbps,Math.Min(startingRate,kbps+Math.Max(128,kbps/4)));
                }else if(fillingBudget){
                    int ceiling=lan?LanMaximumKbps:InternetMaximumKbps;
                    Volatile.Write(ref kbps,Math.Min(ceiling,kbps+Math.Max(96,kbps/8)));
                }
            }
            sampleStarted=now;
            acknowledgedBytes=0;
            cleanAcks=sampleAcks=0;
        }
    }

    internal void ObserveAckWait(long now,long age,long baseline)
    {
        if(age<Math.Max(650,baseline+250))return;
        lock(feedback)Reduce(now,age>=Math.Max(1000,baseline+500));
    }

    void Reduce(long now,bool severe)
    {
        if(now<nextReduction)return;
        nextReduction=now+900;
        int reduced=Math.Max(MinimumKbps,severe?kbps/2:kbps*3/4);
        // Repeated stalls at the floor must not extend the recovery hold forever.
        // Recovery still requires a new sample of predominantly healthy ACKs.
        if(reduced==kbps)return;
        holdGrowthUntil=now+8000;
        sampleStarted=-1;
        acknowledgedBytes=0;
        cleanAcks=sampleAcks=delayedAcks=0;
        Volatile.Write(ref kbps,reduced);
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
