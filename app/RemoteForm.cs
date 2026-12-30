using Microsoft.Win32;

internal sealed partial class RemoteForm : Form
{
    readonly Identity identity = new();
    readonly DeviceDirectory directory;
    readonly TextBox ownId = new() { Dock = DockStyle.Fill, ReadOnly = true, Text = "…" };
    readonly TextBox targetId = new() { Dock = DockStyle.Fill, PlaceholderText = "π.χ. 123 456 789" };
    readonly TextBox remotePassword = new() { Dock=DockStyle.Fill, PlaceholderText="Κωδικός του άλλου PC", UseSystemPasswordChar=true, MaxLength=256 };
    const string UpdateLabel="↻  Έλεγχος νέων εκδόσεων";
    readonly ActionButton update=new(){Name="HomeUpdateCheck",Text=UpdateLabel,AutoSize=true,Quiet=false,
        BackColor=Color.FromArgb(23,26,39),ForeColor=Theme.Text,Padding=new Padding(14,5,14,5)};
    readonly BufferedLayoutPanel updates=new(){
        Name="UpdateFooter",Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty,Padding=new Padding(18,0,18,12),
        ColumnCount=3,RowCount=2
    };
    readonly Label updateProgress=new(){
        Name="UpdateProgress",AutoSize=true,Visible=false,Anchor=AnchorStyles.Left|AnchorStyles.Right,
        ForeColor=Theme.Muted,Margin=new Padding(2,3,0,3),UseMnemonic=false
    };
    readonly System.Windows.Forms.Timer updateResultTimer=new(){Interval=15000};
    static readonly Padding HomeInsets=new(18,10,18,10);
    CancellationTokenSource? updateCancel,startupCodecCancel;
    bool closeAfterCancel;
    readonly ActionButton settings=new() { Text = "Ρυθμίσεις", AutoSize = true };
    readonly ActionButton exitButton=new(){Name="ExitApplication",Text="Έξοδος",AccessibleName=$"Πλήρης έξοδος από το {Program.AppName}",AutoSize=true,ForeColor=Theme.Error};
    readonly ActionButton join=new() { Text = "Σύνδεση", AutoSize = false };
    bool preferRelay;
    readonly ActionButton copy=new(){
        Text="Αντιγραφή",AccessibleName="Αντιγραφή του ID μου",Glyph=ButtonGlyph.Copy,
        AutoSize=false,Size=new Size(38,38),Padding=Padding.Empty,Margin=Padding.Empty
    };
    readonly ActionButton stop=new() { Text = "Αποσύνδεση", AutoSize = true, Visible = false };
    readonly ActionButton resume=new() { Text = "Ενεργοποίηση πρόσβασης", AutoSize = true, Visible = false };
    readonly ActionButton retry=new() { Text = "Επανάληψη", AutoSize = true, Visible = false };
    readonly ConnectionStatusLabel status=new(){Name="ConnectionStatus",Text="Σύνδεση στον server…",AutoSize=true,MaximumSize=new Size(380,0)};
    readonly ViewerBox screen=new(){Dock=DockStyle.Fill,BackColor=Theme.Viewer,Visible=false};
    const int PresentFrameMessage=0x8047;
    int presentationPosted;
    nint presentationWindow;
    readonly DesktopWaitView desktopPaused=new(){Name="DesktopWaitView",Dock=DockStyle.Fill,Visible=false};
    int presentedDesktopEpoch=-1,shownDesktopStateEpoch;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer listenerRetry = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer listener = new() { Interval = 1600 };
    readonly System.Windows.Forms.Timer peerPresenceTimer = new() { Interval = 500 };
    int presenceRevision;
    bool presenceOccupied;
    string? presencePeer;
    int presenceMisses;
    void SchedulePresence(int delay){
        peerPresenceTimer.Stop();
        if(closing||IsDisposed||Disposing||presenceOccupied||wpfHome==null)return;
        peerPresenceTimer.Interval=delay;
        peerPresenceTimer.Start();
    }
    void ResetPresence(bool force=false){
        if(wpfHome==null||closing||Disposing||IsDisposed)return;
        bool occupied=session!=null&&!listening||IsReconnectingAfterUpdate;
        string? active=accepted?session?.PeerId:null;
        if(!force&&occupied==presenceOccupied&&active==presencePeer)return;
        presenceOccupied=occupied;presencePeer=active;
        presenceRevision++;
        presenceMisses=0;
        bool same=active!=null&&active==Normalize(targetId.Text);
        wpfHome.SetPeerPresence(same?true:null,same);
        SchedulePresence(500);
    }
    async void CheckPeerPresence(object? sender,EventArgs e){
        peerPresenceTimer.Stop();
        int revision=presenceRevision;
        string id=Normalize(targetId.Text);
        if(presenceOccupied||!DeviceDirectory.ValidId(id)||id==directory.Id)return;
        if(directory.Id==null){SchedulePresence(1000);return;}
        try{
            bool online=await directory.IsOnlineAsync(id);
            if(revision!=presenceRevision||closing||IsDisposed||Disposing)return;
            // A listener can disappear briefly as a previous viewer disconnects.
            presenceMisses=online?0:Math.Min(2,presenceMisses+1);
            wpfHome?.SetPeerPresence(online?true:presenceMisses>=2?false:null);
            SchedulePresence(online?6000:presenceMisses==1?1200:3000);
        }catch{
            if(revision!=presenceRevision||closing||IsDisposed||Disposing)return;
            presenceMisses=0;
            wpfHome?.SetPeerPresence(null);
            SchedulePresence(3000);
        }
    }
    readonly System.Windows.Forms.Timer clipboardTimer = new() { Interval = 80 };
    ClipboardBridge? clipboardBridge;
    readonly HashSet<int> heldKeys = new(), heldButtons = new();
    readonly object inputGate=new();
    Session? inputSession;
    bool minimizing;
    volatile bool presentationSuspended;
    Session? session;
    bool accepted, busy, listening, paused, closing;
    Session? moveOwner;
    readonly System.Windows.Forms.Timer presentationYield=new(){Interval=1};
    long nextListenAt,nextJoinAt,nextLogonRegistration=-1;
    int hostFailures;
    Task disconnecting=Task.CompletedTask;
    (MouseEventArgs Event,int DesktopEpoch)? latestMove;
    Task keyboardSend=Task.CompletedTask;
    long lastInputProbe;
    Size homeSize;
    LatestDesktopFrame? latestDesktop;
    readonly LiveSessionMenu streamMenu;
    LiveStreamOptions streamOptions=new();
    RemoteAudioPlayback? viewerAudio;
    int viewerVolume=100;
    Label? accessNoticeText;
    Button? accessNoticeFiles;
    bool allowSystemAudio,allowClipboardFiles;
    long lastReceivedAt, lastStatsAt;
    int receivedFrames, lastImageBytes;
    WindowsKeyCapture? windowsKeyCapture;
    readonly ActionButton systemActionsButton=new(){Name="SessionSystemActions",Text="Τροφοδοσία",AccessibleName="Επανεκκίνηση ή τερματισμός απομακρυσμένου PC",AutoSize=false,Glyph=ButtonGlyph.PowerMenu};
    readonly ContextMenuStrip systemActionsMenu=new();
    int qualityMode;
    readonly BufferedLayoutPanel sessionBar=new(){
        Name="SessionToolbar",Dock=DockStyle.None,Anchor=AnchorStyles.None,ColumnCount=11,RowCount=1,Margin=Padding.Empty,
        Padding=new Padding(10,5,10,5),BackColor=Theme.SessionRail,SessionGlass=true
    };
    readonly Panel viewport=new(){Dock=DockStyle.Fill,BackColor=Theme.Viewer,Margin=Padding.Empty};
    readonly ConnectionStatusLabel peerLabel=new(){
        Name="SessionPeer",AutoSize=false,Dock=DockStyle.Fill,Margin=Padding.Empty,
        Font=new Font("Segoe UI Semibold",10.5f),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,
        ForeColor=Color.White,DotColor=Theme.Ready,UseMnemonic=false,BackColor=Color.Transparent,Padding=new Padding(16,0,0,0)
    };
    readonly Label remoteStats=new(){
        Name="SessionStatus",AutoSize=false,Dock=DockStyle.Fill,AutoEllipsis=true,UseMnemonic=false,
        Font=new Font("Segoe UI",8.25f),TextAlign=ContentAlignment.MiddleLeft,
        ForeColor=Color.FromArgb(142,142,147),BackColor=Color.Transparent,Margin=new Padding(16,0,0,0)
    };

