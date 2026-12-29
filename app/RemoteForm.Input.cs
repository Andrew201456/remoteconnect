using System.Runtime.InteropServices;

internal sealed partial class RemoteForm
{
    // Keep pointer packets in event order even while transport writes are pending.
    Task pointerSend=Task.CompletedTask;
    long lastHostInputRejected;
    long lastViewerInputEvent,lastViewerInputBlocked,lastViewerInputSent;

    // Rate-limited counters only. Never log keys, pointer positions or clipboard data.
    static void TraceInput(ref long last,string message){
        long now=Environment.TickCount64;
        if(last!=0&&now-last<2000)return;
        last=now;
        StreamTrace.Write(message);
    }

    void TraceViewerInputEvent(){
        if(CanControl)TraceInput(ref lastViewerInputEvent,"viewer local input event");
    }

    void TraceViewerInputBlock(string reason){
        if(CanControl)TraceInput(ref lastViewerInputBlocked,"viewer input blocked: "+reason);
    }

    long lastPointerObservation,lastViewerClickSent;

    // The host receive loop is ordered. Keep native input on that worker:
    // Windows caption tracking can stop a form from pumping InvokeAsync until
    // mouse-up, which would otherwise be stuck behind the very same window.
    void EndHostInput(Session active)
    {
        lock(inputGate){
            if(inputSession!=active)return;
            inputSession=null;
            ReleaseInput();
        }
    }

    long elevatedHelperDeniedUntil;

    async Task<bool> DispatchDesktopInputAsync(Session active,Packet packet,Rectangle display,Func<bool> current)
    {
        if(active.Token.IsCancellationRequested||!current())return false;

        // Stream gate stays open via Read()==Interactive so capture continues.
        // Input routing must use the real desktop: ProbeRaw detects Winlogon/UAC
        // and SendInput from the user session is ACCESS_DENIED there (win32=5).
        // Elevated windows on the Default desktop (Task Manager, installers) still
        // look interactive, but UIPI drops medium-integrity clicks. Those go
        // through the SYSTEM helper as well.
        var availability=DesktopAvailabilityCheck.ProbeRaw();
        bool protectedDesktop=availability!=DesktopAvailability.Interactive;
        bool elevatedTarget=!protectedDesktop&&NeedsElevatedHelper(packet,display);
        if(protectedDesktop||elevatedTarget)
        {
            if(protectedDesktop)active.LastClickFailure=4;
            long now=Environment.TickCount64;
            bool helperReady=SecureDesktopBridge.RecentlyAvailable(now);
            if(!helperReady&&!(elevatedTarget&&now<elevatedHelperDeniedUntil))
                helperReady=(await SecureDesktopBridge.ProbeAsync(active.Token).ConfigureAwait(false)).Available;
            if(helperReady)
            {
                elevatedHelperDeniedUntil=0;
                bool secured=await DispatchSecureDesktopInputAsync(active,packet,display,current).ConfigureAwait(false);
                if(secured)return true;
                if(protectedDesktop)
                {
                    TraceInput(ref lastHostInputRejected,"host input rejected: secure-desktop helper failed");
                    return false;
                }
                TraceInput(ref lastHostInputRejected,"elevated input helper failed; trying local injection");
            }
            else if(protectedDesktop)
            {
                TraceInput(ref lastHostInputRejected,$"host input rejected by interactive desktop probe={availability}");
                return false;
            }
            else elevatedHelperDeniedUntil=now+5000;
        }

        lock(inputGate){
            if(inputSession!=active||!active.Host||!active.Authenticated||
                active.Token.IsCancellationRequested||!current())return false;
            if(DesktopAvailabilityCheck.ProbeRaw()!=DesktopAvailability.Interactive){
                active.LastClickFailure=4;
                TraceInput(ref lastHostInputRejected,"host input rejected after desktop change");
                return false;
            }
            bool observe=packet.Type=="move"&&packet.X is >=0 and <=10000&&packet.Y is >=0 and <=10000&&
                (lastPointerObservation==0||Environment.TickCount64-lastPointerObservation>=2000);
            Point before=observe&&RemotePointer.TryGetPosition(out var position)?position:Point.Empty;
            bool applied=ApplyInput(packet,display);
            if(observe){
                lastPointerObservation=Environment.TickCount64;
                Point target=VirtualDesktop.ToDesktopPoint(new Point(packet.X,packet.Y),display);
                _=ObservePointerAsync(active,before,target,applied);
            }
            return applied;
        }
    }

