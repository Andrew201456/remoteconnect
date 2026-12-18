using System.Diagnostics;
using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SharpMediaFoundationInterop.Transforms.H264;

internal sealed record VideoFrame(byte[] Bytes,Size Size,int Generation,bool IsTilePatch=false);

internal enum EncoderTuning { Default, Balanced, Speed, Detail }

internal readonly record struct VideoSpec(int Width,int Height,int Fps,int Bitrate,EncoderTuning Tuning=EncoderTuning.Default)
{
    internal static VideoSpec Select(int mode,int adaptive,long delay,Size source=default)
    {
        int level=mode==0?adaptive+1:mode;
        var canvas=VirtualDesktop.ForMode(mode,source);
        int target=mode==3&&canvas.Height>VirtualDesktop.Height?5_200_000:
            level switch {1=>2_000_000,2=>3_200_000,_=>4_200_000};
        int bitrate=LimitBitrate(target,delay);
        // Auto adjusts bitrate without changing encoder tuning on every tier change.
        var tuning=mode switch {1=>EncoderTuning.Speed,3=>EncoderTuning.Default,_=>EncoderTuning.Balanced};
        return new VideoSpec(canvas.Width,canvas.Height,CapturePacer.MaxFps(mode),bitrate,tuning);
    }

    internal static int LimitBitrate(int target,long delay)=>delay switch {
        >=400=>target/2,
        >=220=>target*65/100,
        >=140=>target*85/100,
        _=>target
    };
}

internal static class VideoWire
{
    internal const byte Marker=0xF7,MoreMarker=0xF8;
    internal static bool IsVideo(byte marker)=>marker is Marker or MoreMarker;
    internal const int Header=9,RetryFps=30;
    internal static bool ValidSize(Size s)=>s.Width>=2&&s.Height>=2&&s.Width<=1920&&s.Height<=1080&&s.Width%2==0&&s.Height%2==0;
    internal static byte[] Pack(byte[] data,Size size,int generation,bool more=false)
    {
        if(!ValidSize(size)||generation<=0||data.Length<5||data.Length>8*1024*1024-Header)throw new InvalidDataException("Invalid H264 frame.");
        var packet=new byte[data.Length+Header];packet[0]=more?MoreMarker:Marker;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(1),(ushort)size.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(3),(ushort)size.Height);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(5),generation);
        data.CopyTo(packet,Header);return packet;
    }
    internal static (Size Size,int Generation) Read(byte[] data)
    {
        if(data.Length<Header+5||data.Length>8*1024*1024||!IsVideo(data[0]))throw new InvalidDataException("Invalid H264 packet.");
        var size=new Size(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1)),BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(3)));
        int generation=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(5));
        if(!ValidSize(size)||generation<=0)throw new InvalidDataException("Invalid H264 dimensions.");
        return (size,generation);
    }
}

// The pinned Media Foundation wrapper uses synchronous transforms.
internal sealed class RealtimeMfEncoder(uint width,uint height,uint fps,uint bitrate,EncoderTuning tuning):H264Encoder(width,height,fps,1,bitrate)
{
    static readonly Guid LowLatency=new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    static readonly Guid RealTime=new("143a0ff6-a131-43da-b81e-98fbb8ec378e");
    static readonly Guid BPictureCount=new("8d390aac-dc5c-4200-b57f-814d04babab2");
    static readonly Guid QualityVsSpeed=new("98332df8-03cd-476b-89fa-3f9e442dec9f");
    static readonly Guid Cabac=new("ee6cad62-d305-4248-a50e-e1b255f7caf8");
    static readonly Guid MeanBitrate=new("f7222374-2144-4815-b550-a37f8e12ee52");

    internal void Start()
    {
        Initialize();
        TrySet(LowLatency,true);
        TrySet(RealTime,true);
        TrySet(BPictureCount,0u);
        if(tuning!=EncoderTuning.Default)
            TrySet(QualityVsSpeed,tuning switch {EncoderTuning.Speed=>0u,EncoderTuning.Detail=>70u,_=>25u});
        if(tuning==EncoderTuning.Speed)TrySet(Cabac,false);
    }

    internal bool TrySetBitrate(int value)=>TrySet(MeanBitrate,(uint)value);