    int viewerMode;
    readonly MonitorPicker toolbarMonitors=new(inline:true){Name="SessionMonitors"};
    readonly ActionButton fullScreenButton=new(){
        Name="SessionFullscreen",Text="⛶",AccessibleName="Πλήρης οθόνη",AutoSize=false,Size=new Size(36,34),
        Glyph=ButtonGlyph.Fullscreen
    };
    readonly ActionButton streamOptionsButton=new(){Name="LiveStreamOptionsButton",Text="Ρυθμίσεις",AccessibleName="Ρυθμίσεις συνεδρίας",AutoSize=false,Glyph=ButtonGlyph.Sliders};
    readonly ActionButton remoteStop=new(){Name="SessionDisconnect",Text="Αποσύνδεση",AccessibleName="Αποσύνδεση",AutoSize=false,Glyph=ButtonGlyph.Disconnect,Font=new Font("Segoe UI",10f),BackColor=Color.Transparent,ForeColor=Color.FromArgb(255,69,58)};

    readonly ToolTip monitorTips=new();
    MonitorInfo[] remoteMonitors=[];
    int requestedMonitor,requestedMonitorEpoch,presentedMonitorEpoch=-1;
    // Keep the existing wire values; mode 0 is adaptive balanced and mode 2 is legacy balanced.

