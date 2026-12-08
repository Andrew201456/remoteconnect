using System.Diagnostics;

internal sealed partial class RemoteForm
{
    void SetMonitors(MonitorInfo[] monitors)
    {
        foreach(var item in monitorMenu.Items.Cast<ToolStripItem>().ToArray())item.Dispose();
        monitorMenu.Items.Clear();
        remoteMonitors=monitors;
        requestedMonitor=0;requestedMonitorEpoch=0;presentedMonitorEpoch=-1;
        foreach(var monitor in monitors){
            int index=monitor.Index;
            var item=new ToolStripMenuItem($"Οθόνη {index+1}"){
                ToolTipText=$"{monitor.Width}×{monitor.Height}"+(index==0?" · Κύρια":"")
            };
            item.Click+=async (_,_)=>await SelectMonitorAsync(index);
            monitorMenu.Items.Add(item);
        }
        monitorButton.Enabled=monitors.Length>1;
        RefreshMonitorMenu();
    }

    void RefreshMonitorMenu()
    {
        monitorButton.Text=$"Οθόνη {requestedMonitor+1}"+(remoteMonitors.Length>1?" ▾":"");
        CheckMenuSelection(monitorMenu.Items,requestedMonitor);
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
        if(pending is not { } next){PresentRemoteCursor();return;}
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

    void OpenMonitorMenu()
    {
        if(!CanControl||remoteMonitors.Length<2)return;
        if(monitorMenu.Visible){monitorMenu.Close();return;}
        if(monitorButton.Visible)monitorMenu.Show(monitorButton,new Point(0,monitorButton.Height));
        else monitorMenu.Show(screen,new Point(16,16));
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
        streamMenu.Configure(streamOptions,viewerVolume,active.WindowsEncoder,active.FfmpegEncoder,active.Avc444,active.LiveAudio,active.HardwareEncoders,qualityMode);
        if(streamOptionsButton.Visible)streamMenu.Show(streamOptionsButton,new Point(0,streamOptionsButton.Height));
        else if(screen.Visible)streamMenu.Show(screen,new Point(16,16));
    }

    void ApplyStreamOptions(LiveStreamOptions next)
    {
        if(!CanControl||session is not {LiveTuning:true} active)return;
        next=next.Normalize() with {Audio=active.LiveAudio&&next.Audio};
        if(streamOptions==next)return;
        streamOptions=next;
        if(next.Profile>=0&&qualityMode!=next.Profile){
            qualityMode=next.Profile;profileButton.Text=ProfileLabel(qualityMode);
            try{Microsoft.Win32.Registry.SetValue(RegistryPath,"Quality",qualityMode,Microsoft.Win32.RegistryValueKind.DWord);}catch{}
        }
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

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if(CanControl&&keyData==Keys.F9){OpenStreamSettings();return true;}
        if(CanControl&&keyData==Keys.F10){OpenMonitorMenu();return true;}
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

    Control BuildSessionView()
    {
        var root=new TableLayoutPanel{
            Name="DesktopSessionView",Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,
            Margin=Padding.Empty,BackColor=Theme.Viewer,Visible=false
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var railHeight=new RowStyle(SizeType.Absolute,LogicalToDeviceUnits(44));
        root.RowStyles.Add(railHeight);
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        DpiChanged+=(_,_)=>railHeight.Height=fullscreen?0:LogicalToDeviceUnits(44);

        sessionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sessionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<4;i++)sessionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sessionBar.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        sessionBar.Controls.Add(peerLabel,0,0);
        sessionBar.Controls.Add(remoteStats,1,0);
        sessionBar.Controls.Add(monitorButton,2,0);
        sessionBar.Controls.Add(desktopOptions,3,0);
        sessionBar.Controls.Add(streamOptionsButton,4,0);
        sessionBar.Controls.Add(remoteStop,5,0);
        foreach(var button in new[]{monitorButton,desktopOptions,streamOptionsButton,remoteStop}){
            button.Margin=new Padding(3,0,0,0);
            button.Anchor=AnchorStyles.Right;
        }
        sessionBar.SizeChanged+=(_,_)=>peerLabel.Visible=sessionBar.ClientSize.Width>=LogicalToDeviceUnits(780);
        monitorTips.SetToolTip(monitorButton,"Επιλογή οθόνης (F10)");
        monitorButton.ContextMenuStrip=monitorMenu;
        monitorButton.Click+=(_,_)=>OpenMonitorMenu();
        Theme.StyleMenu(monitorMenu);
        monitorMenu.Closed+=(_,_)=>RestoreViewerFocus();
        remoteStop.Click+=(_,_)=>End("Η σύνδεση τερματίστηκε.");
        status.TextChanged+=(_,_)=>{
            remoteStats.Text=status.Text;
            if(CanControl)monitorTips.SetToolTip(remoteStats,peerLabel.Text+" · "+status.Text);
        };

        for(int i=0;i<ViewModes.Length;i++){
            int mode=i;
            var item=new ToolStripMenuItem(ViewModes[i]);
            item.Click+=(_,_)=>{viewerMode=mode;ConfigureViewport();};
            sessionView.DropDownItems.Add(item);
        }
        foreach(int mode in ProfileModes){
            var item=new ToolStripMenuItem(Modes[mode]);
            item.Click+=async (_,_)=>await SetQualityAsync(mode);
            sessionProfile.DropDownItems.Add(item);
        }
        sessionFullscreen.Click+=(_,_)=>ToggleFullscreen();
        desktopMenu.Items.AddRange([sessionView,sessionProfile,new ToolStripSeparator(),sessionFullscreen]);
        Theme.StyleMenu(desktopMenu);
        Theme.StyleMenu(sessionView.DropDown);
        Theme.StyleMenu(sessionProfile.DropDown);
        desktopMenu.Opening+=(_,_)=>{
            CheckMenuSelection(sessionView.DropDownItems,viewerMode);
            CheckQualitySelection(sessionProfile.DropDownItems,EffectiveProfileMode);
        };
        desktopMenu.Closed+=(_,_)=>RestoreViewerFocus();
        desktopOptions.ContextMenuStrip=desktopMenu;
        desktopOptions.Click+=(_,_)=>desktopMenu.Show(desktopOptions,new Point(0,desktopOptions.Height));

        viewport.Controls.Add(screen);
        viewport.Controls.Add(desktopPaused);
        desktopPaused.BringToFront();
        viewport.Resize+=(_,_)=>{if(CanControl&&screen.ViewMode==1)ConfigureViewport();};
        root.Controls.Add(sessionBar,0,0);
        root.Controls.Add(viewport,0,1);
        return root;
    }

    static void CheckMenuSelection(ToolStripItemCollection items,int selected)
    {
        for(int i=0;i<items.Count;i++)
            if(items[i] is ToolStripMenuItem item)item.Checked=i==selected;
    }

    void RestoreViewerFocus()
    {
        if(CanControl&&IsHandleCreated&&!Disposing)
            BeginInvoke((Action)(()=>{if(CanControl&&screen.CanFocus)screen.Focus();}));
    }

    void ApplyViewerLayout()
    {
        if(homeRoot==null||sessionRoot==null||WindowState==FormWindowState.Minimized)return;
        bool remote=CanControl;
        homeRoot.Visible=!remote;
        sessionRoot.Visible=remote;
        if(sessionRoot is TableLayoutPanel layout){
            layout.SuspendLayout();
            sessionBar.Visible=!fullscreen;
            layout.RowStyles[0].Height=fullscreen?0:LogicalToDeviceUnits(44);
            layout.ResumeLayout(true);
        }
        sessionFullscreen.Text=fullscreen?"Έξοδος πλήρους οθόνης":"Πλήρης οθόνη";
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
}
