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
    internal static StreamProfile SelectV3(int mode,int adaptiveLevel) => mode switch {
        1 => new(1280,800,75,20,125000),
        2 => new(1920,1200,88,25,260000),
        3 => new(1920,1200,94,33,420000),
        _ => adaptiveLevel switch {
            0 => new(1280,800,74,33,130000),
            2 => new(1920,1200,88,25,300000),
            _ => new(1920,1200,82,30,220000)
        }
    };
    public static StreamProfile Select(int mode,int adaptiveLevel,bool modern) =>
        !modern ? new(1280,900,70,100) : mode switch {
            1 => new(1024,720,75,60,130000),
            2 => new(1920,1200,84,50,260000),
            3 => new(1920,1200,92,60,420000),
            _ => adaptiveLevel switch {
                0 => new(1280,800,77,100,140000),
                2 => new(1920,1200,88,60,300000),
                _ => new(1920,1200,84,55,230000)
            }
        };
}