    Form? accessNotice;
    bool accessNoticeAudio,servicesStarted;
    NotifyIcon? appTray;
    ContextMenuStrip? appTrayMenu;
    bool exitRequested;
    int displayedCursor=-1;
    ToolStripItem? activeNoticeItem,trayStatusItem,clipboardNoticeItem,trayDisconnectItem,trayPauseItem,trayResumeItem;
    ToolStripMenuItem? trayClipboardFiles;
    bool fullscreen;
    bool integratedHomeChrome,integratedFrame;
    Rectangle windowedBounds;
    FormWindowState windowedState;
    Control? homeRoot,sessionRoot;
    Rectangle bounds;
    string localPassword="";
    Dictionary<string,string> allowedPeers=new(StringComparer.Ordinal);
    const string RegistryPath = @"HKEY_CURRENT_USER\Software\RemoteConnect";

    static string Normalize(string s) => s.Replace(" ", "").Replace("-", "").Trim();

    public RemoteForm():this(startServices:true) { }

    internal RemoteForm(bool startServices,UpdateStartup? updated=null,bool nativeHome=false)
    {
        directory = new DeviceDirectory(identity);
        paused=updated==UpdateStartup.Paused;
        Text = Program.AppName;
        Icon=FlameMark.AppIcon;
        SuspendLayout();
        Font=new Font("Segoe UI",10);
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Appearance.Canvas;ForeColor=Appearance.Ink;DoubleBuffered=true;
        integratedHomeChrome=false;integratedFrame=false;
        ClientSize=nativeHome||SystemInformation.HighContrast?new Size(1000,510):new Size(902,600);MinimumSize=SizeFromClientSize(new Size(650,478));
        homeRoot=BuildHomeView(nativeHome);
        wpfHome?.InstallWindowActions(this);
        streamMenu=new LiveSessionMenu(ApplyStreamOptions,SetStreamVolume){AudioHelp=ToggleSessionAudio};
        Theme.StyleMenu(historyMenu);
        IslandMotion.Attach(historyMenu);
        sessionRoot=BuildSessionView();
        streamMenu.Closed+=(_,_)=>RestoreViewerFocus();
        streamOptionsButton.ContextMenuStrip=streamMenu;
        streamOptionsButton.Click+=(_,_)=>OpenStreamSettings();
        streamMenu.Opening+=(_,_)=>{
            if(CanControl&&session is { } active)
                RefreshClipboardFilePermission(active,notify:false);
        };
        monitorTips.SetToolTip(streamOptionsButton,"Ρυθμίσεις εικόνας, ήχου και μετρήσεις (F9)");
        Controls.Add(homeRoot);
        Controls.Add(sessionRoot);
        ResumeLayout(true);
        CaptureHomeScale();
        // Resize is not guaranteed to run after ClientSize and the docked
        // home layout have both settled. Keep both notifications: FitHomeScale
        // already ignores them during an interactive drag and reentrant layout.
        ClientSizeChanged+=(_,_)=>FitHomeScale();
        homeRoot.SizeChanged+=(_,_)=>FitHomeScale();
        FitHomeScale();
        // Avoid expensive font/layout scaling during actual interactive sizing.
        ResizeEnd+=(_,_)=>EndHomeResize();
        DpiChanged+=(_,_)=>FitHomeScale();
        Disposed+=(_,_)=>ReleaseHomeScale();
        Resize += (_,_) => {
            bool minimized=WindowState==FormWindowState.Minimized;
            presentationSuspended=minimized||!Visible;
            if(minimized!=minimizing){minimizing=minimized;StreamTrace.Write("window "+(minimized?"minimized":"restored"));}
            if(minimized){
                presentationYield.Stop();fullscreenBarTimer.Stop();
                Interlocked.Exchange(ref presentationPosted,0);
            }
            if(!minimized&&!homeResizing) { ApplyViewerLayout(); CompletePresentation(); screen.Invalidate(); }
        };
        VisibleChanged+=(_,_)=>{
            presentationSuspended=!Visible||WindowState==FormWindowState.Minimized;
            if(!presentationSuspended){ApplyViewerLayout();CompletePresentation();}
        };
        LoadSettings();
        LoadPeerHistory();
        targetId.TextChanged+=(_,_)=>{RememberTarget();ResetPresence(true);};
        peerPresenceTimer.Tick+=CheckPeerPresence;
        Disposed+=(_,_)=>{historyMenu.Dispose();peerPresenceTimer.Dispose();};
        Activated+=(_,_)=>{if(!presenceOccupied&&peerPresenceTimer.Enabled)SchedulePresence(250);};
        ResetPresence(true);
        UpdateButtons();
        if(startServices)Shown+=async (_,_)=>await StartServicesAsync(updated.HasValue);
        retry.Click += async (_,_) => await RegisterAsync();
        updateResultTimer.Tick+=(_,_)=>SetUpdateProgress(null);
        settings.Click += (_,_) => OpenSettings();
        join.Click += async (_,_) => await JoinAsync();
        targetId.KeyDown += (_,e) => {if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;remotePassword.Focus();}};
        remotePassword.KeyDown += async (_,e) => { if(e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await JoinAsync(); } };
        copy.Click+=async (_,_)=>{
            try{
                Clipboard.SetText(ownId.Text);
                copy.Glyph=ButtonGlyph.Check;
                wpfHome?.RefreshCopyIndicator();
                monitorTips.SetToolTip(copy,"Αντιγράφηκε");
                await Task.Delay(1200);
                if(!copy.IsDisposed){
                    copy.Glyph=ButtonGlyph.Copy;
                    wpfHome?.RefreshCopyIndicator();
                    monitorTips.SetToolTip(copy,"Αντιγραφή του ID");
                }
            }catch{status.Text="Αδυναμία αντιγραφής.";}
        };
        stop.Click += (_,_) => { if(session?.Host==true)paused=true; End("Η πρόσβαση διακόπηκε."); };
        resume.Click += (_,_) => { paused = false; UpdateButtons(); _ = ListenAsync(); };
        listenerRetry.Tick+=(_,_)=>{
            if(!disconnecting.IsCompleted&&!closing&&!paused&&!busy&&session==null)return;
            listenerRetry.Stop();
            if(!closing&&!Disposing&&!IsDisposed&&servicesStarted)_=ListenAsync();
        };
        listener.Tick += async (_,_) =>{
            lock(inputGate){if(inputSession==null)ReleaseInput();}
            long now=Environment.TickCount64;
            if(nextLogonRegistration>=0&&now>=nextLogonRegistration&&directory.Id==null&&!busy&&!closing){
                nextLogonRegistration=now+30_000;
                await RegisterAsync(afterUpdate:true);
            }else await ListenAsync();
        };
        presentationYield.Tick+=(_,_)=>{
            presentationYield.Stop();
            CompletePresentation();
        };
        timer.Tick+=(_,_)=>{
            if(!CanControl||!Visible||WindowState==FormWindowState.Minimized)return;
            // A desktop transition can be the last message before a long pause.
            // Recover a missed post, including the first frame after unlock.
            if(latestDesktop is { } slot&&(slot.Desktop.Epoch!=shownDesktopStateEpoch||desktopPaused.Visible))
                PresentLatestDesktop();
            SynchronizeKeyboardLayout();
            UpdateStreamStats();
        };
        clipboardTimer.Tick += async (_,_) => { if(clipboardBridge is { } bridge) await bridge.FlushAsync(); };
        screen.MouseMove += async (_,e)=>{
            TraceViewerInputEvent();
            if(!TryDesktopInputEpoch(out int epoch))return;
            latestMove=(e,epoch);
            var owner=session;
            if(owner==null||moveOwner==owner)return;
            moveOwner=owner;
            try{
                while(session==owner&&CanControl&&latestMove is { } next){
                    latestMove=null;
                    await Pointer(next.Event,"move",next.DesktopEpoch);
                }
            }finally{if(moveOwner==owner)moveOwner=null;}
        };
        screen.MouseDown += async (_,e)=>{latestMove=null;screen.Focus();await Pointer(e,"down");};
        screen.MouseUp += async (_,e)=>{latestMove=null;await Pointer(e,"up");};
        screen.MouseWheel += async (_,e) => await Pointer(e,"wheel");
        screen.GotFocus+=(_,_)=>{
            if(CanControl&&windowsKeyCapture==null){
                try{windowsKeyCapture=new WindowsKeyCapture(()=>CanControl&&screen.Focused&&WindowsKeyCapture.IsForeground(Handle)&&TryDesktopInputEpoch(out _),
                    (key,up)=>QueueKeyboard(up?"keyUp":"keyDown",key,false));}
                catch(System.ComponentModel.Win32Exception ex){StreamTrace.Write("Windows key hook unavailable: "+ex.Message);}
            }
        };
        screen.KeyDown += (_,e) => {
            if(!CanControl)return;
            e.Handled=true;
            if(e.KeyCode==Keys.V&&(clipboardPasteKeyDown||
                (e.Modifiers==Keys.Control&&TryHandleSpecialClipboardPaste()))){
                clipboardPasteKeyDown=true;
                return;
            }
            QueueKeyboard("keyDown",e.KeyValue,e.Control&&e.KeyCode==Keys.V);
        };
        screen.KeyUp += (_,e) => {
            if(e.KeyCode==Keys.V&&clipboardPasteKeyDown){
                clipboardPasteKeyDown=false;
                e.Handled=true;
                return;
            }
            if(e.KeyCode==Keys.F10&&monitorShortcutDown){
                monitorShortcutDown=false;
                e.Handled=true;
                return;
            }
            if(CanControl){e.Handled=true;QueueKeyboard("keyUp",e.KeyValue,false);}
        };
        screen.LostFocus += (_,_) => {
            CancelClipboardImagePaste();
            if(CanControl)QueueKeyboard("release",0,false);
        };
        FormClosing += (_,e) => {
            if(updateCancel!=null){closeAfterCancel=true;e.Cancel=true;updateCancel.Cancel();return;}
            if(startupCodecCancel!=null&&(exitRequested||e.CloseReason!=CloseReason.UserClosing)){
                startupCodecCancel.Cancel();
                if(e.CloseReason==CloseReason.UserClosing){closeAfterCancel=true;e.Cancel=true;return;}
            }
            if(e.CloseReason==CloseReason.UserClosing&&!exitRequested){
                e.Cancel=true;
                // X ends an active or connecting session, not an idle listener.
                if(IsReconnectingAfterUpdate||(session!=null&&!listening))End("Η σύνδεση τερματίστηκε.");
                Hide();return;
            }
            closing=true; listener.Stop(); timer.Stop(); clipboardTimer.Stop(); End("Closed");
            if(appTray!=null){appTray.Visible=false;appTray.Dispose();appTray=null;}
            appTrayMenu?.Dispose();appTrayMenu=null;activeNoticeItem=trayStatusItem=clipboardNoticeItem=trayDisconnectItem=trayPauseItem=trayResumeItem=null;
            trayClipboardFiles=null;identity.Dispose(); };
    }
    void RequestAppExit(){exitRequested=true;Close();}

    // Deliver exactly one presentation per native message instead of allowing the
    // WinForms BeginInvoke queue to continuously drain callbacks ahead of WM_PAINT.
    protected override CreateParams CreateParams{
        get{
            const int thickFrame=0x00040000;
            var parameters=base.CreateParams;
            // Home has no system title bar. The thick frame keeps resizing.
            if(FormBorderStyle==FormBorderStyle.None&&integratedHomeChrome&&!fullscreen)
                parameters.Style|=thickFrame;
            return parameters;
        }
    }

    protected override void WndProc(ref Message m){
        Func<int,int,bool>? drag=null;
        if(wpfHome!=null)drag=wpfHome.IsDragRegion;
        if(integratedFrame&&WindowChrome.HandleHomeFrame(this,ref m,drag))return;
        const int WmSizing=0x0214, WmExitSizeMove=0x0232;
        if(m.Msg==WmSizing)BeginHomeResize();
        if(m.Msg==PresentFrameMessage){
            // Posted video messages take priority over hardware mouse messages.
            // Keep coalescing frames while input drains. A low-priority timer
            // consumes the newest frame, even when it is the last in the stream.
            if(!presentationSuspended&&CanControl&&screen.Image!=null&&MouseQueued(GetQueueStatus(MouseQueue))){
                presentationYield.Start();
                return;
            }
            CompletePresentation();
            return;
        }
        base.WndProc(ref m);
        if(m.Msg==WmExitSizeMove)EndHomeResize();
    }
    const uint MouseQueue=0x0002|0x0004; // QS_MOUSEMOVE | QS_MOUSEBUTTON
    internal static bool MouseQueued(uint status)=>((status>>16)&MouseQueue)!=0;
    [System.Runtime.InteropServices.DllImport("user32.dll",ExactSpelling=true)]
    static extern uint GetQueueStatus(uint flags);

    void CompletePresentation(){
        Interlocked.Exchange(ref presentationPosted,0);
        if(!presentationSuspended&&!IsDisposed&&!Disposing)PresentLatestDesktop();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="PostMessageW")]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool PostPresentation(nint window,uint message,nint wParam,nint lParam);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowChrome.Apply(this);
        WindowChrome.UseSystemCaption(this,integratedFrame);
        wpfHome?.ApplyCaptionInset(this);
        Appearance.Changed+=ApplyAppearance;
        Volatile.Write(ref presentationWindow,Handle);
    }
    void ApplyAppearance(){
        if(IsDisposed)return;
        BeginInvoke((Action)(()=>{
            if(IsDisposed)return;
            BackColor=Appearance.Canvas;ForeColor=Appearance.Ink;WindowChrome.Apply(this);
            WindowChrome.UseSystemCaption(this,integratedFrame);
            wpfHome?.ApplyCaptionInset(this);
        }));
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if(!Disposing&&!IsDisposed)presentationYield.Stop();
        Volatile.Write(ref presentationWindow,0);
        Interlocked.Exchange(ref presentationPosted,0);
        base.OnHandleDestroyed(e);
    }

    async Task SetQualityAsync(int mode)
    {
        if(qualityMode!=mode){
            qualityMode=mode;
            try{Registry.SetValue(RegistryPath,"Quality",mode,RegistryValueKind.DWord);}catch{}
            if(CanControl&&session is {StreamV2:true,LiveTuning:false})await SafeSend(new Packet("quality",Quality:mode));
        }
        if(CanControl&&session?.LiveTuning==true)
            ApplyStreamOptions(LiveStreamOptions.ForProfile(mode,streamOptions.Audio));
        if(CanControl)screen.Focus();
    }

    protected override void Dispose(bool disposing)
    {
        // WinForms still uses the menu handle after Closed returns on an item click.
        if(disposing){StopUpdateWatch();islandMenu.Dispose();conversation?.Dispose();presentationYield.Dispose();listenerRetry.Dispose();CloseWpfHistory();wpfHome?.Dispose();wpfTray?.Dispose();windowsKeyCapture?.Dispose();streamMenu?.Dispose();systemActionsMenu.Dispose();updateResultTimer.Dispose();fullscreenBarTimer.Dispose();}
        base.Dispose(disposing);
    }
}
