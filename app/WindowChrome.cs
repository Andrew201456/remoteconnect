using System.Runtime.InteropServices;

internal static class WindowChrome
{
    const int ImmersiveDarkMode=20,CornerPreference=33,CaptionColor=35,TextColor=36;
    const int Round=2;
    static readonly Guid AppModelKey=new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    static readonly Guid PropertyStoreId=typeof(IPropertyStore).GUID;
    static readonly PropertyKey AppId=new(AppModelKey,5),PreventPinning=new(AppModelKey,9);

    internal static void Apply(Form form)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)||SystemInformation.HighContrast||
            !form.IsHandleCreated||form.FormBorderStyle==FormBorderStyle.None)return;
        Set(form.Handle,ImmersiveDarkMode,1);
        Set(form.Handle,CaptionColor,ColorTranslator.ToWin32(Theme.Night));
        Set(form.Handle,TextColor,ColorTranslator.ToWin32(Theme.Text));
        Set(form.Handle,CornerPreference,Round);
    }

    // Native dark scrollbar theme where Windows supports it; no change to scrolling behavior.
    internal static void ApplyDarkControl(Control control){
        if(!SystemInformation.HighContrast&&OperatingSystem.IsWindowsVersionAtLeast(10,0,17763)&&control.IsHandleCreated)
            _=SetWindowTheme(control.Handle,"DarkMode_Explorer",null);
    }
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]
    static extern int SetWindowTheme(nint hwnd,string? subAppName,string? subIdList);

    static void Set(nint window,int attribute,int value)=>_ = DwmSetWindowAttribute(window,attribute,ref value,sizeof(int));

    internal static bool SetTaskbarIdentity(nint window,string? identity)
    {
        if(SHGetPropertyStoreForWindow(window,in PropertyStoreId,out var store)<0||store==null)return false;
        try{
            if(identity==null){
                // Clear window-owned shell properties before the HWND is destroyed.
                _=store.SetValue(in AppId,default);
                _=store.SetValue(in PreventPinning,default);
                return true;
            }
            nint name=Marshal.StringToCoTaskMemUni(identity);
            try{
                // Prevent a temporary session window from becoming a pinned launcher.
                _=store.SetValue(in PreventPinning,new PropertyValue(11,-1)); // VT_BOOL, VARIANT_TRUE
                int result=store.SetValue(in AppId,new PropertyValue(31,name)); // VT_LPWSTR
                if(result<0)_=store.SetValue(in PreventPinning,default);
                return result>=0;
            }finally{Marshal.FreeCoTaskMem(name);}
        }finally{Marshal.ReleaseComObject(store);}
    }

    [StructLayout(LayoutKind.Sequential)]
    readonly struct PropertyKey(Guid format,uint id)
    {
        public readonly Guid Format=format;
        public readonly uint Id=id;
    }

    [StructLayout(LayoutKind.Sequential)]
    readonly struct PropertyValue(ushort type,nint value)
    {
        public readonly ushort Type=type,Reserved1=0,Reserved2=0,Reserved3=0;
        public readonly nint Value=value,Padding=0;
    }

    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index,out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key,out PropertyValue value);
        [PreserveSig] int SetValue(in PropertyKey key,in PropertyValue value);
    }

    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHGetPropertyStoreForWindow(nint window,in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window,int attribute,ref int value,int size);
}
