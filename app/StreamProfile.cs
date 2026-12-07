internal readonly record struct StreamProfile(int Width,int Height,int Quality,int Interval,int ByteBudget=260000)
{
    internal static bool NeedsRefresh(long now,long lastFrameAt) => lastFrameAt==0 || now-lastFrameAt>=1000;
    public static StreamProfile Select(int mode,int adaptiveLevel,bool modern) =>
        !modern ? new(1280,900,70,100) : mode switch {
            1 => new(1024,720,75,60,130000),
            2 => new(1920,1200,84,75,260000),
            3 => new(1920,1200,92,85,420000),
            _ => adaptiveLevel switch {
                0 => new(1280,800,77,100,140000),
                2 => new(1920,1200,88,60,300000),
                _ => new(1600,1000,84,75,230000)
            }
        };
}
