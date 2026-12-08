using Microsoft.Win32;

internal sealed partial class RemoteForm : Form
{
    readonly Identity identity = new();
    readonly DeviceDirectory directory;
    readonly TextBox ownId = new() { Dock = DockStyle.Fill, ReadOnly = true, Text = "…" };
    readonly TextBox targetId = new() { Dock = DockStyle.Fill, PlaceholderText = "123 456 789" };
    readonly TextBox remotePassword = new() { Dock=DockStyle.Fill, PlaceholderText="Κωδικός άλλου PC", UseSystemPasswordChar=true, MaxLength=256 };
    const string UpdateLabel="Έλεγχος για ενημερώσεις";
    readonly ActionButton update=new(){Text=UpdateLabel,AutoSize=true,Quiet=true,ForeColor=Theme.Text};
    readonly TableLayoutPanel updates=new(){
        Name="UpdateFooter",Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty,Padding=new Padding(24,0,24,12),
        ColumnCount=2,RowCount=3
    };
    readonly Label updateProgress=new(){
        Name="UpdateProgress",AutoSize=true,Visible=false,Anchor=AnchorStyles.Left|AnchorStyles.Right,
        ForeColor=Theme.Text,Margin=new Padding(9,0,0,6),UseMnemonic=false
    };
    static readonly Padding HomeInsets=new(24,18,24,0);
    CancellationTokenSource? updateCancel,startupCodecCancel;
    bool closeAfterCancel;
    readonly ActionButton settings=new() { Text = "Ρυθμίσεις", AutoSize = true };
    readonly ActionButton join=new() { Text = "Σύνδεση", AutoSize = false };
    readonly ActionButton copy=new(){
        Text="Αντιγραφή",AccessibleName="Αντιγραφή του ID μου",Glyph=ButtonGlyph.Copy,
        AutoSize=false,Size=new Size(38,38),Padding=Padding.Empty,Margin=Padding.Empty
    };
    readonly ActionButton stop=new() { Text = "Αποσύνδεση", AutoSize = true, Visible = false };
    readonly ActionButton resume=new() { Text = "Ενεργοποίηση πρόσβασης", AutoSize = true, Visible = false };
    readonly ActionButton retry=new() { Text = "Επανάληψη", AutoSize = true, Visible = false };
    readonly ConnectionStatusLabel status=new(){Name="ConnectionStatus",Text="Σύνδεση στον server…",AutoSize=true,MaximumSize=new Size(380,0)};
    readonly ViewerBox screen=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Theme.Viewer,Visible=false};
    const string DesktopPausedMessage="Η απομακρυσμένη επιφάνεια εργασίας δεν είναι διαθέσιμη.\r\nΑν εμφανίζεται προτροπή των Windows, απάντησε τοπικά στο άλλο PC.";
    readonly Label desktopPaused=new(){Dock=DockStyle.Fill,Visible=false,TextAlign=ContentAlignment.MiddleCenter,
        ForeColor=Theme.Text,BackColor=Theme.Viewer,Text=DesktopPausedMessage};
    int presentedDesktopEpoch=-1,shownDesktopStateEpoch;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer listener = new() { Interval = 1600 };
    readonly System.Windows.Forms.Timer clipboardTimer = new() { Interval = 80 };
    ClipboardBridge? clipboardBridge;
    readonly HashSet<int> heldKeys = new(), heldButtons = new();
    readonly object inputGate=new();
    Session? inputSession;
    bool minimizing;
    volatile bool presentationSuspended;
    Session? session;
    bool accepted, moving, busy, listening, paused, closing;
    long nextListenAt,nextJoinAt;
    int hostFailures;
    Task disconnecting=Task.CompletedTask;
    (MouseEventArgs Event,int DesktopEpoch)? latestMove;
    Task keyboardSend=Task.CompletedTask;
    Size homeSize;
    LatestDesktopFrame? latestDesktop;
    readonly LiveSessionMenu streamMenu;
    LiveStreamOptions streamOptions=new();
    RemoteAudioPlayback? viewerAudio;
    int viewerVolume=100;
    Label? accessNoticeText;
    bool allowSystemAudio;
    long lastReceivedAt, lastStatsAt;
    int receivedFrames, lastImageBytes;
    readonly ActionButton profileButton=new(){Name="ProfileButton",AutoSize=true,AccessibleName="Ποιότητα εικόνας"};
    readonly ContextMenuStrip qualityMenu=new();
    int qualityMode;
    readonly TableLayoutPanel sessionBar=new(){
        Name="SessionToolbar",Dock=DockStyle.Fill,ColumnCount=6,RowCount=1,Margin=Padding.Empty,
        Padding=new Padding(10,3,9,3),BackColor=Theme.Card
    };
    readonly Panel viewport=new(){Dock=DockStyle.Fill,BackColor=Theme.Viewer,Margin=Padding.Empty};
    readonly Label peerLabel=new(){AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(2,0,10,0),ForeColor=Theme.Ready};
    readonly Label remoteStats=new(){
        AutoSize=false,Dock=DockStyle.Fill,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
        ForeColor=Theme.Text,Margin=new Padding(0,0,5,0)
    };
    readonly ActionButton desktopOptions=new(){
        Name="DesktopOptions",Text="Προβολή ▾",AccessibleName="Μέγεθος, ποιότητα και πλήρης οθόνη",AutoSize=true,Quiet=true
    };
    readonly ContextMenuStrip desktopMenu=new();
    readonly ActionButton monitorButton=new(){Name="SessionMonitor",Text="Οθόνη 1 ▾",AccessibleName="Επιλογή οθόνης",AutoSize=true,Quiet=true,Enabled=false};
    readonly ContextMenuStrip monitorMenu=new();
    readonly ToolStripMenuItem sessionView=new("Μέγεθος εικόνας");
    readonly ToolStripMenuItem sessionProfile=new("Προφίλ ποιότητας");
    readonly ToolStripMenuItem sessionFullscreen=new("Πλήρης οθόνη") { ShortcutKeyDisplayString="F11" };
    static readonly string[] ViewModes=["Προσαρμογή","Πραγματικό μέγεθος (100%)","Κάλυψη"];
    int viewerMode;
    readonly ActionButton streamOptionsButton=new(){Name="LiveStreamOptionsButton",Text="Ροή ▾",AccessibleName="Ρυθμίσεις ροής",AutoSize=true,Quiet=true};
    readonly ActionButton remoteStop=new(){Name="SessionDisconnect",Text="Αποσύνδεση",AutoSize=true,BackColor=Theme.Danger};

    readonly ToolTip monitorTips=new();
    MonitorInfo[] remoteMonitors=[];
    int requestedMonitor,requestedMonitorEpoch,presentedMonitorEpoch=-1;
    // Keep the existing wire values; mode 0 is adaptive balanced and mode 2 is legacy balanced.
    static readonly string[] Modes=[LiveSessionMenu.BalancedLabel,LiveSessionMenu.FastLabel,LiveSessionMenu.BalancedLabel,LiveSessionMenu.DetailLabel];
    static readonly int[] ProfileModes=[3,0,1];
    Form? accessNotice;
    NotifyIcon? appTray;
    ContextMenuStrip? appTrayMenu;
    bool exitRequested;
    int displayedCursor=-1;
    ToolStripItem? activeNoticeItem,trayStatusItem,trayDisconnectItem,trayPauseItem,trayResumeItem;
    bool fullscreen;
    Rectangle windowedBounds;
    FormWindowState windowedState;
    Control? homeRoot,sessionRoot;
    Rectangle bounds;
    string localPassword="";
    Dictionary<string,string> allowedPeers=new(StringComparer.Ordinal);
    const string RegistryPath = @"HKEY_CURRENT_USER\Software\RemoteConnect";

    static string Normalize(string s) => s.Replace(" ", "").Replace("-", "").Trim();

    public RemoteForm():this(startServices:true) { }

    internal RemoteForm(bool startServices)
    {
        directory = new DeviceDirectory(identity);
        Text = "FlameSupport";
        Icon=FlameMark.AppIcon;
        SuspendLayout();
        Font=new Font("Segoe UI",10);
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Theme.Night;ForeColor=Theme.Text;DoubleBuffered=true;
        ClientSize=new Size(820,504);MinimumSize=new Size(450,550);
        homeRoot=BuildHomeView();
        sessionRoot=BuildSessionView();
        streamMenu=new LiveSessionMenu(ApplyStreamOptions,SetStreamVolume);
        streamMenu.Closed+=(_,_)=>RestoreViewerFocus();
        streamOptionsButton.Click+=(_,_)=>OpenStreamSettings();
        monitorTips.SetToolTip(streamOptionsButton,"Ρυθμίσεις εικόνας, ήχου και μετρήσεις (F9)");
        Controls.Add(homeRoot);
        Controls.Add(sessionRoot);
        ResumeLayout(true);
        Resize += (_,_) => {
            bool minimized=WindowState==FormWindowState.Minimized;
            presentationSuspended=minimized||!Visible;
            if(minimized!=minimizing){minimizing=minimized;StreamTrace.Write("window "+(minimized?"minimized":"restored"));}
            if(!minimized) { ApplyViewerLayout(); PresentLatestDesktop(); screen.Invalidate(); }
        };
        VisibleChanged+=(_,_)=>{presentationSuspended=!Visible||WindowState==FormWindowState.Minimized;if(!presentationSuspended)PresentLatestDesktop();};
        LoadSettings();
        UpdateButtons();
        if(startServices)Shown+=async (_,_)=>{
            InitializeAppTray();
            MfVideo.WarmUp();
            await Task.WhenAll(PrepareCodecOnStartupAsync(),RegisterAsync());
        };
        retry.Click += async (_,_) => await RegisterAsync();
        settings.Click += (_,_) => OpenSettings();
        join.Click += async (_,_) => await JoinAsync();
        targetId.KeyDown += (_,e) => {if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;remotePassword.Focus();}};
        remotePassword.KeyDown += async (_,e) => { if(e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await JoinAsync(); } };
        copy.Click+=async (_,_)=>{
            try{
                Clipboard.SetText(ownId.Text);
                copy.Glyph=ButtonGlyph.Check;
                monitorTips.SetToolTip(copy,"Αντιγράφηκε");
                await Task.Delay(1200);
                if(!copy.IsDisposed){
                    copy.Glyph=ButtonGlyph.Copy;
                    monitorTips.SetToolTip(copy,"Αντιγραφή του ID");
                }
            }catch{status.Text="Αδυναμία αντιγραφής.";}
        };
        stop.Click += (_,_) => { if(session?.Host==true)paused=true; End("Η πρόσβαση διακόπηκε."); };
        resume.Click += (_,_) => { paused = false; UpdateButtons(); _ = ListenAsync(); };
        listener.Tick += async (_,_) =>{
            lock(inputGate){if(inputSession==null)ReleaseInput();}
            await ListenAsync();
        };
        if(startServices)listener.Start();
        timer.Tick+=(_,_)=>{if(CanControl&&Visible&&WindowState!=FormWindowState.Minimized)UpdateStreamStats();};
        clipboardTimer.Tick += async (_,_) => { if(clipboardBridge is { } bridge) await bridge.FlushAsync(); };
        screen.MouseMove += async (_,e)=>{
            if(!TryDesktopInputEpoch(out int epoch))return;
            latestMove=(e,epoch);
            if(moving)return;
            moving=true;
            try{
                while(CanControl && latestMove is { } next){
                    latestMove=null;
                    await Pointer(next.Event,"move",next.DesktopEpoch);
                    await Task.Yield();
                }
            }finally{moving=false;}
        };
        screen.MouseDown += async (_,e)=>{latestMove=null;screen.Focus();await Pointer(e,"down");};
        screen.MouseUp += async (_,e)=>{latestMove=null;await Pointer(e,"up");};
        screen.MouseWheel += async (_,e) => await Pointer(e,"wheel");
        screen.KeyDown += (_,e) => {
            if(!CanControl)return;
            e.Handled=true; QueueKeyboard("keyDown",e.KeyValue,e.Control&&e.KeyCode==Keys.V);
        };
        screen.KeyUp += (_,e) => { if(CanControl) { e.Handled=true; QueueKeyboard("keyUp",e.KeyValue,false); } };
        screen.LostFocus += (_,_) => { if(CanControl) QueueKeyboard("release",0,false); };
        FormClosing += (_,e) => {
            if(updateCancel!=null){closeAfterCancel=true;e.Cancel=true;updateCancel.Cancel();return;}
            if(startupCodecCancel!=null&&(exitRequested||e.CloseReason!=CloseReason.UserClosing)){
                startupCodecCancel.Cancel();
                if(e.CloseReason==CloseReason.UserClosing){closeAfterCancel=true;e.Cancel=true;return;}
            }
            if(e.CloseReason==CloseReason.UserClosing&&!exitRequested){
                e.Cancel=true;
                // X ends an active or connecting session, not an idle listener.
                if(session!=null&&!listening)End("Η σύνδεση τερματίστηκε.");
                Hide();return;
            }
            closing=true; listener.Stop(); timer.Stop(); clipboardTimer.Stop(); End("Closed");
            if(appTray!=null){appTray.Visible=false;appTray.Dispose();appTray=null;}
            appTrayMenu?.Dispose();appTrayMenu=null;activeNoticeItem=trayStatusItem=trayDisconnectItem=trayPauseItem=trayResumeItem=null;identity.Dispose(); };
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowChrome.Apply(this);
    }


    static string ProfileLabel(int mode)=>Modes[mode]+"  ▾";

    int EffectiveProfileMode=>CanControl&&streamOptions.Profile>=0?streamOptions.Profile:qualityMode;
    void CheckQualitySelection(ToolStripItemCollection items,int mode)=>CheckMenuSelection(items,Array.IndexOf(ProfileModes,mode==2?0:mode));

    async Task SetQualityAsync(int mode)
    {
        if(qualityMode!=mode){
            qualityMode=mode;
            profileButton.Text=ProfileLabel(mode);
            try{Registry.SetValue(RegistryPath,"Quality",mode,RegistryValueKind.DWord);}catch{}
            if(CanControl&&session is {StreamV2:true,LiveTuning:false})await SafeSend(new Packet("quality",Quality:mode));
        }
        if(CanControl&&session?.LiveTuning==true)
            ApplyStreamOptions(LiveStreamOptions.ForProfile(mode,streamOptions.Audio));
        if(CanControl)screen.Focus();
    }

    void InitializeQualityMenu()
    {
        Theme.StyleMenu(qualityMenu);
        foreach(int mode in ProfileModes){
            var item=new ToolStripMenuItem(Modes[mode]);
            item.Click+=async (_,_)=>await SetQualityAsync(mode);
            qualityMenu.Items.Add(item);
        }
        qualityMenu.Opening+=(_,_)=>CheckQualitySelection(qualityMenu.Items,qualityMode);
        qualityMenu.Closed+=(_,_)=>RestoreViewerFocus();
        profileButton.ContextMenuStrip=qualityMenu;
    }

    protected override void Dispose(bool disposing)
    {
        // WinForms still uses the menu handle after Closed returns on an item click.
        if(disposing){streamMenu?.Dispose();qualityMenu.Dispose();desktopMenu.Dispose();}
        base.Dispose(disposing);
    }
}
