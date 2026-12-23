using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;

// The executable, installer and native chrome already share this embedded ICO.
// WPF consumes that exact mark too, instead of maintaining another flame path.
// [release-v1.1.4] [supersede-build] Keep the release build marker on the final UI commit.
internal static class AppBrand
{
    internal const string IconResource="FlameSupport.Icon";
    static readonly Lazy<M.Imaging.BitmapSource> logo=new(()=>{
        var image=W.Interop.Imaging.CreateBitmapSourceFromHIcon(FlameMark.AppIcon.Handle,W.Int32Rect.Empty,M.Imaging.BitmapSizeOptions.FromEmptyOptions());
        image.Freeze();return image;
    });
    internal static M.Imaging.BitmapSource Logo=>logo.Value;
    internal static C.Border CreateLogo(double size)=>CreateGradientLogo(size);
    internal static C.Border CreateGradientLogo(double size)
    {
        // Draw the flame as a vector instead of using the ICO as an opacity mask.
        // Some Windows icon decoders flatten the ICO's purple tile into the mask.
        var gradient=new M.LinearGradientBrush();
        gradient.StartPoint=new W.Point(.2,0);gradient.EndPoint=new W.Point(.85,1);
        gradient.GradientStops.Add(new M.GradientStop(M.Color.FromRgb(213,190,255),0));
        gradient.GradientStops.Add(new M.GradientStop(M.Color.FromRgb(158,111,246),.48));
        gradient.GradientStops.Add(new M.GradientStop(M.Color.FromRgb(105,61,202),1));
        var flame=M.Geometry.Parse("M50,3 C45,18 31,25 34,42 C26,36 23,29 25,20 C11,34 8,47 14,62 C20,79 35,91 52,91 C72,91 87,77 89,58 C91,42 80,25 68,16 C70,30 63,38 58,44 C59,28 55,14 50,3 Z M52,53 C46,60 40,66 42,74 C44,83 57,86 64,77 C70,68 62,58 52,53 Z");
        var mark=new System.Windows.Shapes.Path{
            Data=flame,Fill=gradient,Stretch=M.Stretch.Uniform,
            Width=size,Height=size,SnapsToDevicePixels=true,
            HorizontalAlignment=W.HorizontalAlignment.Center,
            VerticalAlignment=W.VerticalAlignment.Center
        };
        return new C.Border{Width=size,Height=size,Background=M.Brushes.Transparent,
            Child=mark,SnapsToDevicePixels=true,IsHitTestVisible=false};
    }
}
