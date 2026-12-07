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
    internal static Rectangle ImageBounds(Size client,Size image,int mode)
    {
        if(client.Width<1||client.Height<1||image.Width<1||image.Height<1)return Rectangle.Empty;
        if(mode==2)return new Rectangle(Point.Empty,client);
        double scale=mode==1?1:Math.Min(client.Width/(double)image.Width,client.Height/(double)image.Height);
        int w=Math.Max(1,(int)Math.Round(image.Width*scale)),h=Math.Max(1,(int)Math.Round(image.Height*scale));
        return new Rectangle((client.Width-w)/2,(client.Height-h)/2,w,h);
    }
    internal static Point RemotePoint(Point point,Rectangle image)=>new(
        (int)Math.Clamp((point.X-image.X)/(double)Math.Max(1,image.Width)*10000,0,10000),
        (int)Math.Clamp((point.Y-image.Y)/(double)Math.Max(1,image.Height)*10000,0,10000));
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Image is not Image image || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        var rect=ImageBounds(ClientSize,image.Size,ViewMode);
        int x=rect.X,y=rect.Y,w=rect.Width,h=rect.Height;
        if (w == image.Width && h == image.Height) e.Graphics.DrawImageUnscaled(image, x, y);
        else {
            e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(image, new Rectangle(x,y,w,h), 0,0,image.Width,image.Height,GraphicsUnit.Pixel);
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
    readonly ActionButton update=new(){Text=UpdateLabel,AutoSize=true,FlatStyle=FlatStyle.Flat,ForeColor=Color.FromArgb(145,207,255)};
    readonly FlowLayoutPanel updates=new(){Dock=DockStyle.Fill,AutoSize=true};
    CancellationTokenSource? updateCancel;
    bool closeAfterCancel;
    readonly ActionButton settings=new() { Text = "Ρυθμίσεις", AutoSize = true };
    readonly ActionButton join=new() { Text = "Σύνδεση", AutoSize = false };
    readonly ActionButton copy=new() { Text = "Αντιγραφή", AutoSize = true };
    readonly ActionButton stop=new() { Text = "Αποσύνδεση", AutoSize = true, Visible = false };
    readonly ActionButton resume=new() { Text = "Ενεργοποίηση πρόσβασης", AutoSize = true, Visible = false };
    readonly ActionButton retry=new() { Text = "Επανάληψη", AutoSize = true, Visible = false };
    readonly Label status = new() { Text = "Σύνδεση στον server…", AutoSize = true, MaximumSize = new Size(380,0) };
    readonly ViewerBox screen = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(8,15,26), Visible = false };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    readonly System.Windows.Forms.Timer listener = new() { Interval = 1600 };
    readonly System.Windows.Forms.Timer clipboardTimer = new() { Interval = 80 };
    ClipboardBridge? clipboardBridge;
    readonly HashSet<int> heldKeys = new(), heldButtons = new();
    readonly object inputGate=new();
    Session? inputSession;
    bool minimizing;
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
    readonly ComboBox quality=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=165,AccessibleName="Ποιότητα εικόνας"};
    readonly FlowLayoutPanel monitorBar=new(){AutoSize=true,WrapContents=true,Margin=new Padding(0,0,4,0),Visible=false};
    readonly FlowLayoutPanel remoteBar=new(){Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty,Padding=new Padding(8,5,8,5),BackColor=Theme.Card,Visible=false};
    readonly Panel viewport=new(){Dock=DockStyle.Fill,BackColor=Color.FromArgb(8,15,26),Margin=Padding.Empty};
    readonly Label peerLabel=new(){AutoSize=true,Margin=new Padding(3,10,8,0),ForeColor=Color.White};
    readonly Label remoteStats=new(){AutoSize=false,Size=new Size(220,32),TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Light,Margin=new Padding(4,2,0,0)};
    readonly ComboBox remoteQuality=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=148,AccessibleName="Ποιότητα απομακρυσμένης εικόνας"};
    readonly ComboBox viewMode=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=195,AccessibleName="Μέγεθος προβολής"};
    readonly ComboBox monitorSelect=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=200,AccessibleName="Επιλογή οθόνης",Visible=false};
    readonly ActionButton remoteStop=new(){Text="× Αποσύνδεση",AutoSize=true,BackColor=Color.FromArgb(182,46,57)};
    bool syncingControls;
    readonly ToolTip monitorTips=new();
    MonitorInfo[] remoteMonitors=[];
    int requestedMonitor,requestedMonitorEpoch,presentedMonitorEpoch=-1;
    static readonly string[] Modes=["Αυτόματη","Ταχύτητα","Ισορροπημένη","Υψηλή · Full HD"];
    Form? accessNotice;
    NotifyIcon? appTray;
    ContextMenuStrip? appTrayMenu;
    bool exitRequested;
    int displayedCursor=-1;
    ToolStripItem? activeNoticeItem;
    bool fullscreen;
    Rectangle windowedBounds;
    FormWindowState windowedState;
    TableLayoutPanel? mainLayout;
    Control? homePanel,sessionBar;
    readonly ActionButton fullscreenButton=new() { Text = "Πλήρης οθόνη (F11)", AutoSize = true, Visible = false };
    Rectangle bounds;
    string allowedId = "", localPassword = "";
    string? pinnedKey;
    const string RegistryPath = @"HKEY_CURRENT_USER\Software\RemoteConnect";
    sealed record Saved(string Id, string PublicKey, string Password);
    static string Normalize(string s) => s.Replace(" ", "").Replace("-", "").Trim();

    public RemoteForm()
    {
        directory = new DeviceDirectory(identity);
        Text = "FlameSupport";
        Icon=FlameMark.AppIcon;
        SuspendLayout();
        Font=new Font("Segoe UI",10);
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Theme.Night;ForeColor=Color.White;DoubleBuffered=true;
        ClientSize=new Size(520,590);MinimumSize=new Size(460,550);
        var layout=new TableLayoutPanel{AutoScroll=true,Dock=DockStyle.Fill,Padding=new Padding(22),ColumnCount=1,RowCount=4};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        mainLayout=layout;
        var home=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=3,Margin=Padding.Empty};
        home.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<3;i++)home.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        homePanel=home;layout.Controls.Add(home,0,0);
        var heading=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Margin=new Padding(0,0,0,12)};
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var brand=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};
        brand.Controls.Add(new FlameMark());brand.Controls.Add(Theme.Caption("FlameSupport",17,true));
        heading.Controls.Add(brand,0,0);heading.Controls.Add(settings,1,0);home.Controls.Add(heading,0,0);
        var local=new Surface(2){RowCount=2};
        local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        local.Controls.Add(Theme.Caption("Το ID μου"),0,0);
        ownId.Font=new Font("Segoe UI",24,FontStyle.Bold);ownId.BackColor=Theme.Card;
        ownId.ForeColor=Theme.Light;ownId.BorderStyle=BorderStyle.None;ownId.TabStop=false;
        ownId.AccessibleName="Το ID μου";copy.Anchor=AnchorStyles.Right;
        local.Controls.Add(ownId,0,1);local.Controls.Add(copy,1,1);home.Controls.Add(local,0,1);
        var connect=new Surface(1){RowCount=4};
        for(int i=0;i<3;i++)connect.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        // Reserve only the button height and its margin; never distribute extra vertical space here.
        connect.RowStyles.Add(new RowStyle(SizeType.Absolute,53));
        connect.Controls.Add(Theme.Caption("Σύνδεση σε άλλο PC",13,true),0,0);
        targetId.PlaceholderText="ID υπολογιστή";remotePassword.PlaceholderText="Κωδικός πρόσβασης";
        connect.Controls.Add(Theme.Input(targetId,"ID άλλου PC"),0,1);
        connect.Controls.Add(Theme.Input(remotePassword,"Κωδικός άλλου PC"),0,2);
        join.BackColor=Theme.Blue;join.Font=new Font("Segoe UI",11,FontStyle.Bold);
        join.Dock=DockStyle.None;join.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        join.Margin=new Padding(0,9,0,0);join.Height=44;
        join.MinimumSize=new Size(0,44);join.MaximumSize=new Size(0,44);
        connect.Controls.Add(join,0,3);home.Controls.Add(connect,0,2);
        var bottom=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=new Padding(0,6,0,0)};
        stop.BackColor=Color.FromArgb(151,47,61);
        foreach(var b in new[]{stop,resume,retry})bottom.Controls.Add(b);
        quality.FlatStyle=FlatStyle.Flat;quality.BackColor=Theme.Card;quality.ForeColor=Color.White;
        quality.Items.AddRange(Modes);
        int savedMode=0;
        try{if(Registry.GetValue(RegistryPath,"Quality",0) is int q && q is >=0 and <=3)savedMode=q;}catch{}
        quality.SelectedIndex=savedMode;
        quality.SelectedIndexChanged+=async (_,_)=>{
            if(remoteQuality.SelectedIndex!=quality.SelectedIndex){
                syncingControls=true;remoteQuality.SelectedIndex=quality.SelectedIndex;syncingControls=false;
            }
            try{Registry.SetValue(RegistryPath,"Quality",quality.SelectedIndex,RegistryValueKind.DWord);}catch{}
            if(CanControl && session?.StreamV2==true){
                await SafeSend(new Packet("quality",Quality:quality.SelectedIndex));
                if(CanControl)screen.Focus();
            }
        };
        bottom.Controls.Add(Theme.Caption("Ποιότητα"));
        bottom.Controls.Add(quality);
        status.ForeColor=Theme.Muted;status.Margin=new Padding(8,4,3,3);
        status.TextChanged+=(_,_)=>status.ForeColor=status.Text.StartsWith("Online")?Color.FromArgb(95,224,178):Theme.Muted;
        bottom.Controls.Add(status);sessionBar=bottom;
        var barHost=new Panel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,Margin=Padding.Empty};
        barHost.Controls.Add(bottom);barHost.Controls.Add(remoteBar);layout.Controls.Add(barHost,0,1);
        foreach(var combo in new[]{remoteQuality,viewMode,monitorSelect}){
            combo.FlatStyle=FlatStyle.Flat;combo.BackColor=Theme.Field;combo.ForeColor=Color.White;combo.Margin=new Padding(3,7,3,3);
        }
        remoteQuality.Items.AddRange(Modes);remoteQuality.SelectedIndex=savedMode;
        remoteQuality.SelectedIndexChanged+=(_,_)=>{if(!syncingControls&&remoteQuality.SelectedIndex>=0)quality.SelectedIndex=remoteQuality.SelectedIndex;};
        viewMode.Items.AddRange(new object[]{"Προσαρμογή στο παράθυρο","100% εικόνας","Πλήρης κάλυψη"});
        viewMode.SelectedIndex=0;
        viewMode.SelectedIndexChanged+=(_,_)=>{ConfigureViewport();if(CanControl)screen.Focus();};
        monitorSelect.SelectedIndexChanged+=async (_,_)=>{if(!syncingControls&&monitorSelect.SelectedIndex>=0)await SelectMonitorAsync(monitorSelect.SelectedIndex);};
        remoteStop.Click+=(_,_)=>End("Η σύνδεση τερματίστηκε.");
        status.TextChanged+=(_,_)=>remoteStats.Text=status.Text;
        foreach(Control control in new Control[]{peerLabel,monitorSelect,monitorBar,viewMode,remoteQuality,fullscreenButton,remoteStop,remoteStats})remoteBar.Controls.Add(control);
        viewport.Controls.Add(screen);layout.Controls.Add(viewport,0,2);
        viewport.Resize+=(_,_)=>{if(CanControl&&screen.ViewMode==1)ConfigureViewport();};
        update.BackColor=Theme.Night;update.Padding=new Padding(1,3,1,3);
        updates.Controls.Add(update);
        updates.Controls.Add(new Label{Text="v"+Updater.Current.ToString(3),AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(5,11,0,0)});
        layout.Controls.Add(updates,0,3);
        update.Click+=async (_,_)=>await CheckUpdatesAsync();
        Controls.Add(layout);
        ResumeLayout(true);
        fullscreenButton.Click += (_,_) => ToggleFullscreen();
        Resize += (_,_) => {
            bool minimized=WindowState==FormWindowState.Minimized;
            if(minimized!=minimizing){minimizing=minimized;StreamTrace.Write("window "+(minimized?"minimized":"restored"));}
            if(!minimized) { ApplyViewerLayout(); PresentLatestDesktop(); screen.Invalidate(); }
        };
        LoadSettings();
        UpdateButtons();
        Shown += async (_,_) => { InitializeAppTray(); await RegisterAsync(); };
        retry.Click += async (_,_) => await RegisterAsync();
        settings.Click += (_,_) => OpenSettings();
        join.Click += async (_,_) => await JoinAsync();
        targetId.KeyDown += (_,e) => {if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;remotePassword.Focus();}};
        remotePassword.KeyDown += async (_,e) => { if(e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await JoinAsync(); } };
        copy.Click += async (_,_) => { try { Clipboard.SetText(ownId.Text);copy.Text="Αντιγράφηκε";await Task.Delay(1200);if(!closing)copy.Text="Αντιγραφή"; } catch {status.Text="Αδυναμία αντιγραφής.";} };
        stop.Click += (_,_) => { if(session?.Host==true)paused=true; End("Η πρόσβαση διακόπηκε."); };
        resume.Click += (_,_) => { paused = false; UpdateButtons(); _ = ListenAsync(); };
        listener.Tick += async (_,_) => await ListenAsync();
        listener.Start();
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
            appTrayMenu?.Dispose();activeNoticeItem=null;identity.Dispose(); };
    }
    void InitializeAppTray()
    {
        if(appTray!=null)return;
        var menu=new ContextMenuStrip();
        menu.Items.Add("Άνοιγμα FlameSupport",null,(_,_)=>RestoreApp());
        activeNoticeItem=menu.Items.Add("Ενεργή πρόσβαση — Εμφάνιση ειδοποίησης",null,(_,_)=>RestoreAccessNotice());
        activeNoticeItem.Visible=false;
        menu.Items.Add("Διακοπή / παύση εισερχόμενης πρόσβασης",null,(_,_)=>{paused=true;if(session is {Host:true})End("Η πρόσβαση διακόπηκε.");UpdateButtons();});
        menu.Items.Add("Ενεργοποίηση πρόσβασης",null,(_,_)=>{paused=false;RestoreApp();UpdateButtons();_=ListenAsync();});
        menu.Items.Add("Έξοδος FlameSupport",null,(_,_)=>{exitRequested=true;BeginInvoke((Action)Close);});
        var tray=new NotifyIcon{Icon=FlameMark.AppIcon,Text="FlameSupport",ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>RestoreApp();appTray=tray;appTrayMenu=menu;
    }
    internal void RestoreFromTray()=>RestoreApp();
    void RestoreApp(){if(closing||IsDisposed)return;Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;Activate();}
    void RestoreAccessNotice(){if(accessNotice is {IsDisposed:false} notice){notice.WindowState=FormWindowState.Normal;notice.Activate();}}

    bool CanControl => session is { Host:false, Authenticated:true } && accepted;
    bool Configured => localPassword.Length is >=12 and <=256;
    void LoadSettings()
    {
        try {
            var stored = Registry.GetValue(RegistryPath,"PrivateSettingsV3",null) as byte[];
            if(stored == null || stored.Length==0) return;
            var bytes = ProtectedData.Unprotect(stored,null,DataProtectionScope.CurrentUser);
            try {
                var value = System.Text.Json.JsonSerializer.Deserialize<Saved>(bytes);
                if(value != null && ((value.Id=="" && value.PublicKey=="") || (DeviceDirectory.ValidId(value.Id) && value.PublicKey.Length>0)) && value.Password.Length is >=12 and <=256) {
                    allowedId=value.Id; pinnedKey=value.PublicKey; localPassword=value.Password;
                    targetId.Text=DeviceDirectory.Format(allowedId);
                }
            } finally { CryptographicOperations.ZeroMemory(bytes); }
        } catch { status.Text="Οι τοπικές ρυθμίσεις χρειάζονται επαναφορά."; }
    }
    void SaveSettings(string id,string key,string password)
    {
        var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Saved(id,key,password));
        try { Registry.SetValue(RegistryPath,"PrivateSettingsV3",ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser),RegistryValueKind.Binary); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        allowedId=id; pinnedKey=key; localPassword=password; targetId.Text=DeviceDirectory.Format(id);
    }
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
        quality.Enabled=idle||(CanControl&&session?.StreamV2==true);
        stop.Visible=session!=null&&!listening;
        fullscreenButton.Visible=CanControl;
        remoteQuality.Enabled=CanControl&&session?.StreamV2==true;
        resume.Visible=paused&&Configured&&session==null&&!busy;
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
            update.Text="Έλεγχος για νέα έκδοση…";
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
                restart=await Updater.InstallAsync(release,text=>update.Text=text,cancel.Token);
            }
        }catch(Exception ex){
            StreamTrace.Write("update failed: "+ex.GetType().Name+" "+ex.Message);
            if(!closeAfterCancel)MessageBox.Show(this,"Η ενημέρωση δεν ολοκληρώθηκε. "+ex.Message,
                "FlameSupport",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{
            updateCancel=null;busy=false;update.Text=UpdateLabel;UpdateButtons();
        }
        if(restart||closeAfterCancel){exitRequested=true;Close();return;}
        if(!Configured||paused)status.Text=directory.Id==null?"Εκτός σύνδεσης":"Online • Εισερχόμενη πρόσβαση κλειστή";
        _=ListenAsync();
    }

    void OpenSettings()
    {
        if(busy||(session!=null&&!listening))return;
        busy=true;if(listening)End("Ρυθμίσεις");UpdateButtons();
        try {
            using var form=new Form {Text="Ρυθμίσεις",ClientSize=new Size(440,340),
                StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,MinimizeBox=false,Font=Font,BackColor=BackColor,ForeColor=ForeColor};
            var box=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(22),FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
            var pass=new TextBox {Width=370,UseSystemPasswordChar=true,MaxLength=256,PlaceholderText="Νέος κωδικός (12+ χαρακτήρες)"};
            var show=new CheckBox {Text="Εμφάνιση κωδικού",AutoSize=true};
            show.CheckedChanged+=(_,_)=>pass.UseSystemPasswordChar=!show.Checked;
            var save=new ActionButton {Text="Αποθήκευση",AutoSize=true,BackColor=Color.RoyalBlue,FlatStyle=FlatStyle.Flat};
            var remove=new ActionButton {Text="Απενεργοποίηση πρόσβασης",AutoSize=true,Visible=Configured,BackColor=Color.FromArgb(128,45,58),FlatStyle=FlatStyle.Flat};
            box.Controls.Add(Theme.Caption("Πρόσβαση σε αυτό το PC",15,true));
            box.Controls.Add(new Label {Text=allowedId.Length>0?"Πρόσβαση μόνο από "+DeviceDirectory.Format(allowedId):Configured?"Η πρόσβαση με κωδικό είναι ενεργή.":"Κωδικός αυτού του PC",AutoSize=true});
            var field=Theme.Input(pass,"Νέος κωδικός");field.Dock=DockStyle.None;field.AutoSize=false;field.Size=new Size(380,49);save.BackColor=Theme.Blue;box.Controls.Add(field);box.Controls.Add(show);box.Controls.Add(save);box.Controls.Add(remove);
            form.Controls.Add(box);form.AcceptButton=save;
            save.Click+=(_,_)=>{
                if(pass.Text.Trim().Length<12){MessageBox.Show(form,"Χρειάζονται τουλάχιστον 12 χαρακτήρες.");return;}
                if(MessageBox.Show(form,"Όποιος γνωρίζει το ID και τον κωδικό θα μπορεί να χειρίζεται αυτό το PC χωρίς νέα αποδοχή όσο η εφαρμογή είναι ανοιχτή. Ενεργοποίηση;",
                    "Πρόσβαση με κωδικό",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                try{SaveSettings("","",pass.Text);paused=false;form.Close();}
                catch(Exception ex){MessageBox.Show(form,ex.Message);}
            };
            remove.Click+=(_,_)=>{
                try{
                    Registry.SetValue(RegistryPath,"PrivateSettingsV3",Array.Empty<byte>(),RegistryValueKind.Binary);
                    allowedId="";pinnedKey=null;localPassword="";paused=true;form.Close();
                }catch(Exception ex){MessageBox.Show(form,ex.Message);}
            };
            form.ShowDialog(this);
        }finally{busy=false;UpdateButtons();}
        status.Text=Configured?(paused?"Πρόσβαση σε παύση":"Online"):"Εισερχόμενη πρόσβαση κλειστή";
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
            for(int attempt=0;;attempt++){
                current=new Session("direct/"+hostId,asHost);
                session=current;accepted=false;listening=asHost;UpdateButtons();
                status.Text=asHost?"Ενεργοποίηση πρόσβασης…":"Σύνδεση…";
                try{
                    await previousClose.WaitAsync(current.Token);
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(current.Token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(15));await directory.ConnectAsync(current,hostId,deadline.Token);
                    break;
                }catch(Exception ex) when(session==current && !current.Token.IsCancellationRequested && attempt<5 &&
                    DeviceDirectory.RetryableStatus(DeviceDirectory.RelayStatus(ex,current.Socket.HttpStatusCode))){
                    var code=DeviceDirectory.RelayStatus(ex,current.Socket.HttpStatusCode);
                    status.Text=code==System.Net.HttpStatusCode.Conflict
                        ? $"Αναμονή διαθεσιμότητας PC… ({attempt+1}/5)"
                        : $"Επανασύνδεση στον server… ({attempt+1}/5)";
                    await Task.Delay(DeviceDirectory.RetryDelay(attempt),current.Token);
                    if(session!=current)return;
                    current.Dispose();
                }
            }
            if(session!=current)return;
            if(asHost){hostFailures=0;nextListenAt=0;status.Text=allowedId.Length>0?"Online • Μόνο "+DeviceDirectory.Format(allowedId):"Online";}
            if(!asHost)_=Expire(current,TimeSpan.FromSeconds(60),true);
            await ReadLoop(current,password,hostId);
            if(session==current)End(!asHost&&!accepted?"Δεν έγινε σύνδεση. Έλεγξε τον κωδικό.":"Η σύνδεση τερματίστηκε.");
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
                    :!asHost&&ex is WebSocketException?"Το PC δεν είναι διαθέσιμο. Έλεγξε το ID ή δοκίμασε αργότερα."
                    :ex is CryptographicException?"Απορρίφθηκε: λάθος κωδικός ή μη έγκυρη συσκευή.":"Σύνδεση: "+ex.Message);
            }
        }
    }
    async Task Expire(Session s,TimeSpan delay,bool onlyUnapproved)
    {
        try{await Task.Delay(delay,s.Token);if(session==s&&(!onlyUnapproved||!accepted))End("Η σύνδεση έληξε.");}
        catch(OperationCanceledException){}
    }
    async Task ReadLoop(Session s, string password,string hostId)
    {
        using var parts=new ImageParts();
        bool helloSent = false;
        Rectangle batchDirty = Rectangle.Empty;
        string? expectedKey=null;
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
                if(s.Host&&allowedId.Length!=0&&peer!=allowedId)throw new CryptographicException();
                helloSent=true;listening=false;UpdateButtons();
                _=Expire(s,TimeSpan.FromSeconds(30),true);
                expectedKey=await directory.LookupAsync(peer);
                if(session!=s)return;
                if(peer==allowedId&&expectedKey!=pinnedKey)throw new CryptographicException();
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
                    s.EstablishKeys(password, identity.PublicKey);
                    // A caller must prove password knowledge before receiving any password-bound ciphertext.
                    if(!s.Host)await s.SendAsync(new Packet("auth", BinaryFrames:true,DeltaFrames:true,StreamV2:true,Quality:quality.SelectedIndex,StreamV3:true,StreamV4:true,ClipboardText:true,MultiMonitor:true,CursorSync:true));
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
                if(s.Host)requestedQuality=s.StreamV2?Math.Clamp(p.Quality,0,3):0;
                s.Authenticated = true;
                if(s.Host){
                    await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:s.StreamV2,StreamV3:s.StreamV3,StreamV4:s.StreamV4,ClipboardText:s.ClipboardText,MultiMonitor:s.MultiMonitor,CursorSync:s.CursorSync));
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
                    accepted = true; status.Text = "Αναμονή εικόνας…";
                    lastReceivedAt=lastStatsAt=Environment.TickCount64;receivedFrames=lastImageBytes=0;
                    homeSize=Size; Size = new Size(1200,800); screen.Visible = true;
                    peerLabel.Text="● "+DeviceDirectory.Format(s.PeerId??hostId);viewMode.SelectedIndex=0;
                    UpdateButtons(); ApplyViewerLayout(); screen.Focus(); timer.Start();
                    StartClipboard(s);
                    if(s.StreamV3) {
                        var slot=new LatestDesktopFrame(); latestDesktop=slot;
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
        syncingControls=true;monitorSelect.Items.Clear();
        foreach(var monitor in monitors){
            int index=monitor.Index;
            monitorSelect.Items.Add($"Οθόνη {index+1}{(index==0?" *":"")} · {monitor.Width}×{monitor.Height}");
            var button=new ActionButton{Text=$"Οθόνη {index+1}{(index==0?"*":"")}",AutoSize=true,Padding=new Padding(6,3,6,3),Margin=new Padding(2),Tag=index,AccessibleName=$"Οθόνη {index+1}"};
            monitorTips.SetToolTip(button,$"Οθόνη {index+1} · {monitor.Width}×{monitor.Height}"+(index==0?" · Κύρια":""));
            button.Click+=async (_,_)=>await SelectMonitorAsync(index);
            monitorBar.Controls.Add(button);
        }
        monitorSelect.SelectedIndex=monitors.Length>0?0:-1;syncingControls=false;
        monitorSelect.Visible=CanControl&&monitors.Length>0;
        monitorBar.Visible=CanControl&&monitors.Length>1;RefreshMonitorButtons();
    }
    void RefreshMonitorButtons(){
        foreach(var button in monitorBar.Controls.OfType<ActionButton>())
            button.BackColor=button.Tag is int index&&index==requestedMonitor?Theme.Blue:Theme.Line;
    }
    async Task SelectMonitorAsync(int index)
    {
        if(!CanControl||session is not {MultiMonitor:true} active||index<0||index>=remoteMonitors.Length||index==requestedMonitor)return;
        requestedMonitor=index;requestedMonitorEpoch++;
        syncingControls=true;monitorSelect.SelectedIndex=index;syncingControls=false;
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
        if(!CanControl || WindowState==FormWindowState.Minimized || latestDesktop?.Take() is not { } next)return;
        if(session?.MultiMonitor==true && next.Epoch!=requestedMonitorEpoch){next.Image.Dispose();return;}
        presentedMonitorEpoch=next.Epoch;
        var previous=screen.Image;bool changedSize=previous?.Size!=next.Image.Size;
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
            status.Text=$"{image.Width}×{image.Height} · {fps:F0} FPS · {lastImageBytes/1024} KB";
            StreamTrace.Write($"viewer {image.Width}x{image.Height} fps={fps:F1} age={age}ms bytes={lastImageBytes}");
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
        if(CanControl && session?.StreamV2==true && keyData==Keys.F8){
            var menu=new ContextMenuStrip();
            for(int i=0;i<Modes.Length;i++){
                int mode=i;
                var item=new ToolStripMenuItem(Modes[i]){Checked=quality.SelectedIndex==i};
                item.Click+=(_,_)=>quality.SelectedIndex=mode;
                menu.Items.Add(item);
            }
            menu.Closed+=(_,_)=>{menu.Dispose();if(CanControl)screen.Focus();};
            menu.Show(screen,new Point(16,16));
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
        }
        ApplyViewerLayout();
        if (CanControl) screen.Focus();
    }
    void ApplyViewerLayout()
    {
        if (mainLayout == null || homePanel==null || sessionBar==null || WindowState==FormWindowState.Minimized) return;
        bool remote=CanControl;
        mainLayout.SuspendLayout();
        homePanel.Visible=!remote;
        sessionBar.Visible=!remote;remoteBar.Visible=remote;
        fullscreenButton.Text=fullscreen?"Έξοδος F11":"Fullscreen F11";
        mainLayout.AutoScroll=!remote;
        mainLayout.Padding=remote?Padding.Empty:new Padding(22);
        screen.Margin=Padding.Empty;
        mainLayout.ResumeLayout(true);
        fullscreenButton.Visible=remote;
        ConfigureViewport();
    }
    void ConfigureViewport()
    {
        int mode=Math.Max(0,viewMode.SelectedIndex);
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
        var notice = new AccessNoticeForm {
            Text = "FlameSupport • Ενεργή πρόσβαση", FormBorderStyle = FormBorderStyle.FixedSingle,
            ControlBox = true, MinimizeBox = true, MaximizeBox = false, ShowInTaskbar = true, TopMost = true, StartPosition = FormStartPosition.Manual,
            Icon=SystemIcons.Shield,
            BackColor = Color.FromArgb(155,35,45), ForeColor = Color.White, ClientSize = new Size(350,100),
            Font = new Font("Segoe UI",10,FontStyle.Bold)
        };
        var label = new Label { Text = "Ο υπολογιστής ελέγχεται απομακρυσμένα\nID: " + DeviceDirectory.Format(session!.PeerId!),
            Dock = DockStyle.Top, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
        var disconnect = new Button { Text = "Διακοπή πρόσβασης", Dock = DockStyle.Bottom, Height = 38,
            BackColor = Color.White, ForeColor = Color.FromArgb(140,25,35), FlatStyle = FlatStyle.Flat };
        disconnect.Click += (_,_) => { paused = true; End("Η πρόσβαση διακόπηκε."); };
        notice.FormClosing += (_,e) => { if (accessNotice == notice && !closing) { e.Cancel = true; notice.WindowState=FormWindowState.Minimized; } };
        notice.Controls.Add(label); notice.Controls.Add(disconnect);
        var area = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromControl(this).WorkingArea;
        notice.Location = new Point(area.Right - notice.Width - 12, area.Top + 12);
        accessNotice = notice;
        // Use the existing tray icon to expose the active-session notice and controls.
        if(activeNoticeItem!=null)activeNoticeItem.Visible=true;
        if(appTray!=null){appTray.Icon=SystemIcons.Shield;appTray.Text="FlameSupport — Ενεργή απομακρυσμένη πρόσβαση";}
        notice.Show();notice.WindowState=FormWindowState.Minimized;
        appTray?.ShowBalloonTip(5000,"FlameSupport — Ενεργή πρόσβαση","Ο υπολογιστής ελέγχεται απομακρυσμένα. Από το εικονίδιο μπορείς να διακόψεις την πρόσβαση.",ToolTipIcon.Warning);
    }
    void HideAccessNotice()
    {
        if(activeNoticeItem!=null)activeNoticeItem.Visible=false;
        if(appTray!=null){appTray.Icon=FlameMark.AppIcon;appTray.Text="FlameSupport";}
        var notice = accessNotice; accessNotice = null;
        if (notice != null) { notice.Close(); notice.Dispose(); }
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
        SetCursorPos(target.Left + (int)(p.X / 10000.0 * (target.Width - 1)), target.Top + (int)(p.Y / 10000.0 * (target.Height - 1)));
        if (p.Type == "wheel") mouse_event(0x0800, 0, 0, Math.Clamp(p.Delta, -1200, 1200), UIntPtr.Zero);
        if ((p.Type is "down" or "up") && p.Button is >= 1 and <= 5)
        {
            bool down = p.Type == "down";
            if (down) heldButtons.Add(p.Button); else heldButtons.Remove(p.Button);
            MouseButton(p.Button, !down);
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
        var s = session; session = null; accepted = false;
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

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