    bool TrySet(Guid key,object value)
    {
        try{
            if((object)_transform is not CodecApi api)return false;
            int hr=api.SetValue(ref key,ref value);
            StreamTrace.Write($"H264 encoder option {key} = 0x{hr:X8}");
            return hr==0;
        }catch(Exception ex){
            StreamTrace.Write($"H264 encoder option {key}: {ex.GetType().Name}");
            return false;
        }
    }
    [ComImport,Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface CodecApi
    {
        [PreserveSig]int IsSupported(ref Guid id);
        [PreserveSig]int IsModifiable(ref Guid id);
        [PreserveSig]int GetParameterRange(ref Guid id,IntPtr min,IntPtr max,IntPtr step);
        [PreserveSig]int GetParameterValues(ref Guid id,IntPtr values,IntPtr count);
        [PreserveSig]int GetDefaultValue(ref Guid id,IntPtr value);
        [PreserveSig]int GetValue(ref Guid id,IntPtr value);
        [PreserveSig]int SetValue(ref Guid id,[MarshalAs(UnmanagedType.Struct)]ref object value);
    }
}

internal static class MfVideo
{
    static readonly Lazy<Task<bool>> encoderReady=new(()=>Task.Run(()=>Probe(VideoSpec.Select(1,1,0) with {Fps=30},roundtrip:false)));
    static readonly Lazy<Task<bool>> decoderReady=new(()=>Task.Run(ProbeDecoder));

    // Start both checks while the app registers, before a session needs them.
    internal static void WarmUp()
    {
        _=decoderReady.Value;
        _=encoderReady.Value;
    }
    static readonly TimeSpan ProbeWait=TimeSpan.FromMilliseconds(750);
    internal static Task<bool> CanEncodeAsync(CancellationToken token)=>WaitForProbeAsync(encoderReady.Value,ProbeWait,token);
    internal static Task<bool> CanDecodeAsync(CancellationToken token)=>WaitForProbeAsync(decoderReady.Value,ProbeWait,token);

    internal static async Task<bool> WaitForProbeAsync(Task<bool> probe,TimeSpan timeout,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { return await probe.WaitAsync(timeout,token).ConfigureAwait(false); }
        catch(TimeoutException) { return false; }
        catch(Exception) when(probe.IsFaulted) { return false; }
    }
    internal static int Align(int value)=>(value+15)&~15;
    internal static int Clamp(int value)=>Math.Clamp(value,0,255);

