using System.Diagnostics;
using System.Drawing.Drawing2D;

internal sealed class ViewerBox : Control
{
    public ViewerBox() {
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.Opaque |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw,true);
        TabStop = true;
    }
    // A runtime frame is not a PictureBox resource. No layout or image-load machinery
    // is involved on each frame; callers own the previously displayed bitmap.
    Image? frame;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Image? Image {get=>frame;set{if(ReferenceEquals(frame,value))return;frame=value;Invalidate();}}
    protected override void Dispose(bool disposing){if(disposing){frame?.Dispose();frame=null;}base.Dispose(disposing);}
    // Runtime viewer setting; not a WinForms designer-serialized property.
    internal int ViewMode;
    internal long FrameReadyAt;
    internal TimingSamples RenderWait,RenderDraw;

    internal static Rectangle ImageBounds(Size client,Size image,int mode)
    {
        if(client.Width<1||client.Height<1||image.Width<1||image.Height<1)return Rectangle.Empty;
        if(mode==2)return new Rectangle(Point.Empty,client);
        double scale=mode==1?1:Math.Min(1,Math.Min(client.Width/(double)image.Width,client.Height/(double)image.Height));
        int w=Math.Max(1,(int)Math.Round(image.Width*scale)),h=Math.Max(1,(int)Math.Round(image.Height*scale));
        return new Rectangle((client.Width-w)/2,(client.Height-h)/2,w,h);
    }
    internal static Point RemotePoint(Point point,Rectangle image)=>new(
        (int)Math.Clamp((point.X-image.X)/(double)Math.Max(1,image.Width)*10000,0,10000),
        (int)Math.Clamp((point.Y-image.Y)/(double)Math.Max(1,image.Height)*10000,0,10000));
    protected override void OnPaint(PaintEventArgs e)
    {
        if(ClientSize.Width<=0||ClientSize.Height<=0)return;
        if(Image is not Image image){e.Graphics.Clear(BackColor);return;}
        long readyAt=FrameReadyAt;
        long started=readyAt==0?0:Stopwatch.GetTimestamp();
        var rect=ImageBounds(ClientSize,image.Size,ViewMode);
        int x=rect.X,y=rect.Y,w=rect.Width,h=rect.Height;
        // Clear only when letterboxing is needed, not under every full-screen frame.
        if(rect!=ClientRectangle)e.Graphics.Clear(BackColor);
        e.Graphics.CompositingMode=CompositingMode.SourceCopy;
        if (w == image.Width && h == image.Height) e.Graphics.DrawImageUnscaled(image, x, y);
        else {
            e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(image, new Rectangle(x,y,w,h), 0,0,image.Width,image.Height,GraphicsUnit.Pixel);
        }
        if(started!=0){
            RenderDraw.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            RenderWait.Add(Stopwatch.GetElapsedTime(readyAt,started).TotalMilliseconds);
            FrameReadyAt=0;
        }
    }
    protected override bool IsInputKey(Keys keyData) => true;
}
