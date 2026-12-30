using System.Diagnostics;

internal sealed partial class RemoteForm
{
    bool monitorShortcutDown;
    string? sessionNotice;
    long sessionNoticeUntil;
    readonly System.Windows.Forms.Timer fullscreenBarTimer=new(){Interval=16};
    double fullscreenBarProgress;
    long fullscreenBarTick,fullscreenBarHoldUntil;

    internal static int FullscreenBarOffset(int height,double progress)
    {
        double p=Math.Clamp(progress,0,1);
        double eased=p*p*p*(p*(p*6-15)+10);
        return (int)Math.Round(-height*(1-eased));
    }

    const int ToolbarHeight=46,ToolbarRowHeight=60,ToolbarMaxWidth=840;
    bool wideSessionToolbar,toolbarFitting,switchingFrame;
    int toolbarNaturalWidth;
    long sessionConnectedAt;
    readonly ActionButton toolbarAudio=SessionShortcut("SessionAudioShortcut","Ήχος απομακρυσμένου PC",ButtonGlyph.Audio);

    static ActionButton SessionShortcut(string name,string label,ButtonGlyph glyph)=>new(){
        Name=name,Text=label,AccessibleName=label,Glyph=glyph,AutoSize=false,MinimumSize=Size.Empty,
        SessionGlass=true,BackColor=Theme.Button,Margin=new Padding(3,0,0,0),Padding=Padding.Empty
    };

    int ResponsiveToolbarHeight(int width)=>LogicalToDeviceUnits(56);
    int ResponsiveRailHeight(int width)=>LogicalToDeviceUnits(ToolbarRowHeight);

    int ToolbarWidth(int width)=>Math.Max(0,Math.Min(width-LogicalToDeviceUnits(16),LogicalToDeviceUnits(ToolbarMaxWidth)));

    void FitWindowedToolbar(TableLayoutPanel layout)
    {
        if(sessionBar.Parent==this||fullscreen)return;
        int width=ToolbarWidth(layout.ClientSize.Width);
        if(width>0){
            layout.RowStyles[0].Height=ResponsiveRailHeight(width);
            sessionBar.Size=new Size(width,ResponsiveToolbarHeight(width));
        }
    }

    void PositionFullscreenBar()
    {
        int available=ToolbarWidth(ClientSize.Width);
        int width=toolbarNaturalWidth>0?Math.Min(toolbarNaturalWidth,available):available;
        int height=ResponsiveToolbarHeight(width);
        if(width<=0)return;
        var bounds=new Rectangle(IslandLeft(ClientSize.Width,width,islandPosition),
            FullscreenBarOffset(height,fullscreenBarProgress)+(int)Math.Round(LogicalToDeviceUnits(7)*fullscreenBarProgress),width,height);
        // A slide is a position change, not a relayout of all child controls.
        if(sessionBar.Size!=bounds.Size)sessionBar.Bounds=bounds;
        else if(sessionBar.Location!=bounds.Location)sessionBar.Location=bounds.Location;
    }

    bool IslandEdge(Point point){
        if(!ClientRectangle.Contains(point)||point.Y>=LogicalToDeviceUnits(36))return false;
        int distance=Math.Abs(point.X-sessionBar.Left-sessionBar.Width/2);
        return distance<LogicalToDeviceUnits(56)||(point.Y<LogicalToDeviceUnits(5)&&distance<sessionBar.Width/3);
    }

    void WakeIsland(int holdMs){
        if(!CanControl||presentationSuspended||sessionBar.Parent!=this)return;
        fullscreenBarHoldUntil=Math.Max(fullscreenBarHoldUntil,Environment.TickCount64+holdMs);
        if(fullscreenBarTimer.Enabled)return;
        fullscreenBarTick=0;
        fullscreenBarTimer.Interval=16;
        fullscreenBarTimer.Start();
    }

