using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Distinguish loss of the screen source from a video encoder failure.
internal sealed class DesktopSourceException(string message) : IOException(message) { }

// A top-down DIB selected into a reusable memory DC. GDI and GDI+ share the
// same pixel allocation. No screen DC is retained across async continuations.
// The capture pump owns this buffer. Flush the GDI batch before reading.
internal sealed class NativeDesktopBuffer : IDisposable
{
    readonly int width,height;
    IntPtr dc,dib,old,bits;
    Bitmap? image;
    internal Bitmap Image=>image??throw new ObjectDisposedException(nameof(NativeDesktopBuffer));
    internal ReadOnlySpan<byte> Pixels=>WritablePixels;
    internal unsafe Span<byte> WritablePixels=>bits==IntPtr.Zero
        ? throw new ObjectDisposedException(nameof(NativeDesktopBuffer))
        : new Span<byte>((void*)bits,checked(width*height*4));

    internal NativeDesktopBuffer(int width,int height)
    {
        if(width<=0||height<=0||width>1920||height>1200)throw new ArgumentOutOfRangeException();
        this.width=width;this.height=height;
        IntPtr screen=GetDC(IntPtr.Zero);
        if(screen==IntPtr.Zero)throw new DesktopSourceException("Screen DC unavailable");
        try{
            dc=CreateCompatibleDC(screen);
            if(dc==IntPtr.Zero)throw new InvalidOperationException("Memory DC unavailable");
            var header=new BitmapHeader{Size=40,Width=width,Height=-height,Planes=1,BitCount=32};
            dib=CreateDIBSection(screen,ref header,0,out bits,IntPtr.Zero,0);
            if(dib==IntPtr.Zero||bits==IntPtr.Zero)throw new InvalidOperationException("DIB unavailable");
            old=SelectObject(dc,dib);
            if(old==IntPtr.Zero||old==new IntPtr(-1))throw new InvalidOperationException("DIB selection failed");
            image=new Bitmap(width,height,width*4,PixelFormat.Format32bppRgb,bits);
        }catch{Dispose();throw;}
        finally{ReleaseDC(IntPtr.Zero,screen);}
    }

    internal void CopyDesktop(Rectangle desktop,Rectangle target,bool highQualityScale)
    {
        if(dc==IntPtr.Zero)throw new ObjectDisposedException(nameof(NativeDesktopBuffer));
        IntPtr src=GetDC(IntPtr.Zero);
        if(src==IntPtr.Zero)throw new DesktopSourceException("Screen DC unavailable");
        try{
            bool exact=desktop.Size==target.Size;
            if(!exact){
                SetStretchBltMode(dc,highQualityScale?4:3);
                SetBrushOrgEx(dc,target.X,target.Y,IntPtr.Zero);
            }
            bool Copy(uint rop)=>exact
                ? BitBlt(dc,target.X,target.Y,target.Width,target.Height,src,desktop.X,desktop.Y,rop)
                : StretchBlt(dc,target.X,target.Y,target.Width,target.Height,src,desktop.X,desktop.Y,desktop.Width,desktop.Height,rop);
            if(!Copy(0x40CC0020)&&!Copy(0x00CC0020))throw new DesktopSourceException("Native screen copy failed");
            if(!GdiFlush())throw new DesktopSourceException("GDI flush failed");
        }finally{ReleaseDC(IntPtr.Zero,src);}
    }

    public void Dispose()
    {
        image?.Dispose();image=null;
        if(dc!=IntPtr.Zero&&old!=IntPtr.Zero&&old!=new IntPtr(-1))SelectObject(dc,old);
        if(dc!=IntPtr.Zero)DeleteDC(dc);
        if(dib!=IntPtr.Zero)DeleteObject(dib);
        dc=dib=old=bits=IntPtr.Zero;
    }
    [StructLayout(LayoutKind.Sequential)] struct BitmapHeader{
        public uint Size;public int Width,Height;public ushort Planes,BitCount;
        public uint Compression,SizeImage;public int XPelsPerMeter,YPelsPerMeter;
        public uint ColorsUsed,ColorsImportant;
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapHeader header,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool SetBrushOrgEx(IntPtr dc,int x,int y,IntPtr previous);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool BitBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,uint rop);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool StretchBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,uint rop);
}
