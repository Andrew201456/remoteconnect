using System.Runtime.InteropServices;

// Only layout identifiers are exchanged; no typed characters or language-pack installation.
internal sealed record KeyboardLayoutSnapshot(uint Layout,int Epoch);

internal static class KeyboardLayouts
{
    internal static bool Valid(uint id)=>(id&0xffff)!=0;
    internal static uint Id(nint handle)=>unchecked((uint)handle.ToInt64());

    internal static uint Pick(uint requested,IEnumerable<uint> installed){
        if(!Valid(requested))return 0;
        var choices=installed.Where(Valid).Distinct().ToArray();
        if(choices.Contains(requested))return requested;
        var matches=choices.Where(id=>(id&0xffff)==(requested&0xffff)).Take(2).ToArray();
        return matches.Length==1?matches[0]:0;
    }

    internal static uint ReadForeground(){
        var window=GetForegroundWindow();
        if(window==0)return 0;
        uint thread=GetWindowThreadProcessId(window,out _);
        return thread==0?0:Id(GetKeyboardLayout(thread));
    }

    internal static bool TrySetLocal(uint requested){
        var installed=InputLanguage.InstalledInputLanguages.Cast<InputLanguage>().ToArray();
        uint selected=Pick(requested,installed.Select(lang=>Id(lang.Handle)));
        if(selected==0)return false;
        if(Id(InputLanguage.CurrentInputLanguage.Handle)==selected)return true;
        try{
            InputLanguage.CurrentInputLanguage=installed.First(lang=>Id(lang.Handle)==selected);
            return Id(InputLanguage.CurrentInputLanguage.Handle)==selected;
        }catch(ArgumentException){return false;}
        catch(System.ComponentModel.Win32Exception){return false;}
    }

    internal static bool RequestForeground(uint requested){
        if(!Valid(requested)||DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive)return false;
        var window=GetForegroundWindow();
        if(window==0)return false;
        uint thread=GetWindowThreadProcessId(window,out _);
        if(thread==0)return false;
        var installed=InputLanguage.InstalledInputLanguages.Cast<InputLanguage>().ToArray();
        uint selected=Pick(requested,installed.Select(lang=>Id(lang.Handle)));
        if(selected==0)return false;
        if(Id(GetKeyboardLayout(thread))==selected)return true;
        var layout=installed.First(lang=>Id(lang.Handle)==selected);
        if(GetForegroundWindow()!=window||DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive)return false;
        // A normal Windows language-change request; the foreground application
        // and OS may reject it. No focus stealing or privilege elevation.
        return PostMessage(window,0x0050,0,layout.Handle);
    }

    [DllImport("user32.dll")]static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint window,out uint process);
    [DllImport("user32.dll")]static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll",EntryPoint="PostMessageW")]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool PostMessage(nint window,uint message,nint wParam,nint lParam);
}

internal sealed partial class RemoteForm
{
    uint lastLocalKeyboardLayout,lastRemoteKeyboardLayout,pendingKeyboardLayout;
    long pendingKeyboardLayoutUntil;
    int keyboardLayoutEpoch;

    void ResetKeyboardLayoutSync(){
        lastLocalKeyboardLayout=lastRemoteKeyboardLayout=pendingKeyboardLayout=0;
        pendingKeyboardLayoutUntil=0;keyboardLayoutEpoch=0;
    }

    void SynchronizeKeyboardLayout(){
        if(session is not {KeyboardLayoutSync:true} active||!CanControl||!screen.Focused||
            !TryDesktopInputEpoch(out int epoch)||
            latestDesktop?.KeyboardLayoutState is not { } remote||remote.Epoch!=epoch||
            DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive)return;
        if(keyboardLayoutEpoch!=epoch){
            ResetKeyboardLayoutSync();keyboardLayoutEpoch=epoch;
        }
        uint local=KeyboardLayouts.Id(InputLanguage.CurrentInputLanguage.Handle);
        long now=Environment.TickCount64;
        if(lastLocalKeyboardLayout!=0&&local!=lastLocalKeyboardLayout){
            // A local layout change takes priority over an older remote snapshot.
            lastLocalKeyboardLayout=local;
            pendingKeyboardLayout=local;pendingKeyboardLayoutUntil=now+1200;
            if(KeyboardLayouts.Valid(local)&&local!=remote.Layout){
                var previous=keyboardSend;
                keyboardSend=SendLayoutAsync(previous,active,epoch,local);
            }
            return;
        }
        if(pendingKeyboardLayout!=0){
            if(remote.Layout!=pendingKeyboardLayout&&now<pendingKeyboardLayoutUntil)return;
            pendingKeyboardLayout=0;
            // Reconcile even when the host rejected the request and its
            // reported layout never changed from the earlier snapshot.
            lastRemoteKeyboardLayout=0;
        }
        if(remote.Layout!=lastRemoteKeyboardLayout){
            KeyboardLayouts.TrySetLocal(remote.Layout);
            lastRemoteKeyboardLayout=remote.Layout;
        }else if(lastLocalKeyboardLayout==0){
            KeyboardLayouts.TrySetLocal(remote.Layout);
        }
        lastLocalKeyboardLayout=KeyboardLayouts.Id(InputLanguage.CurrentInputLanguage.Handle);
    }

    async Task SendLayoutAsync(Task previous,Session active,int epoch,uint layout){
        try{
            await previous;
            if(session==active&&TryDesktopInputEpoch(out int current)&&current==epoch)
                await SafeSend(new Packet("keyboardLayoutRequest",KeyboardLayout:layout,DesktopEpoch:epoch));
        }catch(OperationCanceledException){}
        catch(Exception ex){if(session==active)EndAfterSendFailure(active,ex);}
    }
}
