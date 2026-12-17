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

    internal static unsafe bool Send(Point point,Rectangle desktop,uint action=0,int data=0)
    {
        if(!desktop.Contains(point))return false;
        // Submit motion once. A synchronous physical warp + readback for every
        // move could discard the event before Windows even got a mouse message.
        // On button/wheel packets still require a verified destination; a
        // clipped cursor must never turn a remote click into a click elsewhere.
        if(action!=0&&(!TryGetPosition(out var actual)||actual!=point)){
            if(!SetPhysicalCursorPos(point.X,point.Y)){
                TraceFailure($"native pointer positioning rejected win32={Marshal.GetLastWin32Error()}");
                return false;
            }
            if(!TryGetPosition(out actual)||!Near(actual,point)){
                TraceFailure("native pointer positioning not confirmed; action withheld");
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
        if(submitted==count)return true;
        int error=Marshal.GetLastWin32Error();
        TraceFailure($"native mouse action rejected: flags=0x{action:X} submitted={submitted}/{count} win32={error}");
        return false;
    }

    internal static bool Near(Point actual,Point target)=>
        Math.Abs((long)actual.X-target.X)<=2&&Math.Abs((long)actual.Y-target.Y)<=2;

    internal static bool TryGetPosition(out Point position)=>GetPhysicalCursorPos(out position);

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
    static extern bool SetPhysicalCursorPos(int x,int y);

    [DllImport("user32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetPhysicalCursorPos(out Point point);

    [DllImport("user32.dll",SetLastError=true)]
    static extern unsafe uint SendInput(uint count,Input* inputs,int size);
}