    // Reusable top-down BGRA -> padded NV12. Parallel rows are independent.
    internal static void ToNv12(byte[] bgra,Size visible,byte[] nv12,int w,int h)
    {
        if(bgra.Length!=visible.Width*visible.Height*4||nv12.Length!=w*h*3/2||w<visible.Width||h<visible.Height)throw new ArgumentException();
        Parallel.For(0,h/2,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount-1,1,8)},row=>{
            int y=row*2, width=visible.Width;
            int top=Math.Min(y,visible.Height-1)*width*4;
            int bottom=Math.Min(y+1,visible.Height-1)*width*4;
            int luma=y*w,uv=w*h+row*w;
            for(int x=0;x<w;x+=2){
                int left=Math.Min(x,width-1)*4,right=Math.Min(x+1,width-1)*4;
                int a=top+left,b=top+right,c=bottom+left,d=bottom+right;
                int ra=bgra[a+2],rb=bgra[b+2],rc=bgra[c+2],rd=bgra[d+2];
                int ga=bgra[a+1],gb=bgra[b+1],gc=bgra[c+1],gd=bgra[d+1];
                int ba=bgra[a],bb=bgra[b],bc=bgra[c],bd=bgra[d];
                nv12[luma+x]=Y(ra,ga,ba);nv12[luma+x+1]=Y(rb,gb,bb);
                nv12[luma+w+x]=Y(rc,gc,bc);nv12[luma+w+x+1]=Y(rd,gd,bd);
                int r=(ra+rb+rc+rd)/4,g=(ga+gb+gc+gd)/4,blue=(ba+bb+bc+bd)/4;
                nv12[uv+x]=(byte)(((-38*r-74*g+112*blue+128)>>8)+128);
                nv12[uv+x+1]=(byte)(((112*r-94*g-18*blue+128)>>8)+128);
            }
            static byte Y(int r,int g,int b)=>(byte)(((66*r+129*g+25*b+128)>>8)+16);
        });
    }
    internal static unsafe Bitmap ToBitmap(byte[] nv12,Size size,int w,int h)
    {
        if(nv12.Length<w*h*3/2||!VideoWire.ValidSize(size)||w<size.Width||h<size.Height)throw new InvalidDataException();
        var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
        try{
            var locked=bitmap.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
            try{
                IntPtr scan=locked.Scan0;int stride=locked.Stride;
                Parallel.For(0,size.Height,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount-1,1,8)},y=>{
                    byte* dst=(byte*)scan+y*stride;
                    int luma=y*w,uvRow=w*h+(y/2)*w;
                    for(int x=0;x<size.Width;x+=2){
                        int u=nv12[uvRow+x]-128,v=nv12[uvRow+x+1]-128;
                        int blue=516*u+128,green=-100*u-208*v+128,red=409*v+128;
                        WritePixel(dst+x*4,298*Math.Max(0,nv12[luma+x]-16),blue,green,red);
                        WritePixel(dst+(x+1)*4,298*Math.Max(0,nv12[luma+x+1]-16),blue,green,red);
                    }
                    static void WritePixel(byte* p,int l,int b,int g,int r){
                        p[0]=(byte)Clamp((l+b)>>8);p[1]=(byte)Clamp((l+g)>>8);p[2]=(byte)Clamp((l+r)>>8);p[3]=255;
                    }
                });
            }finally{bitmap.UnlockBits(locked);}
            return bitmap;
        }catch{bitmap.Dispose();throw;}
    }
    internal static bool ProbeDecoder()
    {
        try{
            using var decoder=new H264Decoder(VirtualDesktop.Width,VirtualDesktop.Height,30,1,true);
            decoder.Initialize();
            StreamTrace.Write("H264 decoder ready 1280x720");
            return true;
        }catch(Exception ex){
            StreamTrace.Write("H264 decoder unavailable: "+ex.GetType().Name+" "+ex.Message);
            return false;
        }
    }

    internal static bool Probe(VideoSpec spec,bool roundtrip=true,bool ffmpegDecoder=false)
    {
        var size=new Size(spec.Width,spec.Height);
        int width=Align(size.Width),height=Align(size.Height);
        try{
            using var encoder=new RealtimeMfEncoder((uint)width,(uint)height,(uint)spec.Fps,(uint)spec.Bitrate,spec.Tuning);
            encoder.Start();
            using var decoder=roundtrip&&!ffmpegDecoder?new MfVideoDecoder():null;
            using var avc=roundtrip&&ffmpegDecoder?new Avc444Decoder(chroma444:false):null;
            byte[] raw=new byte[width*height*3/2],output=new byte[Math.Max(2*1024*1024,(int)encoder.OutputSize)];
            Array.Fill(raw,(byte)128);
            raw.AsSpan(0,width*height).Fill(192);
            for(int i=0;i<16;i++){
                if(!encoder.ProcessInput(raw,i*10_000_000L/spec.Fps)){
                    StreamTrace.Write("H264 encoder probe input rejected");
                    return false;
                }
                for(int n=0;n<4&&encoder.ProcessOutput(ref output,out uint count);n++){
                    if(count<5)continue;
                    if(decoder==null&&avc==null){
                        StreamTrace.Write($"H264 encoder ready {size.Width}x{size.Height}");
                        return true;
                    }
                    var packet=VideoWire.Pack(output.AsSpan(0,(int)count).ToArray(),size,1);
                    using var image=avc!=null?avc.Decode(packet):decoder!.Decode(packet);
                    if(image!=null&&image.Size==size&&image.GetPixel(size.Width/2,size.Height/2).R>160){
                        StreamTrace.Write($"H264 local codec roundtrip OK {size.Width}x{size.Height} at {spec.Fps} FPS");
                        return true;
                    }
                }
            }
        }catch(Exception ex){
            StreamTrace.Write("H264 probe unavailable: "+ex.GetType().Name+" "+ex.Message);
            return false;
        }
        StreamTrace.Write(roundtrip?"H264 round-trip probe produced no usable frame":"H264 encoder probe produced no access unit");
        return false;
    }
}

