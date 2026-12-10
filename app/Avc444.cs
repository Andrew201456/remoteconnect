using System.Runtime.InteropServices;
using System.Drawing.Imaging;
using FFmpeg.AutoGen;

internal static class Avc444
{
    internal static readonly string DirectoryPath=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FlameSupport","avc444");
    static string? LibraryDirectory=>AvcAddon.IsInstalled?AvcAddon.InstallDirectory:AvcAddon.HasLibraries(DirectoryPath)?DirectoryPath:null;
    static readonly Lazy<bool> loaded=new(Load);
    internal static bool NeedsRestart=>attemptedDirectory!=null&&attemptedDirectory!=LibraryDirectory;
    static volatile string? attemptedDirectory;
    // Resolve the native bindings serially the first time they are loaded.
    static readonly Lazy<Task<(bool Encoder,bool Decoder)>> readiness=new(
        ()=>Task.Run(()=>(ProbeEncoder(),ProbeDecoder())));

    static readonly Lazy<Task<int>> hardwareReady=new(ProbeHardwareAsync);

    internal static void WarmUp()
    {
        if(LibraryDirectory!=null)_=hardwareReady.Value;
    }
    internal static async Task PrepareAsync(CancellationToken token)
    {
        await GetReadinessAsync(TimeSpan.FromSeconds(6),token).ConfigureAwait(false);
        if(LibraryDirectory!=null)_=hardwareReady.Value;
    }

    internal static async Task<int> HardwareEncodersAsync(CancellationToken token)
    {
        if(LibraryDirectory==null)return 0;
        try{return await hardwareReady.Value.WaitAsync(TimeSpan.FromSeconds(1),token).ConfigureAwait(false);}
        catch(TimeoutException){return 0;}
    }

    static async Task<int> ProbeHardwareAsync()
    {
        var software=await readiness.Value.ConfigureAwait(false);
        if(!software.Decoder)return 0;
        return await Task.Run(()=>{
            int mask=0,adapters=H264Backends.PresentAdapters();
            foreach(var backend in H264Backends.Hardware){
                if(H264Backends.Has(adapters,backend)&&ProbeHardware(backend))mask|=1<<(int)backend;
            }
            return mask;
        }).ConfigureAwait(false);
    }

    static bool ProbeHardware(H264Backend backend)
    {
        var size=new Size(1280,720);
        try{
            using var encoder=new Avc444Encoder(new VideoSpec(size.Width,size.Height,30,2_000_000),chroma444:false,backend:backend);
            using var decoder=new Avc444Decoder(chroma444:false);
            var pixel=new byte[size.Width*size.Height*4];
            for(int index=2;index<pixel.Length;index+=4)pixel[index]=225;
            for(int i=0;i<8;i++){
                var bytes=encoder.EncodeNext(pixel);
                if(bytes==null)continue;
                using var frame=decoder.Decode(VideoWire.Pack(bytes,size,1));
                if(frame?.Size==size&&frame.GetPixel(10,10).R>150){
                    StreamTrace.Write($"H264 hardware ready: {H264Backends.Name(backend)}");
                    return true;
                }
            }
            StreamTrace.Write($"H264 {H264Backends.Name(backend)} returned no usable frame");
        }catch(Exception ex){
            StreamTrace.Write($"H264 {H264Backends.Name(backend)} unavailable: {ex.Message}");
        }
        return false;
    }

    internal static unsafe bool IsEncoderInAddon(H264Backend backend)
    {
        return loaded.Value&&ffmpeg.avcodec_find_encoder_by_name(H264Backends.LibraryName(backend))!=null;
    }
    internal static async Task<bool> CanEncodeAsync(CancellationToken token)=>
        (await GetReadinessAsync(TimeSpan.FromMilliseconds(750),token).ConfigureAwait(false)).Encoder;
    internal static async Task<bool> CanDecodeAsync(CancellationToken token)=>
        (await GetReadinessAsync(TimeSpan.FromMilliseconds(750),token).ConfigureAwait(false)).Decoder;