    void AnimateFullscreenBar()
    {
        if(!Visible||WindowState==FormWindowState.Minimized||!CanControl){
            fullscreenBarProgress=0;sessionBar.Hide();islandTab.Hide();fullscreenBarTick=0;fullscreenBarTimer.Stop();
            return;
        }
        long now=Environment.TickCount64;
        long tick=Stopwatch.GetTimestamp();
        double elapsed=fullscreenBarTick==0?12:Math.Clamp(Stopwatch.GetElapsedTime(fullscreenBarTick,tick).TotalMilliseconds,0,100);
        fullscreenBarTick=tick;
        var mouse=PointToClient(Cursor.Position);
        bool inWindow=ClientRectangle.Contains(mouse);
        bool menus=streamMenu.Visible||systemActionsMenu.Visible||islandMenu.Visible;
        bool active=Form.ActiveForm==this||menus;
        bool atEdge=MouseButtons==MouseButtons.None&&IslandEdge(mouse);
        bool overBar=sessionBar.Visible&&sessionBar.Bounds.Contains(mouse);
        // The small gap above the floating bar is part of its hover region.
        bool overGap=inWindow&&mouse.Y<LogicalToDeviceUnits(12)&&
            mouse.X>=sessionBar.Left&&mouse.X<sessionBar.Right&&fullscreenBarProgress>0;
        if(active&&(atEdge||overBar||overGap||menus))
            fullscreenBarHoldUntil=Math.Max(fullscreenBarHoldUntil,now+420);
        bool reveal=islandPinned||dragStart!=null||menus||remoteUpdatePending!=0||now<fullscreenBarHoldUntil;
        bool motion=!SystemInformation.HighContrast;
        // 16 ms is one 60 fps frame. Elapsed time still advances the ease if a
        // frame is late, without asking the UI thread for 125 paints a second.
        double step=motion?elapsed/(reveal?240d:200d):1;
        double before=fullscreenBarProgress;
        fullscreenBarProgress=Math.Clamp(before+(reveal?step:-step),0,1);
        int interval=fullscreenBarProgress is 0 or 1?active?50:180:16;
        if(fullscreenBarTimer.Interval!=interval)fullscreenBarTimer.Interval=interval;
        if(before!=fullscreenBarProgress||fullscreenBarProgress>0&&!sessionBar.Visible){
            PositionFullscreenBar();
            if(before==0){
                islandMetrics=null;
                RefreshSessionStatus();
                SampleGlass();
            }
            if(fullscreenBarProgress>0&&!sessionBar.Visible){sessionBar.Show();sessionBar.BringToFront();}
        }
        if(motion&&active&&fullscreenBarProgress==1){
            islandFlame.Invalidate();
            if(remoteUpdateButton.UpdateGlow)remoteUpdateButton.Invalidate();
            if(islandMore.UpdateGlow)islandMore.Invalidate();
        }
        if(fullscreenBarProgress==1){if(islandTab.Visible)islandTab.Hide();return;}
        int tabHeight=LogicalToDeviceUnits(22);
        int top=-(int)Math.Round(tabHeight*Math.Min(1,fullscreenBarProgress*2));
        if(fullscreenBarProgress<.5){
            var handleBounds=new Rectangle(sessionBar.Left+(sessionBar.Width-islandTab.Width)/2,top,islandTab.Width,tabHeight);
            if(islandTab.Bounds!=handleBounds)islandTab.Bounds=handleBounds;
            if(!islandTab.Visible){islandTab.Show();islandTab.BringToFront();}
        }else if(islandTab.Visible)islandTab.Hide();
        if(fullscreenBarProgress==0){fullscreenBarTimer.Stop();fullscreenBarTick=0;}
        if(fullscreenBarProgress==0&&sessionBar.Visible){
            bool focused=sessionBar.ContainsFocus;
            sessionBar.Hide();
            if(focused)RestoreViewerFocus();
        }
    }

    void ConfigureFullscreenToolbar(TableLayoutPanel layout,bool remote)
    {
        if(remote){
            layout.RowStyles[0].Height=0;
            if(sessionBar.Parent!=this){
                sessionBar.Hide();
                sessionBar.Dock=DockStyle.None;
                sessionBar.Anchor=AnchorStyles.Top|AnchorStyles.Left;
                Controls.Add(sessionBar);
                fullscreenBarProgress=1;fullscreenBarHoldUntil=Environment.TickCount64+2600;fullscreenBarTick=0;
                sessionBar.Show();
            }
            PositionFullscreenBar();
            sessionBar.BringToFront();
            if(!fullscreenBarTimer.Enabled&&CanControl){
                fullscreenBarTick=0;
                fullscreenBarTimer.Interval=16;
                fullscreenBarTimer.Start();
            }
        }else{
            fullscreenBarTimer.Stop();islandTab.Hide();dragStart=null;
            sessionBar.ClearGlass();
            fullscreenBarProgress=0;fullscreenBarHoldUntil=fullscreenBarTick=0;
            if(sessionBar.Parent!=layout){
                sessionBar.Hide();
                layout.Controls.Add(sessionBar,0,0);
                sessionBar.Dock=DockStyle.None;
                sessionBar.Anchor=AnchorStyles.None;
            }
            layout.RowStyles[0].Height=LogicalToDeviceUnits(ToolbarRowHeight);
            FitWindowedToolbar(layout);
            sessionBar.Visible=true;
        }
    }

    void ShowSessionNotice(string message)
    {
        WakeIsland(3200);
        sessionNotice=message;
        sessionNoticeUntil=Environment.TickCount64+8000;
        RefreshSessionStatus();
    }

    void SetMonitors(MonitorInfo[] monitors)
    {
        remoteMonitors=monitors;
        refreshingInputEpoch=-1;
        requestedMonitor=0;requestedMonitorEpoch=0;presentedMonitorEpoch=-1;
        RefreshMonitorMenu();
    }
    void RefreshMonitorMenu()
    {
        toolbarMonitors.SetMonitors(remoteMonitors,requestedMonitor);
        streamMenu.SetMonitor(remoteMonitors,requestedMonitor);
        refitToolbarActions?.Invoke();
    }

    int refreshingInputEpoch=-1;
    async Task RecoverViewerInputAsync()
    {
        if(!CanControl||session is not {MultiMonitor:true} active||
            requestedMonitor<0||requestedMonitor>=remoteMonitors.Length)return;
        if(active.DesktopStatus&&latestDesktop?.Desktop.Available!=true){
            ShowSessionNotice("Αναμονή επιφάνειας εργασίας");return;
        }
        // Re-select the current display. The host releases session-owned input
        // before switching epochs. Keep the last image until a fresh frame arrives.
        CancelClipboardImagePaste();
        latestMove=null;
        displayedCursor=-1;
        screen.Cursor=Cursors.Default;
        refreshingInputEpoch=++requestedMonitorEpoch;
        ShowSessionNotice("Επαναφορά χειρισμού…");
        StreamTrace.Write($"viewer input reset requested epoch={refreshingInputEpoch}");
        await SafeSend(new Packet("monitorSelect",Monitor:requestedMonitor,MonitorEpoch:refreshingInputEpoch,RestoreFocus:true));
        if(session==active)RestoreViewerFocus();
    }