internal sealed class MfDesktopCapture:IDisposable
{
    NativeDesktopBuffer? capture;
    readonly DxgiDesktopCapture dxgi=new();
    RealtimeMfEncoder? encoder;
    Avc444Encoder? avc;
    Size size;
    VideoSpec spec;
    int epoch=-1,generation,w,h,missing,refinementTile;
    bool use444;
    H264Backend encoderBackend;
    byte[]? current,previous,nv12,output;
    long timestamp,lastEncode,nextBitrateUpdate,lastDxgiFrame,lastGdiProbe,nextRefinement;
    readonly EncoderRateStabilizer rateStabilizer=new();
    bool produced,canUpdateBitrate;
    internal CaptureTiming Timing { get; private set; }
    internal bool WaitingForDesktopFrame {get;private set;}
    internal bool UsedGdiProbe {get;private set;}
    bool HasTileBaseline=>produced&&missing==0&&avc?.LastOutputMatchesInput==true;

    internal static bool BitrateRestartNeeded(int current,int next)=>current<=0||Math.Abs((long)next-current)*100>=current*25L;

    long verifyUntil;
    internal void VerifyAfterResume(long now)=>verifyUntil=now+1500;
    // Shell previews may open well after the last move. Only sample if
    // DXGI is quiet and let the existing RGB comparison skip unchanged pixels.
    internal static long HoverDeadline(long lastMotion)=>lastMotion>0?lastMotion+3000:0;
    internal void VerifyHover(long lastMotion)=>verifyUntil=Math.Max(verifyUntil,HoverDeadline(lastMotion));
    internal static bool ShouldProbeGdi(bool active,long now,long lastDxgi,long lastProbe,long verifyUntil=0)=>
        (active&&now-lastDxgi>=32&&now-lastProbe>=16)||
        (now<verifyUntil&&now-lastDxgi>=150&&now-lastProbe>=150);

