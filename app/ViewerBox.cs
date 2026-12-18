using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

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
    readonly GpuDesktopPresenter gpu=new();
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string RendererName {get;private set;}="GDI";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Image? Image {get=>frame;set{if(ReferenceEquals(frame,value))return;frame=value;if(value==null)gpu.Reset();Invalidate();}}
    protected override void Dispose(bool disposing){if(disposing){gpu.Dispose();frame?.Dispose();frame=null;}base.Dispose(disposing);}
    protected override void OnHandleDestroyed(EventArgs e){gpu.Reset();base.OnHandleDestroyed(e);}
    // Draw only to the actual live window. WM_PRINT/DrawToBitmap and unsupported GPUs
    // use the ordinary WinForms rendering path; never present over an offscreen HDC.
    protected override void WndProc(ref Message m){
        if(m.Msg==0x000F&&m.WParam==0&&Visible&&frame is Bitmap bitmap&&ClientSize.Width>0&&ClientSize.Height>0){
            long ready=FrameReadyAt,started=Stopwatch.GetTimestamp();
            if(gpu.TryDraw(Handle,ClientSize,bitmap,ImageBounds(ClientSize,bitmap.Size,ViewMode),BackColor)){
                ValidateRect(Handle,0);m.Result=0;RendererName="Direct2D GPU";
                if(ready!=0){RenderWait.Add(Stopwatch.GetElapsedTime(ready,started).TotalMilliseconds);RenderDraw.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);FrameReadyAt=0;}
                return;
            }
        }
        base.WndProc(ref m);
    }
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool ValidateRect(nint window,nint rectangle);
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
    internal static Point RemotePoint(Point point,Rectangle image)
    {
        // The last visible pixel, not the first pixel outside the image, must
        // reach the screen edge that reveals an auto-hidden Windows taskbar.
        static int Axis(int offset,int length) => offset<=0 ? 0 :
            offset>=length-1 ? 10_000 : (int)(offset*10_000L/length);
        return new Point(Axis(point.X-image.Left,image.Width),Axis(point.Y-image.Top,image.Height));
    }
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
        RendererName="GDI";
        if(image is Bitmap bitmap&&TryDrawDib(e.Graphics,bitmap,rect)){RendererName="GDI DIB";}
        else if (w == image.Width && h == image.Height) e.Graphics.DrawImageUnscaled(image, x, y);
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
    // Draw the decoder's existing 32-bit pixel buffer into the WinForms double
    // buffer, avoiding GDI+ image processing. Preserve high-quality downscaling.
    internal static bool TryDrawDib(Graphics graphics,Bitmap bitmap,Rectangle target){
        if(bitmap.PixelFormat!=PixelFormat.Format32bppRgb||target.Width<=0||target.Height<=0)return false;
        BitmapData? data=null;
        nint dc=0;
        int saved=0;
        try{
            data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            if(data.Stride!=bitmap.Width*4)return false;
            var header=new DibHeader{Size=40,Width=bitmap.Width,Height=-bitmap.Height,Planes=1,BitCount=32};
            dc=graphics.GetHdc();
            saved=SaveDC(dc);
            if(saved==0)return false;
            if(target.Size!=bitmap.Size){
                if(SetStretchBltMode(dc,4)==0)return false; // HALFTONE
                if(!SetBrushOrgEx(dc,0,0,0))return false;
            }
            int result=StretchDIBits(dc,target.X,target.Y,target.Width,target.Height,0,0,bitmap.Width,bitmap.Height,
                data.Scan0,ref header,0,0x00CC0020);
            return result!=0&&result!=-1;
        }catch(ExternalException){return false;}
        catch(ArgumentException){return false;}
        finally{
            try{if(dc!=0){if(saved!=0)RestoreDC(dc,saved);graphics.ReleaseHdc(dc);}}
            finally{if(data!=null)bitmap.UnlockBits(data);}
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct DibHeader{
        public uint Size;public int Width,Height;public ushort Planes,BitCount;
        public uint Compression,SizeImage;public int XPelsPerMeter,YPelsPerMeter;
        public uint ColorsUsed,ColorsImportant;
    }
    [DllImport("gdi32.dll")] static extern int SaveDC(nint dc);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool RestoreDC(nint dc,int saved);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(nint dc,int mode);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool SetBrushOrgEx(nint dc,int x,int y,nint previous);
    [DllImport("gdi32.dll")] static extern int StretchDIBits(nint dc,int x,int y,int width,int height,int sx,int sy,
        int sw,int sh,nint bits,ref DibHeader header,uint usage,uint rop);
    protected override bool IsInputKey(Keys keyData) => true;
}
