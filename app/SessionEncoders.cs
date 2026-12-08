internal sealed class SessionEncoders(bool windows,bool ffmpeg,bool chroma444,int hardware)
{
    internal (H264Backend Backend,bool Chroma444) Select(LiveStreamOptions options)=>
        options.SelectEncoder(windows,ffmpeg,chroma444,hardware);

    // Keep an encoder disabled for this session after it fails at the retry frame rate.
    internal bool TryReject(H264Backend backend)
    {
        bool remainingWindows=windows&&backend!=H264Backend.Windows;
        bool remainingFfmpeg=ffmpeg&&backend!=H264Backend.X264;
        int remainingHardware=hardware&~(1<<(int)backend);
        if(!remainingWindows&&!remainingFfmpeg&&remainingHardware==0)return false;

        windows=remainingWindows;
        ffmpeg=remainingFfmpeg;
        hardware=remainingHardware;
        return true;
    }
}
