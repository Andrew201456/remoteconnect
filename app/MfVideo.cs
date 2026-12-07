using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SharpMediaFoundationInterop.Transforms.H264;

internal readonly record struct VideoSpec(int Width,int Height,int Fps,int Bitrate)
{
    internal static VideoSpec Select(int mode,int adaptive,long delay)
    {
        int level=mode==0?adaptive+1:mode;
        var spec=level switch {1=>new VideoSpec(1280,720,30,2400000),2=>new VideoSpec(1600,900,30,4000000),_=>new VideoSpec(1920,1080,30,6000000)};
        // Only change bitrate by coarse tiers, so jitter does not restart the encoder on every ACK.
        return spec with {Bitrate=delay>=400?spec.Bitrate/2:delay>=220?spec.Bitrate*3/4:spec.Bitrate};
    }
    internal Size Fit(Rectangle r)
    {
        double scale=Math.Min(1,Math.Min(Width/(double)r.Width,Height/(double)r.Height));
        return new Size(Math.Max(2,((int)(r.Width*scale))&~1),Math.Max(2,((int)(r.Height*scale))&~1));
    }
}

internal static class VideoWire
{
    internal const byte Marker=0xF7,MoreMarker=0xF8;
    internal static bool IsVideo(byte marker)=>marker is Marker or MoreMarker;
    internal const int Header=9;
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

// Windows Media Foundation encoder. Request real-time / low-latency and zero B
// pictures through ICodecAPI where supported. The pinned wrapper uses synchronous
// MFTs for encoding; hardware encoding is not guaranteed by this implementation.
internal sealed class RealtimeMfEncoder(uint width,uint height,uint fps,uint bitrate):H264Encoder(width,height,fps,1,bitrate)
{
    internal void Start()
    {
        Initialize();
        try{
            if((object)_transform is CodecApi api){
                Set(api,"9c27891a-ed7a-40e1-88e8-b22727a024ee",true);
                Set(api,"9d3ecd55-89e8-490a-970a-0c9548d5a56e",true);
                Set(api,"8d390aac-dc5c-4200-b57f-814d04babab2",(uint)0);
            }
        }catch(Exception ex){StreamTrace.Write("H264 encoder options: "+ex.GetType().Name);}
    }
    static void Set(CodecApi api,string key,object value){
        try{var guid=new Guid(key);int hr=api.SetValue(ref guid,ref value);StreamTrace.Write($"H264 encoder option {key} = 0x{hr:X8}");}catch(Exception){}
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
    static readonly Lazy<bool> availability=new(Probe);
    internal static bool Available=>availability.Value;
    internal static int Align(int value)=>(value+15)&~15;
    internal static int Clamp(int value)=>Math.Clamp(value,0,255);

    // Reusable top-down BGRA -> padded NV12. Parallel rows are independent.
    internal static void ToNv12(byte[] bgra,Size visible,byte[] nv12,int w,int h)
    {
        if(bgra.Length!=visible.Width*visible.Height*4||nv12.Length!=w*h*3/2||w<visible.Width||h<visible.Height)throw new ArgumentException();
        Parallel.For(0,h/2,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount-1,1,8)},row=>{
            int y=row*2;
            for(int x=0;x<w;x+=2){
                int sumR=0,sumG=0,sumB=0;
                for(int dy=0;dy<2;dy++)for(int dx=0;dx<2;dx++){
                    int i=(Math.Min(y+dy,visible.Height-1)*visible.Width+Math.Min(x+dx,visible.Width-1))*4;
                    int b=bgra[i],g=bgra[i+1],r=bgra[i+2];
                    nv12[(y+dy)*w+x+dx]=(byte)Clamp(((66*r+129*g+25*b+128)>>8)+16);
                    sumR+=r;sumG+=g;sumB+=b;
                }
                int rr=sumR/4,gg=sumG/4,bb=sumB/4,uv=w*h+row*w+x;
                nv12[uv]=(byte)Clamp(((-38*rr-74*gg+112*bb+128)>>8)+128);
                nv12[uv+1]=(byte)Clamp(((112*rr-94*gg-18*bb+128)>>8)+128);
            }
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
                    for(int x=0;x<size.Width;x++){
                        int l=Math.Max(0,nv12[y*w+x]-16),uv=w*h+(y/2)*w+(x&~1);
                        int u=nv12[uv]-128,v=nv12[uv+1]-128;
                        dst[x*4]=(byte)Clamp((298*l+516*u+128)>>8);
                        dst[x*4+1]=(byte)Clamp((298*l-100*u-208*v+128)>>8);
                        dst[x*4+2]=(byte)Clamp((298*l+409*v+128)>>8);
                        dst[x*4+3]=255;
                    }
                });
            }finally{bitmap.UnlockBits(locked);}
            return bitmap;
        }catch{bitmap.Dispose();throw;}
    }
    internal static bool Probe()
    {
        try{
            var size=new Size(64,64);using var encoder=new RealtimeMfEncoder(64,64,30,500000);encoder.Start();
            using var decoder=new MfVideoDecoder();
            byte[] raw=new byte[64*64*3/2],output=new byte[Math.Max(65536,(int)encoder.OutputSize)];
            Array.Fill(raw,(byte)128);
            for(int i=0;i<16;i++){
                if(!encoder.ProcessInput(raw,i*333333L))return false;
                for(int n=0;n<4&&encoder.ProcessOutput(ref output,out uint count);n++){
                    if(count<5)continue;
                    using var image=decoder.Decode(VideoWire.Pack(output.AsSpan(0,(int)count).ToArray(),size,1));
                    if(image!=null){StreamTrace.Write("H264 local codec roundtrip OK");return true;}
                }
            }
        }catch(Exception ex){StreamTrace.Write("H264 unavailable: "+ex.GetType().Name+" "+ex.Message);}
        return false;
    }
}

