// Sizes on the wire do not change the host's display mode.
internal static class VirtualDesktop
{
    internal const int Width=1280,Height=720;
    internal static readonly Size Size=new(Width,Height);
    internal static readonly Size BalancedSize=new(1600,900);
    internal static readonly Size DetailSize=new(1920,1080);

    internal static Size ForMode(int mode,Size source=default)
    {
        if(mode==1)return Size;
        return ForHeight(mode==3?DetailSize.Height:BalancedSize.Height,source);
    }

    internal static Size ForHeight(int height,Size source)
    {
        var limit=new Size(height*16/9,height);
        if(source.Width<1||source.Height<1)return limit;

        // Keep an even 16:9 canvas for H.264 and normalized pointer coordinates.
        // On smaller displays, avoid enlarging the capture just to reach the limit.
        int units=Math.Clamp(Math.Max(source.Width/16,source.Height/9),2,limit.Width/16)&~1;
        return new Size(units*16,units*9);
    }

    internal static Rectangle Content(Size source,Size canvas=default)
    {
        if(source.Width<1||source.Height<1)throw new ArgumentOutOfRangeException(nameof(source));
        if(canvas.IsEmpty)canvas=Size;
        int width=canvas.Width,height=canvas.Height;
        if((long)source.Width*height>(long)source.Height*width)
            height=Math.Max(1,(int)((long)source.Height*width/source.Width));
        else
            width=Math.Max(1,(int)((long)source.Width*height/source.Height));
        return new Rectangle((canvas.Width-width)/2,(canvas.Height-height)/2,width,height);
    }

    internal static Point ToDesktopPoint(Point normalized,Rectangle desktop)
    {
        double aspect=desktop.Width/(double)desktop.Height;
        double visibleWidth=Math.Min(1,aspect*9/16);
        double visibleHeight=Math.Min(1,16/(aspect*9));
        return new Point(
            desktop.Left+Scale(normalized.X,visibleWidth,desktop.Width),
            desktop.Top+Scale(normalized.Y,visibleHeight,desktop.Height));

        static int Scale(int value,double visible,int physical)
        {
            double within=(value/10_000.0-(1-visible)/2)/visible;
            return (int)Math.Round(Math.Clamp(within,0,1)*(physical-1));
        }
    }
}
