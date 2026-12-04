using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Buffers.Binary;

internal sealed record CapturedFrame(byte[] Jpeg, Rectangle Region, bool Full);
internal sealed class FastCapture : IDisposable
{
    readonly object gate = new();
    Bitmap? bitmap;
    byte[]? pixels, previous;
    int width, height, stride;
    bool hasPrevious, disposed;
    long lastFull;
    static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);

    public CapturedFrame? Capture(Rectangle desktop, int maxWidth, int quality, bool delta)
    {
        lock (gate)
        {
            if (disposed) return null;
            double scale = Math.Min(1, Math.Min(maxWidth / (double)desktop.Width, 720.0 / desktop.Height));
            int w = Math.Max(1, (int)(desktop.Width * scale)), h = Math.Max(1, (int)(desktop.Height * scale));
            if (bitmap == null || w != width || h != height)
            {
                bitmap?.Dispose();
                bitmap = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                width = w; height = h; stride = w * 4;
                pixels = new byte[stride * h]; previous = new byte[stride * h]; hasPrevious = false;
            }
            // Scale during the screen copy instead of allocating a full-resolution screenshot.
            using (var graphics = Graphics.FromImage(bitmap))
            {
                IntPtr src = GetDC(IntPtr.Zero);
                if (src == IntPtr.Zero) throw new InvalidOperationException("Screen DC unavailable.");
                IntPtr dest = IntPtr.Zero;
                try
                {
                    dest = graphics.GetHdc();
                    SetStretchBltMode(dest, 3); // COLORONCOLOR: low CPU cost
                    if (!StretchBlt(dest, 0, 0, w, h, src, desktop.X, desktop.Y, desktop.Width, desktop.Height, 0x40CC0020) &&
                        !StretchBlt(dest, 0, 0, w, h, src, desktop.X, desktop.Y, desktop.Width, desktop.Height, 0x00CC0020))
                        throw new InvalidOperationException("Screen capture failed.");
                }
                finally
                {
                    if (dest != IntPtr.Zero) graphics.ReleaseHdc(dest);
                    ReleaseDC(IntPtr.Zero, src);
                }
            }
            var current = pixels!;
            var prior = previous!;
            var data = bitmap.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try
            {
                if (data.Stride == stride) Marshal.Copy(data.Scan0,current,0,current.Length);
                else for(int y=0;y<h;y++) Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),current,y*stride,stride);
            }
            finally { bitmap.UnlockBits(data); }

            // Compare raw pixels before invoking the expensive JPEG encoder.
            // Compare whole rows first, then locate changed pixel bounds only on changed rows.
            int minX=w,minY=h,maxX=-1,maxY=-1;
            if (hasPrevious)
            {
                for (int y=0;y<h;y++)
                {
                    int offset=y*stride;
                    var row=current.AsSpan(offset,stride);
                    var old=prior.AsSpan(offset,stride);
                    if(row.SequenceEqual(old))continue;
                    int l=0,r=w-1;
                    while(l<w&&BinaryPrimitives.ReadUInt32LittleEndian(row.Slice(l*4,4))==BinaryPrimitives.ReadUInt32LittleEndian(old.Slice(l*4,4)))l++;
                    while(r>=l&&BinaryPrimitives.ReadUInt32LittleEndian(row.Slice(r*4,4))==BinaryPrimitives.ReadUInt32LittleEndian(old.Slice(r*4,4)))r--;
                    if(l<=r){ minX=Math.Min(minX,l);maxX=Math.Max(maxX,r);minY=Math.Min(minY,y);maxY=y; }
                }
                if(maxX<0)return null;
            }
            long now=Environment.TickCount64;
            bool full=!hasPrevious||!delta||now-lastFull>10000;
            var region=new Rectangle(0,0,w,h);
            if(!full)
            {
                // Expand to 16-pixel boundaries for stable JPEG blocks.
                int left=minX/16*16, top=minY/16*16;
                int right=Math.Min(w,((maxX+16)/16)*16), bottom=Math.Min(h,((maxY+16)/16)*16);
                var changed=Rectangle.FromLTRB(left,top,right,bottom);
                if((long)changed.Width*changed.Height<(long)w*h*65/100)region=changed;
                else full=true;
            }
            Bitmap image=bitmap;
            Bitmap? crop=null;
            try
            {
                if(!full){crop=bitmap.Clone(region,PixelFormat.Format32bppRgb);image=crop;}
                using var output=new MemoryStream();
                using var parameters=new EncoderParameters(1);
                parameters.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,(long)quality);
                image.Save(output,Jpeg,parameters);
                if(output.Length>350000)return null;
                // The caller disconnects on send failure; only successful capture advances the baseline.
                (pixels,previous)=(previous,pixels);
                hasPrevious=true;
                if(full)lastFull=now;
                return new CapturedFrame(output.ToArray(),region,full);
            }
            finally {crop?.Dispose();}
        }
    }

    public void Dispose()
    {
        lock(gate){disposed=true;bitmap?.Dispose();bitmap=null;pixels=null;previous=null;}
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool StretchBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,uint rop);
}