    bool NeedsElevatedHelper(Packet packet,Rectangle display)
    {
        if(!OperatingSystem.IsWindows()||packet.Type=="release")return false;
        // An elevated foreground window (Task Manager, an installer) keeps the
        // foreground lock. Medium-integrity clicks outside it are discarded, so
        // every pointer and key goes through the SYSTEM helper until focus leaves.
        if(PrivilegeInput.ForegroundNeedsHelper())
            return packet.Type is "move" or "down" or "up" or "wheel" or "keyDown" or "keyUp";
        if(packet.Type is "keyDown" or "keyUp")return false;
        if(packet.Type is not ("move" or "down" or "up" or "wheel"))return false;
        if(packet.X is <0 or >10000||packet.Y is <0 or >10000)return false;
        return PrivilegeInput.PointNeedsHelper(VirtualDesktop.ToDesktopPoint(new Point(packet.X,packet.Y),display));
    }

    async Task ObservePointerAsync(Session active,Point before,Point target,bool submitted)
    {
        try{
            await Task.Delay(35,active.Token).ConfigureAwait(false);
            lock(inputGate){if(inputSession!=active||active.Token.IsCancellationRequested)return;}
            if(DesktopAvailabilityCheck.ProbeRaw()!=DesktopAvailability.Interactive)return;
            if(!RemotePointer.TryGetPosition(out var after)){
                StreamTrace.Write("host pointer observation unavailable");return;
            }
            bool nearTarget=RemotePointer.Near(after,target);
            StreamTrace.Write($"host pointer observation submitted={submitted} changed={after!=before} near_target={nearTarget}");
        }catch(OperationCanceledException){}
    }

    bool TryDesktopInputEpoch(out int epoch)
    {
        epoch=0;
        if(!CanControl)return false;
        if(session?.DesktopStatus!=true)return true;
        if(latestDesktop?.Desktop is not {Available:true} desktop||desktop.Epoch!=presentedDesktopEpoch){
            TraceViewerInputBlock($"desktop state available={latestDesktop?.Desktop.Available} current_epoch={latestDesktop?.Desktop.Epoch} presented_epoch={presentedDesktopEpoch}");
            return false;
        }
        epoch=desktop.Epoch;
        return true;
    }

    void QueueKeyboard(string type,int key,bool flushClipboard)
    {
        TraceViewerInputEvent();
        if(type=="keyDown")SynchronizeKeyboardLayout();
        var active=session;
        if(active==null||!TryDesktopInputEpoch(out int desktopEpoch))return;
        int epoch=requestedMonitorEpoch;
        if(type!="release"&&active.MultiMonitor&&presentedMonitorEpoch!=epoch){
            TraceViewerInputBlock($"monitor current_epoch={epoch} presented_epoch={presentedMonitorEpoch}");
            return;
        }
        var previous=keyboardSend;
        keyboardSend=SendAfterAsync();
        async Task SendAfterAsync(){
            try{
                await previous;
                if(session!=active||!TryDesktopInputEpoch(out int currentEpoch)||currentEpoch!=desktopEpoch)return;
                if(flushClipboard && clipboardBridge is { } bridge)await bridge.FlushAsync(explicitTextPaste:true);
                if(session==active&&TryDesktopInputEpoch(out currentEpoch)&&currentEpoch==desktopEpoch&&
                    (type=="release"||!active.MultiMonitor||epoch==requestedMonitorEpoch))
                    await SafeSend(new Packet(type,Key:key,MonitorEpoch:epoch,DesktopEpoch:desktopEpoch,
                        ClipboardPaste:flushClipboard&&active.ClipboardText));
            }catch(OperationCanceledException){}catch(Exception ex){if(session==active)EndAfterSendFailure(active,ex);}
        }
    }

