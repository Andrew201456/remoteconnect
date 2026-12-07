using System.Runtime.InteropServices;
internal sealed record CursorSnapshot(int Kind,int Epoch);
internal static class RemoteCursor
{
    // Standard shared Windows cursors; no remote handle or executable content crosses the wire.
    static readonly int[] Ids=[32512,32649,32513,32514,32515,32650,32646,32644,32645,32642,32643,32648,32651,32516];
    static readonly IntPtr[] Handles=Ids.Select(id=>LoadCursor(IntPtr.Zero,(IntPtr)id)).ToArray();
    internal static bool Valid(int kind)=>kind>=0&&kind<Ids.Length;
    internal static int ReadKind(){
        var ci=new CursorInfo{Size=Marshal.SizeOf<CursorInfo>()};
        if(!GetCursorInfo(ref ci)||(ci.Flags&1)==0||ci.Handle==IntPtr.Zero)return 0;
        int n=Array.IndexOf(Handles,ci.Handle);return n<0?0:n;
    }
    internal static Cursor Resolve(int kind)=>kind switch {
        1=>Cursors.Hand,2=>Cursors.IBeam,3=>Cursors.WaitCursor,4=>Cursors.Cross,5=>Cursors.AppStarting,
        6=>Cursors.SizeAll,7=>Cursors.SizeWE,8=>Cursors.SizeNS,9=>Cursors.SizeNWSE,10=>Cursors.SizeNESW,
        11=>Cursors.No,12=>Cursors.Help,13=>Cursors.UpArrow,_=>Cursors.Default
    };
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo{public int Size,Flags;public IntPtr Handle;public Point Position;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr LoadCursor(IntPtr instance,IntPtr name);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool GetCursorInfo(ref CursorInfo info);
}
