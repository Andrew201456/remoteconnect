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
        Set(form.Handle,ImmersiveDarkMode,Appearance.Light?0:1);
        Set(form.Handle,CaptionColor,ColorTranslator.ToWin32(Appearance.Canvas));
        Set(form.Handle,TextColor,ColorTranslator.ToWin32(Appearance.Ink));
        Set(form.Handle,CornerPreference,Round);
    }

    // Keep WS_THICKFRAME / system commands, but let the WPF home draw the
    // complete client area. Session and high-contrast windows keep native chrome.
    internal static bool RemoveCaption(Form form,ref Message message){
        if(message.Msg!=0x0083)return false; // WM_NCCALCSIZE
        if(IsZoomed(form.Handle)){
            var area=Screen.FromHandle(form.Handle).WorkingArea;
            Marshal.StructureToPtr(new ClientRect{Left=area.Left,Top=area.Top,Right=area.Right,Bottom=area.Bottom},message.LParam,false);
        }
        message.Result=0;return true;
    }
    internal static void RefreshFrame(Form form){
        if(form.IsHandleCreated)_=SetWindowPos(form.Handle,0,0,0,0,0,0x0037);
    }
    internal static void BeginMoveOrResize(Form form,int hit){
        if(!form.IsHandleCreated)return;
        _=ReleaseCapture();_=SendMessage(form.Handle,0x00A1,hit,0); // WM_NCLBUTTONDOWN
    }
    internal static int ResizeHit(double x,double y,double width,double height,double edge){
        bool left=x<edge,right=x>=width-edge,top=y<edge,bottom=y>=height-edge;
        return top?(left?13:right?14:12):bottom?(left?16:right?17:15):left?10:right?11:0;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ClientRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")]static extern bool ReleaseCapture();
    [DllImport("user32.dll",EntryPoint="SendMessageW")]static extern nint SendMessage(nint window,int message,nint wParam,nint lParam);
    [DllImport("user32.dll")]static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);

    // Native dark scrollbar theme where Windows supports it; no change to scrolling behavior.
    internal static void ApplyDarkControl(Control control){
        if(!SystemInformation.HighContrast&&OperatingSystem.IsWindowsVersionAtLeast(10,0,17763)&&control.IsHandleCreated)
            _=SetWindowTheme(control.Handle,"DarkMode_Explorer",null);
    }
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]
    static extern int SetWindowTheme(nint hwnd,string? subAppName,string? subIdList);

    static void Set(nint window,int attribute,int value)=>_ = DwmSetWindowAttribute(window,attribute,ref value,sizeof(int));

    // SW_SHOWMINNOACTIVE shows a taskbar entry without activating the window.
    internal static void ShowOnTaskbar(nint window)=>_ = ShowWindow(window,7);

    [StructLayout(LayoutKind.Sequential)]
    struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags,Count,Timeout;
    }

    internal static void FlashTaskbar(nint window,bool start)
    {
        const uint tray=0x2,timerNoForeground=0xc;
        var info=new FlashInfo{
            Size=(uint)Marshal.SizeOf<FlashInfo>(),Window=window,
            Flags=start?tray|timerNoForeground:0u,Count=start?uint.MaxValue:0u,Timeout=0
        };
        _=FlashWindowEx(ref info);
    }

    [DllImport("user32.dll",ExactSpelling=true)]
    static extern bool FlashWindowEx(ref FlashInfo info);
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern bool ShowWindow(nint window,int command);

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
