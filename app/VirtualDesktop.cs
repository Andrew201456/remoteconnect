// The virtual canvas is a stream size. Windows display modes stay untouched.
internal static class VirtualDesktop
{
    internal const int Width=1280,Height=720;
    internal static readonly Size Size=new(Width,Height);

    internal static Rectangle Content(Size source)
    {
        if(source.Width<1||source.Height<1)throw new ArgumentOutOfRangeException(nameof(source));
        int width=Width,height=Height;
        if((long)source.Width*Height>(long)source.Height*Width)
            height=Math.Max(1,(int)((long)source.Height*Width/source.Width));
        else
            width=Math.Max(1,(int)((long)source.Width*Height/source.Height));
        return new Rectangle((Width-width)/2,(Height-height)/2,width,height);
    }

    internal static Point ToDesktopPoint(Point normalized,Rectangle desktop)
    {
        var content=Content(desktop.Size);
        return new Point(
            desktop.Left+Scale(normalized.X,Width,content.X,content.Width,desktop.Width),
            desktop.Top+Scale(normalized.Y,Height,content.Y,content.Height,desktop.Height));

        static int Scale(int value,int canvas,int offset,int visible,int physical)
        {
            double frame=Math.Round(value*canvas/10_000.0);
            double contentPixel=Math.Clamp(frame-offset,0,visible-1);
            return (int)Math.Round(contentPixel*(physical-1)/Math.Max(1,visible-1));
        }
    }
}
