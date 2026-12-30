using System.Runtime.InteropServices;

internal static class WindowChrome
{
    const int ImmersiveDarkMode=20,CornerPreference=33,BorderColor=34,CaptionColor=35,TextColor=36;
    const int Round=2;
    static readonly Guid AppModelKey=new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    static readonly Guid PropertyStoreId=typeof(IPropertyStore).GUID;
    static readonly PropertyKey AppId=new(AppModelKey,5),PreventPinning=new(AppModelKey,9);

    internal static void Apply(Form form)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)||SystemInformation.HighContrast||
            !form.IsHandleCreated||form.FormBorderStyle==FormBorderStyle.None)return;
        var chrome=Appearance.Light?Color.FromArgb(238,242,247):Color.FromArgb(27,43,59);
        int color=ColorTranslator.ToWin32(chrome);
        Set(form.Handle,ImmersiveDarkMode,Appearance.Light?0:1);
        Set(form.Handle,CaptionColor,color);
        Set(form.Handle,TextColor,ColorTranslator.ToWin32(Appearance.Ink));
        Set(form.Handle,BorderColor,color);
        Set(form.Handle,CornerPreference,Round);
    }

    internal static void ApplyHomeCaption(Form form)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)||SystemInformation.HighContrast||
            !form.IsHandleCreated)return;
        Set(form.Handle,CaptionColor,ColorTranslator.ToWin32(Appearance.Light?Color.White:Color.FromArgb(20,32,45)));
        Set(form.Handle,BorderColor,ColorTranslator.ToWin32(Appearance.Light?Color.FromArgb(212,222,230):Color.FromArgb(86,105,124)));
    }

    // Only the integrated frame requires custom non-client sizing.
    internal static bool HandleHomeFrame(Form form, ref Message message, Func<int,int,bool>? drag){
        const int WM_NCCALCSIZE=0x0083,WM_NCHITTEST=0x0084;
        _=drag;
        if(message.Msg==WM_NCCALCSIZE)return AdjustClient(form,ref message);
        if(message.Msg!=WM_NCHITTEST||form.WindowState==FormWindowState.Maximized)return false;
        int packed=message.LParam.ToInt32();
        int x=(short)(packed&0xFFFF),y=(short)((packed>>16)&0xFFFF);
        var client=form.PointToClient(new Point(x,y));
        int edge=ResizeHit(client.X,client.Y,form.ClientSize.Width,form.ClientSize.Height,6);
        if(edge!=0){message.Result=edge;return true;}
        return false;
    }
    static bool AdjustClient(Form form,ref Message message){
        if(message.WParam==0)return false;
        var rect=Marshal.PtrToStructure<RECT>(message.LParam);
        if(IsZoomed(form.Handle)){
            var area=Screen.FromHandle(form.Handle).WorkingArea;
            rect=new RECT{Left=area.Left,Top=area.Top,Right=area.Right,Bottom=area.Bottom};
        }else{
            int frameX=Frame(form,32),frameY=Frame(form,33);
            rect.Left+=frameX;rect.Right-=frameX;rect.Bottom-=frameY;
        }
        Marshal.StructureToPtr(rect,message.LParam,false);
        message.Result=0;return true;
    }
    static int Frame(Form form,int metric){
        uint dpi=form.IsHandleCreated?GetDpiForWindow(form.Handle):96;if(dpi==0)dpi=96;
        int value=GetSystemMetricsForDpi(metric,dpi)+GetSystemMetricsForDpi(92,dpi);
        return value>0?value:8;
    }
    internal static (int Width,int Height) CaptionMetrics(Form form){
        uint dpi=96;
        if(form.IsHandleCreated){
            dpi=GetDpiForWindow(form.Handle);if(dpi==0)dpi=96;
            if(DwmGetWindowAttribute(form.Handle,5,out RECT bounds,Marshal.SizeOf<RECT>())==0){
                int width=bounds.Right-bounds.Left,height=bounds.Bottom-bounds.Top;
                if(width>=80)return (width,height>=24?height:(int)Math.Round(32d*dpi/96));
            }
        }
        return ((int)Math.Round(138d*dpi/96),(int)Math.Round(32d*dpi/96));
    }
    internal static void UseSystemCaption(Form form,bool enabled){
        if(!form.IsHandleCreated)return;
        var margins=new MARGINS();
        _=enabled;
        _=DwmExtendFrameIntoClientArea(form.Handle,ref margins);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct RECT{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]
    struct MARGINS{public int cxLeftWidth,cxRightWidth,cyTopHeight,cyBottomHeight;}
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")]static extern int GetSystemMetricsForDpi(int index,uint dpi);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(nint window,int attribute,out RECT bounds,int size);
    [DllImport("dwmapi.dll")]static extern int DwmExtendFrameIntoClientArea(nint window,ref MARGINS margins);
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