    async Task SafeSend(Packet p)
    {
        var s = session;
        if (s == null) return;
        try {
            await s.SendAsync(p);
            if(session==s&&!s.Host&&p.Type is ("move" or "down" or "up" or "wheel" or "keyDown" or "keyUp"))
                TraceInput(ref lastViewerInputSent,$"viewer input sent via {s.TransportLabel}");
        }
        catch(Exception ex){if(session==s)EndAfterSendFailure(s,ex);}
    }

    void EndAfterSendFailure(Session active,Exception ex)
    {
        StreamTrace.Write($"connection {(active.Host?"host":"viewer")} send failed via {active.TransportLabel}: {ex.GetType().Name} 0x{ex.HResult:X8}");
        End(!active.Host&&active.IsDirect
            ?"Χάθηκε η απευθείας σύνδεση. Στις Ρυθμίσεις μπορείς να δοκιμάσεις Cloudflare relay."
            :"Χάθηκε η σύνδεση.",connectionLost:!active.Host);
    }

    async Task Pointer(MouseEventArgs e,string type,int? capturedEpoch=null)
    {
        TraceViewerInputEvent();
        if(!TryDesktopInputEpoch(out int desktopEpoch))return;
        if(capturedEpoch.HasValue&&capturedEpoch!=desktopEpoch){
            TraceViewerInputBlock("desktop changed while pointer event was queued");return;
        }
        if(screen.Image==null){TraceViewerInputBlock("no presented image");return;}
        if(session?.MultiMonitor==true&&presentedMonitorEpoch!=requestedMonitorEpoch){
            TraceViewerInputBlock($"monitor current_epoch={requestedMonitorEpoch} presented_epoch={presentedMonitorEpoch}");return;
        }
        var imageRect=ViewerBox.ImageBounds(screen.ClientSize,screen.Image.Size,screen.ViewMode);
        if(imageRect.IsEmpty)return;
        var point=ViewerBox.RemotePoint(e.Location,imageRect);
        int x=point.X,y=point.Y;
        int button = PointerButton(e.Button);
        // Multiple pressed buttons are still a drag. A zero move means none.
        if(type=="move"&&button==0&&e.Button!=MouseButtons.None)button=1;
        if ((type == "down" || type == "up") && button == 0) return;
        long stamp=type is ("down" or "up")&&session?.ClickFeedback==true?System.Diagnostics.Stopwatch.GetTimestamp():0;
        if(type=="move"){
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(lastInputProbe==0||System.Diagnostics.Stopwatch.GetElapsedTime(lastInputProbe,now).TotalMilliseconds>=250){
                stamp=now;lastInputProbe=now;
            }
        }
        var active=session;
        if(active==null)return;
        var packet=new Packet(type,X:x,Y:y,Button:button,Delta:e.Delta,
            MonitorEpoch:presentedMonitorEpoch,DesktopEpoch:desktopEpoch,InputStamp:stamp);
        var previous=pointerSend;
        pointerSend=SendAfterAsync();
        await pointerSend;

        async Task SendAfterAsync(){
            try{
                await previous;
                if(session!=active||!TryDesktopInputEpoch(out int currentEpoch)||currentEpoch!=desktopEpoch||
                    (active.MultiMonitor&&(packet.MonitorEpoch!=requestedMonitorEpoch||packet.MonitorEpoch!=presentedMonitorEpoch)))return;
                if(type=="down")TraceInput(ref lastViewerClickSent,"viewer click queued");
                await SafeSend(packet);
            }catch(OperationCanceledException){}catch(Exception ex){if(session==active)EndAfterSendFailure(active,ex);}
        }
    }

