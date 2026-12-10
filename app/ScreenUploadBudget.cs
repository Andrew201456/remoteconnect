using System.Diagnostics;

// One screen sender per session. Control records bypass this budget.
internal sealed class ScreenUploadBudget(bool lan)
{
    internal const int RecordBytes=8*1024;
    internal const int MinimumKbps=192;
    internal const int DirectMinimumKbps=600;
    const int InternetStartingKbps=512,LanStartingKbps=1000,InternetMaximumKbps=2000,LanMaximumKbps=6000;
    readonly object feedback=new();
    int kbps=lan?LanStartingKbps:InternetStartingKbps;
    int startingRate=lan?LanStartingKbps:InternetStartingKbps;
    int ceiling=lan?LanMaximumKbps:InternetMaximumKbps;
    int configuredTarget;
    bool configuredQuality,configuredDirect,directWaitReduced;

    // The encoder's selected profile supplies the upper bound. The transport
    // remains free to reduce the rate when real congestion persists.
    internal void ConfigureProfile(int requestedKbps,bool quality,bool direct,long now)
    {
        requestedKbps=Math.Clamp(requestedKbps,400,8000);
        lock(feedback){
            if(configuredTarget==requestedKbps&&configuredQuality==quality&&configuredDirect==direct)return;
            bool first=configuredTarget==0;
            int previousStart=startingRate;
            configuredTarget=requestedKbps;configuredQuality=quality;configuredDirect=direct;
            ceiling=Math.Clamp((requestedKbps*100+84)/85,512,10000);
            startingRate=Math.Min(ceiling,lan?(quality?5500:4000):
                direct?(quality?4500:3200):(quality?2200:1200));
            int next=Math.Min(kbps,ceiling);
            if((first||quality&&kbps>=previousStart)&&now>=holdGrowthUntil)
                next=Math.Max(next,startingRate);
            Volatile.Write(ref kbps,next);
            sampleStarted=-1;acknowledgedBytes=0;cleanAcks=sampleAcks=delayedAcks=0;
            directWaitReduced=false;
        }
    }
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
        int desired=configuredDirect&&fullHdRate>=1_250_000
            ?(fullHdRate>=2_500_000?60:45)
            :fullHdRate switch {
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
            bool alreadyReduced=configuredDirect&&directWaitReduced;
            directWaitReduced=false;
            // Reliable SCTP has its own congestion control. A frame's
            // application ACK includes decode and scheduling; 70–120 ms
            // of jitter alone does not demonstrate a bandwidth shortage.
            delayedAcks=excessDelay>=(configuredDirect?250:100)?Math.Min(3,delayedAcks+1):0;
            if(configuredDirect?(delayedAcks>=3||excessDelay>=1000&&delayedAcks>=2):
                excessDelay>=1000||delayedAcks>=3){
                if(!alreadyReduced)Reduce(now,excessDelay>=260);
                return;
            }
            if(sampleStarted<0)sampleStarted=now;
            sampleAcks++;
            if(excessDelay<=(configuredDirect?120:35))cleanAcks++;
            acknowledgedBytes+=bytes;
            long elapsed=now-sampleStarted;
            if(elapsed<(kbps<startingRate?2000:configuredTarget!=0?2000:4000))return;
            // A mostly static desktop may send only one frame per second.
            // Retain a sparse sample until it contains enough evidence instead
            // of discarding every two-second window before it can recover.
            int required=configuredDirect&&kbps<startingRate?2:4;
            if(configuredDirect&&sampleAcks<required&&elapsed<8000)return;
            bool healthy=cleanAcks>=required&&cleanAcks*4L>=sampleAcks*(configuredDirect?2L:3L);
            // Allow probes on active desktops even when record overhead or
            // nominal frame pacing prevents the encoder filling 70% of the budget.
            bool fillingBudget=acknowledgedBytes*8>=elapsed*kbps*(configuredTarget!=0?5L:7L)/10;
            if(now>=holdGrowthUntil&&healthy){
                if(kbps<startingRate){
                    // Probe back to the initial rate even on a quiet desktop.
                    int increase=configuredDirect?Math.Max(256,kbps/2):Math.Max(128,kbps/4);
                    Volatile.Write(ref kbps,Math.Min(startingRate,kbps+increase));
                }else if(fillingBudget){
                    Volatile.Write(ref kbps,Math.Min(ceiling,kbps+Math.Max(configuredTarget!=0?256:96,kbps/(configuredTarget!=0?4:8))));
                }
            }
            sampleStarted=now;
            acknowledgedBytes=0;
            cleanAcks=sampleAcks=0;
        }
    }

    internal void ObserveAckWait(long now,long age,long baseline)
    {
        lock(feedback){
            if(configuredDirect){
                // Polling the same outstanding frame is not independent
                // congestion evidence. SCTP already controls the network rate.
                if(age<Math.Max(1200,baseline+750)||directWaitReduced)return;
                directWaitReduced=true;
                Reduce(now,age>=Math.Max(2000,baseline+1200));
            }else if(age>=Math.Max(650,baseline+250))
                Reduce(now,age>=Math.Max(1000,baseline+500));
        }
    }

    void Reduce(long now,bool severe)
    {
        if(now<nextReduction)return;
        nextReduction=now+900;
        // A direct desktop needs a usable minimum even after a burst of
        // delayed frames. Respect an explicitly lower requested ceiling.
        int floor=configuredDirect?Math.Min(DirectMinimumKbps,ceiling):MinimumKbps;
        int reduced=Math.Max(floor,configuredDirect?(severe?kbps*3/5:kbps*4/5):
            severe?kbps/2:kbps*3/4);
        // Repeated stalls at the floor must not extend the recovery hold forever.
        // Recovery still requires a new sample of predominantly healthy ACKs.
        if(reduced==kbps)return;
        holdGrowthUntil=now+(configuredDirect?2500:8000);
        sampleStarted=-1;
        acknowledgedBytes=0;
        cleanAcks=sampleAcks=delayedAcks=0;
        Volatile.Write(ref kbps,reduced);
        if(configuredTarget!=0)StreamTrace.Write($"screen budget reduced to {reduced} kbps direct={configuredDirect} severe={severe}");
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
