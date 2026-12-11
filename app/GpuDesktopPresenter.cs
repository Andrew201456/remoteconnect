using System.Drawing.Imaging;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.DCommon;
using Vortice.Mathematics;
using Color=System.Drawing.Color;
using Bitmap=System.Drawing.Bitmap;
using Rectangle=System.Drawing.Rectangle;
using Point=System.Drawing.Point;

// UI-thread-owned hardware render target. Upload each new decoded bitmap once;
// resize and redraw on the GPU. The CPU decoder/upload remains a separate stage.
internal sealed class GpuDesktopPresenter : IDisposable
{
    ID2D1Factory? factory;
    ID2D1HwndRenderTarget? target;
    ID2D1Bitmap? texture;
    Bitmap? uploaded;
    nint window;
    System.Drawing.Size clientSize,imageSize;
    long retryAt;
    internal bool TryDraw(nint hwnd,System.Drawing.Size client,Bitmap image,Rectangle rect,Color background)
    {
        if(Environment.TickCount64<retryAt||image.PixelFormat!=System.Drawing.Imaging.PixelFormat.Format32bppRgb||
           client.Width<=0||client.Height<=0||rect.IsEmpty)return false;
        try{
            if(target==null||window!=hwnd||clientSize!=client){
                ReleaseTarget();
                factory??=D2D1.D2D1CreateFactory<ID2D1Factory>();
                var format=new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,Vortice.DCommon.AlphaMode.Ignore);
                target=factory.CreateHwndRenderTarget(
                    new RenderTargetProperties(RenderTargetType.Hardware,format,96,96,RenderTargetUsage.None,Vortice.Direct2D1.FeatureLevel.Default),
                    new HwndRenderTargetProperties{Hwnd=hwnd,PixelSize=new SizeI(client.Width,client.Height),PresentOptions=PresentOptions.Immediately});
                window=hwnd;clientSize=client;
            }
            if(texture==null||imageSize!=image.Size){
                texture?.Dispose();texture=null;uploaded=null;
                texture=target.CreateBitmap(new SizeI(image.Width,image.Height),new BitmapProperties(
                    new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,Vortice.DCommon.AlphaMode.Ignore)));
                imageSize=image.Size;
            }
            if(!ReferenceEquals(uploaded,image)){
                var bits=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                try{
                    if(bits.Stride<image.Width*4)return false;
                    texture.CopyFromMemory(bits.Scan0,(uint)bits.Stride).CheckError();
                }finally{image.UnlockBits(bits);}
                uploaded=image;
            }
            target.BeginDraw();
            // An opaque RGB frame that covers the viewport already replaces
            // every pixel. Skip the redundant full-surface GPU clear.
            if(NeedsBackgroundClear(client,rect))
                target.Clear(new Color4(background.R/255f,background.G/255f,background.B/255f,1f));
            target.DrawBitmap(texture,new Rect(rect.X,rect.Y,rect.Width,rect.Height),1f,BitmapInterpolationMode.Linear,
                new Rect(0,0,image.Width,image.Height));
            target.EndDraw().CheckError();
            return true;
        }catch(Exception ex){
            StreamTrace.Write("Direct2D hardware presentation fallback: "+ex.GetType().Name);
            Reset();retryAt=Environment.TickCount64+10000;return false;
        }
    }
    internal static bool NeedsBackgroundClear(System.Drawing.Size client,Rectangle rect)=>
        rect.Left>0||rect.Top>0||rect.Right<client.Width||rect.Bottom<client.Height;
    void ReleaseTarget(){
        uploaded=null;texture?.Dispose();texture=null;
        target?.Dispose();target=null;
        window=0;clientSize=imageSize=System.Drawing.Size.Empty;
    }
    internal void Reset(){
        ReleaseTarget();factory?.Dispose();factory=null;
    }
    public void Dispose()=>Reset();
}
