using System.Drawing.Drawing2D;
using Microsoft.Win32;

internal sealed class IslandFlame(bool tab) : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(tab){
            using var path=Theme.Round(new Rectangle(0,-12,Width-1,Height+11),LogicalToDeviceUnits(12));
            using var body=new SolidBrush(Theme.SessionRail);
            using var rim=new Pen(Color.FromArgb(114,101,154));
            g.FillPath(body,path);g.DrawPath(rim,path);
        }
        double wave=tab||SystemInformation.HighContrast?0:Math.Sin(Environment.TickCount64/290d);
        float size=Math.Min(Width,Height)-LogicalToDeviceUnits(tab?4:7);
        if(size<1)return;
        int side=(int)Math.Round(size);
        FlameMark.DrawVector(g,new Rectangle((Width-side)/2,(Height-side)/2,side,side),(float)wave*3f);
    }
    internal void Prepare(){
        SetStyle(ControlStyles.SupportsTransparentBackColor|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        BackColor=tab?Theme.SessionRail:Color.Transparent;Cursor=Cursors.SizeWE;
        if(tab)SizeChanged+=(_,_)=>{
            if(Width<4||Height<4)return;
            using var path=Theme.Round(new Rectangle(0,-12,Width,Height+12),LogicalToDeviceUnits(12));
            Region=new Region(path);
        };
    }
}

internal sealed class SessionHud : Control
{
    string caption="";
    internal SessionHud()
    {
        Name="SessionLatency";
        Size=new Size(176,30);
        Font=new Font("Consolas",9f,FontStyle.Regular,GraphicsUnit.Point);
        SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.ResizeRedraw,true);
        TabStop=false;
    }
    internal void SetCaption(string value)
    {
        if(caption==value)return;
        caption=value;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        g.Clear(Theme.Viewer);
        var bounds=new Rectangle(0,0,Width-1,Height-1);
        using var path=Theme.Round(bounds,Height);
        using var fill=new SolidBrush(Color.FromArgb(210,24,24,27));
        using var edge=new Pen(Color.FromArgb(32,255,255,255));
        g.FillPath(fill,path);
        g.DrawPath(edge,path);
        double wave=0.55+0.45*Math.Sin(Environment.TickCount64/280d);
        using var dot=new SolidBrush(Color.FromArgb((int)(180+75*wave),52,211,153));
        g.FillEllipse(dot,11,(Height-8)/2,8,8);
        TextRenderer.DrawText(g,caption,Font,new Rectangle(26,0,Width-34,Height),Color.FromArgb(250,250,250),
            TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis);
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x84){m.Result=(nint)(-1);return;}
        base.WndProc(ref m);
    }
}

internal sealed partial class RemoteForm
{
    readonly IslandFlame islandTab=new(true){Name="SessionHandle",Visible=false,Size=new Size(58,22)};
    readonly IslandFlame islandFlame=new(false){Dock=DockStyle.Fill,Margin=new Padding(0,0,6,0)};
    readonly ActionButton islandPin=SessionShortcut("SessionPin","Καρφίτσωμα γραμμής",ButtonGlyph.Pin);
    readonly ActionButton islandMore=SessionShortcut("SessionTools","Εργαλεία και συνομιλία",ButtonGlyph.More);
    readonly ContextMenuStrip islandMenu=new();
    bool islandPinned;
    int islandPosition=500,dragLeft;
    Point? dragStart;
    string? islandMetrics;
    internal static int IslandLeft(int client,int width,int position)=>
        (int)Math.Round(Math.Max(0,client-width)*Math.Clamp(position,0,1000)/1000d);
    internal static string LinkGrade(long rtt,bool healthy)=>!healthy?"Poor":rtt<0?"—":rtt<80?"Excellent":rtt<180?"Moderate":"Poor";

    readonly SessionHud sessionHud=new();

