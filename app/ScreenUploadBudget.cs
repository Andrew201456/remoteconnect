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
    int encoderCadence,candidateCadence,cleanAcks;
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
            if(excessDelay>=100){
                Reduce(now,excessDelay>=260);
                return;
            }
            if(excessDelay>35){
                holdGrowthUntil=Math.Max(holdGrowthUntil,now+3000);
                cleanAcks=0;
            }else if(cleanAcks<4)cleanAcks++;
            if(sampleStarted<0)sampleStarted=now;
            acknowledgedBytes+=bytes;
            long elapsed=now-sampleStarted;
            if(elapsed<4000)return;
            int startingRate=lan?LanStartingKbps:InternetStartingKbps;
            bool fillingBudget=acknowledgedBytes*8>=elapsed*kbps*7L/10;
            if(now>=holdGrowthUntil&&fillingBudget){
                int ceiling=lan?LanMaximumKbps:InternetMaximumKbps;
                Volatile.Write(ref kbps,Math.Min(ceiling,kbps+Math.Max(96,kbps/8)));
            }else if(now>=holdGrowthUntil&&kbps<startingRate&&cleanAcks>=4){
                // A quiet desktop cannot fill the reduced budget. Let healthy
                // acknowledgments restore the safe initial rate in small steps.
                Volatile.Write(ref kbps,Math.Min(startingRate,kbps+64));
            }
            sampleStarted=now;
            acknowledgedBytes=0;
            cleanAcks=0;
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
        cleanAcks=0;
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
