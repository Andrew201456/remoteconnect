internal readonly record struct StreamProfile(int Width,int Height,int Quality,int Interval,int ByteBudget=260000)
{
    // Preserve selected resolution, but reduce bytes per frame when ACKs show
    // congestion. This affects the encoder, not the wire format or capture size.
    internal int CongestionBudget(long ackDelay)=>ackDelay switch {
        >=400=>Math.Max(65000,ByteBudget*45/100),
        >=250=>Math.Max(75000,ByteBudget*65/100),
        >=160=>Math.Max(90000,ByteBudget*85/100),
        _=>ByteBudget
    };
    internal static bool NeedsRefresh(long now,long lastFrameAt) => lastFrameAt==0 || now-lastFrameAt>=1000;
    internal static StreamProfile SelectV3(int mode,int adaptiveLevel,Size source=default)
    {
        var size=VirtualDesktop.ForMode(mode,source);
        var (quality,budget)=mode switch{
            1=>(82,150_000),
            2=>(90,240_000),
            3=>(95,380_000),
            _=>adaptiveLevel switch {0=>(80,150_000),2=>(92,270_000),_=>(88,215_000)}
        };
        return new StreamProfile(size.Width,size.Height,quality,1000/CapturePacer.MaxFps(mode),budget);
    }
    public static StreamProfile Select(int mode,int adaptiveLevel,bool modern) =>
        !modern ? new(VirtualDesktop.Width,VirtualDesktop.Height,70,100) : mode switch {
            1 => new(VirtualDesktop.Width,VirtualDesktop.Height,75,60,130000),
            2 => new(VirtualDesktop.Width,VirtualDesktop.Height,84,50,260000),
            3 => new(VirtualDesktop.Width,VirtualDesktop.Height,92,60,420000),
            _ => adaptiveLevel switch {
                0 => new(VirtualDesktop.Width,VirtualDesktop.Height,77,100,140000),
                2 => new(VirtualDesktop.Width,VirtualDesktop.Height,88,60,300000),
                _ => new(VirtualDesktop.Width,VirtualDesktop.Height,84,55,230000)
            }
        };
}