    void UpdateIslandMetrics(double fps,bool healthy,long now){
        if(!CanControl||latestDesktop is not { } slot){
            if(sessionHud.Visible)sessionHud.Visible=false;
            return;
        }
        var host=now-Interlocked.Read(ref slot.HostStatsAt)<4500?slot.HostStats:null;
        bool echo=now-Interlocked.Read(ref slot.InputEchoAt)<3200&&slot.InputRttMs>=0;
        long ms=echo?Interlocked.Read(ref slot.InputRttMs):host?.AckMs??-1;
        string time=ms<0?"—":ms+" ms";
        var duration=TimeSpan.FromMilliseconds(Math.Max(0,now-sessionConnectedAt));
        sessionHud.SetCaption($"{time}   {duration:hh\\:mm\\:ss}");
        sessionHud.Invalidate();
        if(!sessionHud.Visible)sessionHud.Visible=true;
        if(!sessionBar.Visible)return;
        if(fullscreenBarProgress==1&&sessionBar.Glass==null)SampleGlass();
        string grade=LinkGrade(ms,healthy);
        Color qualityDot=grade switch{
            "Excellent"=>Theme.Ready,
            "Moderate"=>Color.FromArgb(255,174,66),
            "Poor"=>Theme.Error,
            _=>healthy?Theme.Ready:Theme.Error
        };
        peerLabel.DotColor=qualityDot;
        peerLabel.Invalidate(new Rectangle(0,0,peerLabel.Padding.Left,peerLabel.Height));
        islandMetrics=$"{time}   ·   {fps:F0} FPS";
        string rate=host==null?"—":$"{host.ActualKbps/1000d:F2} Mbps";
        string dimensions=host==null?"—":$"{host.Width} × {host.Height}";
        var tip=$"{grade}   ·   {session?.TransportLabel}   ·   {duration:hh\\:mm\\:ss}\r\n"+
            $"{(echo?"Input RTT":"Frame ACK")}   {time}     ·     {fps:F1} FPS\r\n{dimensions}     ·     {rate}\r\n"+
            $"ID   {DeviceDirectory.Format(session?.PeerId??"")}   ·   F9 για μετρήσεις";
        if(!remoteStats.ClientRectangle.Contains(remoteStats.PointToClient(Cursor.Position)))monitorTips.SetToolTip(remoteStats,tip);
    }

