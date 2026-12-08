using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using InterpolationMode=System.Drawing.Drawing2D.InterpolationMode;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

internal sealed class DxgiDesktopCapture : IDisposable
{
    const int WaitTimeout=unchecked((int)0x887A0027);
    ID3D11Device? device;
    ID3D11DeviceContext? context;
    ID3D11Texture2D? staging;
    IDXGIOutputDuplication? duplication;
    Size source;
    Rectangle selected;
    long nextAttempt;
    bool copiedFrame;

    internal bool IsActive=>duplication!=null;

    internal void SelectOutput(Rectangle desktop,long now)
    {
        if(selected!=desktop){
            Dispose();
            selected=desktop;
            nextAttempt=0;
        }
        if(IsActive||now<nextAttempt)return;
        nextAttempt=now+5_000;
        TryInitialize(desktop);
    }

    bool TryInitialize(Rectangle desktop)
    {
        Dispose();
        try{
            using var factory=DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for(uint adapterIndex=0;factory.EnumAdapters1(adapterIndex,out var adapter).Success;adapterIndex++){
                using(adapter){
                    for(uint outputIndex=0;adapter.EnumOutputs(outputIndex,out var output).Success;outputIndex++){
                        using(output){
                            var description=output.Description;
                            var bounds=description.DesktopCoordinates;
                            if(!description.AttachedToDesktop||description.Rotation!=ModeRotation.Identity||
                               Rectangle.FromLTRB(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom)!=desktop)continue;

                            using var output1=output.QueryInterface<IDXGIOutput1>();
                            D3D11.D3D11CreateDevice(adapter,DriverType.Unknown,DeviceCreationFlags.BgraSupport,null,out device).CheckError();
                            context=device!.ImmediateContext;
                            var texture=new Texture2DDescription(Format.B8G8R8A8_UNorm,(uint)desktop.Width,(uint)desktop.Height,
                                mipLevels:1,bindFlags:BindFlags.None,usage:ResourceUsage.Staging,cpuAccessFlags:CpuAccessFlags.Read);
                            staging=device.CreateTexture2D(texture);
                            duplication=output1.DuplicateOutput(device);
                            source=desktop.Size;
                            return true;
                        }
                    }
                }
            }
        }catch(Exception ex){
            StreamTrace.Write("DXGI unavailable: "+ex.GetType().Name+" "+ex.Message);
            Dispose();
        }
        return false;
    }

    internal bool TryCopy(Size canvas,Rectangle target,Span<byte> destination,bool fastScale=false)
    {
        if(duplication==null||context==null||staging==null)return false;

        try{
            var result=duplication.AcquireNextFrame(0,out var info,out var resource);
            if(result.Code==WaitTimeout)return false;
            result.CheckError();
            try{
                using(resource){
                    // Cursor position is sent independently. Skip pointer-only updates.
                    if(copiedFrame&&info.LastPresentTime==0)return false;

                    using var texture=resource.QueryInterface<ID3D11Texture2D>();
                    var desc=texture.Description;
                    if(desc.Width!=(uint)source.Width||desc.Height!=(uint)source.Height||desc.Format!=Format.B8G8R8A8_UNorm)
                        throw new IOException("The DXGI desktop mode changed.");

                    context.CopyResource(staging,texture);
                    var mapped=context.Map(staging,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
                    try{
                        CopyPixels(mapped.DataPointer,checked((int)mapped.RowPitch),source,canvas,target,destination,fastScale);
                    }finally{
                        context.Unmap(staging,0);
                    }
                }
            }finally{
                duplication.ReleaseFrame().CheckError();
            }
            if(!copiedFrame)StreamTrace.Write($"DXGI desktop frame captured {source.Width}x{source.Height}");
            copiedFrame=true;
            return true;
        }catch(Exception ex){
            StreamTrace.Write("DXGI capture reset: "+ex.GetType().Name+" "+ex.Message);
            Dispose();
            return false;
        }
    }

    internal static unsafe void CopyPixels(nint input,int pitch,Size source,Size canvas,Rectangle target,Span<byte> destination,bool fastScale=false)
    {
        if(source==target.Size){
            for(int y=0;y<source.Height;y++){
                byte* row=(byte*)input+y*pitch;
                int pixelOffset=(target.Top+y)*canvas.Width+target.Left;
                new ReadOnlySpan<byte>(row,source.Width*4).CopyTo(destination.Slice(pixelOffset*4,source.Width*4));
            }
            return;
        }

        // Wrap the mapped source and existing destination memory without allocating another frame.
        // Prefilter downscaled desktops so thin glyph strokes survive the conversion to 720p.
        fixed(byte* output=destination){
            using var sourceBitmap=new Bitmap(source.Width,source.Height,pitch,PixelFormat.Format32bppRgb,input);
            using var targetBitmap=new Bitmap(canvas.Width,canvas.Height,canvas.Width*4,PixelFormat.Format32bppRgb,(nint)output);
            using var graphics=Graphics.FromImage(targetBitmap);
            using var edges=new ImageAttributes();
            edges.SetWrapMode(WrapMode.TileFlipXY);
            graphics.CompositingMode=CompositingMode.SourceCopy;
            graphics.InterpolationMode=!fastScale&&(source.Width>target.Width||source.Height>target.Height)
                ?InterpolationMode.HighQualityBicubic:InterpolationMode.Bilinear;
            graphics.PixelOffsetMode=PixelOffsetMode.Half;
            graphics.DrawImage(sourceBitmap,target,0,0,source.Width,source.Height,GraphicsUnit.Pixel,edges);
        }
    }

    internal void ResetOutput()
    {
        Dispose();
        selected=Rectangle.Empty;
        nextAttempt=0;
    }

    public void Dispose()
    {
        duplication?.Dispose();duplication=null;
        staging?.Dispose();staging=null;
        context?.Dispose();context=null;
        device?.Dispose();device=null;
        copiedFrame=false;
    }
}
