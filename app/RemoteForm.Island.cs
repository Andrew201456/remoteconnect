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
            using var rim=new Pen(Color.FromArgb(166,125,255));
            g.FillPath(body,path);g.DrawPath(rim,path);
        }
        double wave=tab||SystemInformation.HighContrast?0:Math.Sin(Environment.TickCount64/290d);
        float size=Math.Min(Width,Height)-LogicalToDeviceUnits(tab?4:7);
        if(size<1)return;
        g.TranslateTransform(Width/2f,Height/2f);
        g.ScaleTransform(size/24f,size/24f);
        g.TranslateTransform(-12,-12);
        using var flame=new GraphicsPath();
        float tip=2+(float)wave*1.25f;
        flame.AddBezier(10,tip,13,9,3,9,4,16);
        flame.AddBezier(4,16,5,25,15,24,19,19);
        flame.AddBezier(19,19,23,14,18,8,17,7);
        flame.AddLine(17,7,16,12);
        flame.AddBezier(16,12,16,6,13,3,10,tip);
        using var fire=new LinearGradientBrush(new Point(7,3),new Point(14,22),Color.FromArgb(190,158,255),Color.FromArgb(108,72,205));
        g.FillPath(fire,flame);
        using var core=new GraphicsPath();
        core.AddBezier(12,13,12,16,7,19,12,22);
        core.AddBezier(12,22,17,20,15,16,12,13);
        using var coreBrush=new SolidBrush(Color.FromArgb(226,211,255));
        g.FillPath(coreBrush,core);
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

    void UpdateIslandMetrics(double fps,bool healthy,long now){
        if(!CanControl||latestDesktop is not { } slot)return;
        if(!sessionBar.Visible)return;
        if(fullscreenBarProgress==1&&sessionBar.Glass==null)SampleGlass();
        var host=now-Interlocked.Read(ref slot.HostStatsAt)<4500?slot.HostStats:null;
        bool echo=now-Interlocked.Read(ref slot.InputEchoAt)<3200&&slot.InputRttMs>=0;
        long ms=echo?Interlocked.Read(ref slot.InputRttMs):host?.AckMs??-1;
        string time=ms<0?"—":ms+" ms";
        string grade=LinkGrade(ms,healthy);
        Color qualityDot=grade switch{
            "Excellent"=>Color.FromArgb(73,211,143),
            "Moderate"=>Color.FromArgb(255,174,66),
            "Poor"=>Color.FromArgb(239,78,87),
            _=>healthy?Color.FromArgb(73,211,143):Color.FromArgb(239,78,87)
        };
        peerLabel.DotColor=qualityDot;
        peerLabel.Invalidate(new Rectangle(0,0,peerLabel.Padding.Left,peerLabel.Height));
        islandMetrics=$"{time}   ·   {fps:F0} FPS";
        string rate=host==null?"—":$"{host.ActualKbps/1000d:F2} Mbps";
        string dimensions=host==null?"—":$"{host.Width} × {host.Height}";
        var duration=TimeSpan.FromMilliseconds(Math.Max(0,now-sessionConnectedAt));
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
            using var rim=new Pen(Color.FromArgb(101,83,105));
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
