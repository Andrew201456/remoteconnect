using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try {
            // Update helpers do not own the interactive app's mutex.
            if(Updater.Handle(args))return;
            using var activation=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FlameSupport.Activate.v1");
            using var single=new Mutex(false,@"Local\FlameSupport.Interactive.v1");
            bool owner;
            try{owner=single.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
            if(!owner){activation.Set();return;}
            try{
                using var form=new RemoteForm();
                using var activationTimer=new System.Windows.Forms.Timer{Interval=200};
                activationTimer.Tick+=(_,_)=>{if(activation.WaitOne(0))form.RestoreFromTray();};
                activationTimer.Start();
                Application.Run(form);
            }finally{single.ReleaseMutex();}
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "FlameSupport"); }
    }
}

internal sealed class ViewerBox : PictureBox
{
    public ViewerBox() {
        SetStyle(ControlStyles.Selectable | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        TabStop = true;
    }
    // Runtime viewer setting; not a WinForms designer-serialized property.
    internal int ViewMode;
    internal long FrameReadyAt;
    internal TimingSamples RenderWait,RenderDraw;

    internal static Rectangle ImageBounds(Size client,Size image,int mode)
    {
        if(client.Width<1||client.Height<1||image.Width<1||image.Height<1)return Rectangle.Empty;
        if(mode==2)return new Rectangle(Point.Empty,client);
        double scale=mode==1?1:Math.Min(1,Math.Min(client.Width/(double)image.Width,client.Height/(double)image.Height));
        int w=Math.Max(1,(int)Math.Round(image.Width*scale)),h=Math.Max(1,(int)Math.Round(image.Height*scale));
        return new Rectangle((client.Width-w)/2,(client.Height-h)/2,w,h);
    }
    internal static Point RemotePoint(Point point,Rectangle image)=>new(
        (int)Math.Clamp((point.X-image.X)/(double)Math.Max(1,image.Width)*10000,0,10000),
        (int)Math.Clamp((point.Y-image.Y)/(double)Math.Max(1,image.Height)*10000,0,10000));
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Image is not Image image || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        long readyAt=FrameReadyAt;
        long started=readyAt==0?0:Stopwatch.GetTimestamp();
        var rect=ImageBounds(ClientSize,image.Size,ViewMode);
        int x=rect.X,y=rect.Y,w=rect.Width,h=rect.Height;
        if (w == image.Width && h == image.Height) e.Graphics.DrawImageUnscaled(image, x, y);
        else {
            e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(image, new Rectangle(x,y,w,h), 0,0,image.Width,image.Height,GraphicsUnit.Pixel);
        }
        if(started!=0){
            RenderDraw.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            RenderWait.Add(Stopwatch.GetElapsedTime(readyAt,started).TotalMilliseconds);
            FrameReadyAt=0;
        }
    }
    protected override bool IsInputKey(Keys keyData) => true;
}

