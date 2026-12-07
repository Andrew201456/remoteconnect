using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

// Desktop Duplication obtains the desktop image from the DWM/GPU instead of
// BitBlt. The encoder still receives a CPU NV12 buffer for now, but capture
// is no longer tied to GDI when the selected monitor has a DXGI output.
// Returning false is deliberate: the caller can retain the known-good GDI
// path for locked desktops, RDP/virtual outputs and unsupported adapters.
internal sealed class DxgiDesktopCapture : IDisposable
{
    IDXGIAdapter1? adapter;
    IDXGIOutput1? output;
    ID3D11Device? device;
    ID3D11Texture2D? staging;
    IDXGIOutputDuplication? duplication;
    Size source;
    Rectangle bounds;

    internal bool IsActive => duplication != null;

    internal bool TryInitialize(Rectangle desktop)
    {
        Dispose();
        try {
            using var factory=DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for(uint adapterIndex=0;;adapterIndex++) {
                if(factory.EnumAdapters1(adapterIndex,out var candidate).Failure)break;
                bool keep=false;
                try {
                    for(uint outputIndex=0;;outputIndex++) {
                        if(candidate.EnumOutputs(outputIndex,out var rawOutput).Failure)break;
                        using(rawOutput) {
                            var candidateOutput=rawOutput.QueryInterface<IDXGIOutput1>();
                            var r=candidateOutput.Description.DesktopCoordinates;
                            var candidateBounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
                            if(candidateBounds!=desktop) { candidateOutput.Dispose(); continue; }
                            D3D11.D3D11CreateDevice(candidate,DriverType.Unknown,DeviceCreationFlags.BgraSupport,null,out var candidateDevice).CheckError();
                            var description=new Texture2DDescription {
                                Width=candidateBounds.Width,Height=candidateBounds.Height,
                                MipLevels=1,ArraySize=1,Format=Format.B8G8R8A8_UNorm,
                                SampleDescription=new SampleDescription(1,0),Usage=ResourceUsage.Staging,
                                BindFlags=BindFlags.None,CpuAccessFlags=CpuAccessFlags.Read,OptionFlags=ResourceOptionFlags.None
                            };
                            var candidateStaging=candidateDevice!.CreateTexture2D(description);
                            var candidateDuplication=candidateOutput.DuplicateOutput(candidateDevice);
                            adapter=candidate;output=candidateOutput;device=candidateDevice;staging=candidateStaging;duplication=candidateDuplication;
                            bounds=candidateBounds;source=candidateBounds.Size;keep=true;
                            StreamTrace.Write($"DXGI desktop duplication enabled {source.Width}x{source.Height}");
                            return true;
                        }
                    }
                } finally { if(!keep)candidate.Dispose(); }
            }
        } catch(Exception ex) {
            StreamTrace.Write("DXGI unavailable: "+ex.GetType().Name+" "+ex.Message);
            Dispose();
        }
        return false;
    }

    // Returns a fresh frame only. AcquireNextFrame does not busy-poll a static
    // desktop, which keeps both the encoder and the relay out of the hot path.
    internal unsafe bool TryCopy(Rectangle desktop,Size target,byte[] destination)
    {
        if(duplication==null||device==null||staging==null||desktop!=bounds||target.Width<1||target.Height<1||destination.Length!=target.Width*target.Height*4)return false;
        bool acquired=false;
        IDXGIResource? resource=null;
        try {
            var result=duplication.TryAcquireNextFrame(0,out _,out resource);
            if(result.Failure)return false;
            acquired=true;
            using var texture=resource.QueryInterface<ID3D11Texture2D>();
            device.ImmediateContext.CopyResource(staging,texture);
            var mapped=device.ImmediateContext.Map(staging,0,MapMode.Read,MapFlags.None);
            try {
                byte* input=(byte*)mapped.DataPointer;
                fixed(byte* outputBytes=destination) {
                    for(int y=0;y<target.Height;y++) {
                        byte* from=input+(y*source.Height/target.Height)*mapped.RowPitch;
                        byte* to=outputBytes+y*target.Width*4;
                        for(int x=0;x<target.Width;x++) {
                            byte* pixel=from+(x*source.Width/target.Width)*4;
                            to[x*4]=pixel[0];to[x*4+1]=pixel[1];to[x*4+2]=pixel[2];to[x*4+3]=pixel[3];
                        }
                    }
                }
            } finally { device.ImmediateContext.Unmap(staging,0); }
            return true;
        } catch(Exception ex) {
            StreamTrace.Write("DXGI capture reset: "+ex.GetType().Name+" "+ex.Message);
            Dispose();
            return false;
        } finally {
            resource?.Dispose();
            if(acquired)try { duplication?.ReleaseFrame(); } catch { }
        }
    }

    public void Dispose()
    {
        duplication?.Dispose();staging?.Dispose();device?.Dispose();output?.Dispose();adapter?.Dispose();
        duplication=null;staging=null;device=null;output=null;adapter=null;source=Size.Empty;bounds=Rectangle.Empty;
    }
}
