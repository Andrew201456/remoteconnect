internal sealed record LiveStreamOptions(int Encoder=0,int Chroma=0,int Height=0,int Fps=0,int BitrateKbps=0,bool Adaptive=true,bool Audio=false)
{
    internal LiveStreamOptions Normalize()=>this with {
        Encoder=Encoder is >=0 and <=(int)H264Backend.Amf?Encoder:0,
        Chroma=Chroma is 420 or 444?Chroma:0,
        Height=Height is 540 or 720 or 900 or 1080?Height:0,
        Fps=Fps is 15 or 24 or 30 or 45 or 60?Fps:0,
        BitrateKbps=BitrateKbps==0?0:Math.Clamp(BitrateKbps,400,8_000)
    };

    internal (H264Backend Backend,bool Chroma444) SelectEncoder(bool windows,bool ffmpeg,bool can444,int hardware=0)
    {
        var requested=(H264Backend)Encoder;
        if(H264Backends.Has(hardware,requested))return (requested,false);
        if(requested==H264Backend.Windows&&windows)return (H264Backend.Windows,false);
        if(ffmpeg&&can444&&Chroma==444&&requested!=H264Backend.Windows)return (H264Backend.X264,true);
        if(requested==H264Backend.X264&&ffmpeg)return (H264Backend.X264,false);
        foreach(var backend in H264Backends.Hardware)
            if(H264Backends.Has(hardware,backend))return (backend,false);
        return (windows||!ffmpeg?H264Backend.Windows:H264Backend.X264,false);
    }

    internal VideoSpec SelectVideo(int mode,int adaptive,long delay,Size source,bool ffmpeg,bool limitedTo30)
    {
        var spec=VideoSpec.Select(mode,Adaptive?adaptive:1,Adaptive?delay:0,source);
        var canvas=Height==0?new Size(spec.Width,spec.Height):VirtualDesktop.ForHeight(Height,source);
        int fps=Fps==0?(ffmpeg?30:spec.Fps):Fps;
        int target=BitrateKbps==0?spec.Bitrate:VideoSpec.LimitBitrate(BitrateKbps*1000,Adaptive?delay:0);
        return spec with {Width=canvas.Width,Height=canvas.Height,Fps=limitedTo30?Math.Min(fps,30):fps,Bitrate=target};
    }
}

internal sealed record LiveVideoConfig(int Generation,bool Ffmpeg,bool Chroma444,H264Backend Encoder=H264Backend.Auto);

internal sealed record LiveHostStats(string Capture,int Width,int Height,int TargetFps,int TargetKbps,
    int ActualKbps,long AckMs,int Pending,double CaptureMs,double ConvertMs,double EncodeMs,double QueueMs,
    double SendMs,bool Audio,bool Restored);

internal sealed record LiveViewerStats(double ReceiveMs,double DecodeMs,int Dropped);