    internal List<VideoFrame>? Capture(Rectangle desktop,VideoSpec requested,int monitorEpoch,H264Backend backend,bool chroma444,
        bool interactive=false,bool allowTiles=false,bool refineStillImage=false,int extraDetailLimit=0)
    {
        WaitingForDesktopFrame=UsedGdiProbe=false;
        long started=Stopwatch.GetTimestamp();
        long now=Environment.TickCount64;
        bool hardware=H264Backends.IsHardware(backend);
        var frameSize=new Size(requested.Width,requested.Height);
        var target=VirtualDesktop.Content(desktop.Size,frameSize);
        // Changes to the coded video or monitor start a new generation.
        bool changed=(encoder==null&&avc==null)||size!=frameSize||spec.Tuning!=requested.Tuning||
            spec.Fps!=requested.Fps||epoch!=monitorEpoch||encoderBackend!=backend||use444!=chroma444;
        // Vendor rate changes can require a new encoder. Limit adaptive restarts to avoid churn.
        if(hardware&&encoderBackend==backend&&rateStabilizer.ShouldRestart(spec.Bitrate,requested.Bitrate,now,nextBitrateUpdate))changed=true;
        if(changed){
            ResetCodec();size=frameSize;spec=requested;epoch=monitorEpoch;generation++;
            encoderBackend=backend;use444=chroma444;
            w=MfVideo.Align(size.Width);h=MfVideo.Align(size.Height);
            if(backend!=H264Backend.Windows)avc=new Avc444Encoder(spec,chroma444,backend);
            else{
                encoder=new RealtimeMfEncoder((uint)w,(uint)h,(uint)spec.Fps,(uint)spec.Bitrate,spec.Tuning);
                encoder.Start();
                nv12=new byte[w*h*3/2];output=new byte[Math.Max(2*1024*1024,(int)encoder.OutputSize)];
            }
            canUpdateBitrate=!hardware;
            if(hardware)nextBitrateUpdate=now+12_000;
            current=new byte[size.Width*size.Height*4];previous=new byte[current.Length];
        }
        dxgi.SelectOutput(desktop,now);
        long copyStarted=Stopwatch.GetTimestamp();
        bool usedDxgi=dxgi.TryCopy(size,target,current!,spec.Tuning==EncoderTuning.Speed);
        if(usedDxgi)lastDxgiFrame=now;
        if(!usedDxgi){
            bool usedHelper=TryCopySecureDesktop(desktop,size,target,current!);
            if(usedHelper){
                lastDxgiFrame=now;
                UsedGdiProbe=false;
            }else{
                if(dxgi.IsActive&&produced&&missing==0){
                    if(!ShouldProbeGdi(interactive,now,lastDxgiFrame,lastGdiProbe,verifyUntil))return StillFrame(allowTiles&&refineStillImage,now,started);
                    UsedGdiProbe=true;
                }
                lastGdiProbe=now;
                if(capture==null){
                    capture=new NativeDesktopBuffer(size.Width,size.Height);
                    capture.WritablePixels.Clear();
                }
                capture.CopyDesktop(desktop,target,true);
                capture.Pixels.CopyTo(current!);
            }
        }
        long copied=Stopwatch.GetTimestamp();
        if(canUpdateBitrate&&spec.Bitrate!=requested.Bitrate&&now>=nextBitrateUpdate){
            nextBitrateUpdate=now+2_000;
            canUpdateBitrate=avc!=null?avc.SetBitrate(requested.Bitrate):encoder!.TrySetBitrate(requested.Bitrate);
            if(canUpdateBitrate)spec=spec with {Bitrate=requested.Bitrate};
        }
        bool hasTileBaseline=allowTiles&&HasTileBaseline;
        if(produced&&missing==0&&(hasTileBaseline||now-lastEncode<1000)&&DirtyTileWire.RgbEquals(current!,previous!))
            return StillFrame(hasTileBaseline&&refineStillImage,now,started);
        // Absolute RGB patches preserve detail between H.264 frames.
        if(hasTileBaseline){
            long patchStarted=Stopwatch.GetTimestamp();
            int detail=now>=nextRefinement?extraDetailLimit:0;
            if(DirtyTileWire.TryPack(current!,previous!,size,generation,detail,ref refinementTile) is { } patch){
                lastEncode=now;
                (current,previous)=(previous,current);
                Timing=new CaptureTiming(usedDxgi?"dxgi-tiles":"gdi-tiles",
                    Stopwatch.GetElapsedTime(started,copyStarted).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(copyStarted,copied).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(copied,patchStarted).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(patchStarted).TotalMilliseconds);
                return [new VideoFrame(patch,size,generation,true)];
            }
        }
        if(avc!=null)return CaptureAvc(started,copyStarted,copied,now,usedDxgi);
        MfVideo.ToNv12(current!,size,nv12!,w,h);
        timestamp+=10_000_000L/spec.Fps;
        long encodeStarted=Stopwatch.GetTimestamp();
        if(!encoder!.ProcessInput(nv12!,timestamp))throw new IOException("H264 input rejected.");
        lastEncode=now;
        (current,previous)=(previous,current);
        var frames=new List<VideoFrame>(2);
        var bytes=output!;
        for(int i=0;i<4&&encoder.ProcessOutput(ref bytes,out uint count);i++){
            if(count<5)continue;
            frames.Add(new VideoFrame(bytes.AsSpan(0,(int)count).ToArray(),size,generation));
        }
        output=bytes;
        if(frames.Count==0){
            if(++missing>=12)throw new IOException("H264 encoder produced no output.");
            return null;
        }
        missing=0;produced=true;
        Timing=new CaptureTiming(usedDxgi?"dxgi-readback":"gdi-dib",
            Stopwatch.GetElapsedTime(started,copyStarted).TotalMilliseconds,
            Stopwatch.GetElapsedTime(copyStarted,copied).TotalMilliseconds,
            Stopwatch.GetElapsedTime(copied,encodeStarted).TotalMilliseconds,
            Stopwatch.GetElapsedTime(encodeStarted).TotalMilliseconds);
        return frames;
    }
    List<VideoFrame>? CaptureAvc(long started,long copyStarted,long copied,long now,bool usedDxgi)
    {
        long encodeStarted=Stopwatch.GetTimestamp();
        byte[]? bytes=avc!.EncodeNext(current!);
        lastEncode=now;
        (current,previous)=(previous,current);
        if(bytes==null){
            if(++missing>=12)throw new IOException("H264 encoder produced no output.");
            return null;
        }
        missing=0;produced=true;refinementTile=0;nextRefinement=now+180;
        Timing=new CaptureTiming(usedDxgi?"dxgi-readback":"gdi-dib",
            Stopwatch.GetElapsedTime(started,copyStarted).TotalMilliseconds,
            Stopwatch.GetElapsedTime(copyStarted,copied).TotalMilliseconds,
            Stopwatch.GetElapsedTime(copied,encodeStarted).TotalMilliseconds,
            Stopwatch.GetElapsedTime(encodeStarted).TotalMilliseconds);
        return [new VideoFrame(bytes,size,generation)];
    }

