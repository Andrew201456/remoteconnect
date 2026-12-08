using System.ComponentModel;
using System.Runtime.InteropServices;

internal sealed class WindowsKeyCapture:IDisposable
{
    readonly Func<bool> active;
    readonly Action<int,bool> forward;
    readonly HookProc callback;
    readonly HashSet<int> captured=[];
    nint handle;
    internal WindowsKeyCapture(Func<bool> active,Action<int,bool> forward)
    {
        this.active=active;this.forward=forward;
        callback=OnKeyboard;
        handle=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);
        if(handle==0)throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    internal static bool IsWindowsKey(int key)=>key is 91 or 92;
    internal static bool IsForeground(nint window)=>GetForegroundWindow()==window;
    nint OnKeyboard(int code,nint message,nint data)
    {
        if(code>=0){
            int key=Marshal.ReadInt32(data),flags=Marshal.ReadInt32(data,8);
            int kind=(int)message;
            bool up=kind is 0x101 or 0x105,down=kind is 0x100 or 0x104;
            if(IsWindowsKey(key)&&(flags&0x10)==0&&(up||down)){
                try{
                    if(up&&captured.Remove(key)){
                        if(active())forward(key,true);
                        return 1;
                    }
                    if(down&&active()){
                        if(captured.Add(key))forward(key,false);
                        return 1;
                    }
                }catch(Exception ex){StreamTrace.Write("Windows key routing: "+ex.Message);}
            }
        }
        return CallNextHookEx(handle,code,message,data);
    }
    public void Dispose(){if(handle!=0){UnhookWindowsHookEx(handle);handle=0;}captured.Clear();}
    delegate nint HookProc(int code,nint wParam,nint lParam);
    [DllImport("user32.dll",EntryPoint="SetWindowsHookExW",SetLastError=true)]static extern nint SetWindowsHookEx(int type,HookProc callback,nint module,uint thread);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]static extern nint CallNextHookEx(nint hook,int code,nint wParam,nint lParam);
    [DllImport("kernel32.dll",EntryPoint="GetModuleHandleW")]static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll")]static extern nint GetForegroundWindow();
}