internal sealed class RemoteForm : Form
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
    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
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
    readonly TableLayoutPanel remoteBar=new(){
        Name="SessionToolbar",Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
        ColumnCount=1,RowCount=2,Margin=Padding.Empty,BackColor=Theme.Card,Visible=false
    };
    readonly Panel viewport=new(){Dock=DockStyle.Fill,BackColor=Theme.Viewer,Margin=Padding.Empty,Visible=false};
    readonly Label peerLabel=new(){AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(0,0,12,0),ForeColor=Theme.Text};
    readonly Label remoteStats=new(){
        AutoSize=false,Dock=DockStyle.Fill,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
        ForeColor=Theme.Muted,Margin=new Padding(0,0,8,0)
    };
    readonly ActionButton monitorButton=new(){Name="MonitorDropdown",AccessibleName="Επιλογή οθόνης",AutoSize=true,Visible=false};
    readonly ActionButton viewButton=new(){Name="ViewDropdown",AccessibleName="Προβολή εικόνας",AutoSize=true,Text="Προσαρμογή  ▾"};
    readonly ActionButton sessionQualityButton=new(){Name="SessionQualityDropdown",AccessibleName="Προφίλ ποιότητας",AutoSize=true};
    readonly ContextMenuStrip monitorMenu=new(),viewMenu=new();
    static readonly string[] ViewModes=["Προσαρμογή","Πραγματικό μέγεθος (100%)","Κάλυψη"];
    static readonly string[] ShortQualityModes=["Αυτόματη","Ταχύτητα 720p","Ισορροπημένη","Ευκρίνεια"];
    int viewerMode;
    readonly ActionButton streamOptionsButton=new(){Name="LiveStreamOptionsButton",Text="Ρυθμίσεις ροής ▾",AccessibleName="Ρυθμίσεις ροής",AutoSize=true};
    readonly ActionButton remoteStop=new(){Name="SessionDisconnect",Text="Αποσύνδεση",AutoSize=true,BackColor=Theme.Danger};

    readonly ToolTip monitorTips=new();
    MonitorInfo[] remoteMonitors=[];
    int requestedMonitor,requestedMonitorEpoch,presentedMonitorEpoch=-1;
    static readonly string[] Modes=["Αυτόματη","Ταχύτητα 720p","Ισορροπημένη 900p","Ευκρίνεια έως 1080p"];
    Form? accessNotice;
    NotifyIcon? appTray;
    ContextMenuStrip? appTrayMenu;
    bool exitRequested;
    int displayedCursor=-1;
    ToolStripItem? activeNoticeItem,trayStatusItem,trayDisconnectItem,trayPauseItem,trayResumeItem;
    bool fullscreen;
    Rectangle windowedBounds;
    FormWindowState windowedState;
    TableLayoutPanel? mainLayout;
    Control? homePanel;
    readonly ActionButton fullscreenButton=new() { Text = "Πλήρης οθόνη (F11)", AutoSize = true, Visible = false };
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
        ClientSize=new Size(800,510);MinimumSize=new Size(450,550);
        var layout=new TableLayoutPanel{
            Name="MainContent",AutoScroll=true,Dock=DockStyle.Fill,Padding=HomeInsets,Margin=Padding.Empty,
            ColumnCount=1,RowCount=3
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        mainLayout=layout;
        var home=new TableLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=2,Margin=Padding.Empty
        };
        home.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        home.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        home.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        homePanel=home;
        layout.Controls.Add(home,0,0);
        var heading=CreateHomeHeading();
        home.Controls.Add(heading,0,0);
        home.Controls.Add(CreateHomeWorkspace(heading),0,1);
        layout.Controls.Add(remoteBar,0,1);

        BuildSessionToolbar();
        streamMenu=new LiveSessionMenu(ApplyStreamOptions,SetStreamVolume);
        streamMenu.Closed+=(_,_)=>{
            if(CanControl&&IsHandleCreated&&!Disposing)
                BeginInvoke((Action)(()=>{if(CanControl&&screen.CanFocus)screen.Focus();}));
        };
        streamOptionsButton.Click+=(_,_)=>OpenStreamSettings();
        monitorTips.SetToolTip(streamOptionsButton,"Ρυθμίσεις εικόνας, ήχου και μετρήσεις (F9)");
        viewport.Controls.Add(screen);viewport.Controls.Add(desktopPaused);layout.Controls.Add(viewport,0,2);
        viewport.Resize+=(_,_)=>{if(CanControl&&screen.ViewMode==1)ConfigureViewport();};
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updates.RowStyles.Add(new RowStyle(SizeType.Absolute,1));
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var footerRule=new Panel{Dock=DockStyle.Fill,BackColor=Theme.Line,Margin=Padding.Empty};
        updates.Controls.Add(footerRule,0,0);
        updates.SetColumnSpan(footerRule,2);
        update.Anchor=AnchorStyles.Left;
        update.Margin=new Padding(0,4,0,0);
        updates.Controls.Add(update,0,1);
        var version=Theme.Caption("v"+Updater.Current.ToString(3),9);
        version.Anchor=AnchorStyles.Right;
        version.Margin=new Padding(0,4,0,0);
        updates.Controls.Add(version,1,1);
        updates.Controls.Add(updateProgress,0,2);
        updates.SetColumnSpan(updateProgress,2);
        update.Click+=async (_,_)=>await CheckUpdatesAsync();

        // Resize or scroll the home content independently of the updater.
        var windowLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};
        windowLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        windowLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        windowLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        windowLayout.Controls.Add(layout,0,0);
        windowLayout.Controls.Add(updates,0,1);
        Controls.Add(windowLayout);
        ResumeLayout(true);
        fullscreenButton.Click += (_,_) => ToggleFullscreen();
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
        timer.Tick += (_,_) => { if(CanControl && Visible && WindowState!=FormWindowState.Minimized) { PresentLatestDesktop(); PresentRemoteCursor(); UpdateStreamStats(); } };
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

    TableLayoutPanel CreateHomeHeading()
    {
        var heading=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Margin=new Padding(0,0,0,18)};
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var brand=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty,Anchor=AnchorStyles.Left};
        var brandTitle=Theme.Caption("FlameSupport",23,true);
        brandTitle.Margin=Padding.Empty;
        brand.Controls.Add(new FlameMark());
        brand.Controls.Add(brandTitle);
        settings.Anchor=AnchorStyles.Right;
        settings.Margin=Padding.Empty;
        heading.Controls.Add(brand,0,0);
        heading.Controls.Add(settings,1,0);
        return heading;
    }

    TableLayoutPanel CreateHomeWorkspace(Control heading)
    {
        var connection=CreateConnectionPanel();
        var device=CreateDevicePanel();
        var deviceTitle=device.Controls.OfType<Label>().Single(label=>label.Name=="DeviceHeading");
        var connectionTitle=connection.Controls.OfType<Label>().Single(label=>label.Name=="ConnectionHeading");
        var deviceRule=device.GetControlFromPosition(0,2)!;
        var profile=connection.GetControlFromPosition(0,5)!;

        void ApplyDensity(bool wide)
        {
            heading.Margin=new Padding(0,0,0,wide?22:8);
            deviceTitle.Visible=wide;
            device.Padding=wide?new Padding(18,18,18,16):new Padding(12,5,12,5);
            deviceRule.Margin=wide?new Padding(0,11,0,6):new Padding(0,5,0,3);
            connection.Padding=wide?new Padding(18,16,19,15):new Padding(10,6,10,6);
            connectionTitle.Margin=new Padding(0,0,0,wide?13:6);
            profile.Margin=new Padding(0,0,0,wide?10:7);
            foreach(var field in connection.Controls.OfType<Surface>()){
                field.Margin=new Padding(0,0,0,wide?13:6);
                field.Padding=wide?new Padding(13,10,13,10):new Padding(13,7,13,7);
            }
        }
        var workspace=new Surface(1){
            Name="HomeWorkspace",RowCount=2,Margin=Padding.Empty,Padding=new Padding(8),CornerRadius=16
        };
        workspace.Controls.Add(device,0,0);
        workspace.Controls.Add(connection,0,1);
        device.Margin=new Padding(0,0,0,5);
        ApplyDensity(false);

        void Arrange()
        {
            bool wide=workspace.ClientSize.Width>=620*DeviceDpi/96;
            if(wide==(workspace.ColumnCount==2))return;

            workspace.SuspendLayout();
            if(wide){
                workspace.ColumnCount=2;
                workspace.SetCellPosition(device,new TableLayoutPanelCellPosition(1,0));
                workspace.SetCellPosition(connection,new TableLayoutPanelCellPosition(0,0));
                workspace.RowCount=1;
                workspace.ColumnStyles.Clear();
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,57));
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,43));
                device.Dock=DockStyle.Fill;
                device.Margin=Padding.Empty;
                connection.Margin=new Padding(0,0,8,0);
            }else{
                workspace.RowCount=2;
                workspace.SetCellPosition(connection,new TableLayoutPanelCellPosition(0,1));
                workspace.SetCellPosition(device,new TableLayoutPanelCellPosition(0,0));
                workspace.ColumnCount=1;
                workspace.ColumnStyles.Clear();
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                device.Dock=DockStyle.Top;
                device.Margin=new Padding(0,0,0,5);
                connection.Margin=Padding.Empty;
            }
            ApplyDensity(wide);
            device.TabIndex=wide?1:0;
            connection.TabIndex=wide?0:1;
            workspace.ResumeLayout(true);
        }

        workspace.SizeChanged+=(_,_)=>Arrange();
        return workspace;
    }

    Surface CreateConnectionPanel()
    {
        var connect=new Surface(1){
            Name="ConnectionForm",RowCount=7,Padding=new Padding(19,15,19,16),Margin=Padding.Empty,Frameless=true
        };
        for(int i=0;i<6;i++)connect.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        connect.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
        var title=Theme.Caption("Σύνδεση σε άλλο PC",17,true);
        title.Name="ConnectionHeading";
        title.Margin=new Padding(0,0,0,13);
        connect.Controls.Add(title,0,0);
        connect.Controls.Add(Theme.Caption("ID υπολογιστή",9,true),0,1);
        targetId.PlaceholderText="123 456 789";
        connect.Controls.Add(Theme.Input(targetId,"ID υπολογιστή"),0,2);
        connect.Controls.Add(Theme.Caption("Κωδικός πρόσβασης",9,true),0,3);
        remotePassword.PlaceholderText="";
        connect.Controls.Add(Theme.Input(remotePassword,"Κωδικός πρόσβασης"),0,4);

        var profile=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=1,Margin=new Padding(0,0,0,10)};
        profile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        profile.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        try{if(Registry.GetValue(RegistryPath,"Quality",0) is int q && q is >=0 and <=3)qualityMode=q;}catch{}
        var qualityLabel=Theme.Caption("Ποιότητα εικόνας",9);
        qualityLabel.Anchor=AnchorStyles.Left;
        qualityLabel.Margin=Padding.Empty;
        profileButton.Text=ProfileLabel(qualityMode);
        profileButton.Margin=Padding.Empty;
        profileButton.Anchor=AnchorStyles.Right;
        InitializeQualityMenu();
        profileButton.Click+=(_,_)=>qualityMenu.Show(profileButton,new Point(0,profileButton.Height));
        profile.Controls.Add(qualityLabel,0,0);
        profile.Controls.Add(profileButton,1,0);
        connect.Controls.Add(profile,0,5);

        join.BackColor=Theme.Accent;
        join.Font=new Font("Segoe UI Semibold",11);
        join.Dock=DockStyle.None;
        join.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        join.Margin=Padding.Empty;
        join.Height=44;
        join.MinimumSize=new Size(0,44);
        join.MaximumSize=new Size(0,44);
        connect.Controls.Add(join,0,6);
        return connect;
    }

    Surface CreateDevicePanel()
    {
        var local=new Surface(1){
            Name="DevicePanel",RowCount=4,Padding=new Padding(18,15,18,16),Margin=Padding.Empty,
            BackColor=Theme.Device,CornerRadius=10
        };
        for(int i=0;i<4;i++)local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title=Theme.Caption("Αυτός ο υπολογιστής",12,true);
        title.Name="DeviceHeading";
        title.Margin=new Padding(0,0,0,11);
        local.Controls.Add(title,0,0);

        var idRow=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var idLabel=Theme.Caption("Το ID μου",9);
        idLabel.Margin=new Padding(0,0,0,1);
        idRow.Controls.Add(idLabel,0,0);
        ownId.Font=new Font("Consolas",22);
        ownId.BackColor=Theme.Device;
        ownId.ForeColor=Theme.Accent;
        ownId.BorderStyle=BorderStyle.None;
        ownId.TabStop=false;
        ownId.Margin=Padding.Empty;
        ownId.AccessibleName="Το ID μου";
        copy.Anchor=AnchorStyles.Right;
        copy.Margin=new Padding(6,0,0,0);
        monitorTips.SetToolTip(copy,"Αντιγραφή του ID");
        idRow.Controls.Add(ownId,0,1);
        idRow.Controls.Add(copy,1,0);
        idRow.SetRowSpan(copy,2);
        local.Controls.Add(idRow,0,1);
        local.Controls.Add(new Panel{Dock=DockStyle.Top,Height=1,BackColor=Theme.Line,Margin=new Padding(0,11,0,6)},0,2);

        var actions=new FlowLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty
        };
        stop.BackColor=Theme.Danger;
        actions.Controls.AddRange(new Control[]{stop,resume,retry});
        status.ForeColor=Theme.Muted;
        status.Margin=new Padding(0,3,0,0);
        status.TextChanged+=(_,_)=>status.ForeColor=status.Text.StartsWith("Online",StringComparison.Ordinal)
            ?Theme.Ready:status.Text.StartsWith("Απορρίφθηκε",StringComparison.Ordinal)||
                status.Text.StartsWith("Αδυναμία",StringComparison.Ordinal)?Theme.Error:Theme.Muted;

        var sessionPanel=new TableLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=2,Margin=Padding.Empty
        };
        sessionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        sessionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionPanel.Controls.Add(actions,0,0);
        sessionPanel.Controls.Add(status,0,1);
        sessionPanel.SizeChanged+=(_,_)=>{
            int width=sessionPanel.ClientSize.Width;
            if(width>24&&status.MaximumSize.Width!=width)status.MaximumSize=new Size(width,0);
        };
        local.Controls.Add(sessionPanel,0,3);
        return local;
    }

    static string ProfileLabel(int mode)=>Modes[mode]+"  ▾";

    async Task SetQualityAsync(int mode)
    {
        if(qualityMode!=mode){
            qualityMode=mode;
            profileButton.Text=ProfileLabel(mode);
            sessionQualityButton.Text=ShortQualityModes[mode]+"  ▾";
            try{Registry.SetValue(RegistryPath,"Quality",mode,RegistryValueKind.DWord);}catch{}
            if(CanControl&&session?.StreamV2==true)await SafeSend(new Packet("quality",Quality:mode));
        }
        if(CanControl)screen.Focus();
    }

    void InitializeQualityMenu()
    {
        Theme.StyleMenu(qualityMenu);
        for(int i=0;i<Modes.Length;i++){
            int mode=i;
            var item=new ToolStripMenuItem(Modes[i]);
            item.Click+=async (_,_)=>await SetQualityAsync(mode);
            qualityMenu.Items.Add(item);
        }
        qualityMenu.Opening+=(_,_)=>{
            for(int i=0;i<qualityMenu.Items.Count;i++)
                if(qualityMenu.Items[i] is ToolStripMenuItem item)item.Checked=qualityMode==i;
        };
        qualityMenu.Closed+=(_,_)=>{
            if(CanControl&&IsHandleCreated&&!Disposing)
                BeginInvoke((Action)(()=>{if(CanControl&&screen.CanFocus)screen.Focus();}));
        };
        profileButton.ContextMenuStrip=qualityMenu;
    }

    protected override void Dispose(bool disposing)
    {
        // WinForms still uses the menu handle after Closed returns on an item click.
        if(disposing){streamMenu?.Dispose();qualityMenu.Dispose();viewMenu.Dispose();monitorMenu.Dispose();}
        base.Dispose(disposing);
    }
    void BuildSessionToolbar()
    {
        remoteBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var heading=new TableLayoutPanel{
            Name="SessionHeading",Dock=DockStyle.Top,AutoSize=true,ColumnCount=3,RowCount=1,
            Margin=Padding.Empty,Padding=new Padding(12,6,12,6),BackColor=Theme.Device
        };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        remoteStop.Anchor=AnchorStyles.Right;
        remoteStop.Margin=Padding.Empty;
        remoteStop.Click+=(_,_)=>End("Η σύνδεση τερματίστηκε.");
        status.TextChanged+=(_,_)=>{
            remoteStats.Text=status.Text;
            if(remoteBar.Visible)monitorTips.SetToolTip(remoteStats,status.Text);
        };
        heading.Controls.Add(peerLabel,0,0);
        heading.Controls.Add(remoteStats,1,0);
        heading.Controls.Add(remoteStop,2,0);
        remoteBar.Controls.Add(heading,0,0);

        var actions=new FlowLayoutPanel{
            Name="SessionActions",Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            Margin=Padding.Empty,Padding=new Padding(10,4,8,4),WrapContents=true,BackColor=Theme.Card
        };
        actions.Controls.AddRange([monitorButton,viewButton,sessionQualityButton,streamOptionsButton,fullscreenButton]);
        remoteBar.Controls.Add(actions,0,1);
        sessionQualityButton.Text=ShortQualityModes[qualityMode]+"  ▾";
        sessionQualityButton.Click+=(_,_)=>qualityMenu.Show(sessionQualityButton,new Point(0,sessionQualityButton.Height));
        monitorTips.SetToolTip(fullscreenButton,"Πλήρης οθόνη (F11)");

        for(int i=0;i<ViewModes.Length;i++){
            int mode=i;
            var item=new ToolStripMenuItem(ViewModes[i]);
            item.Click+=(_,_)=>{
                viewerMode=mode;
                viewButton.Text=(mode==1?"100%":ViewModes[mode])+"  ▾";
                ConfigureViewport();
            };
            viewMenu.Items.Add(item);
        }
        viewMenu.Opening+=(_,_)=>{
            for(int i=0;i<viewMenu.Items.Count;i++)
                if(viewMenu.Items[i] is ToolStripMenuItem item)item.Checked=i==viewerMode;
        };
        foreach(var (button,menu) in new[]{(monitorButton,monitorMenu),(viewButton,viewMenu)}){
            Theme.StyleMenu(menu);
            button.Click+=(_,_)=>menu.Show(button,new Point(0,button.Height));
            menu.Closed+=(_,_)=>{
                if(CanControl&&IsHandleCreated&&!Disposing)
                    BeginInvoke((Action)(()=>{if(CanControl&&screen.CanFocus)screen.Focus();}));
            };
        }
    }

    void InitializeAppTray()
    {
        if(appTray!=null||closing)return;
        var menu=new ContextMenuStrip();
        Theme.StyleMenu(menu);
        trayStatusItem=menu.Items.Add("FlameSupport");trayStatusItem.Enabled=false;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Άνοιγμα FlameSupport",null,(_,_)=>RestoreApp());
        activeNoticeItem=menu.Items.Add("Εμφάνιση ενεργής σύνδεσης",null,(_,_)=>RestoreAccessNotice());
        trayDisconnectItem=menu.Items.Add("Αποσύνδεση τώρα",null,(_,_)=>{
            if(session!=null&&!listening)End("Η σύνδεση τερματίστηκε.");
        });
        trayPauseItem=menu.Items.Add("Παύση εισερχόμενης πρόσβασης",null,(_,_)=>{
            paused=true;if(session is {Host:true})End("Η πρόσβαση διακόπηκε.");UpdateButtons();
        });
        trayResumeItem=menu.Items.Add("Ενεργοποίηση πρόσβασης",null,(_,_)=>{
            paused=false;UpdateButtons();_=ListenAsync();
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Έξοδος FlameSupport",null,(_,_)=>{exitRequested=true;BeginInvoke((Action)Close);});
        var tray=new NotifyIcon{Icon=FlameMark.AppIcon,Text="FlameSupport",ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>RestoreApp();appTray=tray;appTrayMenu=menu;
        menu.Opening+=(_,_)=>RefreshTray();
        RefreshTray();
    }
    internal static string TrayState(bool incoming,bool outgoing,bool paused,bool configured,bool listening)=>
        incoming?"Ενεργή εισερχόμενη σύνδεση":outgoing?"Ενεργή εξερχόμενη σύνδεση":
        paused?"Πρόσβαση σε παύση":!configured?"Πρόσβαση απενεργοποιημένη":
        listening?"Διαθέσιμο για σύνδεση":"Αναμονή σύνδεσης στον server";

    void RefreshTray()
    {
        if(appTray==null||closing)return;
        bool incoming=accepted&&session is {Host:true};
        bool outgoing=CanControl;
        string state=TrayState(incoming,outgoing,paused,Configured,listening&&session?.Socket.State==WebSocketState.Open);
        if(trayStatusItem!=null)trayStatusItem.Text=state;
        if(activeNoticeItem!=null)activeNoticeItem.Available=incoming;
        if(trayDisconnectItem!=null)trayDisconnectItem.Available=session!=null&&!listening;
        if(trayPauseItem!=null)trayPauseItem.Available=Configured&&!paused;
        if(trayResumeItem!=null)trayResumeItem.Available=Configured&&paused;
        var icon=incoming?SystemIcons.Shield:FlameMark.AppIcon;
        if(!ReferenceEquals(appTray.Icon,icon))appTray.Icon=icon;
        string tip="FlameSupport — "+state;
        if(appTray.Text!=tip)appTray.Text=tip;
    }
    internal void RestoreFromTray()=>RestoreApp();
    void RestoreApp(){if(closing||IsDisposed)return;Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;Activate();}
    void RestoreAccessNotice(){if(accepted&&session is {Host:true}&&accessNotice is {IsDisposed:false} notice){notice.WindowState=FormWindowState.Normal;notice.Activate();}}

    bool CanControl => session is { Host:false, Authenticated:true } && accepted;
    bool Configured => localPassword.Length is >=12 and <=256;
    void LoadSettings()
    {
        try{allowSystemAudio=Registry.GetValue(RegistryPath,"AllowSystemAudio",0) is 1;}catch{}
        try {
            var stored=Registry.GetValue(RegistryPath,"PrivateSettingsV3",null) as byte[];
            if(stored==null||stored.Length==0)return;
            var bytes=ProtectedData.Unprotect(stored,null,DataProtectionScope.CurrentUser);
            try {
                var value=System.Text.Json.JsonSerializer.Deserialize<AccessSettings>(bytes);
                if(value==null||!AccessSettings.TryRead(value,out var peers))throw new InvalidDataException();
                allowedPeers=peers;localPassword=value.Password;
                if(peers.Count==1)targetId.Text=DeviceDirectory.Format(peers.Keys.First());
            }finally{CryptographicOperations.ZeroMemory(bytes);}
        }catch{allowedPeers.Clear();localPassword="";status.Text="Οι τοπικές ρυθμίσεις χρειάζονται επαναφορά.";}
    }
    void SaveSettings(Dictionary<string,string> peers,string password)
    {
        // Preserve the legacy first pinned peer so a downgrade stays restricted.
        var first=peers.FirstOrDefault();
        var value=new AccessSettings(first.Key??"",first.Value??"",password,peers);
        var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value);
        try{Registry.SetValue(RegistryPath,"PrivateSettingsV3",ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser),RegistryValueKind.Binary);}
        finally{CryptographicOperations.ZeroMemory(bytes);}
        allowedPeers=new Dictionary<string,string>(peers,StringComparer.Ordinal);localPassword=password;
    }
    string OnlineStatus()=>allowedPeers.Count==0?"Online":allowedPeers.Count==1
        ?"Online • Μόνο "+DeviceDirectory.Format(allowedPeers.Keys.First()):$"Online • {allowedPeers.Count} επιτρεπόμενα ID";
    void UpdateButtons()
    {
        bool idle=!busy&&(session==null||listening);
        bool registered=directory.Id!=null;
        retry.Visible=!registered&&!busy; retry.Enabled=idle;
        copy.Enabled=registered;
        settings.Enabled=idle&&startupCodecCancel==null;
        updates.Visible=!accepted;
        update.Enabled=idle&&startupCodecCancel==null;
        join.Enabled=registered&&idle&&startupCodecCancel==null;
        targetId.Enabled=remotePassword.Enabled=idle;
        profileButton.Enabled=idle;
        stop.Visible=session!=null&&!listening;
        fullscreenButton.Visible=CanControl;
        sessionQualityButton.Enabled=CanControl&&session?.StreamV2==true;
        streamOptionsButton.Enabled=CanControl;
        resume.Visible=paused&&Configured&&session==null&&!busy;
        RefreshTray();
    }
    async Task RegisterAsync()
    {
        if(busy||closing||directory.Id!=null)return;
        busy=true; UpdateButtons();
        try {
            status.Text="Σύνδεση στον server…";
            bool registered=await directory.RegisterAsync();
            if(closing||IsDisposed)return;
            if(!registered) { status.Text="Αποτυχία εγγραφής. Πάτα Επανάληψη."; return; }
            ownId.Text=DeviceDirectory.Format(directory.Id!);
            status.Text=Configured?"Online":"Online • Όρισε πρόσβαση στις Ρυθμίσεις.";
        } catch(Exception ex) { if(!closing&&!IsDisposed)status.Text="Αδυναμία σύνδεσης: "+ex.Message; }
        finally { busy=false; if(!closing&&!IsDisposed)UpdateButtons(); }
        _=ListenAsync();
    }
    internal void SetUpdateProgress(string? text)
    {
        updateProgress.Text=text??string.Empty;
        updateProgress.Visible=text!=null;
    }

    internal async Task PrepareCodecOnStartupAsync()
    {
        bool alreadyInstalled=AvcAddon.IsInstalled;
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        startupCodecCancel=cancel;
        UpdateButtons();
        SetUpdateProgress("Προετοιμασία H.264…");
        var progress=new Progress<int>(value=>{
            if(ReferenceEquals(startupCodecCancel,cancel)&&!closing&&!IsDisposed)
                SetUpdateProgress(value<100?$"Λήψη H.264 · {value}%":"Εγκατάσταση H.264…");
        });
        bool completed=false;
        try{
            if(!alreadyInstalled){
                await AvcAddon.InstallAsync(((IProgress<int>)progress).Report,cancel.Token);
                StreamTrace.Write("H264 add-on installed at startup");
            }
            completed=AvcAddon.IsInstalled;
            await Avc444.PrepareAsync(cancel.Token);
        }catch(Exception ex){
            StreamTrace.Write("H264 startup preparation failed: "+ex.GetType().Name+" "+ex.Message);
        }finally{
            startupCodecCancel=null;
            if(!closing&&!IsDisposed){
                if(closeAfterCancel){exitRequested=true;Close();}
                else{
                    SetUpdateProgress(completed?null:"Η λήψη H.264 απέτυχε. Δοκίμασε από τις Ρυθμίσεις.");
                    UpdateButtons();
                    _=ListenAsync();
                }
            }
        }
    }

    async Task CheckUpdatesAsync()
    {
        if(busy||closing||startupCodecCancel!=null||(session!=null&&!listening))return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        updateCancel=cancel;
        busy=true;
        if(listening)End("Προσωρινή παύση πρόσβασης");
        UpdateButtons();
        bool restart=false;
        try{
            SetUpdateProgress("Έλεγχος για νέα έκδοση…");
            // Fail open on an unavailable release service rather than block normal startup.
            using var check=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            check.CancelAfter(TimeSpan.FromSeconds(10));
            var release=await Updater.CheckAsync(check.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if(release==null){
                if(!closeAfterCancel)MessageBox.Show(this,"Έχεις την τελευταία έκδοση.","FlameSupport",
                    MessageBoxButtons.OK,MessageBoxIcon.Information);
            }else if(!closeAfterCancel && MessageBox.Show(this,Updater.ConfirmationText(release.Version),
                "FlameSupport — Ενημέρωση",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                cancel.Token.ThrowIfCancellationRequested();
                restart=await Updater.InstallAsync(release,SetUpdateProgress,cancel.Token);
            }
        }catch(Exception ex){
            StreamTrace.Write("update failed: "+ex.GetType().Name+" "+ex.Message);
            if(!closeAfterCancel)MessageBox.Show(this,"Η ενημέρωση δεν ολοκληρώθηκε. "+ex.Message,
                "FlameSupport",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{
            updateCancel=null;busy=false;SetUpdateProgress(null);UpdateButtons();
        }
        if(restart||closeAfterCancel){exitRequested=true;Close();return;}
        if(!Configured||paused)status.Text=directory.Id==null?"Εκτός σύνδεσης":"Online • Εισερχόμενη πρόσβαση κλειστή";
        _=ListenAsync();
    }

    void OpenSettings()
    {
        if(busy||startupCodecCancel!=null||(session!=null&&!listening))return;
        busy=true;if(listening)End("Ρυθμίσεις");UpdateButtons();
        try{
            using var form=new Form{Text="FlameSupport — Ρυθμίσεις",ClientSize=new Size(490,590),
                StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,MinimizeBox=false,Font=Font,BackColor=Theme.Night,ForeColor=Theme.Text};
            form.HandleCreated+=(_,_)=>WindowChrome.Apply(form);
            var box=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(22),FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
            var pass=new TextBox{Width=420,Text=localPassword,UseSystemPasswordChar=true,MaxLength=256,PlaceholderText="Κωδικός (12+ χαρακτήρες)"};
            var show=new CheckBox{Text="Εμφάνιση κωδικού",AutoSize=true};
            show.CheckedChanged+=(_,_)=>pass.UseSystemPasswordChar=!show.Checked;
            var any=new CheckBox{Text="Να επιτρέπεται οποιοδήποτε ID με τον σωστό κωδικό",AutoSize=true,Checked=allowedPeers.Count==0};
            var ids=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Width=420,Height=110,MaxLength=1024,BackColor=Theme.Field,ForeColor=Color.White,
                Text=string.Join(Environment.NewLine,allowedPeers.Keys.Select(DeviceDirectory.Format)),Enabled=!any.Checked};
            any.CheckedChanged+=(_,_)=>ids.Enabled=!any.Checked;
            var hint=new Label{Text="Ένα ID ανά γραμμή. Έως 16 υπολογιστές.",AutoSize=true,ForeColor=Theme.Muted};
            var save=new ActionButton{Text="Αποθήκευση",AutoSize=true,BackColor=Theme.Accent};
            var remove=new ActionButton{Text="Απενεργοποίηση πρόσβασης",AutoSize=true,Visible=Configured,BackColor=Theme.Danger};
            box.Controls.Add(Theme.Caption("Πρόσβαση σε αυτό το PC",17,true));
            box.Controls.Add(Theme.Caption("Κωδικός πρόσβασης",10,true));
            var field=Theme.Input(pass,"Κωδικός πρόσβασης");field.Dock=DockStyle.None;field.AutoSize=false;field.Size=new Size(420,49);
            box.Controls.Add(field);box.Controls.Add(show);
            box.Controls.Add(Theme.Caption("Επιτρεπόμενα ID",12,true));box.Controls.Add(any);
            var idField=Theme.Input(ids,"Επιτρεπόμενα ID");idField.Dock=DockStyle.None;idField.AutoSize=false;idField.Size=new Size(420,122);
            box.Controls.Add(idField);box.Controls.Add(hint);
            var codec=new ActionButton{Text=AvcAddon.IsInstalled?"Κωδικοποιητής H.264 εγκατεστημένος":"Εγκατάσταση κωδικοποιητή H.264",
                AutoSize=true,Enabled=!AvcAddon.IsInstalled};
            var audioAllowed=new CheckBox{Text="Να επιτρέπεται η μετάδοση ήχου συστήματος",AutoSize=true,Checked=allowSystemAudio};
            audioAllowed.CheckedChanged+=(_,_)=>{
                if(audioAllowed.Checked==allowSystemAudio)return;
                try{
                    Registry.SetValue(RegistryPath,"AllowSystemAudio",audioAllowed.Checked?1:0,RegistryValueKind.DWord);
                    allowSystemAudio=audioAllowed.Checked;
                }catch(Exception ex){
                    audioAllowed.Checked=allowSystemAudio;
                    MessageBox.Show(form,"Η ρύθμιση ήχου δεν αποθηκεύτηκε. "+ex.Message);
                }
            };
            box.Controls.Add(save);box.Controls.Add(remove);box.Controls.Add(audioAllowed);box.Controls.Add(codec);
            form.Controls.Add(box);form.AcceptButton=save;
            bool saving=false;
            CancellationTokenSource? codecDownload=null;
            form.FormClosing+=(_,e)=>{
                if(saving)e.Cancel=true;
                codecDownload?.Cancel();
            };
            codec.Click+=async (_,_)=>{
                if(saving)return;
                if(MessageBox.Show(form,"Λήψη του πρόσθετου FFmpeg για H.264 (περίπου 87 MB) από το GitHub;","Κωδικοποιητής H.264",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(4));
                codecDownload=cancel;saving=true;box.Enabled=false;
                var progress=new Progress<int>(value=>{
                    if(!form.IsDisposed&&ReferenceEquals(codecDownload,cancel))
                        codec.Text=value<100?$"Λήψη κωδικοποιητή H.264 · {value}%":"Εγκατάσταση κωδικοποιητή H.264…";
                });
                try{
                    await AvcAddon.InstallAsync(((IProgress<int>)progress).Report,cancel.Token);
                    SetUpdateProgress(null);
                    if(!Avc444.NeedsRestart)Avc444.WarmUp();
                    MessageBox.Show(form,Avc444.NeedsRestart
                        ?"Το πρόσθετο εγκαταστάθηκε. Βγες από το FlameSupport από το εικονίδιο δίπλα στο ρολόι και άνοιξέ το ξανά."
                        :"Ο κωδικοποιητής εγκαταστάθηκε. Κλείσε τις Ρυθμίσεις και δοκίμασε ξανά τη σύνδεση.",
                        "Κωδικοποιητής H.264",MessageBoxButtons.OK,MessageBoxIcon.Information);
                }catch(OperationCanceledException)when(cancel.IsCancellationRequested){
                    codec.Text="Εγκατάσταση κωδικοποιητή H.264";
                }catch(Exception ex){
                    StreamTrace.Write("H264 add-on install failed: "+ex.GetType().Name+" "+ex.Message);
                    MessageBox.Show(form,"Η εγκατάσταση του H.264 δεν ολοκληρώθηκε. "+ex.Message,
                        "Κωδικοποιητής H.264",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }finally{
                    codecDownload=null;saving=false;box.Enabled=true;
                    codec.Enabled=!AvcAddon.IsInstalled;
                    codec.Text=codec.Enabled?"Εγκατάσταση κωδικοποιητή H.264":"Κωδικοποιητής H.264 εγκατεστημένος";
                }
            };
            save.Click+=async (_,_)=>{
                if(saving)return;
                string password=pass.Text;
                if(password.Trim().Length<12){MessageBox.Show(form,"Χρειάζονται τουλάχιστον 12 χαρακτήρες.");return;}
                string[] selected;
                try{selected=any.Checked?[]:AccessSettings.ParseIds(ids.Text,directory.Id);}
                catch(ArgumentException ex){MessageBox.Show(form,ex.Message);return;}
                if(MessageBox.Show(form,any.Checked
                    ?"Οποιοδήποτε ID με τον σωστό κωδικό θα έχει πρόσβαση χωρίς νέα αποδοχή. Συνέχεια;"
                    :$"Μόνο τα {selected.Length} επιλεγμένα ID με τον σωστό κωδικό θα έχουν πρόσβαση. Συνέχεια;",
                    "Πρόσβαση με κωδικό",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                saving=true;box.Enabled=false;save.Text="Έλεγχος ID…";
                try{
                    var peers=new Dictionary<string,string>(StringComparer.Ordinal);
                    // Resolve and pin every new peer. Existing trusted keys are not silently changed.
                    foreach(var id in selected){
                        if(allowedPeers.TryGetValue(id,out var key))peers.Add(id,key);
                        else peers.Add(id,await directory.LookupAsync(id));
                    }
                    SaveSettings(peers,password);paused=false;saving=false;form.Close();
                }catch(Exception ex){MessageBox.Show(form,"Δεν αποθηκεύτηκαν οι αλλαγές. "+ex.Message);}
                finally{saving=false;if(!form.IsDisposed){box.Enabled=true;save.Text="Αποθήκευση";}}
            };
            remove.Click+=(_,_)=>{
                try{
                    Registry.SetValue(RegistryPath,"PrivateSettingsV3",Array.Empty<byte>(),RegistryValueKind.Binary);
                    allowedPeers.Clear();localPassword="";paused=true;form.Close();
                }catch(Exception ex){MessageBox.Show(form,ex.Message);}
            };
            form.ShowDialog(this);
        }finally{busy=false;UpdateButtons();}
        status.Text=Configured?(paused?"Πρόσβαση σε παύση":OnlineStatus()):"Εισερχόμενη πρόσβαση κλειστή";
        _=ListenAsync();
    }
    async Task JoinAsync()
    {
        if(busy||startupCodecCancel!=null||(session!=null&&!listening)||directory.Id==null)return;
        if(Environment.TickCount64<nextJoinAt){status.Text=$"Προσωρινός περιορισμός · {Math.Ceiling((nextJoinAt-Environment.TickCount64)/1000.0):F0}s";return;}
        var id=Normalize(targetId.Text);
        if(!DeviceDirectory.ValidId(id)||id==directory.Id){status.Text="Γράψε ένα έγκυρο ID άλλου PC.";return;}
        var pass=remotePassword.Text;
        if(pass.Length<12){status.Text="Συμπλήρωσε τον κωδικό του άλλου PC.";remotePassword.Focus();return;}
        if(listening)End("Σύνδεση…");
        remotePassword.Clear();
        await StartAsync(false,pass,id);
    }
    async Task ListenAsync()
    {
        if(closing||paused||busy||startupCodecCancel!=null||session!=null||directory.Id==null||!Configured||!disconnecting.IsCompleted||Environment.TickCount64<nextListenAt)return;
        await StartAsync(true,localPassword,directory.Id);
    }
    async Task StartAsync(bool asHost,string password,string hostId)
    {
        if(session!=null||busy||closing)return;
        Session? current=null;
        try {
            if(directory.Id==null||(asHost&&!Configured))return;
            bounds=Screen.PrimaryScreen?.Bounds??throw new Exception("No display.");
            var previousClose=disconnecting;
            long relayStarted=Stopwatch.GetTimestamp();
            string role=asHost?"host":"viewer";
            using var relayDeadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            for(int attempt=0;;attempt++){
                current=new Session("direct/"+hostId,asHost);
                session=current;accepted=false;listening=asHost;UpdateButtons();
                if(attempt==0)status.Text=asHost?"Ενεργοποίηση πρόσβασης…":"Σύνδεση στον server…";
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(current.Token,relayDeadline.Token);
                try{
                    await previousClose.WaitAsync(deadline.Token);
                    await directory.ConnectAsync(current,hostId,deadline.Token);
                    break;
                }catch(Exception ex) when(session==current && !deadline.IsCancellationRequested && attempt<5 &&
                    DeviceDirectory.RetryableStatus(DeviceDirectory.RelayStatus(ex,current.Socket.HttpStatusCode))){
                    var code=DeviceDirectory.RelayStatus(ex,current.Socket.HttpStatusCode);
                    status.Text=code==System.Net.HttpStatusCode.Conflict
                        ? $"Αναμονή διαθεσιμότητας PC… ({attempt+1}/5)"
                        : $"Επανασύνδεση στον server… ({attempt+1}/5)";
                    await Task.Delay(DeviceDirectory.RetryDelay(attempt),deadline.Token);
                    if(session!=current)return;
                    current.Dispose();
                }
            }
            if(session!=current)return;
            StreamTrace.Write($"connect {role} relay_open_ms={Stopwatch.GetElapsedTime(relayStarted).TotalMilliseconds:F2}");
            if(asHost){hostFailures=0;nextListenAt=0;status.Text=OnlineStatus();RefreshTray();}
            if(!asHost){
                status.Text="Αναμονή απάντησης από το άλλο PC…";
                _=ExpirePendingConnection(current,TimeSpan.FromSeconds(25),
                    "Το άλλο PC δεν ολοκλήρωσε τη σύνδεση. Έλεγξε ότι είναι Online.");
            }
            await ReadLoop(current,password,hostId);
            if(session==current)End(!asHost&&!accepted
                ?"Το άλλο PC έκλεισε τη σύνδεση. Έλεγξε τον κωδικό και τα επιτρεπόμενα ID."
                :"Η σύνδεση τερματίστηκε.");
        } catch(Exception ex) {
            if(session!=current)return;
            var code=DeviceDirectory.RelayStatus(ex,current?.Socket.HttpStatusCode??0);
            bool limited=code==System.Net.HttpStatusCode.TooManyRequests;
            if(limited){
                // Stop automatic retries during server rate limiting, including old servers without Retry-After.
                int seconds=300;
                if(current?.Socket.HttpResponseHeaders is { } headers&&headers.TryGetValue("Retry-After",out var values)&&int.TryParse(values.FirstOrDefault(),out int retry))
                    seconds=Math.Clamp(retry,5,300);
                if(asHost)nextListenAt=Environment.TickCount64+seconds*1000L;
                else nextJoinAt=Environment.TickCount64+seconds*1000L;
                End($"Προσωρινός περιορισμός server · {seconds}s");
            }else{
                if(asHost){hostFailures=Math.Min(hostFailures+1,6);nextListenAt=Environment.TickCount64+Math.Min(60000,2000*(1<<hostFailures));}
                StreamTrace.Write($"connection {(asHost?"host":"viewer")} failed status={(int)code} {ex.GetType().Name}");
                End(code==System.Net.HttpStatusCode.Conflict
                    ? (asHost?"Αναμονή λήξης παλιάς σύνδεσης…":"Το άλλο PC είναι απασχολημένο ή δεν είναι ακόμη διαθέσιμο.")
                    :!asHost&&ex is OperationCanceledException?"Ο server δεν απάντησε έγκαιρα. Δοκίμασε ξανά."
                    :!asHost&&ex is WebSocketException?"Το PC δεν είναι διαθέσιμο. Έλεγξε το ID ή δοκίμασε αργότερα."
                    :ex is CryptographicException?"Απορρίφθηκε: λάθος κωδικός ή μη έγκυρη συσκευή.":"Σύνδεση: "+ex.Message);
            }
        }
    }
    async Task ExpirePendingConnection(Session s,TimeSpan delay,string message)
    {
        try{
            await Task.Delay(delay,s.Token);
            if(session==s&&!accepted){
                StreamTrace.Write($"connection {(s.Host?"host":"viewer")} timed out while waiting for approval");
                End(message);
            }
        }catch(OperationCanceledException){}
    }
    async Task ReadLoop(Session s, string password,string hostId)
    {
        bool helloSent = false;
        bool viewerVideoAvailable=false,viewerAvc444Available=false;
        string? expectedKey=null;
        string role=s.Host?"host":"viewer";
        long relayOpenedAt=Stopwatch.GetTimestamp(),pairedAt=0;
        while (!s.Token.IsCancellationRequested)
        {
            var msg = await s.ReceiveAsync();
            if (session != s || msg == null) return;
            if (msg.Value.Type == WebSocketMessageType.Text)
            {
                var notice=Encoding.UTF8.GetString(msg.Value.Data);
                if(helloSent||!notice.StartsWith("paired:",StringComparison.Ordinal))throw new InvalidDataException();
                var peer=notice[7..];
                if(!DeviceDirectory.ValidId(peer)||peer==directory.Id||(!s.Host&&peer!=hostId))throw new CryptographicException();
                if(s.Host&&allowedPeers.Count!=0&&!allowedPeers.ContainsKey(peer))throw new CryptographicException("Το ID δεν επιτρέπεται.");
                pairedAt=Stopwatch.GetTimestamp();
                StreamTrace.Write($"connect {role} relay_pair_wait_ms={Stopwatch.GetElapsedTime(relayOpenedAt,pairedAt).TotalMilliseconds:F2}");
                helloSent=true;listening=false;UpdateButtons();
                if(s.Host){
                    status.Text="Έλεγχος ταυτότητας καλούντος…";
                    _=ExpirePendingConnection(s,TimeSpan.FromSeconds(25),"Ο καλών δεν ολοκλήρωσε τη σύνδεση.");
                }else status.Text="Έλεγχος ταυτότητας του άλλου PC…";
                long lookupStarted=Stopwatch.GetTimestamp();
                expectedKey=await directory.LookupAsync(peer);
                if(session!=s)return;
                StreamTrace.Write($"connect {role} directory_ms={Stopwatch.GetElapsedTime(lookupStarted).TotalMilliseconds:F2}");
                if(allowedPeers.TryGetValue(peer,out var pinnedKey)&&expectedKey!=pinnedKey)throw new CryptographicException("Η ταυτότητα του PC άλλαξε.");
                s.PeerId=peer;
                await s.SendHandshakeAsync(new Packet("hello", PublicKey: identity.PublicKey, Challenge: s.Challenge, EphemeralKey: s.EphemeralKey));
                continue;
            }
            if (!s.KeysReady)
            {
                if (!helloSent || msg.Value.Data.Length > 4096) throw new CryptographicException();
                var handshake = System.Text.Json.JsonSerializer.Deserialize<Packet>(msg.Value.Data) ?? throw new CryptographicException();
                if (handshake.Type == "hello" && s.PeerKey == null && expectedKey != null && handshake.PublicKey == expectedKey &&
                    handshake.Challenge != null && handshake.EphemeralKey != null)
                {
                    if (Convert.FromBase64String(handshake.Challenge).Length != 32 || handshake.EphemeralKey.Length > 256) throw new CryptographicException();
                    s.PeerKey = handshake.PublicKey; s.PeerChallenge = handshake.Challenge; s.PeerEphemeral = handshake.EphemeralKey;

                    await s.SendHandshakeAsync(new Packet("proof", Signature: identity.Sign(s.Transcript(s.Host, identity.PublicKey))));
                }
                else if (handshake.Type == "proof" && s.PeerKey != null && handshake.Signature != null &&
                    Identity.Verify(Convert.FromBase64String(s.PeerKey), s.Transcript(!s.Host, identity.PublicKey), handshake.Signature))
                {
                    long keyStarted=Stopwatch.GetTimestamp();
                    s.EstablishKeys(password, identity.PublicKey);
                    StreamTrace.Write($"connect {role} key_setup_ms={Stopwatch.GetElapsedTime(keyStarted).TotalMilliseconds:F2} handshake_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2}");
                    // A caller must prove password knowledge before receiving any password-bound ciphertext.
                    if(!s.Host){
                        status.Text="Έλεγχος κωδικού στο άλλο PC…";
                        viewerAvc444Available=await Avc444.CanDecodeAsync(s.Token);
                        viewerVideoAvailable=viewerAvc444Available||await MfVideo.CanDecodeAsync(s.Token);
                        StreamTrace.Write($"H264 viewer decoder ready={viewerVideoAvailable}");
                        await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:true,
                            Quality:qualityMode,StreamV3:true,StreamV4:true,ClipboardText:true,
                            MultiMonitor:true,CursorSync:true,VideoH264:viewerVideoAvailable,Avc444:viewerAvc444Available,LiveTuning:true,LiveAudio:true,DesktopStatus:true));
                    }
                }
                else throw new CryptographicException("Invalid peer identity.");
                continue;
            }
            var payload = msg.Value.Data.Length >= 65536
                ? await Task.Run(() => s.OpenPayload(msg.Value.Data))
                : s.OpenPayload(msg.Value.Data);
            if (session != s) return;
            var p = System.Text.Json.JsonSerializer.Deserialize<Packet>(payload) ?? throw new InvalidDataException();
            if (!s.Authenticated)
            {
                if (p.Type != "auth") throw new CryptographicException("Password confirmation failed.");
                s.BinaryFrames = p.BinaryFrames;
                s.DeltaFrames = p.BinaryFrames && p.DeltaFrames;
                s.StreamV2=s.DeltaFrames&&p.StreamV2;
                s.StreamV3=s.StreamV2&&p.StreamV3;
                s.StreamV4=s.StreamV3&&p.StreamV4;
                s.ClipboardText=s.StreamV3&&p.ClipboardText;
                s.MultiMonitor=s.StreamV3&&p.MultiMonitor;
                s.CursorSync=s.StreamV3&&p.CursorSync;
                s.UseFfmpeg=s.StreamV4&&(s.Host
                    ?(p.VideoH264||p.Avc444)&&await Avc444.CanEncodeAsync(s.Token)
                    :viewerAvc444Available);
                s.Avc444=s.UseFfmpeg&&p.Avc444;
                s.LiveTuning=s.StreamV4&&p.LiveTuning;
                s.DesktopStatus=s.StreamV4&&p.DesktopStatus;
                s.LiveAudio=s.LiveTuning&&p.LiveAudio&&(!s.Host||allowSystemAudio);
                s.FfmpegEncoder=s.LiveTuning&&(s.Host?s.UseFfmpeg:p.FfmpegEncoder);
                s.WindowsEncoder=s.LiveTuning&&(s.Host?p.VideoH264&&await MfVideo.CanEncodeAsync(s.Token):p.WindowsEncoder);
                s.HardwareEncoders=s.LiveTuning
                    ?s.Host?(p.VideoH264?await Avc444.HardwareEncodersAsync(s.Token):0):p.HardwareEncoders&H264Backends.HardwareMask
                    :0;
                s.VideoH264=s.Avc444||(s.StreamV4&&p.VideoH264&&(s.Host
                    ?s.UseFfmpeg||s.HardwareEncoders!=0||await MfVideo.CanEncodeAsync(s.Token)
                    :viewerVideoAvailable));
                if(!s.VideoH264)
                    StreamTrace.Write($"H264 {role} not negotiated: stream_v4={s.StreamV4} peer_video={p.VideoH264}");
                s.Authenticated = true;
                if(s.Host)
                    await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:s.StreamV2,StreamV3:s.StreamV3,StreamV4:s.StreamV4,ClipboardText:s.ClipboardText,MultiMonitor:s.MultiMonitor,CursorSync:s.CursorSync,VideoH264:s.VideoH264,Avc444:s.Avc444,LiveTuning:s.LiveTuning,LiveAudio:s.LiveAudio,
                        WindowsEncoder:s.WindowsEncoder,FfmpegEncoder:s.FfmpegEncoder,HardwareEncoders:s.HardwareEncoders,DesktopStatus:s.DesktopStatus));
                if(session!=s)return;
                if(!s.VideoH264){
                    End(!s.StreamV4?"Απαιτείται ενημερωμένο FlameSupport και στα δύο PC για H.264."
                        :s.Host?(p.VideoH264?"Ο κωδικοποιητής H.264 δεν είναι διαθέσιμος σε αυτό το PC."
                            :"Ο αποκωδικοποιητής H.264 δεν είναι διαθέσιμος στο άλλο PC.")
                        :viewerVideoAvailable?"Στο άλλο PC, πάτησε Ρυθμίσεις → Εγκατάσταση κωδικοποιητή H.264."
                            :"Ο αποκωδικοποιητής H.264 δεν είναι διαθέσιμος σε αυτό το PC.");
                    return;
                }
                StreamTrace.Write($"connect {role} authenticated_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2} video={(s.Avc444?"h264-444":"h264-420")}");
                if(s.Host){
                    await ApproveAsync();
                    if(session==s&&accepted) {
                        Rectangle desktop=bounds; int mode=Math.Clamp(p.Quality,0,3);
                        Rectangle[] displays=s.MultiMonitor?Screen.AllScreens.OrderByDescending(x=>x.Primary).ThenBy(x=>x.Bounds.Left).ThenBy(x=>x.Bounds.Top).Take(16).Select(x=>x.Bounds).ToArray():[desktop];
                        if(displays.Length==0)displays=[desktop];
                        await Task.Run(()=>DesktopHostStream.RunAsync(s,displays,mode,(packet,display)=>{
                            lock(inputGate){
                                if(inputSession==s&&!s.Token.IsCancellationRequested&&
                                    DesktopAvailabilityCheck.Read()==DesktopAvailability.Interactive)ApplyInput(packet,display);
                            }
                            return Task.CompletedTask;
                        },text=>ReceiveClipboardAsync(s,text),active=>SetAudioNoticeAsync(s,active)));
                        return;
                    }
                }
                continue;
            }
            if (s.Host || p.Type != "approved" || accepted) throw new InvalidDataException("Unexpected session packet.");
            StreamTrace.Write($"connect viewer approved_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2}");
            accepted = true; status.Text = "Αναμονή εικόνας…";
            lastReceivedAt=lastStatsAt=Environment.TickCount64;receivedFrames=lastImageBytes=0;
            homeSize=Size; Size = new Size(1200,800); screen.Visible = true;
            peerLabel.Text="PC "+DeviceDirectory.Format(s.PeerId??hostId);
            viewerMode=0;viewButton.Text=ViewModes[0]+"  ▾";
            UpdateButtons(); ApplyViewerLayout(); screen.Focus(); timer.Start();
            StartClipboard(s);
            var slot=new LatestDesktopFrame(); latestDesktop=slot;
            using var audio=s.LiveAudio?new RemoteAudioPlayback():null;
            viewerAudio=audio;
            viewerVolume=100;
            streamOptions=new LiveStreamOptions();
            int presentPosted=0;
            slot.FrameAvailable=()=>{
                if(presentationSuspended||Interlocked.Exchange(ref presentPosted,1)!=0)return;
                try{
                    BeginInvoke((Action)(()=>{
                        Interlocked.Exchange(ref presentPosted,0);
                        if(session==s&&ReferenceEquals(latestDesktop,slot)&&!presentationSuspended)
                            PresentLatestDesktop();
                    }));
                }catch(InvalidOperationException){Interlocked.Exchange(ref presentPosted,0);}
            };
            try { await Task.Run(()=>DesktopViewerStream.RunAsync(s,slot,text=>ReceiveClipboardAsync(s,text),monitors=>InvokeAsync(()=>{if(session==s&&accepted)SetMonitors(monitors);},s.Token),audio)); }
            finally { if(ReferenceEquals(viewerAudio,audio))viewerAudio=null;slot.Dispose(); }
            return;
        }
    }

    void SetMonitors(MonitorInfo[] monitors)
    {
        foreach(var item in monitorMenu.Items.Cast<ToolStripItem>().ToArray())item.Dispose();
        monitorMenu.Items.Clear();
        remoteMonitors=monitors;
        requestedMonitor=0;requestedMonitorEpoch=0;presentedMonitorEpoch=-1;
        foreach(var monitor in monitors){
            int index=monitor.Index;
            var item=new ToolStripMenuItem($"Οθόνη {index+1} · {monitor.Width}×{monitor.Height}"+(index==0?" · Κύρια":""));
            item.Click+=async (_,_)=>await SelectMonitorAsync(index);
            monitorMenu.Items.Add(item);
        }
        monitorButton.Visible=CanControl&&monitors.Length>0;
        RefreshMonitorMenu();
    }

    void RefreshMonitorMenu()
    {
        for(int i=0;i<monitorMenu.Items.Count;i++)
            if(monitorMenu.Items[i] is ToolStripMenuItem item)item.Checked=i==requestedMonitor;
        monitorButton.Text=$"Οθόνη {requestedMonitor+1}  ▾";
    }

    async Task SelectMonitorAsync(int index)
    {
        if(!CanControl||session is not {MultiMonitor:true} active||index<0||index>=remoteMonitors.Length||index==requestedMonitor)return;
        requestedMonitor=index;requestedMonitorEpoch++;
        int epoch=requestedMonitorEpoch;
        latestMove=null;displayedCursor=-1;screen.Cursor=Cursors.Default;RefreshMonitorMenu();
        var previous=screen.Image;screen.Image=null;previous?.Dispose();screen.Invalidate();
        status.Text=$"Αλλαγή στην οθόνη {index+1}…";
        await SafeSend(new Packet("monitorSelect",Monitor:index,MonitorEpoch:epoch));
        if(session==active&&CanControl)screen.Focus();
    }

    void PresentRemoteCursor()
    {
        if(session?.CursorSync!=true||latestDesktop?.CursorState is not { } state||state.Epoch!=presentedMonitorEpoch||state.Epoch!=requestedMonitorEpoch||state.Kind==displayedCursor)return;
        displayedCursor=state.Kind;screen.Cursor=RemoteCursor.Resolve(state.Kind);
    }

    void PresentLatestDesktop()
    {
        if(!CanControl||!Visible||WindowState==FormWindowState.Minimized||latestDesktop is not { } slot)return;
        bool tracksDesktop=session?.DesktopStatus==true;
        var pending=slot.Take(out var desktop);
        if(tracksDesktop&&desktop.Epoch>0&&desktop.Epoch!=shownDesktopStateEpoch){
            shownDesktopStateEpoch=desktop.Epoch;
            lastReceivedAt=lastStatsAt=Environment.TickCount64;
            receivedFrames=lastImageBytes=0;
            status.Text=desktop.Available?"Αναμονή νέας εικόνας…":"Αναμονή τοπικής ενέργειας στο άλλο PC";
            if(!desktop.Available||desktop.Epoch>1){
                presentedDesktopEpoch=-1;
                latestMove=null;
                var oldImage=screen.Image;
                screen.Image=null;oldImage?.Dispose();
                displayedCursor=-1;screen.Cursor=Cursors.Default;
                desktopPaused.Text=desktop.Available?"Αναμονή νέας εικόνας…":DesktopPausedMessage;
                if(!desktopPaused.Visible){desktopPaused.BringToFront();desktopPaused.Show();}
            }
        }
        if(pending is not { } next)return;
        if((tracksDesktop&&(!desktop.Available||next.DesktopEpoch!=desktop.Epoch||slot.Desktop!=desktop))||
            (session?.MultiMonitor==true&&next.Epoch!=requestedMonitorEpoch)){next.Image.Dispose();return;}
        presentedDesktopEpoch=next.DesktopEpoch;
        presentedMonitorEpoch=next.Epoch;
        if(desktopPaused.Visible){desktopPaused.Hide();screen.Focus();}
        var previous=screen.Image;bool changedSize=previous?.Size!=next.Image.Size;
        screen.FrameReadyAt=next.ReadyAt;
        screen.Image=next.Image;previous?.Dispose();
        if(changedSize)ConfigureViewport();
        NoteFrame(next.Bytes);PresentRemoteCursor();
    }

    void NoteFrame(int bytes)
    {
        lastReceivedAt=Environment.TickCount64;
        receivedFrames++;
        lastImageBytes=bytes;
    }

    void OpenStreamSettings()
    {
        if(!CanControl||session is not { } active)return;
        if(!active.LiveTuning){
            MessageBox.Show(this,"Για ζωντανές ρυθμίσεις ροής ενημέρωσε το FlameSupport και στο άλλο PC.","Ρυθμίσεις ροής",
                MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        if(streamMenu.Visible){streamMenu.Close();return;}
        streamMenu.Configure(streamOptions,viewerVolume,active.WindowsEncoder,active.FfmpegEncoder,active.Avc444,active.LiveAudio,active.HardwareEncoders);
        if(streamOptionsButton.Visible)streamMenu.Show(streamOptionsButton,new Point(0,streamOptionsButton.Height));
        else if(screen.Visible)streamMenu.Show(screen,new Point(16,16));
    }

    void ApplyStreamOptions(LiveStreamOptions next)
    {
        if(!CanControl||session is not {LiveTuning:true} active)return;
        next=next.Normalize() with {Audio=active.LiveAudio&&next.Audio};
        if(streamOptions==next)return;
        streamOptions=next;
        viewerAudio?.SetEnabled(next.Audio);
        _=SafeSend(new Packet("streamOptions",StreamOptions:next));
    }

    void SetStreamVolume(int volume)
    {
        if(!CanControl)return;
        viewerVolume=volume;
        viewerAudio?.SetVolume(volume);
    }

    void UpdateStreamStats()
    {
        long now=Environment.TickCount64, elapsed=now-lastStatsAt;
        if(elapsed<1000)return;
        long age=now-lastReceivedAt;
        double fps=receivedFrames*1000.0/elapsed;
        receivedFrames=0;lastStatsAt=now;
        if(session?.DesktopStatus==true&&latestDesktop?.Desktop is {Epoch:>0,Available:false}){
            status.Text="Αναμονή τοπικής ενέργειας στο άλλο PC";
            return;
        }
        bool idle=latestDesktop is { } slot&&now-Interlocked.Read(ref slot.IdleAt)<3500;
        if(age>(session?.StreamV4==true?7500:3500)&&!idle) {
            status.Text=$"Δεν έρχεται εικόνα · {age/1000.0:F1}s";
            StreamTrace.Write($"viewer no frame for {age}ms");
        }
        else if(screen.Image is Image image) {
            bool chroma444=latestDesktop?.VideoConfig?.Chroma444??(session?.Avc444==true);
            status.Text=idle&&fps==0?$"{image.Width}×{image.Height} · Αμετάβλητη εικόνα":
                $"{image.Width}×{image.Height} · {fps:F0} FPS · H.264 {(chroma444?"4:4:4":"4:2:0")}";
            UpdateLiveDiagnostics(fps,age,screen.RenderWait.Mean,screen.RenderDraw.Mean);
            StreamTrace.Write($"pipeline render {image.Width}x{image.Height} fps={fps:F1} age={age}ms bytes={lastImageBytes} "+
                $"painted={screen.RenderDraw.Count} render_wait_ms={screen.RenderWait.Take()} render_ms={screen.RenderDraw.Take()}");
        }
        else status.Text="Αναμονή εικόνας…";
        if(age>7500&&!idle)UpdateLiveDiagnostics(fps,age,0,0);
    }

    void UpdateLiveDiagnostics(double fps,long age,double renderWait,double render)
    {
        if(!streamMenu.Visible||latestDesktop is not { } slot)return;
        string codec=slot.VideoConfig is { } config
            ?$"{H264Backends.Name(config.Encoder==H264Backend.Auto
                ?(config.Ffmpeg?H264Backend.X264:H264Backend.Windows):config.Encoder)} H.264 {(config.Chroma444?"4:4:4":"4:2:0")}"
            :"Αναμονή δεδομένων";
        var host=slot.HostStats;
        string source=host==null?"Αναμονή μετρήσεων από το άλλο PC…":
            $"{codec} · {host.Width}×{host.Height} · στόχος {host.TargetFps} FPS\r\n"+
            $"Bitrate στόχος {host.TargetKbps/1000d:F2} Mbps · μέτρηση {host.ActualKbps/1000d:F2} Mbps · ήχος {(host.Audio?"ενεργός":streamOptions.Audio?"αναμονή συσκευής":"κλειστός")}\r\n"+
            $"Λήψη οθόνης ({host.Capture}) {host.CaptureMs:F1} ms · προετοιμασία {host.ConvertMs:F1} · encode {host.EncodeMs:F1}\r\n"+
            $"Ουρά {host.QueueMs:F1} ms · αποστολή {host.SendMs:F1} ms · επιβεβαίωση καρέ {host.AckMs} ms · εκκρεμή {host.Pending}\r\n"+
            $"Ηλικία μετρήσεων {(Environment.TickCount64-Interlocked.Read(ref slot.HostStatsAt))/1000d:F1}s"+
            (host.Restored?" · επανήλθαν οι βασικές ρυθμίσεις μετά από σφάλμα":"");
        var viewer=slot.ViewerStats;
        string receive=viewer==null?"":"\r\n"+
            $"Αποσυσκευασία {viewer.ReceiveMs:F1} ms · decode {viewer.DecodeMs:F1} ms · νεότερα καρέ αντικατέστησαν {viewer.Dropped}";
        streamMenu.SetDiagnostics(source+receive+"\r\n"+
            $"Εμφάνιση {fps:F1} FPS · αναμονή σχεδίασης {renderWait:F1} ms · σχεδίαση {render:F1} ms · τελευταία εικόνα {age/1000d:F1}s");
    }

    async Task ApproveAsync()
    {
        if (session is not { Host: true, Authenticated: true } s || accepted) return;
        accepted = true; listening = false; lock(inputGate)inputSession=s; UpdateButtons();
        Text = "FlameSupport — ΕΝΕΡΓΟΣ ΑΠΟΜΑΚΡΥΣΜΕΝΟΣ ΧΕΙΡΙΣΜΟΣ";
        status.Text = "Ενεργή πρόσβαση από "+DeviceDirectory.Format(s.PeerId!);
        ShowAccessNotice();
        StreamTrace.Write($"host windows_client_animations={RemotePointer.ClientAnimationsEnabled() switch {true=>"on",false=>"off",_=>"unknown"}}");
        await SafeSend(new Packet("approved"));
        if(session==s){StartClipboard(s);_=directory.CreditAuthenticatedAsync(s);}
    }

    void StartClipboard(Session s)
    {
        if(!s.ClipboardText || !s.Authenticated || session!=s || !accepted)return;
        clipboardBridge=new ClipboardBridge(s);clipboardTimer.Start();
    }

    Task ReceiveClipboardAsync(Session s,string text) => InvokeAsync(()=>{
        if(session==s && accepted && s.ClipboardText)clipboardBridge?.ApplyRemote(text);
    },s.Token);

    bool TryDesktopInputEpoch(out int epoch)
    {
        epoch=0;
        if(!CanControl)return false;
        if(session?.DesktopStatus!=true)return true;
        if(latestDesktop?.Desktop is not {Available:true} desktop||desktop.Epoch!=presentedDesktopEpoch)return false;
        epoch=desktop.Epoch;
        return true;
    }

    void QueueKeyboard(string type,int key,bool flushClipboard)
    {
        var active=session;
        if(active==null||!TryDesktopInputEpoch(out int desktopEpoch))return;
        int epoch=requestedMonitorEpoch;
        if(type!="release"&&active.MultiMonitor&&presentedMonitorEpoch!=epoch)return;
        var previous=keyboardSend;
        keyboardSend=SendAfterAsync();
        async Task SendAfterAsync(){
            try{
                await previous;
                if(session!=active||!TryDesktopInputEpoch(out int currentEpoch)||currentEpoch!=desktopEpoch)return;
                if(flushClipboard && clipboardBridge is { } bridge)await bridge.FlushAsync();
                if(session==active&&TryDesktopInputEpoch(out currentEpoch)&&currentEpoch==desktopEpoch&&
                    (type=="release"||!active.MultiMonitor||epoch==requestedMonitorEpoch))
                    await SafeSend(new Packet(type,Key:key,MonitorEpoch:epoch,DesktopEpoch:desktopEpoch));
            }catch(OperationCanceledException){}catch{if(session==active)End("Connection lost");}
        }
    }

    async Task SafeSend(Packet p)
    {
        var s = session;
        if (s == null) return;
        try { await s.SendAsync(p); }
        catch { if (session == s) End("Connection lost"); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if(CanControl&&keyData==Keys.F9){OpenStreamSettings();return true;}
        if (CanControl && keyData == Keys.F11) { ToggleFullscreen(); return true; }
        if(CanControl&&session?.StreamV2==true&&keyData==Keys.F8){
            qualityMenu.Show(screen,new Point(16,16));
            return true;
        }
        if (CanControl && (fullscreen || WindowState == FormWindowState.Maximized) && keyData == (Keys.Control | Keys.Alt | Keys.Escape))
        {
            if (fullscreen) ToggleFullscreen(); else WindowState = FormWindowState.Normal;
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    void ToggleFullscreen()
    {
        if (!CanControl && !fullscreen) return;
        if (!fullscreen)
        {
            windowedState = WindowState; windowedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            var display = Screen.FromControl(this);
            fullscreen = true; WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None; Bounds = display.Bounds;
        }
        else
        {
            fullscreen = false; FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Normal; Bounds = windowedBounds; WindowState = windowedState;
            WindowChrome.Apply(this);
        }
        ApplyViewerLayout();
        if (CanControl) screen.Focus();
    }
    void ApplyViewerLayout()
    {
        if (mainLayout == null || homePanel==null || WindowState==FormWindowState.Minimized) return;
        bool remote=CanControl;
        mainLayout.SuspendLayout();
        homePanel.Visible=!remote;
        remoteBar.Visible=remote;
        viewport.Visible=remote;
        fullscreenButton.Text=fullscreen?"Έξοδος πλήρους οθόνης":"Πλήρης οθόνη";
        mainLayout.AutoScroll=!remote;
        mainLayout.Padding=remote?Padding.Empty:HomeInsets;
        screen.Margin=Padding.Empty;
        mainLayout.ResumeLayout(true);
        fullscreenButton.Visible=remote;
        ConfigureViewport();
    }
    void ConfigureViewport()
    {
        int mode=viewerMode;
        screen.ViewMode=mode;
        if(mode==1&&CanControl&&screen.Image is Image image){
            viewport.AutoScroll=true;
            screen.Dock=DockStyle.None;
            var size=image.Size;
            // Do not reset the scrollbar on every frame.
            if(screen.Size!=size)screen.Size=size;
        }else{
            viewport.AutoScroll=false;screen.Dock=DockStyle.Fill;
        }
        screen.Invalidate();
    }
    sealed class AccessNoticeForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }
    void ShowAccessNotice()
    {
        if(!accepted||session is not {Host:true} active)return;
        HideAccessNotice();
        var notice = new AccessNoticeForm {
            Text = "FlameSupport • Ενεργή πρόσβαση", FormBorderStyle = FormBorderStyle.FixedSingle,
            ControlBox = true, MinimizeBox = true, MaximizeBox = false, ShowInTaskbar = true, TopMost = true, StartPosition = FormStartPosition.Manual,
            Icon=SystemIcons.Shield,
            BackColor = Color.FromArgb(155,35,45), ForeColor = Color.White, ClientSize = new Size(350,100),
            Font = new Font("Segoe UI",10,FontStyle.Bold)
        };
        var label = new Label { Text = "Ο υπολογιστής ελέγχεται απομακρυσμένα\nID: " + DeviceDirectory.Format(active.PeerId!),
            Dock = DockStyle.Top, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
        var disconnect = new Button { Text = "Διακοπή πρόσβασης", Dock = DockStyle.Bottom, Height = 38,
            BackColor = Color.White, ForeColor = Color.FromArgb(140,25,35), FlatStyle = FlatStyle.Flat };
        disconnect.Click += (_,_) => { if(session==active&&accessNotice==notice){paused=true;End("Η πρόσβαση διακόπηκε.");} };
        notice.FormClosing += (_,e) => { if (accessNotice == notice && !closing) { e.Cancel = true; notice.WindowState=FormWindowState.Minimized; } };
        accessNoticeText=label;
        notice.Controls.Add(label); notice.Controls.Add(disconnect);
        var area = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromControl(this).WorkingArea;
        notice.Location = new Point(area.Right - notice.Width - 12, area.Top + 12);
        accessNotice = notice;
        // A live window and tray status are tied to the session. Windows toast
        // notifications may persist in notification history after disconnect.
        // Do not generate one for transient session state.
        notice.Show();notice.WindowState=FormWindowState.Minimized;
        RefreshTray();
    }
    Task SetAudioNoticeAsync(Session active,bool on)=>InvokeAsync(()=>{
        if(session!=active||!accepted||accessNotice is not {IsDisposed:false} notice||accessNoticeText==null)return;
        accessNoticeText.Text="Ο υπολογιστής ελέγχεται απομακρυσμένα\nID: "+DeviceDirectory.Format(active.PeerId!) +
            (on?" · Μετάδοση ήχου":"");
        if(on)notice.WindowState=FormWindowState.Normal;
    },active.Token);

    void HideAccessNotice()
    {
        var notice=accessNotice;accessNotice=null;accessNoticeText=null;
        if(notice!=null&&!notice.IsDisposed){notice.Close();notice.Dispose();}
        RefreshTray();
    }
    async Task Pointer(MouseEventArgs e,string type,int? capturedEpoch=null)
    {
        if(!TryDesktopInputEpoch(out int desktopEpoch)||(capturedEpoch.HasValue&&capturedEpoch!=desktopEpoch)||
            screen.Image==null||(session?.MultiMonitor==true&&presentedMonitorEpoch!=requestedMonitorEpoch))return;
        var imageRect=ViewerBox.ImageBounds(screen.ClientSize,screen.Image.Size,screen.ViewMode);
        if(imageRect.IsEmpty)return;
        var point=ViewerBox.RemotePoint(e.Location,imageRect);
        int x=point.X,y=point.Y;
        int button = PointerButton(e.Button);
        if ((type == "down" || type == "up") && button == 0) return;
        await SafeSend(new Packet(type, X: x, Y: y, Button: button, Delta: e.Delta,MonitorEpoch:presentedMonitorEpoch,DesktopEpoch:desktopEpoch));
    }

    void ApplyInput(Packet p,Rectangle? display=null)
    {
        if (p.Type == "release") { ReleaseInput(); return; }
        if (p.Type is "keyDown" or "keyUp")
        {
            if (p.Key is < 1 or > 254) return;
            bool down = p.Type == "keyDown";
            if (down) heldKeys.Add(p.Key); else heldKeys.Remove(p.Key);
            Key(p.Key, !down); return;
        }
        if (p.Type is not ("move" or "down" or "up" or "wheel")) throw new InvalidDataException();
        if (p.X is < 0 or > 10000 || p.Y is < 0 or > 10000) return;
        var target=display??bounds;
        var point=VirtualDesktop.ToDesktopPoint(new Point(p.X,p.Y),target);
        var virtualScreen=SystemInformation.VirtualScreen;
        if(p.Type=="wheel"){
            RemotePointer.Send(point,virtualScreen,0x0800,Math.Clamp(p.Delta,-1200,1200));
        }else if((p.Type is "down" or "up")&&p.Button is >=1 and <=5){
            bool down=p.Type=="down";
            var action=MouseButtonEvent(p.Button,!down);
            if(RemotePointer.Send(point,virtualScreen,action.Flag,action.Data)){
                if(down)heldButtons.Add(p.Button);else heldButtons.Remove(p.Button);
            }
        }else if(p.Type=="move"){
            RemotePointer.Send(point,virtualScreen);
        }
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
        if(DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive)return;
        foreach (int k in heldKeys) Key(k, true);
        foreach (int b in heldButtons) MouseButton(b, true);
        heldKeys.Clear(); heldButtons.Clear();
    }
    void End(string message)
    {
        var s = session; session = null; accepted = false; listening=false;
        timer.Stop(); clipboardTimer.Stop(); clipboardBridge?.Dispose(); clipboardBridge=null;
        streamMenu.Close();streamMenu.SetDiagnostics(null);
        viewerAudio?.SetEnabled(false);viewerAudio=null;
        keyboardSend=Task.CompletedTask;
        SetMonitors([]);displayedCursor=-1;screen.Cursor=Cursors.Default;
        lock(inputGate){inputSession=null;ReleaseInput();}
        if(s!=null)disconnecting=Task.WhenAll(disconnecting,s.CloseGracefullyAsync());
        latestDesktop?.Dispose(); latestDesktop=null;
        HideAccessNotice();
        if (fullscreen) ToggleFullscreen();
        if (s is {Host:false} && WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        Text = "FlameSupport"; TopMost = false; listening = false;
        latestMove=null;if(s is {Host:false}&&!homeSize.IsEmpty){Size=homeSize;homeSize=Size.Empty;}
        presentedDesktopEpoch=-1;shownDesktopStateEpoch=0;desktopPaused.Hide();
        screen.Visible = false; UpdateButtons(); ApplyViewerLayout();
        screen.FrameReadyAt=0;screen.RenderWait=screen.RenderDraw=default;
        var im = screen.Image; screen.Image = null; im?.Dispose();
        status.Text = message;
        if(s is {Host:true}&&!paused&&!closing&&!busy)_=ReconnectListenerAsync();
    }

    async Task ReconnectListenerAsync()
    {
        await disconnecting;
        await Task.Delay(250);
        if(!closing&&!paused&&!busy&&session==null)await ListenAsync();
    }

    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