    async Task SelectMonitorAsync(int index)
    {
        if(!CanControl||session is not {MultiMonitor:true} active||index<0||index>=remoteMonitors.Length)return;
        if(index==requestedMonitor){screen.Focus();return;}
        CancelClipboardImagePaste();
        refreshingInputEpoch=-1;
        requestedMonitor=index;requestedMonitorEpoch++;
        int epoch=requestedMonitorEpoch;
        latestMove=null;displayedCursor=-1;screen.Cursor=Cursors.Default;RefreshMonitorMenu();
        var previous=screen.Image;screen.Image=null;previous?.Dispose();screen.Invalidate();
        status.Text=$"Αλλαγή στην οθόνη {MonitorPicker.Number(index)}…";
        await SafeSend(new Packet("monitorSelect",Monitor:index,MonitorEpoch:epoch));
        if(session==active&&CanControl)screen.Focus();
    }

    Task SelectNextMonitorAsync() => remoteMonitors.Length > 1
        ? SelectMonitorAsync((requestedMonitor + 1) % remoteMonitors.Length)
        : Task.CompletedTask;

    void PresentRemoteCursor()
    {
        if(session?.CursorSync!=true||latestDesktop?.CursorState is not { } state||state.Epoch!=presentedMonitorEpoch||state.Epoch!=requestedMonitorEpoch||state.Kind==displayedCursor)return;
        displayedCursor=state.Kind;screen.Cursor=RemoteCursor.Resolve(state.Kind);
    }

    DesktopPauseReason shownPauseReason;
    void PresentLatestDesktop()
    {
        if(!CanControl||!Visible||WindowState==FormWindowState.Minimized||latestDesktop is not { } slot)return;
        if(Interlocked.Exchange(ref slot.InstallationUnavailable,0)!=0&&session!=null){
            session.AskedForInstallation=false;
            ShowSessionNotice("Άλλο PC απασχολημένο · Δοκίμασε σε 1 λεπτό");
        }
        int clickFailure=Interlocked.Exchange(ref slot.ClickRejected,0);
        if(clickFailure!=0)ShowSessionNotice(clickFailure switch{
            2=>"Θέση δείκτη · Επαναφορά χειρισμού",
            3=>"Τα Windows απέρριψαν το κλικ",
            4=>"Η επιφάνεια άλλαξε · Δοκίμασε ξανά",
            5=>"Δεν διαβάστηκαν τα όρια του δείκτη",
            6=>"Ο δείκτης περιορίζεται στο άλλο PC",
            7=>"Ο στόχος βρίσκεται εκτός οθόνης",
            _=>"Κλικ απορρίφθηκε · Έλεγξε τη σύνδεση"
        });
        if(Interlocked.Exchange(ref slot.SystemActionResult,null) is { } result){
            ShowSessionNotice(result);
        }
        bool tracksDesktop=session?.DesktopStatus==true;
        var pending=slot.Take(out var desktop);
        if(tracksDesktop&&desktop.Epoch>0&&!desktop.Available&&desktop.Epoch==shownDesktopStateEpoch&&
            desktop.Reason!=shownPauseReason){
            shownPauseReason=desktop.Reason;
            desktopPaused.ShowDesktopState(desktop);
            status.Text=desktopPaused.Title;
        }
        if(tracksDesktop&&desktop.Epoch>0&&desktop.Epoch!=shownDesktopStateEpoch){
            shownPauseReason=desktop.Reason;
            CancelClipboardImagePaste();
            shownDesktopStateEpoch=desktop.Epoch;
            lastReceivedAt=lastStatsAt=Environment.TickCount64;
            receivedFrames=lastImageBytes=0;
            if(!desktop.Available||desktop.Epoch>1){
                presentedDesktopEpoch=-1;
                latestMove=null;
                var oldImage=screen.Image;
                screen.Image=null;oldImage?.Dispose();
                displayedCursor=-1;screen.Cursor=Cursors.Default;
                desktopPaused.ShowDesktopState(desktop);
                status.Text=desktopPaused.Title;
                SetSessionDot(Color.FromArgb(237,185,104));
                RefreshRemoteUpdateButton();
                if(!desktopPaused.Visible){desktopPaused.BringToFront();desktopPaused.Show();}
            }
        }
        if(pending is not { } next){PresentRemoteCursor();return;}
        if((tracksDesktop&&(!desktop.Available||next.DesktopEpoch!=desktop.Epoch||slot.Desktop!=desktop))||
            (session?.MultiMonitor==true&&next.Epoch!=requestedMonitorEpoch)){next.Image.Dispose();return;}
        bool firstFrame=presentedDesktopEpoch!=next.DesktopEpoch;
        presentedDesktopEpoch=next.DesktopEpoch;
        presentedMonitorEpoch=next.Epoch;
        if(refreshingInputEpoch>=0&&refreshingInputEpoch==next.Epoch){
            refreshingInputEpoch=-1;
            StreamTrace.Write($"viewer input reset fresh frame epoch={next.Epoch}");
            ShowSessionNotice("Νέα εικόνα · Δοκίμασε κλικ");
            RestoreViewerFocus();
        }
        if(desktopPaused.Visible){
            desktopPaused.Hide();
            desktopPaused.SetBackdrop(null);
            status.Text="Η σύνδεση συνεχίζεται";
            SetSessionDot(Theme.Ready);
            screen.Focus();
        }
        if(firstFrame){RefreshRemoteUpdateButton();}
        var previous=screen.Image;bool changedSize=previous?.Size!=next.Image.Size;
        screen.FrameReadyAt=next.ReadyAt;
        screen.Image=next.Image;previous?.Dispose();
        if(changedSize)ConfigureViewport();
        // Paint the selected newest frame now, not at an indefinitely postponed
        // low-priority WM_PAINT after a busy stream of posted messages.
        if(screen.Visible)screen.Update();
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
        if(!streamMenu.Visible)OpenStreamSettings();
    }