internal sealed class MfDesktopCapture:IDisposable
{
    NativeDesktopBuffer? capture;
    DxgiDesktopCapture? dxgi;
    RealtimeMfEncoder? encoder;
    Size size;
    VideoSpec spec;
    int epoch=-1,generation,w,h,missing;
    byte[]? current,previous,nv12,output;
    long timestamp,lastEncode;
    bool produced;
    internal List<CapturedFrame>? Capture(Rectangle desktop,VideoSpec requested,int monitorEpoch)
    {
        Size next=requested.Fit(desktop);
        // Keep bitrate changes stable for a running stream. Resolution or
        // quality/monitor changes are applied with a new coded generation.
        bool changed=encoder==null||size!=next||spec.Width!=requested.Width||spec.Height!=requested.Height||epoch!=monitorEpoch;
        if(changed){
            Reset();size=next;spec=requested;epoch=monitorEpoch;generation++;
            w=MfVideo.Align(size.Width);h=MfVideo.Align(size.Height);
            capture=new NativeDesktopBuffer(size.Width,size.Height);
            encoder=new RealtimeMfEncoder((uint)w,(uint)h,(uint)spec.Fps,(uint)spec.Bitrate);encoder.Start();
            current=new byte[size.Width*size.Height*4];previous=new byte[current.Length];
            nv12=new byte[w*h*3/2];output=new byte[Math.Max(2*1024*1024,(int)encoder.OutputSize)];
            dxgi=new DxgiDesktopCapture();
            // DXGI needs a single physical output. Its failure is not fatal:
            // mirror, virtual and secure desktops continue through GDI.
            dxgi.TryInitialize(desktop);
        }
        bool fresh=dxgi?.TryCopy(desktop,size,current!)==true;
        if(!fresh) {
            if(dxgi?.IsActive==true)return null;
            capture!.CopyDesktop(desktop,false);
            capture.Pixels.CopyTo(current!);
        }
        long now=Environment.TickCount64;
        if(produced&&now-lastEncode<1000&&current!.AsSpan().SequenceEqual(previous))return null;
        MfVideo.ToNv12(current!,size,nv12!,w,h);
        timestamp+=10_000_000L/spec.Fps;
        if(!encoder!.ProcessInput(nv12!,timestamp))throw new IOException("H264 input rejected.");
        lastEncode=now;
        (current,previous)=(previous,current);
        var frames=new List<CapturedFrame>(2);
        var bytes=output!;
        for(int i=0;i<4&&encoder.ProcessOutput(ref bytes,out uint count);i++){
            if(count<5)continue;
            frames.Add(new CapturedFrame(bytes.AsSpan(0,(int)count).ToArray(),new Rectangle(Point.Empty,size),true,generation));
        }
        output=bytes;
        if(frames.Count==0){
            if(++missing>=12)throw new IOException("H264 encoder produced no output.");
            return null;
        }
        missing=0;produced=true;
        return frames;
    }
    internal void Reset(){encoder?.Dispose();encoder=null;dxgi?.Dispose();dxgi=null;capture?.Dispose();capture=null;current=previous=nv12=output=null;produced=false;timestamp=lastEncode=0;missing=0;}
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