    static bool TryCopySecureDesktop(Rectangle desktop, Size canvas, Rectangle target, Span<byte> destination)
    {
        if (!OperatingSystem.IsWindows()) return false;
        long now = Environment.TickCount64;
        if (SecureDesktopBridge.RecentlyFailed(now)) return false;
        if (!SecureDesktopBridge.RecentlyAvailable(now) &&
            !SecureDesktopBridge.IsHelperAliveAsync().GetAwaiter().GetResult())
            return false;

        var result = SecureDesktopBridge.CaptureAsync(desktop).GetAwaiter().GetResult();
        if (!result.Ok || result.Bgra is null || result.Width < 2 || result.Height < 2)
            return false;

        var source = new Size(result.Width, result.Height);
        if (source == target.Size && target.Location == Point.Empty && canvas == source)
        {
            result.Bgra.AsSpan(0, canvas.Width * canvas.Height * 4).CopyTo(destination);
            return true;
        }

        unsafe
        {
            fixed (byte* srcPtr = result.Bgra)
            fixed (byte* dstPtr = destination)
            {
                using var sourceBitmap = new System.Drawing.Bitmap(
                    source.Width, source.Height, source.Width * 4,
                    System.Drawing.Imaging.PixelFormat.Format32bppRgb, (nint)srcPtr);
                using var targetBitmap = new System.Drawing.Bitmap(
                    canvas.Width, canvas.Height, canvas.Width * 4,
                    System.Drawing.Imaging.PixelFormat.Format32bppRgb, (nint)dstPtr);
                using var graphics = System.Drawing.Graphics.FromImage(targetBitmap);
                graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                graphics.DrawImage(sourceBitmap, target, 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            }
        }
        return true;
    }

    List<VideoFrame>? StillFrame(bool refine,long now,long started)
    {
        if(refine&&HasTileBaseline&&now>=nextRefinement){
            long prepare=Stopwatch.GetTimestamp();
            if(DirtyTileWire.Refine(previous!,size,generation,ref refinementTile) is { } patch){
                Timing=new CaptureTiming("still-tiles",0,Stopwatch.GetElapsedTime(started,prepare).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(prepare).TotalMilliseconds,0);
                return [new VideoFrame(patch,size,generation,true)];
            }
            nextRefinement=now+40;
        }
        WaitingForDesktopFrame=true;
        return null;
    }

    internal void Reset()
    {
        ResetCodec();
        dxgi.ResetOutput();
        verifyUntil=0;
    }

    internal void ResetCodec()
    {
        encoder?.Dispose();encoder=null;
        avc?.Dispose();avc=null;
        capture?.Dispose();capture=null;
        current=previous=nv12=output=null;
        produced=canUpdateBitrate=false;
        timestamp=lastEncode=nextBitrateUpdate=lastDxgiFrame=lastGdiProbe=nextRefinement=0;
        rateStabilizer.Reset();
        missing=refinementTile=0;
    }
    public void Dispose()=>Reset();
}

internal sealed class MfVideoDecoder:IDisposable
{
    H264Decoder? decoder;
    Size size;
    int generation,w,h;
    long timestamp;
    byte[]? nv12;
    internal Bitmap? Decode(byte[] packet)
    {
        var header=VideoWire.Read(packet);
        if(decoder==null||header.Generation!=generation){
            Dispose();size=header.Size;generation=header.Generation;
            w=MfVideo.Align(size.Width);h=MfVideo.Align(size.Height);
            decoder=new H264Decoder((uint)w,(uint)h,30,1,true);decoder.Initialize();
            nv12=new byte[Math.Max(w*h*3/2,(int)decoder.OutputSize)];
        }else if(header.Size!=size)throw new InvalidDataException("Video resolution changed without a new generation.");
        timestamp+=333333;
        if(!decoder.ProcessInput(packet.AsSpan(VideoWire.Header).ToArray(),timestamp))throw new IOException("H264 decode input rejected.");
        byte[] bytes=nv12!;
        // The first Media Foundation output call may just negotiate its output type.
        Bitmap? newest=null;
        try{
            for(int i=0;i<4;i++){
                if(!decoder.ProcessOutput(ref bytes,out uint count)){if(i==0)continue;break;}
                if(count<w*h*3/2)throw new InvalidDataException("Invalid NV12 output.");
                newest?.Dispose();newest=MfVideo.ToBitmap(bytes,size,w,h);
            }
            nv12=bytes;return newest;
        }catch{newest?.Dispose();throw;}
    }
    public void Dispose(){decoder?.Dispose();decoder=null;nv12=null;timestamp=0;}
}
