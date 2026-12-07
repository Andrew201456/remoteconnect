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
    CancellationTokenSource? updateCancel;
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
    bool accepted, capturing, moving, busy, listening, paused, closing;
    long nextListenAt,nextJoinAt;
    int hostFailures;
    Task disconnecting=Task.CompletedTask;
    MouseEventArgs? latestMove;
    Task keyboardSend=Task.CompletedTask;
    Size homeSize;
    int pendingFrames;
    long lastFrameAt;
    long lastAckAt;
    long lastCaptureTrace, lastAckTrace;
    LatestDesktopFrame? latestDesktop;
    long lastReceivedAt, lastStatsAt;
    int receivedFrames, lastImageBytes;
    long ackDelayMs;
    readonly Queue<long> frameSentAt = new();
    FastCapture? fastCapture;
    long lastCaptureAt;
    int captureCostMs;
    int idleCaptures;
    int requestedQuality,adaptiveLevel=1;
    long lastAdaptAt,queuedBytes;
    readonly Queue<int> frameSizes=new();
    readonly ActionButton profileButton=new(){Name="ProfileButton",AutoSize=true,AccessibleName="Ποιότητα εικόνας"};
    readonly ContextMenuStrip qualityMenu=new();
    int qualityMode;
    readonly FlowLayoutPanel monitorBar=new(){AutoSize=true,WrapContents=true,Margin=new Padding(0,0,4,0),Visible=false};
    readonly FlowLayoutPanel remoteBar=new(){Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty,Padding=new Padding(8,5,8,5),BackColor=Theme.Card,Visible=false};
    readonly Panel viewport=new(){Dock=DockStyle.Fill,BackColor=Theme.Viewer,Margin=Padding.Empty,Visible=false};
    readonly Label peerLabel=new(){AutoSize=true,Margin=new Padding(3,10,8,0),ForeColor=Color.White};
    readonly Label remoteStats=new(){AutoSize=false,Size=new Size(220,32),TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Muted,Margin=new Padding(4,2,0,0)};
    readonly FlowLayoutPanel qualityButtons=new(){AutoSize=true,WrapContents=false,Margin=new Padding(5,0,5,0)};
    readonly FlowLayoutPanel viewButtons=new(){AutoSize=true,WrapContents=false,Margin=new Padding(5,0,5,0)};
    readonly Label monitorLabel=new(){AutoSize=true,Margin=new Padding(4,10,5,0),ForeColor=Theme.Muted};
    int viewerMode;
    readonly ActionButton remoteStop=new(){Text="Αποσύνδεση",AutoSize=true,BackColor=Theme.Danger};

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
        ClientSize=new Size(780,490);MinimumSize=new Size(450,550);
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

        foreach(var entry in new[]{"Προσαρμογή","100%","Κάλυψη"}.Select((name,index)=>(name,index))){
            var b=ToolButton(entry.name,entry.index);
            monitorTips.SetToolTip(b,new[]{"Προσαρμογή χωρίς μεγέθυνση","Πραγματικό μέγεθος εικόνας","Πλήρης κάλυψη"}[entry.index]);
            b.Click+=(_,_)=>{viewerMode=entry.index;RefreshToolButtons(viewButtons,viewerMode);ConfigureViewport();if(CanControl)screen.Focus();};
            viewButtons.Controls.Add(b);
        }
        foreach(var entry in new[]{"Auto","Speed 720p","Balanced 900p","Detail 1080p"}.Select((name,index)=>(name,index))){
            var b=ToolButton(entry.name,entry.index);
            monitorTips.SetToolTip(b,Modes[entry.index]);
            b.Click+=async (_,_)=>await SetQualityAsync(entry.index);
            qualityButtons.Controls.Add(b);
        }
        RefreshToolButtons(viewButtons,viewerMode);RefreshToolButtons(qualityButtons,qualityMode);
        remoteStop.Click+=(_,_)=>End("Η σύνδεση τερματίστηκε.");
        status.TextChanged+=(_,_)=>remoteStats.Text=status.Text;
        // Keep each category together when the outer toolbar wraps.
        remoteBar.Controls.Add(ToolbarGroup(false,peerLabel,monitorBar,monitorLabel));
        remoteBar.Controls.Add(ToolbarGroup(true,viewButtons));
        remoteBar.Controls.Add(ToolbarGroup(true,qualityButtons));
        remoteBar.Controls.Add(ToolbarGroup(true,fullscreenButton,remoteStop));
        remoteBar.Controls.Add(ToolbarGroup(true,remoteStats));
        viewport.Controls.Add(screen);layout.Controls.Add(viewport,0,2);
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
        if(startServices)Shown += async (_,_) => { InitializeAppTray(); MfVideo.WarmUp(); await RegisterAsync(); };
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
        listener.Tick += async (_,_) => await ListenAsync();
        if(startServices)listener.Start();
        timer.Tick += (_,_) => { if(CanControl && Visible && WindowState!=FormWindowState.Minimized) { PresentLatestDesktop(); PresentRemoteCursor(); UpdateStreamStats(); } };
        clipboardTimer.Tick += async (_,_) => { if(clipboardBridge is { } bridge) await bridge.FlushAsync(); };
        screen.MouseMove += async (_,e)=>{
            if(!CanControl)return;
            latestMove=e;
            if(moving)return;
            moving=true;
            try{
                while(CanControl && latestMove is MouseEventArgs next){
                    latestMove=null;
                    await Pointer(next,"move");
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
        var brandTitle=Theme.Caption("FlameSupport",18,true);
        brandTitle.Margin=new Padding(0,4,0,0);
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
            heading.Margin=new Padding(0,0,0,wide?18:9);
            deviceTitle.Visible=wide;
            device.Padding=wide?new Padding(18,15,18,16):new Padding(14,6,14,6);
            deviceRule.Margin=wide?new Padding(0,11,0,6):new Padding(0,5,0,3);
            connection.Padding=wide?new Padding(19,15,19,16):new Padding(14,9,14,9);
            connectionTitle.Margin=new Padding(0,0,0,wide?13:6);
            profile.Margin=new Padding(0,0,0,wide?10:7);
            foreach(var field in connection.Controls.OfType<Surface>()){
                field.Margin=new Padding(0,0,0,wide?13:6);
                field.Padding=wide?new Padding(13,10,13,10):new Padding(13,7,13,7);
            }
        }
        var workspace=new TableLayoutPanel{
            Name="HomeWorkspace",Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=2,Margin=Padding.Empty
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        workspace.Controls.Add(device,0,0);
        workspace.Controls.Add(connection,0,1);
        device.Margin=new Padding(0,0,0,8);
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
                device.Margin=new Padding(8,0,0,0);
                connection.Margin=new Padding(0,0,8,0);
            }else{
                workspace.RowCount=2;
                workspace.SetCellPosition(connection,new TableLayoutPanelCellPosition(0,1));
                workspace.SetCellPosition(device,new TableLayoutPanelCellPosition(0,0));
                workspace.ColumnCount=1;
                workspace.ColumnStyles.Clear();
                workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                device.Margin=new Padding(0,0,0,8);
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
        var connect=new Surface(1){Name="ConnectionForm",RowCount=7,Padding=new Padding(19,15,19,16),Margin=Padding.Empty};
        for(int i=0;i<6;i++)connect.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        connect.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
        var title=Theme.Caption("Σύνδεση σε άλλο PC",15,true);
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
        var local=new Surface(1){Name="DevicePanel",RowCount=4,Padding=new Padding(18,15,18,16),Margin=Padding.Empty};
        for(int i=0;i<4;i++)local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title=Theme.Caption("Αυτός ο υπολογιστής",15,true);
        title.Name="DeviceHeading";
        title.Margin=new Padding(0,0,0,11);
        local.Controls.Add(title,0,0);

        var idRow=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var idLabel=Theme.Caption("Το ID μου",9);
        idLabel.Margin=new Padding(0,0,0,1);
        idRow.Controls.Add(idLabel,0,0);
        ownId.Font=new Font("Consolas",21);
        ownId.BackColor=Theme.Card;
        ownId.ForeColor=Theme.Text;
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

    static ActionButton ToolButton(string text,int index)=>new(){
        Text=text,Tag=index,AutoSize=true,Padding=new Padding(8,3,8,3),Margin=new Padding(2),
        MinimumSize=new Size(0,32),BackColor=Theme.Button,Font=new Font("Segoe UI Semibold",9)
    };

    static void RefreshToolButtons(FlowLayoutPanel group,int index)
    {
        foreach(var button in group.Controls.OfType<ActionButton>())
            button.BackColor=button.Tag is int value&&value==index?Theme.Selected:Theme.Button;
    }

    static string ProfileLabel(int mode)=>Modes[mode]+"  ▾";

    async Task SetQualityAsync(int mode)
    {
        if(qualityMode!=mode){
            qualityMode=mode;
            profileButton.Text=ProfileLabel(mode);
            RefreshToolButtons(qualityButtons,mode);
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
        if(disposing)qualityMenu.Dispose();
        base.Dispose(disposing);
    }
    static FlowLayoutPanel ToolbarGroup(bool separator,params Control[] controls)
    {
        var group=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty,BackColor=Theme.Card};
        if(separator)group.Controls.Add(new Panel{Name="ToolbarSeparator",Size=new Size(1,28),Margin=new Padding(8,5,8,0),BackColor=Theme.Line});
        foreach(var control in controls)group.Controls.Add(control);
        return group;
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
        settings.Enabled=idle;
        updates.Visible=!accepted;
        update.Enabled=idle;
        join.Enabled=registered&&idle;
        targetId.Enabled=remotePassword.Enabled=idle;
        profileButton.Enabled=idle;
        stop.Visible=session!=null&&!listening;
        fullscreenButton.Visible=CanControl;
        qualityButtons.Enabled=CanControl&&session?.StreamV2==true;
        resume.Visible=paused&&Configured&&session==null&&!busy;
        RefreshTray();
    }
    async Task RegisterAsync()
    {
        if(busy||closing||directory.Id!=null)return;
        busy=true; UpdateButtons();
        try {
            status.Text="Σύνδεση στον server…";
            if(!await directory.RegisterAsync()) { status.Text="Αποτυχία εγγραφής. Πάτα Επανάληψη."; return; }
            ownId.Text=DeviceDirectory.Format(directory.Id!);
            status.Text=Configured?"Online":"Online • Όρισε πρόσβαση στις Ρυθμίσεις.";
        } catch(Exception ex) { status.Text="Αδυναμία σύνδεσης: "+ex.Message; }
        finally { busy=false; UpdateButtons(); }
        _=ListenAsync();
    }
    internal void SetUpdateProgress(string? text)
    {
        updateProgress.Text=text??string.Empty;
        updateProgress.Visible=text!=null;
    }

    async Task CheckUpdatesAsync()
    {
        if(busy||closing||(session!=null&&!listening))return;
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
        if(busy||(session!=null&&!listening))return;
        busy=true;if(listening)End("Ρυθμίσεις");UpdateButtons();
        try{
            using var form=new Form{Text="FlameSupport — Ρυθμίσεις",ClientSize=new Size(490,510),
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
            box.Controls.Add(save);box.Controls.Add(remove);form.Controls.Add(box);form.AcceptButton=save;
            bool saving=false;
            form.FormClosing+=(_,e)=>{if(saving)e.Cancel=true;};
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
        if(busy||(session!=null&&!listening)||directory.Id==null)return;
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
        if(closing||paused||busy||session!=null||directory.Id==null||!Configured||!disconnecting.IsCompleted||Environment.TickCount64<nextListenAt)return;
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
        using var parts=new ImageParts();
        bool helloSent = false;
        bool viewerVideoAvailable = false;
        Rectangle batchDirty = Rectangle.Empty;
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
                        viewerVideoAvailable=await MfVideo.CanDecodeAsync(s.Token);
                        StreamTrace.Write($"H264 viewer decoder ready={viewerVideoAvailable}");
                        await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:true,
                            Quality:qualityMode,StreamV3:true,StreamV4:true,ClipboardText:true,
                            MultiMonitor:true,CursorSync:true,VideoH264:viewerVideoAvailable));
                    }
                }
                else throw new CryptographicException("Invalid peer identity.");
                continue;
            }
            var payload = msg.Value.Data.Length >= 65536
                ? await Task.Run(() => s.OpenPayload(msg.Value.Data))
                : s.OpenPayload(msg.Value.Data);
            if (session != s) return;
            if(payload.Length>0 && (payload[0] is 0xF4 or 0xF5)){
                if(s.Host||!accepted||!s.Authenticated||!s.StreamV2)throw new InvalidDataException();
                var image=parts.Add(payload);
                if(image==null)continue;
                payload=image;
            }
            if (payload.Length > 1 && (payload[0] == 0xF2 || (s.StreamV2 && payload[0]==0xF3)))
            {
                if (s.Host || !s.Authenticated || !accepted || !s.DeltaFrames || payload.Length < 10 || screen.Image is not Bitmap canvas) throw new InvalidDataException("Unexpected patch.");
                int x = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(1));
                int y = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(3));
                int w = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(5));
                int h = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(7));
                if(w<1||h<1||x+w>canvas.Width||y+h>canvas.Height)throw new InvalidDataException("Invalid patch bounds.");
                using var patch = await Task.Run(() => {
                    using var patchStream = new MemoryStream(payload,9,payload.Length-9,false);
                    using var source = Image.FromStream(patchStream,false,true);
                    if(source.Width!=w||source.Height!=h)throw new InvalidDataException("Invalid patch size.");
                    return new Bitmap(source);
                });
                if(session!=s || !accepted || !ReferenceEquals(screen.Image,canvas))return;
                using(var graphics=Graphics.FromImage(canvas)) graphics.DrawImageUnscaled(patch,x,y);
                // Invalidate just the scaled patch, including the interpolation fringe.
                double zoom=Math.Min(screen.ClientSize.Width/(double)canvas.Width,screen.ClientSize.Height/(double)canvas.Height);
                var dirty=new Rectangle((int)((screen.ClientSize.Width-canvas.Width*zoom)/2+x*zoom),
                    (int)((screen.ClientSize.Height-canvas.Height*zoom)/2+y*zoom),
                    (int)Math.Ceiling(w*zoom),(int)Math.Ceiling(h*zoom));
                dirty.Inflate(3,3);
                batchDirty=batchDirty.IsEmpty?dirty:Rectangle.Union(batchDirty,dirty);
                if(payload[0]==0xF3)continue;
                screen.Invalidate(batchDirty);
                batchDirty=Rectangle.Empty;
                NoteFrame(payload.Length);
                await s.SendAsync(new Packet("frameAck"));
                await Task.Delay(1,s.Token);
                continue;
            }
            if (payload.Length > 1 && payload[0] == 0xF1)
            {
                if (s.Host || !s.Authenticated || !accepted || !s.BinaryFrames) throw new InvalidDataException("Unexpected binary frame.");
                var decoded=await Task.Run(()=>{
                    using var stream=new MemoryStream(payload,1,payload.Length-1,false);
                    using var source=Image.FromStream(stream,false,true);
                    if(source.Width>1920||source.Height>1200)throw new InvalidDataException();
                    return new Bitmap(source);
                });
                if(session!=s||!accepted){decoded.Dispose();return;}
                batchDirty=Rectangle.Empty;
                var previous=screen.Image;screen.Image=decoded;previous?.Dispose();
                ConfigureViewport();
                NoteFrame(payload.Length);
                await s.SendAsync(new Packet("frameAck"));
                await Task.Delay(1,s.Token);
                continue;
            }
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
                s.VideoH264=s.StreamV4&&p.VideoH264&&(s.Host?await MfVideo.CanEncodeAsync(s.Token):viewerVideoAvailable);
                if(!s.VideoH264)
                    StreamTrace.Write($"H264 {role} not negotiated: stream_v4={s.StreamV4} peer_video={p.VideoH264}");
                if(!s.Host)status.Text="Αναμονή για έναρξη προβολής…";
                if(s.Host)requestedQuality=s.StreamV2?Math.Clamp(p.Quality,0,3):0;
                s.Authenticated = true;
                StreamTrace.Write($"connect {role} authenticated_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2} video={(s.VideoH264?"h264":"jpeg")}");
                if(s.Host){
                    await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:s.StreamV2,StreamV3:s.StreamV3,StreamV4:s.StreamV4,ClipboardText:s.ClipboardText,MultiMonitor:s.MultiMonitor,CursorSync:s.CursorSync,VideoH264:s.VideoH264));
                    if(session==s)await ApproveAsync();
                    if(session==s && accepted && s.StreamV3) {
                        Rectangle desktop=bounds; int mode=requestedQuality;
                        Rectangle[] displays=s.MultiMonitor?Screen.AllScreens.OrderByDescending(x=>x.Primary).ThenBy(x=>x.Bounds.Left).ThenBy(x=>x.Bounds.Top).Take(16).Select(x=>x.Bounds).ToArray():[desktop];
                        if(displays.Length==0)displays=[desktop];
                        await Task.Run(()=>DesktopStream.RunHostAsync(s,displays,mode,(packet,display)=>{
                            lock(inputGate){if(inputSession==s&&!s.Token.IsCancellationRequested)ApplyInput(packet,display);}
                            return Task.CompletedTask;
                        },text=>ReceiveClipboardAsync(s,text)));
                        return;
                    }
                }
                continue;
            }
            if (s.Host)
            {
                if (!accepted) throw new InvalidDataException("No local approval.");
                if(p.Type=="quality"&&s.StreamV2){
                    requestedQuality=Math.Clamp(p.Quality,0,3);
                    adaptiveLevel=1;lastAdaptAt=Environment.TickCount64;idleCaptures=0;
                    continue;
                }
                if (p.Type == "frameAck" && s.BinaryFrames) {
                    if (frameSentAt.Count == 0) throw new InvalidDataException("Unexpected frame acknowledgment.");
                    queuedBytes-=frameSizes.Dequeue();
                    long sample = Environment.TickCount64 - frameSentAt.Dequeue();
                    ackDelayMs = ackDelayMs == 0 ? sample : (ackDelayMs * 3 + sample) / 4;
                    pendingFrames = frameSentAt.Count;
                    lastAckAt = Environment.TickCount64;
                    if(lastAckAt-lastAckTrace>=1000){lastAckTrace=lastAckAt;StreamTrace.Write($"host ack={sample}ms pending={pendingFrames}");}
                } else {
                    ApplyInput(p);
                    // Capture is scheduled by the session pump, not by input events.
                }
            }
            else
            {
                if (p.Type == "approved" && !accepted) {
                    StreamTrace.Write($"connect viewer approved_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2}");
                    accepted = true; status.Text = "Αναμονή εικόνας…";
                    lastReceivedAt=lastStatsAt=Environment.TickCount64;receivedFrames=lastImageBytes=0;
                    homeSize=Size; Size = new Size(1200,800); screen.Visible = true;
                    peerLabel.Text="● "+DeviceDirectory.Format(s.PeerId??hostId);viewerMode=0;RefreshToolButtons(viewButtons,0);
                    UpdateButtons(); ApplyViewerLayout(); screen.Focus(); timer.Start();
                    StartClipboard(s);
                    if(s.StreamV3) {
                        var slot=new LatestDesktopFrame(); latestDesktop=slot;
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
                        try { await Task.Run(()=>DesktopStream.RunViewerAsync(s,slot,text=>ReceiveClipboardAsync(s,text),monitors=>InvokeAsync(()=>{if(session==s&&accepted)SetMonitorButtons(monitors);},s.Token))); }
                        finally { slot.Dispose(); }
                        return;
                    }
                }
                else if (p.Type == "frame" && accepted && p.Image != null)
                {
                    var bytes = Convert.FromBase64String(p.Image);
                    if (bytes.Length > 365000) throw new InvalidDataException();
                    using var stream = new MemoryStream(bytes);
                    using var source = Image.FromStream(stream, false, true);
                    if (source.Width > 1280 || source.Height > 900) throw new InvalidDataException();
                    var old = screen.Image; screen.Image = new Bitmap(source); old?.Dispose();ConfigureViewport();
                    NoteFrame(bytes.Length); await Task.Delay(1,s.Token);
                }
                else throw new InvalidDataException("Unexpected host packet.");
            }
        }
    }

    void SetMonitorButtons(MonitorInfo[] monitors)
    {
        foreach(Control item in monitorBar.Controls.Cast<Control>().ToArray()){monitorTips.SetToolTip(item,null);item.Dispose();}
        monitorBar.Controls.Clear();remoteMonitors=monitors;
        requestedMonitor=0;requestedMonitorEpoch=0;presentedMonitorEpoch=-1;
        monitorLabel.Text="";
        foreach(var monitor in monitors){
            int index=monitor.Index;
            var button=ToolButton($"Οθόνη {index+1}{(index==0?"*":"")}",index);
            button.AccessibleName=$"Οθόνη {index+1}";
            monitorTips.SetToolTip(button,$"Οθόνη {index+1} · {monitor.Width}×{monitor.Height}"+(index==0?" · Κύρια":""));
            button.Click+=async (_,_)=>await SelectMonitorAsync(index);
            monitorBar.Controls.Add(button);
        }
        monitorBar.Visible=CanControl&&monitors.Length>0;RefreshMonitorButtons();
    }
    void RefreshMonitorButtons(){
        RefreshToolButtons(monitorBar,requestedMonitor);
        monitorLabel.Text=requestedMonitor>=0&&requestedMonitor<remoteMonitors.Length
            ? $"{remoteMonitors[requestedMonitor].Width}×{remoteMonitors[requestedMonitor].Height}" : "";
    }
    async Task SelectMonitorAsync(int index)
    {
        if(!CanControl||session is not {MultiMonitor:true} active||index<0||index>=remoteMonitors.Length||index==requestedMonitor)return;
        requestedMonitor=index;requestedMonitorEpoch++;
        int epoch=requestedMonitorEpoch;
        latestMove=null;displayedCursor=-1;screen.Cursor=Cursors.Default;RefreshMonitorButtons();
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
        if(!CanControl || !Visible || WindowState==FormWindowState.Minimized || latestDesktop?.Take() is not { } next)return;
        if(session?.MultiMonitor==true && next.Epoch!=requestedMonitorEpoch){next.Image.Dispose();return;}
        presentedMonitorEpoch=next.Epoch;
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

    void UpdateStreamStats()
    {
        long now=Environment.TickCount64, elapsed=now-lastStatsAt;
        if(elapsed<1000)return;
        long age=now-lastReceivedAt;
        double fps=receivedFrames*1000.0/elapsed;
        receivedFrames=0;lastStatsAt=now;
        if(age>(session?.StreamV4==true?7500:3500)) { status.Text=$"Δεν έρχεται εικόνα · {age/1000.0:F1}s"; StreamTrace.Write($"viewer no frame for {age}ms"); }
        else if(screen.Image is Image image) {
            status.Text=$"{image.Width}×{image.Height} · {fps:F0} FPS · {(latestDesktop?.VideoActive==true?"H.264":"JPEG")}";
            StreamTrace.Write($"pipeline render {image.Width}x{image.Height} fps={fps:F1} age={age}ms bytes={lastImageBytes} "+
                $"painted={screen.RenderDraw.Count} render_wait_ms={screen.RenderWait.Take()} render_ms={screen.RenderDraw.Take()}");
        }
        else status.Text="Αναμονή εικόνας…";
    }

    async Task ApproveAsync()
    {
        if (session is not { Host: true, Authenticated: true } s || accepted) return;
        accepted = true; listening = false; lock(inputGate)inputSession=s; UpdateButtons();
        Text = "FlameSupport — ΕΝΕΡΓΟΣ ΑΠΟΜΑΚΡΥΣΜΕΝΟΣ ΧΕΙΡΙΣΜΟΣ";
        status.Text = "Ενεργή πρόσβαση από "+DeviceDirectory.Format(s.PeerId!);
        pendingFrames = 0; frameSentAt.Clear(); ackDelayMs = 0; lastFrameAt = 0; lastCaptureAt = 0; captureCostMs = 0; idleCaptures = 0; adaptiveLevel=1;lastAdaptAt=Environment.TickCount64;queuedBytes=0;frameSizes.Clear(); lastAckAt = Environment.TickCount64;
        fastCapture = s.StreamV3 ? null : new FastCapture();
        ShowAccessNotice();
        StreamTrace.Write($"host windows_client_animations={RemotePointer.ClientAnimationsEnabled() switch {true=>"on",false=>"off",_=>"unknown"}}");
        await SafeSend(new Packet("approved"));
        if(session==s){StartClipboard(s);_=directory.CreditAuthenticatedAsync(s);}
        if (session == s && !s.StreamV3) { lastCaptureTrace=lastAckTrace=0; StreamTrace.Write("legacy host stream started"); _=RunHostCaptureAsync(s); }
    }

    async Task RunHostCaptureAsync(Session s)
    {
        // Unlike WM_TIMER, this clock keeps scheduling while window animations or input are active.
        try {
            while(session==s && !s.Token.IsCancellationRequested) {
                _=CaptureAsync();
                await Task.Delay(20,s.Token);
            }
        } catch(OperationCanceledException) { }
    }

    void StartClipboard(Session s)
    {
        if(!s.ClipboardText || !s.Authenticated || session!=s || !accepted)return;
        clipboardBridge=new ClipboardBridge(s);clipboardTimer.Start();
    }

    Task ReceiveClipboardAsync(Session s,string text) => InvokeAsync(()=>{
        if(session==s && accepted && s.ClipboardText)clipboardBridge?.ApplyRemote(text);
    },s.Token);

    void QueueKeyboard(string type,int key,bool flushClipboard)
    {
        var active=session;
        if(active==null)return;
        int epoch=requestedMonitorEpoch;
        if(type!="release"&&active.MultiMonitor&&presentedMonitorEpoch!=epoch)return;
        var previous=keyboardSend;
        keyboardSend=SendAfterAsync();
        async Task SendAfterAsync(){
            try{
                await previous;
                if(session!=active||!CanControl)return;
                if(flushClipboard && clipboardBridge is { } bridge)await bridge.FlushAsync();
                if(session==active&&CanControl&&(type=="release"||!active.MultiMonitor||epoch==requestedMonitorEpoch))await SafeSend(new Packet(type,Key:key,MonitorEpoch:epoch));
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
    void HideAccessNotice()
    {
        var notice=accessNotice;accessNotice=null;
        if(notice!=null&&!notice.IsDisposed){notice.Close();notice.Dispose();}
        RefreshTray();
    }
    async Task CaptureAsync()
    {
        if (!accepted || session is not { Host: true } s || fastCapture is not FastCapture capture) return;
        long now = Environment.TickCount64;
        // A stalled capture/send must not bypass the watchdog.
        if ((capturing && now-lastCaptureAt>10000) ||
            (pendingFrames>0 && now-lastAckAt>10000)) {
            StreamTrace.Write($"host watchdog capturing={capturing} captureAge={now-lastCaptureAt}ms ackAge={now-lastAckAt}ms pending={pendingFrames}");
            End("Η μετάδοση εικόνας διακόπηκε λόγω καθυστέρησης.");
            return;
        }
        if (capturing) return;
        // At most two independent frames in flight; overlap capture and round-trip delay.
        if (s.BinaryFrames && pendingFrames >= (s.StreamV2 ? 2 : 1)) return;
        // Use hysteresis to avoid resizing on individual slow frames.
        if(requestedQuality==0 && now-lastAdaptAt>=3000 && ackDelayMs>0){
            if(ackDelayMs>220||captureCostMs>85)adaptiveLevel=Math.Max(0,adaptiveLevel-1);
            else if(ackDelayMs<120&&captureCostMs<45)adaptiveLevel=Math.Min(2,adaptiveLevel+1);
            lastAdaptAt=now;
        }
        var profile=StreamProfile.Select(requestedQuality,adaptiveLevel,s.StreamV2);
        int interval=s.BinaryFrames?Math.Max(profile.Interval,captureCostMs+5):200;
        if(idleCaptures>=8)interval=Math.Max(interval,85);
        if (now - lastCaptureAt < interval) return;
        capturing = true;
        lastCaptureAt = now;
        try {
            var b = bounds;
            bool force=StreamProfile.NeedsRefresh(now,lastFrameAt);
            // Complete JPEGs avoid dependent patches and periodic refresh makes
            // a stationary desktop distinguishable from a stalled stream.
            var data=await Task.Run(()=>capture.Capture(b,profile,false,s.StreamV2,force));
            if (session != s || !accepted) return;
            int cost = (int)Math.Min(500,Environment.TickCount64-now);
            captureCostMs = captureCostMs == 0 ? cost : (captureCostMs * 3 + cost) / 4;
            if (data == null) { idleCaptures = Math.Min(20,idleCaptures+1); return; }
            if(now-lastCaptureTrace>=1000){lastCaptureTrace=now;StreamTrace.Write($"host capture={cost}ms bytes={data[0].Jpeg.Length} pending={pendingFrames} state={WindowState}");}
            idleCaptures=0;
            lastFrameAt = Environment.TickCount64;
            if (s.BinaryFrames)
            {
                if (frameSentAt.Count == 0) lastAckAt = lastFrameAt;
                int bytes=data.Sum(f=>f.Jpeg.Length);frameSizes.Enqueue(bytes);queuedBytes+=bytes;
                frameSentAt.Enqueue(lastFrameAt); pendingFrames = frameSentAt.Count;
                long sendStart=Environment.TickCount64;
                await Task.Run(async () => {
                    if(s.StreamV2)await s.SendPatchAsync(data[0],false);
                    else await s.SendFrameAsync(data[0].Jpeg);
                });
                long sendMs=Environment.TickCount64-sendStart;
                if(sendMs>200)StreamTrace.Write($"host slow send={sendMs}ms bytes={bytes}");
            }
            else await SafeSend(new Packet("frame", Image: Convert.ToBase64String(data[0].Jpeg)));
        } catch(Exception ex) { if (session == s) { StreamTrace.Write("host capture error "+ex.GetType().Name); End("Σφάλμα μετάδοσης: "+ex.Message); } }
        finally { if(session==s)capturing = false; }
    }

    async Task Pointer(MouseEventArgs e, string type)
    {
        if (!CanControl || screen.Image == null || (session?.MultiMonitor==true&&presentedMonitorEpoch!=requestedMonitorEpoch)) return;
        var imageRect=ViewerBox.ImageBounds(screen.ClientSize,screen.Image.Size,screen.ViewMode);
        if(imageRect.IsEmpty)return;
        var point=ViewerBox.RemotePoint(e.Location,imageRect);
        int x=point.X,y=point.Y;
        int button = PointerButton(e.Button);
        if ((type == "down" || type == "up") && button == 0) return;
        await SafeSend(new Packet(type, X: x, Y: y, Button: button, Delta: e.Delta,MonitorEpoch:presentedMonitorEpoch));
    }

    void ApplyInput(Packet p,Rectangle? display=null)
    {
        idleCaptures = 0;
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
        foreach (int k in heldKeys) Key(k, true);
        foreach (int b in heldButtons) MouseButton(b, true);
        heldKeys.Clear(); heldButtons.Clear();
    }
    void End(string message)
    {
        var s = session; session = null; accepted = false; listening=false;
        timer.Stop(); clipboardTimer.Stop(); clipboardBridge?.Dispose(); clipboardBridge=null;
        keyboardSend=Task.CompletedTask; capturing=false;
        SetMonitorButtons([]);displayedCursor=-1;screen.Cursor=Cursors.Default;
        lock(inputGate){inputSession=null;ReleaseInput();}
        if(s!=null)disconnecting=Task.WhenAll(disconnecting,s.CloseGracefullyAsync());
        latestDesktop?.Dispose(); latestDesktop=null;
        HideAccessNotice(); pendingFrames = 0; frameSentAt.Clear();
        var capture = fastCapture; fastCapture = null;
        if(capture != null) _ = Task.Run(capture.Dispose);
        if (fullscreen) ToggleFullscreen();
        if (s is {Host:false} && WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        Text = "FlameSupport"; TopMost = false; listening = false;
        latestMove=null;if(s is {Host:false}&&!homeSize.IsEmpty){Size=homeSize;homeSize=Size.Empty;}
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