    void OpenStreamSettings()
    {
        if(!CanControl||session is not { } active)return;
        WakeIsland(900);
        if(streamMenu.Visible){streamMenu.Close();return;}
        ConfigureStreamMenu(active);
        streamMenu.ConfigureDisplay(remoteMonitors,requestedMonitor,viewerMode,fullscreen,index=>_ = SelectMonitorAsync(index),mode=>{viewerMode=mode;ConfigureViewport();},ToggleFullscreen);
        streamMenu.SetPeerId(active.PeerId);
        if(streamOptionsButton.Visible)streamMenu.Show(streamOptionsButton,new Point(streamOptionsButton.Width-streamMenu.PopupSize.Width,streamOptionsButton.Height+LogicalToDeviceUnits(9)));
        else if(screen.Visible)streamMenu.Show(screen,new Point(16,16));
    }

    void ConfigureStreamMenu(Session active)
    {
        streamMenu.Configure(streamOptions,viewerVolume,active.WindowsEncoder,active.FfmpegEncoder,active.Avc444,active.LiveAudio,active.HardwareEncoders,qualityMode,active.LiveTuning);
    }

    void ToggleSessionAudio()
    {
        if(!CanControl||session is not { } active)return;
        if(active.LiveAudio)ApplyStreamOptions(streamOptions with {Audio=!streamOptions.Audio});
        else {
            streamMenu.Close();
            MessageBox.Show(this,active.AudioOptIn
                ?"Στο απομακρυσμένο PC άνοιξε το παράθυρο «Ενεργή σύνδεση» από τη γραμμή εργασιών και πάτησε «Επίτρεψε ήχο για αυτή τη σύνδεση». Μετά πάτησε ξανά το ηχείο."
                :"Στο απομακρυσμένο PC άνοιξε Ρυθμίσεις → Ήχος, επίτρεψε τη μετάδοση ήχου συστήματος και συνδέσου ξανά. Αν η επιλογή λείπει, ενημέρωσε το FlameDesk και στα δύο PC.",
                "Ήχος απομακρυσμένου PC",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        RestoreViewerFocus();
    }

    void ApplyStreamOptions(LiveStreamOptions next)
    {
        if(!CanControl||session is not { } active)return;
        if(!active.LiveTuning){if(next.Profile>=0)_=SetQualityAsync(next.Profile);return;}
        next=next.Normalize() with {Audio=active.LiveAudio&&next.Audio};
        if(streamOptions==next)return;
        streamOptions=next;
        if(next.Profile>=0&&qualityMode!=next.Profile){
            qualityMode=next.Profile;
            try{Microsoft.Win32.Registry.SetValue(RegistryPath,"Quality",qualityMode,Microsoft.Win32.RegistryValueKind.DWord);}catch{}
        }
        viewerAudio?.SetEnabled(next.Audio);
        RefreshToolbarShortcuts();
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
        bool healthy=CanControl&&screen.Image!=null&&
            !(session?.DesktopStatus==true&&latestDesktop?.Desktop is {Epoch:>0,Available:false})&&
            (age<=(session?.StreamV4==true?7500:3500)||
             latestDesktop is { } recent&&now-Interlocked.Read(ref recent.IdleAt)<3500);
        SetSessionDot(healthy?Theme.Ready:CanControl?Theme.Error:Theme.Muted);
        double fps=receivedFrames*1000.0/elapsed;
        UpdateIslandMetrics(fps,healthy,now);
        RefreshSessionStatus();
        receivedFrames=0;lastStatsAt=now;
        if(session?.DesktopStatus==true&&latestDesktop?.Desktop is {Epoch:>0,Available:false}){
            status.Text=desktopPaused.Title;
            return;
        }
        bool idle=latestDesktop is { } slot&&now-Interlocked.Read(ref slot.IdleAt)<3500;
        if(age>(session?.StreamV4==true?7500:3500)&&!idle) {
            status.Text=$"Δεν έρχεται εικόνα · {age/1000.0:F1}s";
            StreamTrace.Write($"viewer no frame for {age}ms");
        }
        else if(screen.Image is Image image) {
            status.Text=idle&&fps==0?"Αμετάβλητη εικόνα":$"{fps:F0} FPS · {image.Width}×{image.Height}";
            UpdateLiveDiagnostics(fps,age,screen.RenderWait.Mean,screen.RenderDraw.Mean);
            StreamTrace.Write($"pipeline render {image.Width}x{image.Height} fps={fps:F1} age={age}ms bytes={lastImageBytes} "+
                $"painted={screen.RenderDraw.Count} render_wait_ms={screen.RenderWait.Take()} render_ms={screen.RenderDraw.Take()} "+
                $"input_rtt_ms={(latestDesktop is { } currentSlot?Interlocked.Read(ref currentSlot.InputRttMs):-1)}");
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
            (string.IsNullOrEmpty(host.StreamingEngine)?"":$"Streaming engine: {host.StreamingEngine}\r\n")+
            $"{codec} · {host.Width}×{host.Height} · στόχος {host.TargetFps} FPS\r\n"+
            $"Bitrate στόχος {host.TargetKbps/1000d:F2} Mbps · μέτρηση {host.ActualKbps/1000d:F2} Mbps · ήχος {(host.Audio?"ενεργός":streamOptions.Audio?"αναμονή συσκευής":"κλειστός")}\r\n"+
            (host.UploadBudgetKbps>0?$"Όριο αποστολής εικόνας {host.UploadBudgetKbps/1000d:F2} Mbps\r\n":"")+
            $"Λήψη οθόνης ({host.Capture}) {host.CaptureMs:F1} ms · προετοιμασία {host.ConvertMs:F1} · encode {host.EncodeMs:F1}\r\n"+
            $"Ουρά {host.QueueMs:F1} ms · αποστολή {host.SendMs:F1} ms · επιβεβαίωση καρέ {host.AckMs} ms · εκκρεμή {host.Pending}\r\n"+
            $"Βασικό ACK {host.BaseAckMs} ms · πρόσθετη καθυστέρηση {host.ExcessAckMs} ms\r\n"+
            $"Μέγιστα ms: setup {host.SetupMaxMs:F1} · capture {host.CaptureMaxMs:F1} · encode {host.EncodeMaxMs:F1} · send {host.SendMaxMs:F1}\r\n"+
            (host.SentFps<0?"":$"Host αποστολή {host.SentFps:F1} FPS · μέγιστο κενό {host.SendGapMaxMs:F1} ms · αναμονή παραθύρου ACK {host.FlowWaitMs:F0} ms · DXGI χωρίς νέο καρέ {host.IdlePolls} · λοιπές κενές λήψεις {host.EmptyEncodes}\r\n")+
            (host.CpuPercent<0?"":$"Host CPU {host.CpuPercent:F1}% συνολικής ισχύος · RAM {host.WorkingSetMiB} MiB · Gen2 GC {host.Gen2Collections} · GDI probes {host.GdiProbes} · lossless tiles {host.TileFrames}\r\n")+
            $"Ηλικία μετρήσεων {(Environment.TickCount64-Interlocked.Read(ref slot.HostStatsAt))/1000d:F1}s"+
            (host.Restored?" · επανήλθαν οι βασικές ρυθμίσεις μετά από σφάλμα":"");
        var viewer=slot.ViewerStats;
        string receive=viewer==null?"":"\r\n"+
            $"Αποσυσκευασία {viewer.ReceiveMs:F1} ms · decode {viewer.DecodeMs:F1} / max {viewer.DecodeMaxMs:F1} ms · αντικαταστάσεις καρέ {viewer.Dropped}\r\n"+
            $"Διάστημα άφιξης καρέ {viewer.ArrivalMeanMs:F1} / max {viewer.ArrivalMaxMs:F1} ms"+
            (viewer.ReceivedFps<0?"":$"\r\nViewer λήψη {viewer.ReceivedFps:F1} FPS · αποκωδικοποιημένα {viewer.DecodedFps:F1} FPS")+
            (viewer.CpuPercent<0?"":$"\r\nViewer CPU {viewer.CpuPercent:F1}% συνολικής ισχύος · RAM {viewer.WorkingSetMiB} MiB · Gen2 GC {viewer.Gen2Collections}");
        long inputRtt=Interlocked.Read(ref slot.InputRttMs);
        string input=inputRtt<0?"\r\nInput RTT: αναμονή κίνησης / υποστήριξης από το άλλο PC":
            $"\r\nInput RTT {inputRtt} ms · max {Interlocked.Read(ref slot.InputRttMaxMs)} ms · ηλικία {(Environment.TickCount64-Interlocked.Read(ref slot.InputEchoAt))/1000d:F1}s";
        streamMenu.SetDiagnostics($"Διαδρομή: {(session?.TransportLabel??"Cloudflare relay")}\r\n"+
            (string.IsNullOrEmpty(session?.HostDescription)?"":$"Remote Windows: {session.HostDescription}\r\n")+source+receive+input+"\r\n"+
            $"Εμφάνιση {fps:F1} FPS · αναμονή σχεδίασης {renderWait:F1} ms · σχεδίαση {render:F1} ms ({screen.RendererName}) · τελευταία εικόνα {age/1000d:F1}s");
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if(IsReconnectingAfterUpdate&&keyData==Keys.Escape){
            End("Η επανασύνδεση ακυρώθηκε.");
            return true;
        }
        if(CanControl&&keyData==Keys.F9){OpenStreamSettings();return true;}
        if(CanControl&&keyData==Keys.F10){
            monitorShortcutDown=true;
            // Bit 30 indicates key repeat. Advance one display per physical press.
            if((msg.LParam.ToInt64() & 0x40000000) == 0){
                if(fullscreen)_=SelectNextMonitorAsync();
                else OpenMonitorMenu();
            }
            return true;
        }
        if ((CanControl||IsReconnectingAfterUpdate&&fullscreen) && keyData == Keys.F11) { ToggleFullscreen(); return true; }
        if(CanControl&&keyData==Keys.F8){OpenStreamSettings();return true;}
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
        var railHeight=new RowStyle(SizeType.Absolute,LogicalToDeviceUnits(ToolbarRowHeight));
        root.RowStyles.Add(railHeight);
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        DpiChanged+=(_,_)=>{
            railHeight.Height=sessionBar.Parent==this?0:LogicalToDeviceUnits(ToolbarRowHeight);
            if(sessionBar.Parent==this)PositionFullscreenBar();else FitWindowedToolbar(root);
        };
        root.SizeChanged+=(_,_)=>FitWindowedToolbar(root);

        // Rebuild the rail as one row with deterministic action widths. Only
        // the connection details stretch; every other cell is explicitly budgeted.
        for(int i=0;i<sessionBar.ColumnCount;i++)
            sessionBar.ColumnStyles.Add(new ColumnStyle(i==1?SizeType.Percent:SizeType.Absolute,i==1?100:0));
        sessionBar.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        sessionBar.Font=new Font("Segoe UI",9);
        islandFlame.Margin=new Padding(2,0,0,0);
        sessionBar.Controls.Add(islandFlame,0,0);

        var details=new TableLayoutPanel{
            Name="SessionDetails",Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty,
            BackColor=Color.Transparent
        };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        details.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        details.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        details.Controls.Add(peerLabel,0,0);
        details.Controls.Add(remoteStats,0,1);
        sessionBar.Controls.Add(details,1,0);
        toolbarMonitors.Anchor=AnchorStyles.Left;
        toolbarMonitors.Margin=Padding.Empty;
        toolbarMonitors.BackColor=Color.Transparent;
        sessionBar.Controls.Add(toolbarMonitors,2,0);

        // Actions are real keyboard-accessible buttons, not a painted overlay.
        // Leave the existing menus available when the rail is narrow.
        var actions=new[]{toolbarAudio,systemActionsButton,
            remoteUpdateButton,streamOptionsButton,fullScreenButton,islandMore,islandPin,remoteStop};
        for(int i=0;i<actions.Length;i++){
            var button=actions[i];
            button.AutoSize=false;button.MinimumSize=Size.Empty;
            button.Margin=new Padding(2,0,2,0);button.Anchor=AnchorStyles.None;
            button.Padding=Padding.Empty;button.SessionGlass=true;button.SessionDanger=button==remoteStop;
            button.SessionBareIcon=button!=remoteStop;
            button.BackColor=Color.Transparent;
            button.ForeColor=button==remoteStop?Color.FromArgb(255,69,58):Color.FromArgb(235,235,245);
            sessionBar.Controls.Add(button,i+3,0);
            monitorTips.SetToolTip(button,button.AccessibleName);
        }
        SetupIsland();
        toolbarAudio.Click+=(_,_)=>{ToggleSessionAudio();};

        void FitMonitors(){
            if(toolbarFitting)return;
            toolbarFitting=true;
            int D(int value)=>LogicalToDeviceUnits(value);
            try{
                int parentWidth=sessionBar.Parent==this?ClientSize.Width:sessionBar.Parent?.ClientSize.Width??0;
                int available=Math.Min(Math.Max(0,parentWidth-D(16)),D(ToolbarMaxWidth));
                if(available<D(280))return;
                sessionBar.SuspendLayout();
                int icon=D(32),gap=D(2),pad=D(8);
                sessionBar.Padding=new Padding(pad,0,pad,0);
                bool updating=remoteUpdateButton.ShowsUpdateProgress;
                wideSessionToolbar=available>=D(updating?770:710);
                int slots=available>=D(820)?4:available>=D(710)?3:2;
                if(available<D(420)||updating&&available<D(580))slots=1;
                toolbarMonitors.SetSlots(slots);
                int shown=available<D(420)?0:Math.Min(slots,remoteMonitors.Length);
                var flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
                string peerText=string.IsNullOrEmpty(peerLabel.Text)?"PC":peerLabel.Text;
                string statText=string.IsNullOrEmpty(remoteStats.Text)?"—":remoteStats.Text;
                int peerW=TextRenderer.MeasureText(peerText,peerLabel.Font,Size.Empty,flags).Width+peerLabel.Padding.Horizontal+D(12);
                int statW=TextRenderer.MeasureText(statText,remoteStats.Font,Size.Empty,flags).Width+remoteStats.Margin.Horizontal+remoteStats.Padding.Horizontal+D(12);
                int detailsW=Math.Max(peerW,statW);
                int flameW=D(30);
                int monitorGap=shown==0?0:D(8);
                int monitorW=shown==0?0:monitorGap+shown*(icon+gap)+D(8);
                toolbarMonitors.Margin=new Padding(monitorGap,0,shown==0?0:D(8),0);
                int label=TextRenderer.MeasureText(remoteStop.Text,remoteStop.Font,Size.Empty,flags).Width;
                int disconnectW=wideSessionToolbar?Math.Max(D(116),label+D(14)+D(20)):icon;
                var actions=new[]{toolbarAudio,systemActionsButton,remoteUpdateButton,streamOptionsButton,fullScreenButton,islandMore,islandPin,remoteStop};
                int iconsW=0;
                foreach(var button in actions){
                    bool visible=button==toolbarAudio?available>=D(560):
                        button==systemActionsButton||button==remoteUpdateButton?available>=D(480):true;
                    button.Visible=visible;
                    int buttonWidth=button==remoteStop?disconnectW:icon;
                    if(button==remoteUpdateButton&&button.ShowsUpdateProgress){
                        buttonWidth=available>=D(620)?D(158):available>=D(530)?D(138):D(96);
                        button.Size=new Size(buttonWidth,D(40));
                    }else button.Size=new Size(buttonWidth,icon);
                    int right=button==islandPin?D(16):button==remoteStop?0:gap;
                    int left=button==toolbarAudio&&shown==0?D(8):0;
                    button.Margin=new Padding(left,0,right,0);
                    int column=sessionBar.GetColumn(button);
                    int cell=visible?button.Width+button.Margin.Horizontal:0;
                    sessionBar.ColumnStyles[column].SizeType=SizeType.Absolute;
                    sessionBar.ColumnStyles[column].Width=cell;
                    iconsW+=cell;
                }
                sessionBar.ColumnStyles[0].SizeType=SizeType.Absolute;
                sessionBar.ColumnStyles[0].Width=flameW;
                // Leave room for every fixed action. Both labels support ellipsis.
                int fixedWidth=pad*2+flameW+monitorW+iconsW;
                detailsW=Math.Clamp(available-fixedWidth,0,detailsW);
                sessionBar.ColumnStyles[1].SizeType=SizeType.Absolute;
                sessionBar.ColumnStyles[1].Width=detailsW;
                sessionBar.ColumnStyles[2].SizeType=SizeType.Absolute;
                sessionBar.ColumnStyles[2].Width=monitorW;
                int natural=fixedWidth+detailsW;
                toolbarNaturalWidth=natural;
                int height=D(56);
                if(sessionBar.Width!=natural||sessionBar.Height!=height)
                    sessionBar.Size=new Size(Math.Max(D(280),natural),height);
                if(sessionBar.Parent==this){
                    int left=IslandLeft(ClientSize.Width,sessionBar.Width,islandPosition);
                    if(sessionBar.Left!=left)sessionBar.Left=left;
                }
                if(sessionBar.Width>2&&sessionBar.Height>2){
                    using var shape=Theme.Round(sessionBar.ClientRectangle,D(16));
                    sessionBar.Region=new Region(shape);
                }
            }finally{
                sessionBar.ResumeLayout(true);
                toolbarFitting=false;
            }
            SyncUpdateGlow();
            sessionBar.Invalidate(true);
        }
        refitToolbarActions=FitMonitors;
        sessionBar.SizeChanged+=(_,_)=>FitMonitors();
        peerLabel.TextChanged+=(_,_)=>{if(!toolbarFitting)FitMonitors();};
        remoteStats.TextChanged+=(_,_)=>{
            if(toolbarFitting||sessionBar.ColumnStyles.Count<2)return;
            int need=TextRenderer.MeasureText(remoteStats.Text,remoteStats.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width+remoteStats.Margin.Horizontal+remoteStats.Padding.Horizontal+LogicalToDeviceUnits(12);
            if(need>sessionBar.ColumnStyles[1].Width)FitMonitors();
        };
        DpiChanged+=(_,_)=>FitMonitors();
        toolbarMonitors.Picked+=async index=>await SelectMonitorAsync(index);
        toolbarMonitors.MoreRequested+=OpenStreamSettings;
        fullScreenButton.Click+=(_,_)=>ToggleFullscreen();
        monitorTips.SetToolTip(fullScreenButton,"Πλήρης οθόνη (F11)");
        monitorTips.SetToolTip(streamOptionsButton,"Ρυθμίσεις σύνδεσης και διαγνωστικά (F9)");
        monitorTips.SetToolTip(systemActionsButton,"Επανεκκίνηση / Τερματισμός");
        monitorTips.SetToolTip(remoteStop,"Αποσύνδεση");
        ConfigureSystemActions();
        remoteUpdateButton.Click+=async (_,_)=>await ToolbarUpdateAsync();
        remoteStop.Click+=(_,_)=>End("Η σύνδεση τερματίστηκε.");
        status.TextChanged+=(_,_)=>RefreshSessionStatus();

        viewport.Controls.Add(screen);
        viewport.Controls.Add(desktopPaused);
        desktopPaused.BringToFront();
        viewport.Resize+=(_,_)=>{if(CanControl&&screen.ViewMode==1)ConfigureViewport();};
        root.ParentChanged+=(_,_)=>{if(root.Parent==this&&islandTab.Parent==null)Controls.Add(islandTab);};
        fullscreenBarTimer.Tick+=(_,_)=>AnimateFullscreenBar();
        root.Controls.Add(sessionBar,0,0);
        root.Controls.Add(viewport,0,1);
        FitWindowedToolbar(root);
        FitMonitors();
        return root;
    }

    void RefreshToolbarShortcuts(){
        bool active=CanControl;
        toolbarAudio.Enabled=active;
        toolbarAudio.BackColor=streamOptions.Audio?Theme.Selected:Theme.Button;
        var audioGlyph=streamOptions.Audio?ButtonGlyph.Audio:ButtonGlyph.AudioMuted;
        if(toolbarAudio.Glyph!=audioGlyph)toolbarAudio.Glyph=audioGlyph;
        monitorTips.SetToolTip(toolbarAudio,session?.LiveAudio!=true?"Ήχος · Χρειάζεται άδεια στο άλλο PC":streamOptions.Audio?"Απενεργοποίηση ήχου":"Ενεργοποίηση ήχου");
        systemActionsButton.Enabled=active&&session?.SystemActions==true;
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
        bool remote=CanControl||IsReconnectingAfterUpdate;
        bool customFrame=integratedHomeChrome&&!remote&&!fullscreen;
        if(integratedFrame!=customFrame){
            integratedFrame=customFrame;
            WindowChrome.UseSystemCaption(this,integratedFrame);
            WindowChrome.RefreshFrame(this);
            if(integratedFrame)wpfHome?.ApplyCaptionInset(this);
        }
        if(!fullscreen&&!switchingFrame){
            var wanted=customFrame?FormBorderStyle.None:FormBorderStyle.Sizable;
            if(FormBorderStyle!=wanted){
                switchingFrame=true;
                var boundsNow=Bounds;
                var stateNow=WindowState;
                try{
                    FormBorderStyle=wanted;
                    if(stateNow==FormWindowState.Maximized)WindowState=FormWindowState.Maximized;
                    else if(!boundsNow.IsEmpty)Bounds=boundsNow;
                }finally{switchingFrame=false;}
            }
        }
        homeRoot.Visible=!remote;
        sessionRoot.Visible=remote;
        if(!remote)FitHomeScale();
        if(sessionRoot is TableLayoutPanel layout){
            layout.SuspendLayout();
            ConfigureFullscreenToolbar(layout,remote);
            layout.ResumeLayout(true);
        }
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
        nint taskbarWindow;
        bool separateIdentity;
        internal bool AttentionRequested {get;private set;}

        ArrivalTip? arrival;
        internal void ShowArrival(string peer,Action open)
        {
            if(arrival!=null)return;
            arrival=new ArrivalTip(peer,open);
            arrival.Show();
        }

        // A non-activating, time-limited hint, independent of the shell's
        // notification queue. The session controls stay on the taskbar.
        sealed class ArrivalTip : Form
        {
            readonly System.Windows.Forms.Timer expiry=new(){Interval=4000};
            readonly System.Windows.Forms.Timer enter=new(){Interval=15};
            long appeared;
            protected override bool ShowWithoutActivation=>true;
            internal ArrivalTip(string peer,Action open)
            {
                Name="IncomingArrival";
                FormBorderStyle=FormBorderStyle.None;
                ShowInTaskbar=false;
                StartPosition=FormStartPosition.Manual;
                TopMost=true;
                AutoScaleMode=AutoScaleMode.None;
                BackColor=Theme.Card;
                ClientSize=LogicalToDeviceUnits(new Size(318,78));
                var area=Screen.PrimaryScreen?.WorkingArea??SystemInformation.WorkingArea;
                Location=new Point(area.Right-Width-12,area.Bottom-Height-12);
                var title=new Label{Text=Program.AppName+"  •  Ενεργή σύνδεση",
                    ForeColor=Theme.Text,Font=new Font("Segoe UI Semibold",10.5f),
                    TextAlign=ContentAlignment.BottomLeft,Dock=DockStyle.Top,Height=Height/2};
                var body=new Label{Text="Νέα σύνδεση από "+peer,ForeColor=Theme.Muted,
                    Font=new Font("Segoe UI",10),TextAlign=ContentAlignment.MiddleLeft,Dock=DockStyle.Fill};
                Padding=new Padding(LogicalToDeviceUnits(48),0,0,LogicalToDeviceUnits(6));
                Controls.Add(body);Controls.Add(title);
                Cursor=Cursors.Hand;
                foreach(Control item in new Control[]{this,title,body})item.Click+=(_,_)=>open();
                expiry.Tick+=(_,_)=>Close();
                if(!SystemInformation.HighContrast&&SystemInformation.IsMenuAnimationEnabled){
                    int target=Top;Opacity=0;
                    enter.Tick+=(_,_)=>{
                        double p=Math.Clamp(Stopwatch.GetElapsedTime(appeared).TotalMilliseconds/220,0,1);
                        double offset=Math.Pow(1-p,3);Opacity=1-offset;Top=target+(int)Math.Round(offset*12);
                        if(p>=1)enter.Stop();
                    };
                }
            }
            protected override void OnPaint(PaintEventArgs e){
                base.OnPaint(e);
                int side=LogicalToDeviceUnits(24);
                FlameMark.DrawVector(e.Graphics,new Rectangle(LogicalToDeviceUnits(13),(Height-side)/2,side,side));
            }
            protected override void OnShown(EventArgs e){
                base.OnShown(e);
                if(!IsDisposed){expiry.Start();if(Opacity<1){appeared=Stopwatch.GetTimestamp();enter.Start();}}
            }
            protected override void Dispose(bool disposing){
                if(disposing){expiry.Dispose();enter.Dispose();}
                base.Dispose(disposing);
            }
        }

        internal void StartOnTaskbar()
        {
            // Let WinForms own the initial visibility and window-state transition.
            // Showing the HWND separately can desynchronize its managed state.
            if(!Visible){
                WindowState=FormWindowState.Minimized;
                Show();
            }
            RequestAttention();
        }

        protected override bool ShowWithoutActivation=>true;
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            taskbarWindow=Handle;
            separateIdentity=WindowChrome.SetTaskbarIdentity(taskbarWindow,Program.AppName+".IncomingSession");
        }

        void RequestAttention()
        {
            if(taskbarWindow==0||Disposing||IsDisposed)return;
            if(WindowState!=FormWindowState.Minimized&&ActiveForm==this)return;
            AttentionRequested=true;
            WindowChrome.FlashTaskbar(taskbarWindow,true);
        }

        void StopAttention()
        {
            if(!AttentionRequested)return;
            AttentionRequested=false;
            if(taskbarWindow!=0)WindowChrome.FlashTaskbar(taskbarWindow,false);
        }

        void CloseArrival()
        {
            // Moving focus between the tip and notice can re-enter activation.
            // Detach first, and never dispose the same HWND twice.
            var tip=arrival;
            arrival=null;
            if(tip is {IsDisposed:false})tip.Dispose();
        }

        protected override void OnActivated(EventArgs e)
        {
            CloseArrival();
            StopAttention();
            base.OnActivated(e);
        }

        internal void SetAudio(bool on)=>
            Text=Program.AppName+" • Ενεργή σύνδεση"+(on?" · Ήχος":"");

        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopAttention();
            if(separateIdentity&&taskbarWindow!=0)WindowChrome.SetTaskbarIdentity(taskbarWindow,null);
            taskbarWindow=0;
            separateIdentity=false;
            base.OnHandleDestroyed(e);
        }
        protected override void Dispose(bool disposing){
            if(disposing)CloseArrival();
            base.Dispose(disposing);
        }
    }
}
