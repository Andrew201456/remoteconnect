using System.Runtime.InteropServices;

internal static class WindowChrome
{
    const int ImmersiveDarkMode=20,CornerPreference=33,CaptionColor=35,TextColor=36;
    const int Round=2;

    internal static void Apply(Form form)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)||SystemInformation.HighContrast||
            !form.IsHandleCreated||form.FormBorderStyle==FormBorderStyle.None)return;
        Set(form.Handle,ImmersiveDarkMode,1);
        Set(form.Handle,CaptionColor,ColorTranslator.ToWin32(Theme.Night));
        Set(form.Handle,TextColor,ColorTranslator.ToWin32(Theme.Text));
        Set(form.Handle,CornerPreference,Round);
    }

    static void Set(nint window,int attribute,int value)=>_ = DwmSetWindowAttribute(window,attribute,ref value,sizeof(int));

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window,int attribute,ref int value,int size);
}
