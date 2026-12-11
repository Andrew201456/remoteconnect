internal sealed record LiveStreamOptions(int Encoder=0,int Chroma=0,int Height=0,int Fps=0,int BitrateKbps=0,bool Adaptive=true,bool Audio=false,int Profile=-1)
{
    // The existing 1080p wire limit is shared by every profile; trade compression and cadence instead of resolution.
    internal static LiveStreamOptions ForAutomatic(bool audio=false)=>new(Height:1080,Audio:audio);
    internal bool IsAutomatic=>Adaptive&&Profile==-1&&Encoder==0&&Chroma==0&&Height==1080&&Fps==0&&BitrateKbps==0;
    internal static LiveStreamOptions ForProfile(int mode,bool audio=false)=>mode switch {
        1=>new(Chroma:420,Height:1080,Fps:60,BitrateKbps:5200,Adaptive:false,Audio:audio,Profile:1),
        3=>new(Chroma:420,Height:1080,Fps:45,BitrateKbps:8000,Adaptive:false,Audio:audio,Profile:3),
        _=>new(Chroma:420,Height:1080,Fps:60,BitrateKbps:6500,Adaptive:false,Audio:audio,Profile:0)
    };
    internal LiveStreamOptions Normalize()=>this with {
        Encoder=Encoder is >=0 and <=(int)H264Backend.Amf?Encoder:0,
        Chroma=Chroma is 420 or 444?Chroma:0,
        Height=Height is 540 or 720 or 900 or 1080?Height:0,
        Fps=Fps is 15 or 24 or 30 or 45 or 60?Fps:0,
        BitrateKbps=BitrateKbps==0?0:Math.Clamp(BitrateKbps,400,8_000),
        Profile=Profile is 0 or 1 or 3?Profile:-1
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
        if(IsAutomatic)mode=0;
        else if(Profile is 0 or 1 or 3)mode=Profile;
        var spec=VideoSpec.Select(mode,Adaptive?adaptive:1,Adaptive?delay:0,source);
        var canvas=Height==0?new Size(spec.Width,spec.Height):VirtualDesktop.ForHeight(Height,source);
        int fps=Fps==0?(ffmpeg?30:spec.Fps):Fps;
        // Match the successful automatic software-encoder cadence rather than
        // forcing 60 fps through x264 and starving the capture/render pipeline.
        if(ffmpeg&&Profile is 0 or 1)fps=Math.Min(fps,30);
        int target=BitrateKbps==0?spec.Bitrate:VideoSpec.LimitBitrate(BitrateKbps*1000,Adaptive?delay:0);
        return spec with {Width=canvas.Width,Height=canvas.Height,Fps=limitedTo30?Math.Min(fps,30):fps,Bitrate=target,
            Tuning=IsAutomatic||Profile is 0 or 1?EncoderTuning.Balanced:spec.Tuning};
    }
}

internal sealed record LiveVideoConfig(int Generation,bool Ffmpeg,bool Chroma444,H264Backend Encoder=H264Backend.Auto);

internal sealed record LiveHostStats(string Capture,int Width,int Height,int TargetFps,int TargetKbps,
    int ActualKbps,long AckMs,int Pending,double CaptureMs,double ConvertMs,double EncodeMs,double QueueMs,
    double SendMs,bool Audio,bool Restored,long BaseAckMs=0,long ExcessAckMs=0,double SetupMaxMs=0,double CaptureMaxMs=0,double EncodeMaxMs=0,double SendMaxMs=0,double SentFps=-1,double SendGapMaxMs=0,int IdlePolls=0,int EmptyEncodes=0,double FlowWaitMs=0,double CpuPercent=-1,long WorkingSetMiB=0,int Gen2Collections=0,int GdiProbes=0,int TileFrames=0,int UploadBudgetKbps=0,double? GpuPercent=null,string? StreamingEngine=null);

internal sealed record LiveViewerStats(double ReceiveMs,double DecodeMs,int Dropped,double ArrivalMeanMs=0,double ArrivalMaxMs=0,double DecodeMaxMs=0,double ReceivedFps=-1,double DecodedFps=-1,double CpuPercent=-1,long WorkingSetMiB=0,int Gen2Collections=0);