    static async Task<(bool Encoder,bool Decoder)> GetReadinessAsync(TimeSpan timeout,CancellationToken token)
    {
        if(LibraryDirectory==null)return default;
        try{return await readiness.Value.WaitAsync(timeout,token).ConfigureAwait(false);}
        catch(TimeoutException){return default;}
    }
    static bool Load()
    {
        attemptedDirectory=LibraryDirectory;
        if(attemptedDirectory==null)return false;
        ffmpeg.RootPath=attemptedDirectory;
        return ffmpeg.avcodec_version()>>16==62;
    }
    static bool ProbeEncoder()
    {
        try {
            if(!loaded.Value)return false;
            using var encoder=new Avc444Encoder(new VideoSpec(64,64,30,500_000));
            return encoder.Encode(new byte[64*64*4]).Length>0;
        }catch(Exception ex){StreamTrace.Write("H264 4:4:4 encoder unavailable: "+ex.Message);return false;}
    }
    static bool ProbeDecoder()
    {
        try {
            if(!loaded.Value)return false;
            using var decoder=new Avc444Decoder();
            return true;
        }catch(Exception ex){StreamTrace.Write("H264 4:4:4 decoder unavailable: "+ex.Message);return false;}
    }
    internal static void RequireLibrary()
    {
        if(!loaded.Value)throw new IOException("H264 4:4:4 requires the FFmpeg 8 add-on.");
    }
    internal static void Check(int result,string operation)
    {
        if(result<0)throw new IOException($"AVC 4:4:4 {operation} failed ({result}).");
    }
    internal static unsafe void Allocate(AVFrame* frame,Size size,AVPixelFormat format)
    {
        frame->width=size.Width;
        frame->height=size.Height;
        frame->format=(int)format;
        Check(ffmpeg.av_frame_get_buffer(frame,32),"frame allocation");
    }
}

internal sealed unsafe class Avc444Encoder : IDisposable
{
    readonly Size size,codedSize;
    readonly bool detail;
    AVCodecContext* codec;
    AVFrame* rgb;
    AVFrame* yuv;
    AVPacket* packet;
    SwsContext* conversion;
    long timestamp;
    internal bool LastOutputMatchesInput {get;private set;}

    internal Avc444Encoder(VideoSpec spec,bool chroma444=true,H264Backend backend=H264Backend.X264)
    {
        bool hardware=H264Backends.IsHardware(backend);
        detail=backend==H264Backend.X264&&spec.Tuning==EncoderTuning.Detail;
        if(hardware&&chroma444)throw new ArgumentException("GPU encoder requires H264 4:2:0.");
        size=new Size(spec.Width,spec.Height);
        // Keep the full macroblock surface for the Windows NV12 decoder.
        codedSize=chroma444?size:new Size(MfVideo.Align(size.Width),MfVideo.Align(size.Height));
        Avc444.RequireLibrary();
        var encoder=ffmpeg.avcodec_find_encoder_by_name(H264Backends.LibraryName(backend));
        if(encoder==null)throw new IOException(H264Backends.Name(backend)+" is unavailable.");
        try{
            codec=ffmpeg.avcodec_alloc_context3(encoder);
            rgb=ffmpeg.av_frame_alloc();yuv=ffmpeg.av_frame_alloc();packet=ffmpeg.av_packet_alloc();
            conversion=ffmpeg.sws_alloc_context();
            if(codec==null||rgb==null||yuv==null||packet==null||conversion==null)
                throw new OutOfMemoryException();
            codec->width=codedSize.Width;codec->height=codedSize.Height;
            codec->pix_fmt=hardware?AVPixelFormat.AV_PIX_FMT_NV12:
                chroma444?AVPixelFormat.AV_PIX_FMT_YUV444P:AVPixelFormat.AV_PIX_FMT_YUV420P;
            codec->time_base=new AVRational{num=1,den=spec.Fps};
            codec->framerate=new AVRational{num=spec.Fps,den=1};
            SetBitrate(spec.Bitrate);
            codec->gop_size=spec.Fps*2;codec->max_b_frames=0;
            codec->thread_count=hardware?4:Math.Clamp(Environment.ProcessorCount/2,2,8);
            ConfigureBackend(backend,chroma444,spec.Tuning);
            if(backend==H264Backend.QuickSync){
                AVBufferRef* device=null;
                int result=ffmpeg.av_hwdevice_ctx_create(&device,AVHWDeviceType.AV_HWDEVICE_TYPE_QSV,"hw_any",null,0);
                codec->hw_device_ctx=device;
                Avc444.Check(result,"Quick Sync hardware device");
            }
            Avc444.Check(ffmpeg.avcodec_open2(codec,encoder,null),"encoder initialization");
            Avc444.Allocate(rgb,codedSize,AVPixelFormat.AV_PIX_FMT_BGRA);
            Avc444.Allocate(yuv,codedSize,codec->pix_fmt);
        }catch{Dispose();throw;}
    }

