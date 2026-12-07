internal readonly record struct StreamProfile(int Width,int Height,int Quality,int Interval)
{
    public static StreamProfile Select(int mode,int adaptiveLevel,bool modern) =>
        !modern ? new(1280,900,70,50) : mode switch {
            1 => new(1024,720,62,32),
            2 => new(1600,1000,80,40),
            3 => new(1920,1200,91,45),
            _ => adaptiveLevel switch {
                0 => new(1280,800,74,65),
                2 => new(1920,1200,88,45),
                _ => new(1600,1000,84,48)
            }
        };
}
