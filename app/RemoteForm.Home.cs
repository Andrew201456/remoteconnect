internal sealed partial class RemoteForm
{
    static readonly Color HomeBackground=Color.FromArgb(12,15,30);
    static readonly Color HomePanel=Color.FromArgb(22,24,37);
    HomeHeroPanel? homeHero;
    Surface? homeDeviceCard,homeConnectCard;
    readonly AmbientGlow homeAmbient=new(){Name="HomeAmbient"};
    Control? homeCanvas;
    bool homeResizing;
    bool ambientMaskQueued;
    HomeAnimationPump? homeMotion;
    readonly List<Control> ambientForeground=[];

    void QueueAmbientMask(){
        if(homeResizing||scalingHome||ambientMaskQueued||homeCanvas==null||homeCanvas.IsDisposed)return;
        if(!homeCanvas.IsHandleCreated){FitAmbientMask();return;}
        ambientMaskQueued=true;
        try{
            homeCanvas.BeginInvoke((Action)(()=>{
                ambientMaskQueued=false;
                FitAmbientMask();
            }));
        }catch(InvalidOperationException){ambientMaskQueued=false;}
    }

    void BeginHomeResize(){
        if(homeResizing||homeRoot==null||!homeRoot.Visible)return;
        homeResizing=true;
        homeMotion?.Stop();homeMotionClock.Stop();
        homeAmbient.SetResizing(true);
        // Native controls stay interactive and laid out normally. Hide the
        // overlay while its old cutouts no longer match their new positions.
        homeAmbient.Hide();
        homeRoot.Invalidate(true);
    }

    void EndHomeResize(){
        if(!homeResizing)return;
        homeResizing=false;
        homeAmbient.SetResizing(false);
        FitHomeScale();
        FitAmbientMask();
        homeAmbient.Show();
        homeRoot.Invalidate(true);
        RefreshHomeMotion();
    }
    void FitAmbientMask(){
        if(homeResizing||scalingHome||homeCanvas==null||homeCanvas.IsDisposed||homeAmbient.IsDisposed)return;
        AmbientGlow.Cutout InCanvas(Control control){
            var bounds=control.ClientRectangle;
            for(Control? p=control;p!=null&&p!=homeCanvas;p=p.Parent)bounds.Offset(p.Left,p.Top);
            return new AmbientGlow.Cutout(bounds,0);
        }
        homeAmbient.SetProtectedBounds(ambientForeground.Where(c=>c.Visible).Select(InCanvas));
    }
    void ProtectFromAmbient(params Control[] controls){
        foreach(var control in controls){
            ambientForeground.Add(control);
            if(control is Surface surface)surface.AmbientUnderlay=homeAmbient;
            else if(control is ActionButton button)button.AmbientUnderlay=homeAmbient;
            else if(control is BufferedLayoutPanel layout)layout.AmbientUnderlay=homeAmbient;
            control.LocationChanged+=(_,_)=>QueueAmbientMask();
            control.SizeChanged+=(_,_)=>QueueAmbientMask();
            control.VisibleChanged+=(_,_)=>QueueAmbientMask();
        }
    }
    readonly ActionButton historyButton=new(){Name="HomeHistory",Text="Ιστορικό",AutoSize=true,Glyph=ButtonGlyph.History};
    readonly List<string> recentPeers=[];
    readonly ContextMenuStrip historyMenu=new();
    string? lastSavedPeer;

    internal static string[] CleanRecentPeers(IEnumerable<string> values)=>
        values.Select(Normalize).Where(DeviceDirectory.ValidId).Distinct(StringComparer.Ordinal).Take(12).ToArray();

    void LoadPeerHistory(){
        try{
            if(Microsoft.Win32.Registry.GetValue(RegistryPath,"RecentRemoteIds",null) is string[] ids)
                recentPeers.AddRange(CleanRecentPeers(ids));
            var last=Microsoft.Win32.Registry.GetValue(RegistryPath,"LastRemoteId",null) as string;
            if(last!=null&&DeviceDirectory.ValidId(Normalize(last))){
                lastSavedPeer=Normalize(last);targetId.Text=DeviceDirectory.Format(lastSavedPeer);
            }else if(recentPeers.Count>0)targetId.Text=DeviceDirectory.Format(recentPeers[0]);
        }catch{}
    }
    void RememberTarget(){
        string id=Normalize(targetId.Text);
        if(!DeviceDirectory.ValidId(id)||id==directory.Id||id==lastSavedPeer)return;
        try{
            Microsoft.Win32.Registry.SetValue(RegistryPath,"LastRemoteId",id);
            lastSavedPeer=id;
        }catch{}
    }
    void RememberConnectedPeer(string id){
        id=Normalize(id);
        if(!DeviceDirectory.ValidId(id)||id==directory.Id)return;
        recentPeers.Remove(id);recentPeers.Insert(0,id);
        if(recentPeers.Count>12)recentPeers.RemoveRange(12,recentPeers.Count-12);
        try{Microsoft.Win32.Registry.SetValue(RegistryPath,"RecentRemoteIds",recentPeers.ToArray(),Microsoft.Win32.RegistryValueKind.MultiString);}catch{}
    }
    void ShowPeerHistory(){
        if(!targetId.Enabled)return;
        foreach(ToolStripItem old in historyMenu.Items.Cast<ToolStripItem>().ToArray())old.Dispose();
        historyMenu.Items.Clear();
        foreach(string id in recentPeers){
            var item=historyMenu.Items.Add(DeviceDirectory.Format(id));
            item.Click+=(_,_)=>{targetId.Text=DeviceDirectory.Format(id);remotePassword.Clear();remotePassword.Focus();};
        }
        if(recentPeers.Count==0)historyMenu.Items.Add("Δεν υπάρχουν πρόσφατες συνδέσεις").Enabled=false;
        else{
            historyMenu.Items.Add(new ToolStripSeparator());
            historyMenu.Items.Add("Εκκαθάριση ιστορικού").Click+=(_,_)=>{
                recentPeers.Clear();
                try{Microsoft.Win32.Registry.SetValue(RegistryPath,"RecentRemoteIds",Array.Empty<string>(),Microsoft.Win32.RegistryValueKind.MultiString);}catch{}
            };
        }
        historyMenu.Show(historyButton,new Point(0,historyButton.Height+5));
    }
    TableLayoutPanel? homeContent,homeWorkspace;
    double homeScale=1;
    bool homeConnecting,scalingHome;
    readonly List<HomeScaleItem> homeScaleItems=[];
    sealed record HomeScaleItem(Control Control,Font Font,Padding Padding,Padding Margin,
        Size Size,Size Minimum,Size Maximum,int Radius){
        internal Font? ScaledFont;
    }
    internal static double HomeLayoutScale(int width,int height)=>
        Math.Clamp(Math.Floor(Math.Min(width/1000d,height/560d)*20)/20,1,1.8);
    static int ScaleHomeValue(int value,double scale)=>(int)Math.Round(value*scale);
    static Size ScaleHomeSize(Size value,double scale)=>new(ScaleHomeValue(value.Width,scale),ScaleHomeValue(value.Height,scale));
    static Padding ScaleHomePadding(Padding value,double scale)=>new(ScaleHomeValue(value.Left,scale),
        ScaleHomeValue(value.Top,scale),ScaleHomeValue(value.Right,scale),ScaleHomeValue(value.Bottom,scale));
    void CaptureHomeScale(){
        if(homeRoot==null||homeScaleItems.Count!=0)return;
        void Capture(Control control){
            // The footer and header utility actions are fixed-size chrome,
            // not part of the responsive content cards.
            if(ReferenceEquals(control,updates)||ReferenceEquals(control,settings)||ReferenceEquals(control,historyButton)||ReferenceEquals(control,homeAmbient))return;
            homeScaleItems.Add(new HomeScaleItem(control,control.Font,control.Padding,control.Margin,
                control.Size,control.MinimumSize,control.MaximumSize,control is Surface card?card.CornerRadius:0));
            foreach(Control child in control.Controls)Capture(child);
        }
        Capture(homeRoot);
    }
    void ReleaseHomeScale(){
        foreach(var item in homeScaleItems)item.ScaledFont?.Dispose();
        homeScaleItems.Clear();
    }
    void FitHomeScale(){
        if(homeContent==null||homeWorkspace==null||homeRoot==null||homeScaleItems.Count==0||
            homeResizing||scalingHome||closing||IsDisposed||CanControl||IsReconnectingAfterUpdate||WindowState==FormWindowState.Minimized)return;
        double scale=HomeLayoutScale((int)(ClientSize.Width*96d/Math.Max(96,DeviceDpi)),
            (int)(ClientSize.Height*96d/Math.Max(96,DeviceDpi)));
        scalingHome=true;
        try{
            if(scale!=homeScale){
                homeScale=scale;
                foreach(var item in homeScaleItems)item.Control.SuspendLayout();
                try{
                    foreach(var item in homeScaleItems){
                        var control=item.Control;
                        if(control is Label or TextBox or ActionButton){
                            Font? next=scale==1?null:new Font(item.Font.FontFamily,(float)(item.Font.Size*scale),item.Font.Style,item.Font.Unit);
                            control.Font=next??item.Font;
                            item.ScaledFont?.Dispose();item.ScaledFont=next;
                        }
                        control.Padding=ScaleHomePadding(item.Padding,scale);
                        control.Margin=ScaleHomePadding(item.Margin,scale);
                        // Reset maximum first so increasing and decreasing fixed heights
                        // cannot be clamped by the previous scale.
                        control.MaximumSize=Size.Empty;
                        control.MinimumSize=ScaleHomeSize(item.Minimum,scale);
                        control.MaximumSize=ScaleHomeSize(item.Maximum,scale);
                        if(control is HomeEmblem||ReferenceEquals(control,copy))control.Size=ScaleHomeSize(item.Size,scale);
                        if(ReferenceEquals(control,join))control.Height=ScaleHomeValue(44,scale);
                        else if(ReferenceEquals(control,connectingProgress))control.Height=ScaleHomeValue(8,scale);
                        if(control is Surface card)card.CornerRadius=ScaleHomeValue(item.Radius,scale);
                    }
                    ApplyHomeStatusSpacing();
                    homeWorkspace.RowStyles[0].Height=scale>1?50:0;
                    homeWorkspace.RowStyles[2].Height=scale>1?50:100;
                }finally{
                    // Resume pending child layout after changing fonts and fixed
                    // sizes. This runs only once after the interactive resize.
                    for(int i=homeScaleItems.Count-1;i>=0;i--)homeScaleItems[i].Control.ResumeLayout(true);
                }
            }
            // On ultrawide monitors, limit the two-card group rather than
            // stretching a single-line text field across half the display.
            bool roomy=ClientSize.Height>=LogicalToDeviceUnits(510);
            int horizontal=Math.Max(ScaleHomeValue(roomy?26:18,scale),
                (ClientSize.Width-ScaleHomeValue(1060,scale))/2);
            int vertical=ScaleHomeValue(roomy?18:10,scale);
            int halfGap=ScaleHomeValue(roomy?14:9,scale);
            var inset=new Padding(horizontal,vertical,horizontal,vertical);
            if(homeDeviceCard!=null){
                homeDeviceCard.Margin=new Padding(0,0,halfGap,0);
                homeDeviceCard.Padding=ScaleHomePadding(roomy?new Padding(22,17,22,17):new Padding(17,13,17,13),scale);
            }
            if(homeConnectCard!=null){
                homeConnectCard.Margin=new Padding(halfGap,0,0,0);
                homeConnectCard.Padding=ScaleHomePadding(roomy?new Padding(22,17,22,17):new Padding(17,13,17,13),scale);
            }
            if(homeContent.Padding!=inset)homeContent.Padding=inset;
            // Apply one top-down layout pass after all scaling properties change.
            homeRoot.PerformLayout();
            if(homeContent.Parent is { } layout)layout.PerformLayout();
            homeHero?.PerformLayout();
            homeContent.PerformLayout();
            homeWorkspace.PerformLayout();
            homeDeviceCard?.PerformLayout();homeConnectCard?.PerformLayout();
            if(status.Parent is { } strip){
                var limit=new Size(Math.Max(24,strip.DisplayRectangle.Width),status.Font.Height*3);
                if(status.MaximumSize!=limit)status.MaximumSize=limit;
            }
        }finally{scalingHome=false;FitAmbientMask();}
    }
    readonly System.Diagnostics.Stopwatch homeMotionClock=new();
    internal static bool HomeMotionAllowed(bool visible,bool minimized,bool resizing,bool sessionActive,bool highContrast,bool animationsEnabled)=>
        visible&&!minimized&&!resizing&&!sessionActive&&!highContrast&&animationsEnabled;
    void RefreshHomeMotion(){
        if(closing||IsDisposed||homeHero==null||homeMotion==null)return;
        bool run=HomeMotionAllowed(Visible&&homeRoot.Visible,WindowState==FormWindowState.Minimized,homeResizing,
            accepted||IsReconnectingAfterUpdate,SystemInformation.HighContrast,RemotePointer.ClientAnimationsEnabled()!=false);
        if(run&&!homeMotion.Enabled&&IsHandleCreated){
            homeAmbient.ResetFrameRate();homeMotionClock.Start();homeMotion.Start();
        }
        else if(!run&&homeMotion.Enabled){homeMotion.Stop();homeMotionClock.Stop();}
    }
    void AnimateHome(){
        if(homeResizing||closing||IsDisposed||!homeAmbient.Visible||accepted||IsReconnectingAfterUpdate)return;
        double phase=homeMotionClock.Elapsed.TotalSeconds*2*Math.PI/9;
        homeAmbient.SetPhase(phase);
        // Only the perimeter needs a fresh copy of the background. Native
        // input fields and text children are not invalidated on every tick.
        foreach(var foreground in ambientForeground){
            if(!foreground.Visible||foreground.Width<4||foreground.Height<4)continue;
            if(foreground is ActionButton){foreground.Invalidate();continue;}
            int radius=foreground is Surface card?card.CornerRadius:LogicalToDeviceUnits(14);
            int w=foreground.Width,h=foreground.Height,r=Math.Min(radius+3,Math.Min(w,h)/2);
            foreground.Invalidate(new Rectangle(0,0,r,r),false);
            foreground.Invalidate(new Rectangle(w-r,0,r,r),false);
            foreground.Invalidate(new Rectangle(0,h-r,r,r),false);
            foreground.Invalidate(new Rectangle(w-r,h-r,r,r),false);
            foreground.Invalidate(new Rectangle(r,0,w-2*r,3),false);
            foreground.Invalidate(new Rectangle(r,h-3,w-2*r,3),false);
            foreground.Invalidate(new Rectangle(0,r,3,h-2*r),false);
            foreground.Invalidate(new Rectangle(w-3,r,3,h-2*r),false);
        }
        join.HomeLight=(1+Math.Sin(phase-.8))/2;join.Invalidate();
        // Present before the next queued animation callback, rather than
        // letting WM_PAINT starve behind repeated timer messages.
        homeAmbient.Update();
    }
    readonly Label connectingTitle=new(){
        Name="ConnectingTitle",Text="Σύνδεση…",AutoSize=true,Visible=false,
        Font=new Font("Segoe UI Semibold",10),ForeColor=Theme.Text,
        Margin=new Padding(0,0,0,10),BackColor=Color.Transparent
    };
    readonly ConnectionLoadingBar connectingProgress=new(){
        Name="ConnectingProgress",Visible=false,Dock=DockStyle.Fill,Height=8,
        Margin=new Padding(0,0,0,2),MinimumSize=new Size(1,8),AccessibleName="Σύνδεση σε εξέλιξη"
    };

    internal void SetConnectionProgress(bool connecting)
    {
        var strip=status.Parent;
        strip?.SuspendLayout();
        try{
            status.Visible=!connecting;
            connectingTitle.Visible=connecting;
            connectingProgress.Visible=connecting;
            homeConnecting=connecting;
            ApplyHomeStatusSpacing();
        }finally{strip?.ResumeLayout(true);}
    }

    void ApplyHomeStatusSpacing(){
        if(status.Parent is not { } strip)return;
        strip.Padding=ScaleHomePadding(homeConnecting?new Padding(13,11,13,11):new Padding(13,8,13,8),homeScale);
        strip.Margin=ScaleHomePadding(new Padding(0,13,0,homeConnecting?8:0),homeScale);
    }

    void FixUtilityButton(ActionButton button,int width,int height){
        button.AutoSize=false;
        button.Font=new Font("Segoe UI",10);
        button.MinimumSize=Size.Empty;
        button.MaximumSize=Size.Empty;
        var size=new Size(LogicalToDeviceUnits(width),LogicalToDeviceUnits(height));
        button.MinimumSize=size;
        button.MaximumSize=size;
        button.Size=size;
    }

    Control BuildHomeView()
    {
        var canvas=new HomeCanvasPanel{Dock=DockStyle.Fill,BackColor=HomeBackground,Margin=Padding.Empty};
        homeCanvas=canvas;
        var root=new TableLayoutPanel{
            Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty,BackColor=HomeBackground
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(CreateHomeHeading(),0,0);

        var content=new TableLayoutPanel{
            Name="MainContent",Dock=DockStyle.Fill,Padding=HomeInsets,Margin=Padding.Empty,
            ColumnCount=1,RowCount=1,BackColor=HomeBackground
        };
        homeContent=content;
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        content.Controls.Add(CreateHomeWorkspace(),0,0);
        root.Controls.Add(content,0,1);

        updates.BackColor=Color.FromArgb(21,24,44);
        updates.Margin=new Padding(18,0,18,12);
        updates.Padding=new Padding(12,4,12,6);
        update.BackColor=Color.FromArgb(35,40,67);
        exitButton.BackColor=Color.FromArgb(68,30,50);
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updates.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updates.RowCount=2;
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        updates.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        FixUtilityButton(update,216,38);
        FixUtilityButton(exitButton,82,36);
        update.Anchor=AnchorStyles.Left;
        update.Margin=new Padding(0,10,12,4);
        updates.Controls.Add(update,0,0);
        var version=Theme.Caption("v"+Updater.Current.ToString(3),9);
        version.Anchor=AnchorStyles.Right;
        version.Margin=new Padding(0,10,0,4);
        updates.Controls.Add(version,1,0);
        exitButton.Anchor=AnchorStyles.Right;
        exitButton.Margin=new Padding(12,10,0,4);
        exitButton.Click+=(_,_)=>RequestAppExit();
        updates.Controls.Add(exitButton,2,0);
        updates.Controls.Add(updateProgress,0,1);
        updates.SetColumnSpan(updateProgress,3);
        update.Click+=async (_,_)=>await CheckUpdatesAsync();
        root.Controls.Add(updates,0,2);
        ProtectFromAmbient(updates);
        canvas.Controls.Add(root);
        canvas.Controls.Add(homeAmbient);
        homeAmbient.BringToFront();
        canvas.Layout+=(_,_)=>QueueAmbientMask();
        canvas.VisibleChanged+=(_,_)=>FitAmbientMask();
        homeAmbient.SizeChanged+=(_,_)=>QueueAmbientMask();
        foreach(var parent in new Control[]{root,homeContent!,homeWorkspace!,homeHero!}){
            parent.LocationChanged+=(_,_)=>QueueAmbientMask();
            parent.SizeChanged+=(_,_)=>QueueAmbientMask();
        }
        FitAmbientMask();
        return canvas;
    }

    TableLayoutPanel CreateHomeHeading()
    {
        var heading=new HomeHeroPanel{
            Name="HomeHero",Dock=DockStyle.Fill,AutoSize=true,ColumnCount=5,Margin=Padding.Empty,
            Padding=new Padding(22,12,22,12),BackColor=HomeBackground
        };
        homeHero=heading;
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var emblem=new HomeEmblem(HomeSymbol.Flame){Size=new Size(52,52),Anchor=AnchorStyles.Left,Margin=Padding.Empty};
        heading.Controls.Add(emblem,0,0);
        var brand=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=2,Margin=new Padding(12,0,0,0),BackColor=Color.Transparent};
        var wordmark=Theme.Caption(Program.AppName,24,true);
        wordmark.Name="AppWordmark";
        wordmark.AccessibleName=Program.AppName;
        wordmark.Margin=Padding.Empty;
        var subtitle=Theme.Caption("Απομακρυσμένη υποστήριξη",9);
        subtitle.Margin=Padding.Empty;
        brand.Controls.Add(wordmark,0,0);
        brand.Controls.Add(subtitle,0,1);
        heading.Controls.Add(brand,1,0);
        settings.Anchor=AnchorStyles.Right;
        settings.Margin=Padding.Empty;
        settings.Name="HomeSettings";
        settings.Quiet=false;
        settings.BackColor=Color.FromArgb(31,35,59);
        settings.LeadingSymbol=MenuSymbol.Settings;
        FixUtilityButton(settings,128,38);
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        historyButton.Anchor=AnchorStyles.Right;
        historyButton.BackColor=Color.FromArgb(31,35,59);
        FixUtilityButton(historyButton,106,38);
        historyButton.Margin=new Padding(0,0,8,0);
        Theme.StyleMenu(historyMenu);
        historyButton.Click+=(_,_)=>ShowPeerHistory();
        targetId.EnabledChanged+=(_,_)=>historyButton.Enabled=targetId.Enabled;
        heading.Controls.Add(historyButton,3,0);
        heading.Controls.Add(settings,4,0);
        homeAmbient.SetBrandArtwork(emblem,wordmark,subtitle);
        // The ambient canvas composites branding; only interactive buttons
        // need native-window cutouts in this row.
        ProtectFromAmbient(historyButton,settings);
        return heading;
    }

    TableLayoutPanel CreateHomeWorkspace()
    {
        var workspace=new TableLayoutPanel{
            Name="HomeWorkspace",Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,Margin=Padding.Empty,
            BackColor=HomeBackground
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        homeWorkspace=workspace;
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent,0));
        workspace.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var connection=CreateConnectionPanel();
        var device=CreateDevicePanel();
        homeConnectCard=connection;homeDeviceCard=device;
        connection.Dock=DockStyle.Fill;
        connection.Margin=new Padding(7,0,0,0);
        device.Dock=DockStyle.Fill;
        device.Margin=new Padding(0,0,7,0);
        foreach(var field in connection.Controls.OfType<Surface>()){
            field.Margin=new Padding(0,0,0,9);
            field.Padding=new Padding(12,8,12,8);
            field.BorderTint=Color.FromArgb(87,79,141);
        }
        workspace.Controls.Add(device,0,1);
        workspace.Controls.Add(connection,1,1);
        ProtectFromAmbient(device,connection);
        connection.TabIndex=0;
        device.TabIndex=1;
        return workspace;
    }

    Surface CreateHomeStatus()
    {
        var strip=new Surface(1){
            Name="HomeStatus",RowCount=3,Padding=new Padding(13,8,13,8),Margin=new Padding(0,13,0,0),
            BackColor=Color.FromArgb(22,30,43),BorderTint=Color.FromArgb(46,59,77),CornerRadius=12
        };
        status.ForeColor=Theme.Muted;
        status.Margin=Padding.Empty;
        status.UseMnemonic=false;
        status.WrapText=true;
        status.TextChanged+=(_,_)=>{
            bool online=status.Text.StartsWith("Online",StringComparison.Ordinal);
            strip.BackColor=online?Color.FromArgb(17,44,43):Color.FromArgb(22,30,43);
            strip.BorderTint=online?Color.FromArgb(53,118,99):Color.FromArgb(46,59,77);
            strip.Invalidate();
            status.ForeColor=online?Theme.Ready:status.Text.StartsWith("Απορρίφθηκε",StringComparison.Ordinal)||
                    status.Text.StartsWith("Αδυναμία",StringComparison.Ordinal)||status.Text.StartsWith("Έχεις εισαγάγει λάθος",StringComparison.Ordinal)?Theme.Error:Theme.Muted;
            if(!CanControl)monitorTips.SetToolTip(status,status.Text);
        };

        for(int i=0;i<3;i++)strip.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        strip.Controls.Add(status,0,0);
        strip.Controls.Add(connectingTitle,0,1);
        strip.Controls.Add(connectingProgress,0,2);
        strip.SizeChanged+=(_,_)=>{
            int width=strip.DisplayRectangle.Width;
            var limit=new Size(width,status.Font.Height*3);
            if(width>24&&status.MaximumSize!=limit)status.MaximumSize=limit;
        };
        return strip;
    }

    Surface CreateConnectionPanel()
    {
        var connect=new Surface(1){
            Name="ConnectionForm",RowCount=6,Padding=new Padding(17,13,17,13),
            BackColor=Color.FromArgb(30,26,58),GradientEnd=Color.FromArgb(19,24,45),
            BorderTint=Color.FromArgb(106,82,170),CornerRadius=22,NeonEdge=true
        };
        for(int i=0;i<connect.RowCount;i++)connect.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        connect.Controls.Add(CreateCardHeading("ConnectionHeading","Σύνδεση σε άλλο PC",HomeSymbol.Connect),0,0);
        connect.Controls.Add(Theme.Caption("ID υπολογιστή",9,true),0,1);
        connect.Controls.Add(Theme.Input(targetId,"ID υπολογιστή"),0,2);
        connect.Controls.Add(Theme.Caption("Κωδικός πρόσβασης",9,true),0,3);
        connect.Controls.Add(Theme.Input(remotePassword,"Κωδικός πρόσβασης"),0,4);
        join.BackColor=Theme.Accent;
        join.VioletAccent=true;
        join.HomePrimary=true;
        join.Font=new Font("Segoe UI Semibold",13);
        join.Dock=DockStyle.None;
        join.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        join.Margin=new Padding(0,4,0,0);
        join.Height=44;
        join.MinimumSize=new Size(0,44);
        join.MaximumSize=new Size(0,44);
        connect.Controls.Add(join,0,5);
        return connect;
    }

    Surface CreateDevicePanel()
    {
        var local=new Surface(1){
            Name="DevicePanel",RowCount=6,Padding=new Padding(17,13,17,13),
            BackColor=Color.FromArgb(29,31,60),GradientEnd=Color.FromArgb(17,23,43),
            BorderTint=Color.FromArgb(85,101,176),CornerRadius=22,NeonEdge=true
        };
        for(int i=0;i<local.RowCount;i++)local.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        local.Controls.Add(CreateCardHeading("DeviceHeading","Ο υπολογιστής μου",HomeSymbol.Laptop),0,0);
        local.Controls.Add(Theme.Caption("ID συσκευής",9,true),0,1);
        var idRow=new Surface(2){BackColor=Theme.Field,Margin=Padding.Empty,Padding=new Padding(9,6,7,6),
            BorderTint=Color.FromArgb(151,99,220),NeonEdge=true};
        ownId.Font=new Font("Segoe UI Semibold",20);
        ownId.BackColor=Theme.Field;
        ownId.ForeColor=Theme.Text;
        ownId.BorderStyle=BorderStyle.None;
        ownId.TabStop=false;
        ownId.Margin=Padding.Empty;
        ownId.AccessibleName="Το ID μου";
        copy.Anchor=AnchorStyles.Right;
        copy.BackColor=Color.FromArgb(52,43,105);
        copy.Margin=new Padding(6,0,0,0);
        monitorTips.SetToolTip(copy,"Αντιγραφή του ID");
        ownId.Dock=DockStyle.None;
        ownId.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        idRow.Controls.Add(ownId,0,0);
        idRow.Controls.Add(copy,1,0);
        local.Controls.Add(idRow,0,2);
        var hint=Theme.Caption("Δώσε το ID για να δεχτείς σύνδεση.",9);
        hint.Dock=DockStyle.Top;
        hint.Margin=new Padding(0,7,0,0);
        local.Controls.Add(hint,0,3);

        var actions=new FlowLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty,BackColor=Color.Transparent
        };
        stop.BackColor=Theme.Danger;
        actions.Controls.AddRange(new Control[]{stop,resume,retry});
        local.Controls.Add(CreateHomeStatus(),0,4);
        local.Controls.Add(actions,0,5);
        return local;
    }

    static Control CreateCardHeading(string name,string text,HomeSymbol symbol)
    {
        var heading=new TableLayoutPanel{
            Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Margin=new Padding(0,0,0,10),BackColor=Color.Transparent
        };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var emblem=new HomeEmblem(symbol){Size=new Size(32,32),Margin=new Padding(0,0,8,0)};
        heading.Controls.Add(emblem,0,0);
        var title=Theme.Caption(text,13,true);
        title.Name=name;
        title.Dock=DockStyle.Fill;
        title.Margin=Padding.Empty;
        title.TextAlign=ContentAlignment.MiddleLeft;
        heading.Controls.Add(title,1,0);
        return heading;
    }
}