    void ConfigureBackend(H264Backend backend,bool chroma444,EncoderTuning tuning)
    {
        switch(backend){
            case H264Backend.Nvenc:
                Set("preset",tuning switch {EncoderTuning.Speed=>"p1",EncoderTuning.Balanced=>"p3",_=>"p4"});Set("tune","ull");Set("delay","0");Set("zerolatency","1");
                Set("rc-lookahead","0");Set("rc","cbr");Set("profile","baseline");
                break;
            case H264Backend.QuickSync:
                Set("preset",tuning switch {EncoderTuning.Speed=>"veryfast",EncoderTuning.Balanced=>"faster",_=>"fast"});Set("async_depth","1");Set("look_ahead","0");Set("profile","baseline");
                break;
            case H264Backend.Amf:
                Set("usage","ultralowlatency");Set("quality",tuning switch {EncoderTuning.Speed=>"speed",EncoderTuning.Balanced=>"balanced",_=>"quality"});Set("rc","cbr");Set("profile",tuning==EncoderTuning.Speed?"constrained_baseline":"high");
                // Explicitly prevent rate-control frame drops; allow the established
                // pacing policy to control frame rate instead of hidden encoder skips.
                Set("frame_skipping","0");
                break;
            default:
                Set("preset",tuning switch {EncoderTuning.Speed=>"ultrafast",EncoderTuning.Balanced=>"superfast",_=>"veryfast"});Set("tune","zerolatency");
                Set("profile",chroma444?"high444":detail?"high":"baseline");
                if(detail)Set("crf","22");
                Set("x264-params","repeat-headers=1:scenecut=0:sliced-threads=1");
                break;
        }
        void Set(string key,string value)=>Avc444.Check(ffmpeg.av_opt_set(codec->priv_data,key,value,0),key);
    }

    internal bool SetBitrate(int bitrate)
    {
        codec->bit_rate=bitrate;
        codec->rc_max_rate=bitrate;
        // Give the first desktop image room for text. The sender still paces its records.
        int buffer=bitrate/4;
        if(detail)buffer=Math.Max(buffer,Math.Min(420_000,bitrate));
        codec->rc_buffer_size=Math.Max(1,buffer);
        return true;
    }

    internal byte[] Encode(ReadOnlySpan<byte> pixels)=>
        EncodeNext(pixels)??throw new IOException("H264 encoder did not produce an immediate access unit.");

    internal byte[]? EncodeNext(ReadOnlySpan<byte> pixels)
    {
        int rowBytes=size.Width*4;
        if(pixels.Length!=rowBytes*size.Height)throw new InvalidDataException("Invalid capture size.");
        Avc444.Check(ffmpeg.av_frame_make_writable(rgb),"RGB input");
        Avc444.Check(ffmpeg.av_frame_make_writable(yuv),"YUV input");
        for(int y=0;y<codedSize.Height;y++){
            var source=pixels.Slice(Math.Min(y,size.Height-1)*rowBytes,rowBytes);
            var dest=new Span<uint>(rgb->data[0]+y*rgb->linesize[0],codedSize.Width);
            MemoryMarshal.Cast<byte,uint>(source).CopyTo(dest);
            dest[size.Width..].Fill(dest[size.Width-1]);
        }
        Avc444.Check(ffmpeg.sws_scale_frame(conversion,yuv,rgb),"RGB to encoder conversion");
        long submitted=timestamp++;
        yuv->pts=submitted;
        LastOutputMatchesInput=false;
        Avc444.Check(ffmpeg.avcodec_send_frame(codec,yuv),"encoder input");
        int result=ffmpeg.avcodec_receive_packet(codec,packet);
        if(result==-11)return null; // Hardware may retain the first input until its output is ready.
        Avc444.Check(result,"encoder output");
        try{
            if(packet->size<=0||packet->size>8*1024*1024-VideoWire.Header)throw new InvalidDataException("Invalid AVC packet size.");
            LastOutputMatchesInput=packet->pts==submitted;
            return new ReadOnlySpan<byte>(packet->data,packet->size).ToArray();
        }finally{ffmpeg.av_packet_unref(packet);}
    }

    public void Dispose()
    {
        var c=codec;codec=null;if(c!=null)ffmpeg.avcodec_free_context(&c);
        var a=rgb;rgb=null;if(a!=null)ffmpeg.av_frame_free(&a);
        var b=yuv;yuv=null;if(b!=null)ffmpeg.av_frame_free(&b);
        var p=packet;packet=null;if(p!=null)ffmpeg.av_packet_free(&p);
        if(conversion!=null){ffmpeg.sws_freeContext(conversion);conversion=null;}
    }
}

internal sealed unsafe class Avc444Decoder : IDisposable
{
    AVCodecContext* codec;
    AVFrame* decoded;
    AVFrame* rgb;
    AVPacket* packet;
    SwsContext* conversion;
    int generation;
    Size size;

    readonly bool chroma444;

