using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Buffers.Binary;

internal sealed record CapturedFrame(byte[] Jpeg, Rectangle Region, bool Full, int VideoGeneration=0);
internal sealed class FastCapture : IDisposable
{
    readonly object gate = new();
    Bitmap? bitmap;
    NativeDesktopBuffer? native;
    readonly DxgiDesktopCapture dxgi=new();
    Rectangle lastDesktop;
    bool nativeUnavailable;
    byte[]? pixels, previous;
    int width, height, stride;
    bool hasPrevious, disposed;
    int lastQuality, previousFullQuality, previousFullBytes, previousFullBudget;
    internal CaptureTiming Timing { get; private set; }
    static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);

    public List<CapturedFrame>? Capture(Rectangle desktop, StreamProfile profile, bool delta, bool modern, bool force = false)
    {
        lock (gate)
        {
            if (disposed) return null;
            long started=Stopwatch.GetTimestamp();
            const int w=VirtualDesktop.Width,h=VirtualDesktop.Height;
            var target=VirtualDesktop.Content(desktop.Size);
            bool newDesktop=lastDesktop!=desktop;
            lastDesktop=desktop;
            bool highQualityScale=profile.Quality>=84;
            if ((bitmap == null && native==null) || w != width || h != height)
            {
                bitmap?.Dispose();bitmap=null;
                native?.Dispose();native=null;
                width = w; height = h; stride = w * 4;
                if(!nativeUnavailable){
                    try{native=new NativeDesktopBuffer(w,h);StreamTrace.Write("capture native DIB "+w+"x"+h);}
                    catch(Exception ex){nativeUnavailable=true;StreamTrace.Write("capture DIB fallback "+ex.GetType().Name);}
                }
                if(native==null)bitmap=new Bitmap(w,h,PixelFormat.Format32bppRgb);
                pixels=native==null?new byte[stride*h]:null;
                previous=new byte[stride*h];hasPrevious=false;
                previousFullQuality=previousFullBytes=previousFullBudget=0;
            }
            if(newDesktop){
                hasPrevious=false;
                if(native!=null)native.WritablePixels.Clear();
                else if(bitmap!=null){
                    using var graphics=Graphics.FromImage(bitmap);
                    graphics.Clear(Color.Black);
                }
            }
            if(native!=null)dxgi.SelectOutput(desktop,Environment.TickCount64);
            long copyStarted=Stopwatch.GetTimestamp();
            bool usedDxgi=false,cachedDxgi=false;
            if(native!=null){
                try{
                    usedDxgi=dxgi.TryCopy(VirtualDesktop.Size,target,native.WritablePixels);
                    if(!usedDxgi){
                        if(dxgi.IsActive&&hasPrevious&&!force)return null;
                        if(!dxgi.IsActive||!hasPrevious)native.CopyDesktop(desktop,target,highQualityScale);
                        else cachedDxgi=true;
                    }
                }catch(Exception ex){
                    native.Dispose();native=null;nativeUnavailable=true;
                    bitmap=new Bitmap(w,h,PixelFormat.Format32bppRgb);
                    pixels=new byte[stride*h];hasPrevious=false;
                    StreamTrace.Write("capture DIB copy fallback "+ex.GetType().Name);
                }
            }
            if(native==null)CaptureFallback(desktop,target,highQualityScale,w,h);
            long copied=Stopwatch.GetTimestamp();
            // Compare the native pixel memory directly. A static desktop needs
            // neither a managed screenshot copy nor a JPEG encode.
            ReadOnlySpan<byte> current=native!=null?native.Pixels:pixels!;
            var prior=previous!;
            Bitmap captured=native?.Image??bitmap!;
            bool compare=hasPrevious && lastQuality==profile.Quality && !force;
            // Full-frame mode only needs a fast equality check, not a dirty-tile scan.
            List<Rectangle> regions;
            if(delta)regions=Changes(current,prior,w,h,compare,modern);
            else regions=compare && current.SequenceEqual(prior) ? [] : [new Rectangle(0,0,w,h)];
            if(regions.Count==0)return null;
            if(compare&&delta&&modern)regions=SplitLargePatch(regions,Environment.ProcessorCount);
            var frames=new List<CapturedFrame>(regions.Count);
            int dirtyArea=regions.Sum(r=>r.Width*r.Height);
            if(lastQuality!=profile.Quality)previousFullQuality=previousFullBytes=previousFullBudget=0;
            long encodeStarted=Stopwatch.GetTimestamp();
            if(ParallelRegions(regions.Count,dirtyArea,Environment.ProcessorCount)){
                // Clone on the capture thread; independent bitmaps can be encoded
                // concurrently without sharing a GDI+ image or changing frame order.
                var crops=new Bitmap?[regions.Count];var encoded=new CapturedFrame[regions.Count];
                try{
                    for(int i=0;i<regions.Count;i++)crops[i]=captured.Clone(regions[i],PixelFormat.Format32bppRgb);
                    Parallel.For(0,regions.Count,new ParallelOptions{MaxDegreeOfParallelism=ParallelDegree(Environment.ProcessorCount)},i=>{
                        var r=regions[i];int budget=modern?RegionBudget(profile.ByteBudget,r.Width*r.Height,dirtyArea):0;
                        encoded[i]=new CapturedFrame(Encode(crops[i]!,profile.Quality,modern,budget),r,false);
                    });
                    frames.AddRange(encoded);
                }finally{foreach(var crop in crops)crop?.Dispose();}
            }else foreach(var region in regions){
                bool full=region.Width==w && region.Height==h;
                using var crop=full?null:captured.Clone(region,PixelFormat.Format32bppRgb);
                int budget=modern?RegionBudget(profile.ByteBudget,region.Width*region.Height,dirtyArea):0;
                bool large=modern&&regions.Count==1&&(long)region.Width*region.Height*2>=(long)w*h;
                int quality=large?InitialQuality(profile.Quality,budget,previousFullQuality,previousFullBytes,previousFullBudget):profile.Quality;
                var encoded=EncodeWithQuality(crop??captured,quality,modern,budget);
                if(large){
                    previousFullQuality=encoded.Quality;previousFullBytes=encoded.Bytes.Length;previousFullBudget=budget;
                }
                frames.Add(new CapturedFrame(encoded.Bytes,region,full));
            }
            long encodedAt=Stopwatch.GetTimestamp();
            if(native!=null)current.CopyTo(prior);
            else (pixels,previous)=(previous,pixels);
            hasPrevious=true;lastQuality=profile.Quality;
            string backend=usedDxgi?"dxgi-readback":cachedDxgi?"dxgi-cached":native==null?"gdi-fallback":"gdi-dib";
            Timing=new CaptureTiming(backend,
                Stopwatch.GetElapsedTime(started,copyStarted).TotalMilliseconds,
                Stopwatch.GetElapsedTime(copyStarted,copied).TotalMilliseconds,
                Stopwatch.GetElapsedTime(copied,encodeStarted).TotalMilliseconds+Stopwatch.GetElapsedTime(encodedAt).TotalMilliseconds,
                Stopwatch.GetElapsedTime(encodeStarted,encodedAt).TotalMilliseconds);
            return frames;
        }
    }

    void CaptureFallback(Rectangle desktop,Rectangle target,bool highQualityScale,int w,int h)
    {
            // Scale during the screen copy instead of allocating a full-resolution screenshot.
            using (var graphics = Graphics.FromImage(bitmap!))
            {
                IntPtr src = GetDC(IntPtr.Zero);
                if (src == IntPtr.Zero) throw new InvalidOperationException("Screen DC unavailable.");
                IntPtr dest = IntPtr.Zero;
                try
                {
                    dest = graphics.GetHdc();
                    // Preserve text when downscaling; exact copies need no resampling.
                    bool exact=desktop.Size==target.Size;
                    if(!exact){
                        SetStretchBltMode(dest,highQualityScale?4:3);
                        SetBrushOrgEx(dest,target.X,target.Y,IntPtr.Zero);
                    }
                    bool Copy(uint rop) => exact
                        ? BitBlt(dest,target.X,target.Y,target.Width,target.Height,src,desktop.X,desktop.Y,rop)
                        : StretchBlt(dest,target.X,target.Y,target.Width,target.Height,src,desktop.X,desktop.Y,desktop.Width,desktop.Height,rop);
                    if (!Copy(0x40CC0020) && !Copy(0x00CC0020))
                        throw new InvalidOperationException("Screen capture failed.");
                }
                finally
                {
                    if (dest != IntPtr.Zero) graphics.ReleaseHdc(dest);
                    ReleaseDC(IntPtr.Zero, src);
                }
            }
            var current = pixels!;
            var data = bitmap!.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try
            {
                if (data.Stride == stride) Marshal.Copy(data.Scan0,current,0,current.Length);
                else for(int y=0;y<h;y++) Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),current,y*stride,stride);
            }
            finally { bitmap.UnlockBits(data); }

    }

    // Merge adjacent dirty tiles. Distant changes (e.g. caret and clock)
    // should not force an otherwise unchanged desktop through the encoder.
    internal static List<Rectangle> Changes(ReadOnlySpan<byte> current,ReadOnlySpan<byte> prior,int w,int h,bool compare,bool sparse)
    {
        var full=new Rectangle(0,0,w,h);
        if(!compare)return [full];
        if(current.SequenceEqual(prior))return [];
        const int tile=64;
        var regions=new List<Rectangle>();
        Rectangle bounds=Rectangle.Empty;
        int area=0;
        for(int y=0;y<h;y+=tile){
            int height=Math.Min(tile,h-y),start=-1;
            for(int x=0;x<w+tile;x+=tile){
                bool dirty=false;
                int len=Math.Min(tile,w-x)*4;
                if(x<w)for(int row=y;row<y+height;row++){
                    int i=(row*w+x)*4;
                    if(!current.Slice(i,len).SequenceEqual(prior.Slice(i,len))){dirty=true;break;}
                }
                if(dirty){if(start<0)start=x;continue;}
                if(start<0)continue;
                var r=new Rectangle(start,y,Math.Min(x,w)-start,height);
                start=-1;area+=r.Width*r.Height;
                bounds=bounds.IsEmpty?r:Rectangle.Union(bounds,r);
                int above=regions.FindLastIndex(v=>v.Bottom==y&&v.X==r.X&&v.Width==r.Width);
                if(above>=0)regions[above]=Rectangle.Union(regions[above],r);
                else regions.Add(r);
            }
        }
        if(regions.Count==0)return [];
        if(sparse&&regions.Count<=12&&area*4<bounds.Width*bounds.Height*3)return regions;
        return [bounds];
    }

    // Allocate the batch budget by dirty area, with room for JPEG headers and
    // crisp small text patches. Large partial frames are no longer unbounded.
    internal static int ParallelDegree(int processors)=>Math.Clamp(processors-1,1,4);
    internal static bool ParallelRegions(int count,int area,int processors)=>count>=2&&area>=120000&&processors>=3;
    // Large moving regions can be encoded in independent, ordered horizontal
    // bands. Never split the initial frame or a forced refresh: callers only
    // use this for changes against an established canvas.
    internal static List<Rectangle> SplitLargePatch(List<Rectangle> regions,int processors)
    {
        if(regions.Count!=1||processors<4)return regions;
        var r=regions[0];
        if((long)r.Width*r.Height<480000||r.Height<128)return regions;
        int n=Math.Min(ParallelDegree(processors),r.Height/64);
        int step=Math.Max(64,(r.Height/n/16)*16);
        var result=new List<Rectangle>(n);
        for(int i=0,y=r.Y;i<n;i++){
            int h=i==n-1?r.Bottom-y:step;
            if(h<=0)return regions;
            result.Add(new Rectangle(r.X,y,r.Width,h));y+=h;
        }
        return result;
    }
    internal static int RegionBudget(int budget,int area,int totalArea)=>
        Math.Max(12000,(int)((long)budget*area/Math.Max(1,totalArea)));

    internal static int InitialQuality(int requested,int budget,int previousQuality,int previousBytes,int previousBudget)
    {
        if(previousQuality<=0||previousBytes<=0||previousBudget<=0||budget<=0)return requested;
        if(previousBytes<budget/2)return requested;
        int adjusted=previousQuality;
        if(budget<previousBudget*3/4)adjusted-=10;
        else if(previousBytes<budget*85/100)adjusted+=4;
        return Math.Clamp(adjusted,1,requested);
    }

    internal static int NextQuality(int quality,long bytes,int limit)
    {
        int step=bytes>limit*3L?36:bytes>limit*2L?24:12;
        return Math.Max(1,quality-step);
    }

    internal static byte[] Encode(Bitmap image,int quality,bool modern,int budget=0)=>
        EncodeWithQuality(image,quality,modern,budget).Bytes;

    static (byte[] Bytes,int Quality) EncodeWithQuality(Bitmap image,int quality,bool modern,int budget)
    {
        using var output=new MemoryStream();
        int limit=modern ? (budget>0?budget:int.MaxValue) : 350000;
        for(int q=quality;;){
            output.SetLength(0);output.Position=0;
            using var parameters=new EncoderParameters(1);
            parameters.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,(long)q);
            image.Save(output,Jpeg,parameters);
            // Modern receivers reassemble large images. Older ones need a smaller JPEG.
            if(output.Length<=limit||q==1)return (output.ToArray(),q);
            q=NextQuality(q,output.Length,limit);
        }
    }

    public void Dispose()
    {
        lock(gate){disposed=true;dxgi.Dispose();native?.Dispose();native=null;bitmap?.Dispose();bitmap=null;pixels=null;previous=null;}
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool SetBrushOrgEx(IntPtr dc,int x,int y,IntPtr previous);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool StretchBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,uint rop);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool BitBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,uint rop);
}
