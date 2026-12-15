using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;

// The executable, installer and native chrome already share this embedded ICO.
// WPF consumes that exact mark too, instead of maintaining another flame path.
internal static class AppBrand
{
    internal const string IconResource="FlameSupport.Icon";
    static readonly Lazy<M.Imaging.BitmapSource> logo=new(()=>{
        var image=W.Interop.Imaging.CreateBitmapSourceFromHIcon(FlameMark.AppIcon.Handle,W.Int32Rect.Empty,M.Imaging.BitmapSizeOptions.FromEmptyOptions());
        image.Freeze();return image;
    });
    internal static M.Imaging.BitmapSource Logo=>logo.Value;
    internal static C.Image CreateLogo(double size)=>new(){Source=Logo,Width=size,Height=size,
        Stretch=M.Stretch.Uniform,SnapsToDevicePixels=true,IsHitTestVisible=false};
}