    // Sample one tiny local backdrop on reveal, never in the frame delivery path.
    void SampleGlass(){
        sessionBar.ClearGlass();
        if(SystemInformation.HighContrast||screen.Image is not Bitmap bitmap||!screen.Visible)return;
        var rect=ViewerBox.ImageBounds(screen.ClientSize,bitmap.Size,screen.ViewMode);
        if(rect.Width<1||rect.Height<1)return;
        var point=screen.PointToClient(PointToScreen(new Point(sessionBar.Left,LogicalToDeviceUnits(7))));
        float x=bitmap.Width/(float)rect.Width,y=bitmap.Height/(float)rect.Height;
        using var tiny=new Bitmap(54,4);
        try{
            using(var g=Graphics.FromImage(tiny)){
                g.InterpolationMode=InterpolationMode.Bilinear;
                g.DrawImage(bitmap,new Rectangle(0,0,54,4),(point.X-rect.Left)*x,(point.Y-rect.Top)*y,
                    sessionBar.Width*x,sessionBar.Height*y,GraphicsUnit.Pixel);
            }
            sessionBar.SetGlass((Bitmap)tiny.Clone());
        }catch(Exception ex) when(ex is ArgumentException or System.Runtime.InteropServices.ExternalException){ }
    }
    void SaveIsland(){
        try{
            Registry.SetValue(RegistryPath,"IslandPin",islandPinned?1:0);
            Registry.SetValue(RegistryPath,"IslandPosition",islandPosition);
        }catch(Exception){ShowSessionNotice("Δεν αποθηκεύτηκε η θέση της γραμμής");}
    }
    void SetupIsland(){
        try{
            islandPinned=Registry.GetValue(RegistryPath,"IslandPin",0) is 1;
            if(Registry.GetValue(RegistryPath,"IslandPosition",500) is int p)islandPosition=Math.Clamp(p,0,1000);
        }catch(Exception){}
        islandTab.Prepare();islandFlame.Prepare();
        islandTab.Width=LogicalToDeviceUnits(58);
        DpiChanged+=(_,_)=>islandTab.Width=LogicalToDeviceUnits(58);
        void SyncPin(){
            islandPin.BackColor=islandPinned?Theme.Selected:Theme.Button;
            monitorTips.SetToolTip(islandPin,islandPinned?"Αυτόματη απόκρυψη":"Καρφίτσωμα γραμμής");
        }
        SyncPin();
        islandPin.Click+=(_,_)=>{islandPinned=!islandPinned;SyncPin();SaveIsland();RestoreViewerFocus();};
        foreach(Control grip in new Control[]{peerLabel,remoteStats,sessionBar}){
            grip.Cursor=Cursors.SizeAll;
            grip.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left){dragStart=Cursor.Position;dragLeft=sessionBar.Left;grip.Capture=true;}};
            grip.MouseMove+=(_,_)=>{
                int room=ClientSize.Width-sessionBar.Width;
                if(dragStart is not Point origin||!grip.Capture||room<=0)return;
                islandPosition=Math.Clamp((dragLeft+Cursor.Position.X-origin.X)*1000/room,0,1000);
                PositionFullscreenBar();
            };
            grip.MouseCaptureChanged+=(_,_)=>{
                if(dragStart==null||grip.Capture)return;
                dragStart=null;sessionBar.ClearGlass();SaveIsland();RestoreViewerFocus();
            };
        }
        islandTab.Cursor=Cursors.SizeAll;
        islandTab.MouseEnter+=(_,_)=>{if(MouseButtons==MouseButtons.None)WakeIsland(800);};
        islandTab.Click+=(_,_)=>WakeIsland(1200);
        // No cursor polling while collapsed. Ignore drags and keep the far
        // corners free for the remote desktop's title-bar controls.
        screen.MouseMove+=(_,e)=>{
            if(!islandTab.Visible||e.Button!=MouseButtons.None||e.Y+screen.Top>LogicalToDeviceUnits(36))return;
            if(IslandEdge(PointToClient(screen.PointToScreen(e.Location))))WakeIsland(800);
        };
        monitorTips.SetToolTip(peerLabel,"Σύρε για μετακίνηση");
        monitorTips.UseAnimation=true;monitorTips.UseFading=true;monitorTips.InitialDelay=330;
        monitorTips.OwnerDraw=!SystemInformation.HighContrast;
        monitorTips.Popup+=(_,e)=>{
            if(!monitorTips.OwnerDraw||e.AssociatedControl==null)return;
            var text=monitorTips.GetToolTip(e.AssociatedControl);
            var size=TextRenderer.MeasureText(text,Font,new Size(LogicalToDeviceUnits(410),0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
            e.ToolTipSize=new Size(size.Width+24,size.Height+16);
        };
        monitorTips.Draw+=(_,e)=>{
            e.Graphics.Clear(Theme.SessionRail);
            using var rim=new Pen(Theme.Line);
            e.Graphics.DrawRectangle(rim,0,0,e.Bounds.Width-1,e.Bounds.Height-1);
            TextRenderer.DrawText(e.Graphics,e.ToolTipText,Font,Rectangle.Inflate(e.Bounds,-12,-8),Theme.Text,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        };
        Theme.StyleMenu(islandMenu);
        islandMore.Click+=(_,_)=>islandMenu.Show(islandMore,new Point(0,islandMore.Height+6));
        islandMenu.Closed+=(_,_)=>{if(conversation?.ContainsFocus!=true)RestoreViewerFocus();};
        ConfigureTools();
        foreach(var menu in new ContextMenuStrip[]{islandMenu,streamMenu,systemActionsMenu})IslandMotion.Attach(menu);
    }
}
