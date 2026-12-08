// Hardware rate changes may require closing and reopening a vendor encoder.
// Avoid a disruptive reinitialization for brief ACK jitter or an unstable rate target.
internal sealed class EncoderRateStabilizer
{
    int candidate,direction;
    long since;
    internal void Reset(){candidate=direction=0;since=0;}
    internal bool ShouldRestart(int current,int next,long now,long earliest)
    {
        if(current<=0||!MfDesktopCapture.BitrateRestartNeeded(current,next)){Reset();return false;}
        int trend=next<current?-1:1;
        if(direction!=trend||candidate<=0||Math.Abs((long)next-candidate)*100>=candidate*15L){
            direction=trend;candidate=next;since=now;return false;
        }
        // Congestion relief can happen earlier than a quality upgrade, but neither
        // should bounce the encoder on transient spikes.
        long hold=trend<0?2500:5000;
        return now>=earliest&&now-since>=hold;
    }
}