    bool ApplyInput(Packet p,Rectangle? display=null)
    {
        if (p.Type == "release") { ReleaseInput(); return true; }
        if(p.Type=="keyboardLayoutRequest")
            return inputSession?.KeyboardLayoutSync==true&&KeyboardLayouts.RequestForeground(p.KeyboardLayout);
        if (p.Type is "keyDown" or "keyUp")
        {
            if (p.Key is < 1 or > 254) return false;
            bool down = p.Type == "keyDown";
            if (down) heldKeys.Add(p.Key); else heldKeys.Remove(p.Key);
            Key(p.Key, !down); return true;
        }
        if (p.Type is not ("move" or "down" or "up" or "wheel")) throw new InvalidDataException();
        if (p.X is < 0 or > 10000 || p.Y is < 0 or > 10000) return false;
        var target=display??bounds;
        var point=VirtualDesktop.ToDesktopPoint(new Point(p.X,p.Y),target);
        var virtualScreen=SystemInformation.VirtualScreen;
        if(p.Type=="wheel"){
            return RemotePointer.Send(point,virtualScreen,0x0800,Math.Clamp(p.Delta,-1200,1200));
        }else if((p.Type is "down" or "up")&&p.Button is >=1 and <=5){
            bool down=p.Type=="down";
            var action=MouseButtonEvent(p.Button,!down);
            if(RemotePointer.SendChecked(point,virtualScreen,action.Flag,action.Data,out int failure)){
                if(down)heldButtons.Add(p.Button);else heldButtons.Remove(p.Button);
                return true;
            }
            if(inputSession!=null)inputSession.LastClickFailure=failure;
            // A clipped destination may prevent the last move. Balance only a
            // press owned by this session, without moving or pressing again.
            if(!down&&heldButtons.Remove(p.Button)){
                MouseButton(p.Button,true);
                // The fallback is cleanup only. It cannot confirm delivery at the target.
                return false;
            }
        }else if(p.Type=="move"){
            // Capture loss or a desktop switch can swallow MouseUp. Balance only
            // this session's presses, before moving, never replay a blocked click.
            ReleaseOrphanedDrag(heldButtons,p.Button,MouseButton);
            return heldButtons.Count==0&&p.Button==0
                ?RemotePointer.MoveForHover(point,virtualScreen)
                :RemotePointer.Send(point,virtualScreen);
        }
        return false;
    }

    internal static void ReleaseOrphanedDrag(HashSet<int> held,int movingButton,Action<int,bool> send){
        if(movingButton!=0||held.Count==0)return;
        foreach(int button in held)send(button,true);
        held.Clear();
    }

    internal static int PointerButton(MouseButtons button) => button switch {
        MouseButtons.Left => 1, MouseButtons.Right => 2, MouseButtons.Middle => 3,
        MouseButtons.XButton1 => 4, MouseButtons.XButton2 => 5, _ => 0
    };
    internal static (uint Flag,int Data) MouseButtonEvent(int button,bool up) => button switch {
        1 => (up ? 4u : 2u,0), 2 => (up ? 16u : 8u,0), 3 => (up ? 64u : 32u,0),
        4 => (up ? 0x0100u : 0x0080u,1), 5 => (up ? 0x0100u : 0x0080u,2),
        _ => (0u,0)
    };
    static void MouseButton(int button, bool up)
    {
        var (flag,data)=MouseButtonEvent(button,up);
        if (flag != 0) mouse_event(flag, 0, 0, data, UIntPtr.Zero);
    }
    static void Key(int key, bool up)
    {
        uint flags = up ? 2u : 0u;
        if (key is 33 or 34 or 35 or 36 or 37 or 38 or 39 or 40 or 45 or 46 or 91 or 92 or 163 or 165) flags |= 1;
        keybd_event((byte)key, 0, flags, UIntPtr.Zero);
    }
    void ReleaseInput()
    {
        if(heldKeys.Count==0&&heldButtons.Count==0)return;
        // A later listener tick can finish cleanup if Windows switched desktops during disconnect.
        if(DesktopAvailabilityCheck.ProbeRaw()!=DesktopAvailability.Interactive)return;
        foreach (int k in heldKeys) Key(k, true);
        foreach (int b in heldButtons) MouseButton(b, true);
        heldKeys.Clear(); heldButtons.Clear();
    }
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
