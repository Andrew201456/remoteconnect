using System.Runtime.InteropServices;

// Used by the approved input session to submit ordinary Windows mouse input.
internal static class RemotePointer
{
    const uint Move=0x0001,Absolute=0x8000,VirtualDesk=0x4000;
    static long lastActionFailure;

    internal static Point ToAbsolute(Point point,Rectangle desktop)
    {
        if(desktop.Width<=0||desktop.Height<=0)throw new ArgumentOutOfRangeException(nameof(desktop));
        return new Point(Scale(point.X,desktop.Left,desktop.Width),Scale(point.Y,desktop.Top,desktop.Height));

        static int Scale(int pixel,int origin,int size)
        {
            long offset=Math.Clamp((long)pixel-origin,0,size-1);
            // Address the center of the pixel's bin, including on monitors left of the primary.
            return (int)((2*offset+1)*65_536/(2L*size));
        }
    }

    internal static bool MoveForHover(Point point,Rectangle desktop)
    {
        if(!desktop.Contains(point))return false;
        // A redraw can produce a viewer MouseMove with no physical movement.
        // Leave a stationary pointer alone so shell hover timers can expire.
        if(TryGetPosition(out var actual)&&actual==point)return true;
        // Deliver one native motion event to the shell, just as for dragging.
        // Repositioning the cursor alone may miss taskbar button tracking.
        return Send(point,desktop);
    }

    internal static bool Send(Point point,Rectangle desktop,uint action=0,int data=0)=>
        SendChecked(point,desktop,action,data,out _);

    internal static unsafe bool SendChecked(Point point,Rectangle desktop,uint action,int data,out int failure)
    {
        failure=2; // The intended pixel could not be verified.
        if(!desktop.Contains(point))return false;
        // Motion is one queued event. For clicks and scrolling use the same
        // screen coordinate space as WinForms and SystemInformation.VirtualScreen.
        // A click can arrive without a prior move (e.g. after coalescing).
        // Validate the target, not a synchronous readback of a moving cursor.
        // SetCursorPos followed by GetCursorPos could race an earlier queued move.
        if(action!=0){
            if(!GetClipCursor(out var clip)){
                failure=5;
                TraceFailure($"cursor limits unavailable win32={Marshal.GetLastWin32Error()}");
                return false;
            }
            failure=DestinationFailure(point,desktop,
                Rectangle.FromLTRB(clip.Left,clip.Top,clip.Right,clip.Bottom),
                MonitorFromPoint(point,0)!=0);
            if(failure!=0){
                TraceFailure($"mouse destination withheld reason={failure}");
                return false;
            }
        }
        Point normalized=ToAbsolute(point,desktop);
        Input* events=stackalloc Input[2];
        events[0]=new Input{Mouse=new MouseInput{X=normalized.X,Y=normalized.Y,Flags=Move|Absolute|VirtualDesk}};
        uint count=1;
        if(action!=0){
            events[1]=new Input{Mouse=new MouseInput{Flags=action,Data=unchecked((uint)data)}};
            count=2;
        }
        // Keep the move and a click/wheel action adjacent in the Windows input queue.
        uint submitted=SendInput(count,events,sizeof(Input));
        if(submitted==count){failure=0;return true;}
        failure=3; // Windows rejected some or all events. Never replay a partial click.
        int error=Marshal.GetLastWin32Error();
        TraceFailure($"native mouse action rejected: flags=0x{action:X} submitted={submitted}/{count} win32={error}");
        return false;
    }

    // Never relax a clip set by another application or target a gap between monitors.
    internal static int DestinationFailure(Point point,Rectangle desktop,Rectangle clip,bool onMonitor)
    {
        if(!desktop.Contains(point))return 2;
        if(!onMonitor)return 7;
        if(!clip.Contains(point))return 6;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left,Top,Right,Bottom; }

    internal static bool Near(Point actual,Point target)=>
        Math.Abs((long)actual.X-target.X)<=2&&Math.Abs((long)actual.Y-target.Y)<=2;

    internal static bool TryGetPosition(out Point position)=>GetCursorPos(out position);

    static void TraceFailure(string message){
        // Bounded diagnostics without pointer coordinates, keys or clipboard.
        long now=Environment.TickCount64;
        long previous=Interlocked.Read(ref lastActionFailure);
        if((previous==0||now-previous>=1000)&&Interlocked.CompareExchange(ref lastActionFailure,now,previous)==previous)
            StreamTrace.Write(message);
    }

    internal static bool? ClientAnimationsEnabled()
    {
        const uint getClientAreaAnimation=0x1042;
        return SystemParametersInfo(getClientAreaAnimation,0,out int enabled,0)?enabled!=0:null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput
    {
        public int X,Y;
        public uint Data,Flags,Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool SystemParametersInfo(uint action,uint parameter,out int output,uint flags);

    [DllImport("user32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetClipCursor(out NativeRect rect);

    [DllImport("user32.dll",ExactSpelling=true)]
    static extern nint MonitorFromPoint(Point point,uint flags);

    [DllImport("user32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll",SetLastError=true)]
    static extern unsafe uint SendInput(uint count,Input* inputs,int size);
}
