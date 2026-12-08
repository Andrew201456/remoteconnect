using Vortice.DXGI;

internal enum H264Backend { Auto, Windows, X264, Nvenc, QuickSync, Amf }

internal static class H264Backends
{
    internal static readonly H264Backend[] Hardware=[H264Backend.Nvenc,H264Backend.QuickSync,H264Backend.Amf];
    internal const int HardwareMask=(1<<(int)H264Backend.Nvenc)|(1<<(int)H264Backend.QuickSync)|(1<<(int)H264Backend.Amf);

    internal static bool IsHardware(H264Backend backend)=>backend is H264Backend.Nvenc or H264Backend.QuickSync or H264Backend.Amf;
    internal static bool Has(int mask,H264Backend backend)=>IsHardware(backend)&&(mask&(1<<(int)backend))!=0;

    internal static string Name(H264Backend backend)=>backend switch {
        H264Backend.Nvenc=>"NVIDIA NVENC",
        H264Backend.QuickSync=>"Intel Quick Sync",
        H264Backend.Amf=>"AMD AMF",
        H264Backend.X264=>"FFmpeg / x264",
        H264Backend.Windows=>"Windows Media Foundation",
        _=>"Αυτόματα"
    };
    internal static string LibraryName(H264Backend backend)=>backend switch {
        H264Backend.Nvenc=>"h264_nvenc",
        H264Backend.QuickSync=>"h264_qsv",
        H264Backend.Amf=>"h264_amf",
        _=>"libx264"
    };

    internal static int PresentAdapters()
    {
        int mask=0;
        try{
            using var factory=DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for(uint index=0;factory.EnumAdapters1(index,out var adapter).Success;index++){
                using(adapter){
                    mask|=adapter.Description1.VendorId switch {
                        0x10de=>1<<(int)H264Backend.Nvenc,
                        0x8086=>1<<(int)H264Backend.QuickSync,
                        0x1002=>1<<(int)H264Backend.Amf,
                        _=>0
                    };
                }
            }
        }catch(Exception ex){StreamTrace.Write("H264 hardware adapter scan: "+ex.GetType().Name);}
        return mask;
    }
}