    internal Avc444Decoder(bool chroma444=true)
    {
        this.chroma444=chroma444;
        Avc444.RequireLibrary();
        var decoder=ffmpeg.avcodec_find_decoder(AVCodecID.AV_CODEC_ID_H264);
        if(decoder==null)throw new IOException("The AVC decoder is unavailable.");
        try {
            codec=ffmpeg.avcodec_alloc_context3(decoder);
            decoded=ffmpeg.av_frame_alloc();rgb=ffmpeg.av_frame_alloc();packet=ffmpeg.av_packet_alloc();
            conversion=ffmpeg.sws_alloc_context();
            if(codec==null||decoded==null||rgb==null||packet==null||conversion==null)
                throw new OutOfMemoryException();
            // Slice threading works on one frame at a time; frame threading would
            // add one frame of latency per worker. Single-slice streams still decode normally.
            codec->thread_count=Math.Clamp(Environment.ProcessorCount/2,1,8);
            codec->thread_type=2; // FF_THREAD_SLICE
            codec->max_pixels=1920*1088;
            Avc444.Check(ffmpeg.avcodec_open2(codec,decoder,null),"decoder initialization");
        }catch{Dispose();throw;}
    }

    internal Bitmap? Decode(byte[] payload)
    {
        var header=VideoWire.Read(payload);
        if(header.Generation!=generation){
            generation=header.Generation;size=header.Size;
            ffmpeg.avcodec_flush_buffers(codec);
            ffmpeg.av_frame_unref(rgb);
        }else if(size!=header.Size)throw new InvalidDataException("Unexpected AVC dimensions.");
        int length=payload.Length-VideoWire.Header;
        Avc444.Check(ffmpeg.av_new_packet(packet,length),"packet allocation");
        try{
            payload.AsSpan(VideoWire.Header).CopyTo(new Span<byte>(packet->data,length));
            Avc444.Check(ffmpeg.avcodec_send_packet(codec,packet),"decoder input");
        }finally{ffmpeg.av_packet_unref(packet);}
        int result=ffmpeg.avcodec_receive_frame(codec,decoded);
        if(result==-11)return null; // The decoder needs another access unit.
        Avc444.Check(result,"decoder output");
        try{
            bool matchingChroma=chroma444?decoded->format==(int)AVPixelFormat.AV_PIX_FMT_YUV444P:
                (AVPixelFormat)decoded->format is AVPixelFormat.AV_PIX_FMT_YUV420P or AVPixelFormat.AV_PIX_FMT_YUVJ420P;
            var coded=new Size(decoded->width,decoded->height);
            var padded=new Size(MfVideo.Align(size.Width),MfVideo.Align(size.Height));
            if(!matchingChroma||(coded!=size&&(chroma444||coded!=padded)))
                throw new InvalidDataException("The peer did not send H.264 in the negotiated format.");
            if(rgb->width!=coded.Width||rgb->height!=coded.Height){
                ffmpeg.av_frame_unref(rgb);
                Avc444.Allocate(rgb,coded,AVPixelFormat.AV_PIX_FMT_BGRA);
            }
            Avc444.Check(ffmpeg.av_frame_make_writable(rgb),"RGB output");
            Avc444.Check(ffmpeg.sws_scale_frame(conversion,rgb,decoded),"4:4:4 to RGB conversion");
            return CopyLastBitmap();
        }finally{ffmpeg.av_frame_unref(decoded);}
    }

    internal Bitmap CopyLastBitmap()
    {
        if(rgb==null||rgb->data[0]==null||!VideoWire.ValidSize(size))throw new InvalidDataException("No decoded tile baseline.");
        var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
        try{
            var bits=bitmap.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
            try{
                int rowBytes=size.Width*4;
                // A contiguous bitmap needs just one bulk copy; keep the stride-safe
                // row path for padded or unusual surfaces.
                if(rgb->linesize[0]==rowBytes&&bits.Stride==rowBytes)
                    new ReadOnlySpan<byte>(rgb->data[0],rowBytes*size.Height)
                        .CopyTo(new Span<byte>((byte*)bits.Scan0,rowBytes*size.Height));
                else for(int y=0;y<size.Height;y++)
                    new ReadOnlySpan<byte>(rgb->data[0]+y*rgb->linesize[0],rowBytes)
                        .CopyTo(new Span<byte>((byte*)bits.Scan0+y*bits.Stride,rowBytes));
            }finally{bitmap.UnlockBits(bits);}
            return bitmap;
        }catch{bitmap.Dispose();throw;}
    }

    public void Dispose()
    {
        var c=codec;codec=null;if(c!=null)ffmpeg.avcodec_free_context(&c);
        var a=decoded;decoded=null;if(a!=null)ffmpeg.av_frame_free(&a);
        var b=rgb;rgb=null;if(b!=null)ffmpeg.av_frame_free(&b);
        var p=packet;packet=null;if(p!=null)ffmpeg.av_packet_free(&p);
        if(conversion!=null){ffmpeg.sws_freeContext(conversion);conversion=null;}
        generation=0;
    }
}
