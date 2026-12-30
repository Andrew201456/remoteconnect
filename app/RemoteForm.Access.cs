using System.Net.WebSockets;
using System.Security.Cryptography;
using Microsoft.Win32;

internal sealed partial class RemoteForm
{
    WpfTrayPresentation? wpfTray;
    ToolStripItem? installationItem;
    internal static bool CanStartInstallationSession(bool configured,bool occupied,bool connected,bool pausedAccess)=>
        configured&&!occupied&&!connected&&!pausedAccess;
    bool CanStartInstallationHere()=>CanStartInstallationSession(Configured,
        Program.InstallationSession||closing||busy||IsReconnectingAfterUpdate||updateQueued||
        startupCodecCancel!=null||updateCancel!=null||settingsDialog!=null,
        accepted||session!=null&&!listening,paused);

    // Never present a consent dialog while a remote session can send input.
    long nextInstallationRequest;
    void BindInstallationRequest(Session active){
        int pending=0;
        active.OnInstallationRequest=()=>{
            if(Interlocked.Exchange(ref pending,1)!=0||!IsHandleCreated||active.Token.IsCancellationRequested)return;
            try{
                BeginInvoke((Action)(async ()=>{
                    try{await OfferLocalInstallationAsync(active);}
                    catch(Exception ex){StreamTrace.Write("Local consent unavailable: "+ex.GetType().Name);}
                    finally{Interlocked.Exchange(ref pending,0);}
                }));
            }catch(InvalidOperationException){Interlocked.Exchange(ref pending,0);}
        };
    }

    async Task OfferLocalInstallationAsync(Session active){
        if(session!=active||!accepted||!active.Host||!active.Authenticated||active.Token.IsCancellationRequested||
            active.PeerId is not string peer||!DeviceDirectory.ValidId(peer))return;
        if(!Configured||paused||closing||busy||Program.InstallationSession||settingsDialog!=null||
            startupCodecCancel!=null||updateCancel!=null||hostUpdate!=null||updateQueued||
            Environment.TickCount64<nextInstallationRequest){
            await SafeSend(new Packet("installationUnavailable"));
            return;
        }
        nextInstallationRequest=Environment.TickCount64+60000;
        AccessAudit.Record(peer,"Αίτημα τοπικής έγκρισης για εγκαταστάσεις");
        busy=true;
        try{
            End("Η απομακρυσμένη σύνδεση έκλεισε πριν την έγκριση.");
            await disconnecting;
        }finally{busy=false;}
        if(closing||IsDisposed||session!=null||!active.Token.IsCancellationRequested)return;
        StartInstallationHere(peer);
    }

    void StartInstallationHere()=>StartInstallationHere(null);
    void StartInstallationHere(string? requestedBy){
        if(!CanStartInstallationHere())return;
        busy=true;
        if(listening)End("Παύση για έγκριση διαχειριστή");
        UpdateButtons();
        bool launched=false;
        try{
            RestoreApp();
            string intro=requestedBy==null?"":$"Το ID {DeviceDirectory.Format(requestedBy)} ζητά λειτουργία εγκατάστασης. Η προηγούμενη σύνδεση έκλεισε.\n\n";
            if(MessageBox.Show(this,intro+"Το FlameDesk θα ανοίξει ως διαχειριστής για μία σύνδεση. "+
                "Ο χειριστής θα έχει πλήρη δικαιώματα διαχειριστή. Θα επιβεβαιώσεις το ID του πριν συνδεθεί. "+
                "Με την αποσύνδεση το FlameDesk θα κλείσει. Συνέχεια;",
                "FlameDesk · Εγκαταστάσεις",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2)!=DialogResult.Yes||closing||session!=null)return;
            using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
            if(user.User==null||Environment.ProcessPath==null)throw new InvalidOperationException();
            using var child=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{
                FileName=Environment.ProcessPath,UseShellExecute=true,Verb="runas",
                Arguments=Program.SupportSwitch+" "+user.User.Value+(requestedBy==null?"":" "+requestedBy)
            });
            launched=child!=null;
        }catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223){
            status.Text="Η έγκριση ακυρώθηκε.";
        }catch(Exception ex){
            StreamTrace.Write("Local installation session failed: "+ex.GetType().Name);
            status.Text="Δεν ξεκίνησε η λειτουργία εγκατάστασης.";
        }finally{
            busy=false;
            if(launched)RequestAppExit();
            else if(!closing){UpdateButtons();_=ListenAsync();}
        }
    }
    void InitializeAppTray()
    {
        if(appTray!=null||closing)return;
        var menu=new ContextMenuStrip();
        Theme.StyleMenu(menu);
        trayStatusItem=menu.Items.Add(Program.AppName);trayStatusItem.Enabled=false;
        clipboardNoticeItem=menu.Items.Add(string.Empty);
        clipboardNoticeItem.Enabled=false;clipboardNoticeItem.Available=false;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Άνοιγμα {Program.AppName}",null,(_,_)=>RestoreApp());
        installationItem=menu.Items.Add("Εγκαταστάσεις για μία σύνδεση",null,
            (_,_)=>BeginInvoke((Action)StartInstallationHere));
        activeNoticeItem=menu.Items.Add("Εμφάνιση ενεργής σύνδεσης",null,(_,_)=>RestoreAccessNotice());
        var files=new ToolStripMenuItem(ClipboardBridge.FileSettingLabel){Name="TrayClipboardFiles"};
        files.Click+=(_,_)=>{
            if(accepted&&allowClipboardFiles)return;
            if(!TrySaveClipboardFilePermission(!allowClipboardFiles))
                ShowClipboardFileMessage("Η ρύθμιση μεταφοράς αρχείων δεν αποθηκεύτηκε.");
        };
        menu.Items.Add(files);trayClipboardFiles=files;
        trayDisconnectItem=menu.Items.Add("Αποσύνδεση τώρα",null,(_,_)=>{
            if(IsReconnectingAfterUpdate||(session!=null&&!listening))End("Η σύνδεση τερματίστηκε.");
        });
        trayPauseItem=menu.Items.Add("Παύση εισερχόμενης πρόσβασης",null,(_,_)=>{
            paused=true;if(session is {Host:true})End("Η πρόσβαση διακόπηκε.");UpdateButtons();
        });
        trayResumeItem=menu.Items.Add("Ενεργοποίηση πρόσβασης",null,(_,_)=>{
            paused=false;UpdateButtons();_=ListenAsync();
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Έξοδος {Program.AppName}",null,(_,_)=>BeginInvoke((Action)RequestAppExit));
        Theme.StyleTray(menu);
        var tray=new NotifyIcon{Icon=FlameMark.AppIcon,Text=Program.AppName,ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>RestoreApp();appTray=tray;appTrayMenu=menu;
        if(!SystemInformation.HighContrast){
            tray.ContextMenuStrip=null;
            wpfTray=new WpfTrayPresentation(this,menu,RefreshTray);
            tray.MouseUp+=(_,e)=>{if(e.Button==MouseButtons.Right)wpfTray?.Show();};
        }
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
        string state=IsReconnectingAfterUpdate?"Επανασύνδεση μετά την ενημέρωση":
            TrayState(incoming,outgoing,paused,Configured,listening&&session?.Socket.State==WebSocketState.Open);
        if(incoming&&accessNoticeAudio)state+=" · Ήχος";
        if(Program.InstallationSession)state="Διαχειριστής · "+state;
        if(installationItem!=null)installationItem.Available=CanStartInstallationHere();
        if(trayStatusItem!=null)trayStatusItem.Text=state;
        if(activeNoticeItem!=null)activeNoticeItem.Available=incoming;
        if(trayClipboardFiles!=null){
            trayClipboardFiles.Checked=allowClipboardFiles;
            trayClipboardFiles.Enabled=!accepted||!allowClipboardFiles;
        }
        if(trayDisconnectItem!=null)trayDisconnectItem.Available=IsReconnectingAfterUpdate||(session!=null&&!listening);
        if(trayPauseItem!=null)trayPauseItem.Available=Configured&&!paused;
        if(trayResumeItem!=null)trayResumeItem.Available=Configured&&paused;
        var icon=FlameMark.AppIcon;
        if(!ReferenceEquals(appTray.Icon,icon))appTray.Icon=icon;
        string tip=$"{Program.AppName} — {state}";
        if(appTray.Text!=tip)appTray.Text=tip;
    }
    internal void RestoreFromTray()=>RestoreApp();
    Form? settingsDialog;
    void RestoreApp(){
        if(closing||IsDisposed)return;
        Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(settingsDialog is {IsDisposed:false} dialog){
            if(dialog.WindowState==FormWindowState.Minimized)dialog.WindowState=FormWindowState.Normal;
            dialog.Activate();return;
        }
        ApplyViewerLayout();UpdateButtons();Activate();
        if(CanControl){CompletePresentation();RestoreViewerFocus();}
        else if(servicesStarted)_=ListenAsync();
    }
    void RestoreAccessNotice()
    {
        if(!accepted||session is not {Host:true}||accessNotice is not AccessNoticeForm {IsDisposed:false} notice)return;
        if(!notice.Visible)notice.Show();
        if(notice.WindowState==FormWindowState.Minimized)notice.WindowState=FormWindowState.Normal;
        notice.Activate();
    }

    bool CanControl => session is { Host:false, Authenticated:true } && accepted;
    bool Configured => localPassword.Length is >=12 and <=256;
    bool CanOpenSettings => !closing&&!busy&&!IsReconnectingAfterUpdate&&startupCodecCancel==null&&
        (session==null||listening||accepted&&session is {Host:true,Authenticated:true});

    // Opening the settings must not end a session. An explicit revocation,
    // however, must not leave the old negotiated permission usable.
    void EndIncomingOnRevocation(string message,Func<Session,bool> revoked)
    {
        if(accepted&&session is {Host:true,Authenticated:true} active&&revoked(active))
            End(message);
    }

    bool TrySaveClipboardFilePermission(bool allowed)
    {
        if(allowed==allowClipboardFiles)return true;
        try{
            Registry.SetValue(RegistryPath,"AllowClipboardFiles",allowed?1:0,RegistryValueKind.DWord);
            allowClipboardFiles=allowed;
            RefreshTray();
            if(allowed&&accepted&&session is { } active){
                RefreshClipboardFilePermission(active,notify:false);
                _=PublishClipboardFilePermissionAsync(active,notify:true);
            }else if(!allowed){
                EndIncomingOnRevocation("Η μεταφορά αρχείων απενεργοποιήθηκε.",active=>active.ClipboardFiles);
            }
            return true;
        }catch(Exception ex){
            StreamTrace.Write($"Clipboard file setting failed: {ex.GetType().Name}");
            return false;
        }
    }

    void LoadSettings()
    {
        try{allowSystemAudio=Registry.GetValue(RegistryPath,"AllowSystemAudio",0) is 1;}catch{}
        try{allowClipboardFiles=Registry.GetValue(RegistryPath,"AllowClipboardFiles",0) is 1;}catch{}
        try{preferRelay=Registry.GetValue(RegistryPath,"PreferRelay",0) is 1;}catch{}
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
    void SetSessionDot(Color color)
    {
        if(peerLabel.DotColor==color)return;
        peerLabel.DotColor=color;
        peerLabel.Invalidate();
    }
    void UpdateButtons()
    {
        ResetPresence();
        bool idle=!busy&&!IsReconnectingAfterUpdate&&(session==null||listening);
        bool registered=directory.Id!=null;
        retry.Visible=!registered&&!busy; retry.Enabled=idle;
        copy.Enabled=registered;
        settings.Enabled=CanOpenSettings;
        updates.Visible=!accepted||pendingRelease!=null;
        update.Enabled=!Program.InstallationSession&&(idle||accepted&&pendingRelease!=null&&!busy&&!updateQueued)&&startupCodecCancel==null;
        if(updateQueued&&idle&&startupCodecCancel==null&&!closing&&IsHandleCreated){
            if(viewerIdle!=null){viewerIdle.TrySetResult();idle=false;update.Enabled=false;}
            else{
                updateQueued=false;
                BeginInvoke((Action)(()=>_=CheckUpdatesAsync()));
            }
        }
        join.Enabled=!Program.InstallationSession&&registered&&idle&&startupCodecCancel==null;
        targetId.Enabled=remotePassword.Enabled=idle;
        historyButton.Enabled=idle;
        stop.Visible=session!=null&&!listening;
        SetConnectionProgress(session is {Host:false}&&!accepted&&!IsReconnectingAfterUpdate);
        SetSessionDot(CanControl&&screen.Image!=null?Theme.Ready:
            CanControl?Theme.Accent:Theme.Muted);
        streamOptionsButton.Enabled=CanControl;
        systemActionsButton.Enabled=CanControl;
        RefreshToolbarShortcuts();
        remoteStop.Enabled=CanControl||IsReconnectingAfterUpdate;
        RefreshRemoteUpdateButton();
        resume.Visible=paused&&Configured&&session==null&&!busy;
        RefreshTray();
    }
    async Task RegisterAsync(bool afterUpdate=false)
    {
        if(busy||closing||directory.Id!=null)return;
        busy=true; UpdateButtons();
        try {
            status.Text="Σύνδεση στον server…";
            bool registered;
            for(int attempt=0;;attempt++){
                try{registered=await directory.RegisterAsync();break;}
                catch(Exception ex) when(afterUpdate&&attempt<2&&!closing&&
                    (ex is TaskCanceledException or HttpRequestException {StatusCode:null}||
                        DeviceDirectory.RetryableStatus(DeviceDirectory.RelayStatus(ex,0)))){
                    await Task.Delay(DeviceDirectory.RetryDelay(attempt));
                    if(closing)return;
                }
            }
            if(closing||IsDisposed)return;
            if(!registered) { StreamTrace.Write("directory registration rejected");status.Text="Αποτυχία εγγραφής. Πάτα Επανάληψη."; return; }
            nextLogonRegistration=-1;
            StreamTrace.Write($"directory registration ready after_update={afterUpdate}");
            ownId.Text=DeviceDirectory.Format(directory.Id!);
            status.Text=Configured?(paused?"Online • Εισερχόμενη πρόσβαση σε παύση":"Online"):
                "Online • Όρισε πρόσβαση στις Ρυθμίσεις.";
        } catch(Exception ex) {
            StreamTrace.Write($"directory registration failed after_update={afterUpdate} {ex.GetType().Name}");
            if(!closing&&!IsDisposed)status.Text="Αδυναμία σύνδεσης: "+ex.Message;
        }
        finally { busy=false; if(!closing&&!IsDisposed)UpdateButtons(); }
        _=ListenAsync();
    }

    internal async Task StartServicesAsync(bool afterUpdate,bool atLogon=false)
    {
        if(servicesStarted||closing)return;
        servicesStarted=true;
        if(!Program.InstallationSession)StartUpdateWatch();
        // A transient directory failure after an update must not leave the host offline.
        if(atLogon||afterUpdate)nextLogonRegistration=Environment.TickCount64+30_000;
        InitializeAppTray();
        listener.Start();
        MfVideo.WarmUp();
        if(afterUpdate||atLogon||Program.InstallationSession){
            Avc444.WarmUp();
            if(closing||IsDisposed)return;
            // The build the user just installed must bring the matching
            // LocalSystem service with it. A cancelled UAC prompt must not
            // take the host offline.
            Task? service=afterUpdate&&!Program.InstallationSession?EnsureSessionServiceAsync():null;
            await RegisterAsync(afterUpdate:true);
            if(service!=null)await service;
        }
        else await Task.WhenAll(PrepareCodecOnStartupAsync(),RegisterAsync());
    }
    internal void SetUpdateProgress(string? text)
    {
        updateResultTimer.Stop();
        updateProgress.Text=text??string.Empty;
        updateProgress.ForeColor=text?.StartsWith("Έχεις την τελευταία έκδοση",StringComparison.Ordinal)==true?Theme.Ready:
            text?.Contains("απέτυχε",StringComparison.OrdinalIgnoreCase)==true||
            text?.Contains("δεν ολοκληρώθηκε",StringComparison.OrdinalIgnoreCase)==true?Theme.Error:
            text?.StartsWith("Διαθέσιμη νέα έκδοση",StringComparison.Ordinal)==true?Theme.Accent:Theme.Muted;
        updateProgress.Visible=text!=null;
        bool working=text!=null&&(text.StartsWith("Έλεγχος για νέα έκδοση",StringComparison.Ordinal)||
            text.StartsWith("Λήψη νέας έκδοσης",StringComparison.Ordinal)||
            text.StartsWith("Έλεγχος αρχείου",StringComparison.Ordinal)||
            text.StartsWith("Εγκατάσταση ·",StringComparison.Ordinal)||
            text.StartsWith("Προετοιμασία H.264",StringComparison.Ordinal)||
            text.StartsWith("Λήψη H.264",StringComparison.Ordinal)||
            text.StartsWith("Εγκατάσταση H.264",StringComparison.Ordinal)||
            text.StartsWith("Λήψη υπηρεσίας Windows",StringComparison.Ordinal)||
            text.StartsWith("Επαλήθευση υπηρεσίας Windows",StringComparison.Ordinal)||
            text.StartsWith("Εγκατάσταση υπηρεσίας Windows",StringComparison.Ordinal))&&
            !text.Contains("απέτυχε",StringComparison.OrdinalIgnoreCase);
        int? percent=null;
        if(working&&text!.EndsWith('%')){
            int start=text.LastIndexOf('·');
            if(start>=0&&int.TryParse(text.AsSpan(start+1,text.Length-start-2).Trim(),out int value))
                percent=Math.Clamp(value,0,100);
        }
        update.SetUpdateIndicator(working,percent);
        wpfHome?.RefreshUpdateIndicator();
    }

    internal void SetUpdateResult(string? text)
    {
        SetUpdateProgress(text);
        update.SetUpdateIndicator(false);
        if(text!=null)updateResultTimer.Start();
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

    TaskCompletionSource? viewerIdle;

    async Task PrepareViewerUpdateAsync()
    {
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        updateCancel=cancel;
        viewerIdle=new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool restart=false;
        try{
            void Report(string message){
                if(CanControl)ShowRemoteUpdateNotice("Αυτό το PC · "+message,finished:true);
                else if(!closing)SetUpdateProgress(message);
            }
            Report("Έλεγχος έκδοσης…");
            using var check=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            check.CancelAfter(TimeSpan.FromSeconds(15));
            var release=await Updater.CheckAsync(check.Token,refresh:true);
            cancel.Token.ThrowIfCancellationRequested();
            if(release==null){
                pendingRelease=null;
                Report("Η νέα έκδοση δεν είναι ακόμη διαθέσιμη. Δοκίμασε ξανά σε λίγο.");
                return;
            }
            restart=await Updater.InstallAsync(release,Report,cancel.Token,
                paused?UpdateStartup.Paused:UpdateStartup.Show,async ()=>{
                    cancel.CancelAfter(Timeout.InfiniteTimeSpan);
                    Report("Η λήψη ολοκληρώθηκε. Επανεκκίνηση μετά την αποσύνδεση.");
                    while(!closing&&(busy||IsReconnectingAfterUpdate||startupCodecCancel!=null||(session!=null&&!listening))){
                        viewerIdle=new(TaskCreationOptions.RunContinuationsAsynchronously);
                        await viewerIdle.Task.WaitAsync(cancel.Token);
                    }
                    return !closing&&!closeAfterCancel;
                });
        }catch(Exception ex){
            StreamTrace.Write("Viewer update: "+ex.GetType().Name);
            if(!closeAfterCancel){
                if(CanControl)ShowRemoteUpdateNotice("Αποτυχία ενημέρωσης αυτού του PC. Δοκίμασε ξανά.",true);
                else SetUpdateResult("Η ενημέρωση δεν ολοκληρώθηκε. Δοκίμασε ξανά.");
            }
        }finally{
            viewerIdle=null;updateCancel=null;updateQueued=false;
            if(!restart&&!closing&&!IsDisposed){
                SetRelease(pendingRelease);
                UpdateButtons();
            }
        }
        if(restart)await CloseForUpdateAsync();
        else if(closeAfterCancel){exitRequested=true;Close();}
    }

    void QueueViewerUpdate()
    {
        // Check the official manifest again once the connection has ended,
        // even when a newer host was seen before the background check ran.
        updateQueued=true;
        update.Enabled=false;
        monitorTips.SetToolTip(update,"Εγκατάσταση μετά την αποσύνδεση");
        wpfHome?.ShowRelease(pendingRelease?.Version,true);
        RefreshRemoteUpdateButton();
        if(CanControl&&updateCancel==null&&IsHandleCreated)_=PrepareViewerUpdateAsync();
        else if(CanControl)ShowSessionNotice("Ενημέρωση μετά την αποσύνδεση");
    }

    async Task EnsureSessionServiceAsync()
    {
        if(Program.InstallationSession||closing)return;
        try{
            using var check=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var (_,service)=await Updater.CheckPairAsync(check.Token,refresh:true);
            if(service==null||closing||IsDisposed)return;
            // Check for updates and the post-update start only install the
            // service when it is missing. An older but present service stays.
            if(WindowsSessionServiceStatus.InstalledVersion()!=null)return;
            if(closeAfterCancel)return;
            SetUpdateProgress("Εγκατάσταση υπηρεσίας Windows · Έγκριση διαχειριστή…");
            using var install=new CancellationTokenSource(TimeSpan.FromMinutes(6));
            bool completed=await Updater.InstallServiceAsync(service,SetUpdateProgress,install.Token);
            if(!closing&&!IsDisposed)
                SetUpdateResult(completed
                    ?"Η υπηρεσία Windows εγκαταστάθηκε. Το UAC, οι εγκαταστάτες και η Διαχείριση Εργασιών ελέγχονται από απόσταση."
                    :"Η εγκατάσταση υπηρεσίας δεν ολοκληρώθηκε. Χρειάζεται έγκριση διαχειριστή. Δοκίμασε ξανά από Έλεγχος για ενημερώσεις.");
        }catch(Exception ex){
            StreamTrace.Write("session service ensure failed: "+ex.GetType().Name+" "+ex.Message);
            if(!closing&&!IsDisposed)
                SetUpdateResult("Η υπηρεσία Windows δεν εγκαταστάθηκε. Δοκίμασε ξανά από Έλεγχος για ενημερώσεις.");
        }
    }

    async Task CheckUpdatesAsync(bool installService=false)
    {
        if(Program.InstallationSession)return;
        if(!installService&&accepted&&pendingRelease!=null&&!closing){
            QueueViewerUpdate();
            return;
        }
        if(updateCancel!=null||busy||closing||IsReconnectingAfterUpdate||startupCodecCancel!=null||(session!=null&&!listening))return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        updateCancel=cancel;
        busy=true;
        if(listening)End("Προσωρινή παύση πρόσβασης");
        UpdateButtons();
        bool restart=false;
        string? result=null;
        try{
            SetUpdateProgress(installService?"Έλεγχος έκδοσης υπηρεσίας…":"Έλεγχος για νέα έκδοση…");
            using var check=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            check.CancelAfter(TimeSpan.FromSeconds(45));
            // Neither path reinstalls a service that is already on disk.
            // A missing FlameDesk.Service.exe is the only reason to prompt for UAC.
            if(installService){
                var (app,service)=await Updater.CheckLocalAsync(check.Token);
                cancel.Token.ThrowIfCancellationRequested();
                if(app!=null){
                    result="Ενημέρωσε πρώτα το FlameDesk και μετά την υπηρεσία από τις Ρυθμίσεις.";
                }else if(service==null){
                    result="Δεν υπάρχει συμβατός installer υπηρεσίας για αυτή την έκδοση.";
                }else if(WindowsSessionServiceStatus.InstalledVersion()==null&&!closeAfterCancel){
                    bool completed=await Updater.InstallServiceAsync(service,SetUpdateProgress,cancel.Token);
                    result=completed?"Η υπηρεσία Windows εγκαταστάθηκε.":"Η εγκατάσταση υπηρεσίας δεν ολοκληρώθηκε. Δοκίμασε ξανά.";
                }else result="Η υπηρεσία Windows είναι ήδη εγκατεστημένη.";
            }else{
                Updater.Release? release,service;
                try{
                    (release,service)=await Updater.CheckPairAsync(check.Token,refresh:true);
                }catch(Exception ex) when(!cancel.IsCancellationRequested&&ex is (IOException or HttpRequestException or TaskCanceledException)){
                    StreamTrace.Write("update check retry: "+ex.GetType().Name);
                    (release,service)=await Updater.CheckPairAsync(check.Token,refresh:true);
                }
                cancel.Token.ThrowIfCancellationRequested();
                SetRelease(release);
                if(release!=null&&!closeAfterCancel){
                    // The restarted build installs the session service only if it is missing.
                    cancel.Token.ThrowIfCancellationRequested();
                    restart=await Updater.InstallAsync(release,SetUpdateProgress,cancel.Token,
                        paused?UpdateStartup.Paused:UpdateStartup.Show);
                    if(!restart)result="Η ενημέρωση δεν ολοκληρώθηκε. Δοκίμασε ξανά.";
                }else if(release==null&&service!=null&&
                    WindowsSessionServiceStatus.InstalledVersion()==null&&
                    !closeAfterCancel){
                    try{
                        bool completed=await Updater.InstallServiceAsync(service,SetUpdateProgress,cancel.Token);
                        result=completed
                            ?"Η υπηρεσία Windows εγκαταστάθηκε. Το UAC, οι εγκαταστάτες και η Διαχείριση Εργασιών ελέγχονται από απόσταση."
                            :"Η εγκατάσταση υπηρεσίας δεν ολοκληρώθηκε. Χρειάζεται έγκριση διαχειριστή.";
                    }catch(Exception ex){
                        StreamTrace.Write("service install during update check: "+ex.GetType().Name+" "+ex.Message);
                        result="Η εγκατάσταση υπηρεσίας δεν ολοκληρώθηκε. Χρειάζεται έγκριση διαχειριστή.";
                    }
                }else if(release==null)result=$"Έχεις την τελευταία έκδοση (v{Updater.Current.ToString(3)}).";
            }
        }catch(Exception ex){
            StreamTrace.Write("update failed: "+ex.GetType().Name+" "+ex.Message);
            result="Η ενημέρωση δεν ολοκληρώθηκε. Δοκίμασε ξανά.";
        }finally{
            updateCancel=null;busy=false;
            if(!restart)SetUpdateResult(closeAfterCancel?null:result);
            UpdateButtons();
        }
        if(restart){await CloseForUpdateAsync();return;}
        if(closeAfterCancel){exitRequested=true;Close();return;}
        if(!Configured||paused)status.Text=directory.Id==null?"Εκτός σύνδεσης":"Online • Εισερχόμενη πρόσβαση κλειστή";
        _=ListenAsync();
    }

    void OpenSettings()
    {
        if(!CanOpenSettings)return;
        // Reserve settings against a second dialog or a new connection, but
        // leave an already authenticated incoming session and its stream alone.
        busy=true;if(listening)End("Ρυθμίσεις");UpdateButtons();
        try{
            var area=Screen.FromControl(this).WorkingArea;
            using var form=new Form{Text=$"{Program.AppName} — Ρυθμίσεις",
                ClientSize=new Size(Math.Min(1030,Math.Max(580,area.Width-80)),Math.Min(760,Math.Max(420,area.Height-90))),
                MinimumSize=new Size(700,480),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.Sizable,
                MaximizeBox=true,MinimizeBox=false,Font=Font,BackColor=Appearance.Canvas,ForeColor=Appearance.Ink,Icon=FlameMark.AppIcon};
            form.HandleCreated+=(_,_)=>WindowChrome.Apply(form);
            var box=new SettingsWorkspace();
            var startWithWindows=new SettingsToggle{Name="StartWithWindows",Text="Άνοιγμα μαζί με τα Windows στο tray",AutoSize=true};
            var startupError=Theme.Caption(string.Empty,9);
            startupError.ForeColor=Theme.Error;
            startupError.MaximumSize=new Size(420,0);
            startupError.Visible=false;
            bool startupEnabled=false;
            try{startupEnabled=startWithWindows.Checked=AppStartup.IsEnabled();}
            catch(Exception ex){
                StreamTrace.Write($"Windows startup read failed: {ex.GetType().Name}");
                startWithWindows.Enabled=false;
                startupError.Text="Η ρύθμιση εκκίνησης των Windows δεν είναι διαθέσιμη.";
                startupError.Visible=true;
            }
            startWithWindows.CheckedChanged+=(_,_)=>{
                if(startWithWindows.Checked==startupEnabled)return;
                try{
                    AppStartup.SetEnabled(startWithWindows.Checked);
                    startupEnabled=startWithWindows.Checked;
                    startupError.Visible=false;
                }catch(Exception ex){
                    StreamTrace.Write($"Windows startup setting failed: {ex.GetType().Name}");
                    startWithWindows.Checked=startupEnabled;
                    startupError.Text="Η ρύθμιση εκκίνησης των Windows δεν αποθηκεύτηκε.";
                    startupError.Visible=true;
                }
            };
            var pass=new TextBox{Width=420,Text=accepted?"":localPassword,Enabled=!accepted,UseSystemPasswordChar=true,MaxLength=256,PlaceholderText="Κωδικός (12+ χαρακτήρες)"};
            var show=new SettingsToggle{Text="Εμφάνιση κωδικού",AutoSize=true};
            show.CheckedChanged+=(_,_)=>pass.UseSystemPasswordChar=!show.Checked;
            var any=new CheckBox{Text="Να επιτρέπεται οποιοδήποτε ID με τον σωστό κωδικό",AutoSize=true,Checked=Configured&&allowedPeers.Count==0};
            var ids=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Width=420,Height=110,MaxLength=1024,BackColor=Theme.Field,ForeColor=Color.White,
                Text=string.Join(Environment.NewLine,allowedPeers.Keys.Select(DeviceDirectory.Format)),Enabled=!any.Checked};
            any.CheckedChanged+=(_,_)=>ids.Enabled=!any.Checked;
            var hint=new Label{Text="Ένα ID ανά γραμμή. Έως 16 υπολογιστές.",AutoSize=true,ForeColor=Theme.Muted};
            var save=new ActionButton{Text="Αποθήκευση",AutoSize=true,BackColor=Theme.Accent};
            var revokeLabel="Απενεργοποίηση και ανάκληση";
            var remove=new ActionButton{Text=revokeLabel,AutoSize=true,Visible=Configured,BackColor=Theme.Danger};
            pass.Dock=DockStyle.Fill;
            var field=Theme.Input(pass,"Κωδικός πρόσβασης");field.Dock=DockStyle.Top;field.AutoSize=false;field.Height=44;
            field.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            field.Padding=new Padding(12,9,12,8);
            ids.Dock=DockStyle.Fill;
            ids.HandleCreated+=(_,_)=>WindowChrome.ApplyDarkControl(ids);
            var idField=Theme.Input(ids,"Επιτρεπόμενα ID");idField.Dock=DockStyle.Top;idField.AutoSize=false;idField.Height=110;
            idField.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            idField.Padding=new Padding(12,8,12,8);
            var codec=new ActionButton{Text=AvcAddon.IsInstalled?"Κωδικοποιητής H.264 εγκατεστημένος":"Εγκατάσταση κωδικοποιητή H.264",
                AutoSize=true,Enabled=!AvcAddon.IsInstalled};
            var audioAllowed=new SettingsToggle{Text="Να επιτρέπεται η μετάδοση ήχου συστήματος",AutoSize=true,Checked=allowSystemAudio};
            audioAllowed.CheckedChanged+=(_,_)=>{
                if(audioAllowed.Checked==allowSystemAudio)return;
                try{
                    Registry.SetValue(RegistryPath,"AllowSystemAudio",audioAllowed.Checked?1:0,RegistryValueKind.DWord);
                    allowSystemAudio=audioAllowed.Checked;
                    if(allowSystemAudio&&session is {Host:true} current)AllowSessionAudio(current);
                    else if(!allowSystemAudio)
                        EndIncomingOnRevocation("Η μετάδοση ήχου απενεργοποιήθηκε.",active=>active.LiveAudio);
                }catch(Exception ex){
                    audioAllowed.Checked=allowSystemAudio;
                    MessageBox.Show(form,"Η ρύθμιση ήχου δεν αποθηκεύτηκε. "+ex.Message);
                }
            };
            var filesAllowed=new SettingsToggle{Text=ClipboardBridge.FileSettingLabel,
                AutoSize=true,Checked=allowClipboardFiles};
            var fileHint=new Label{Text=ClipboardBridge.FileSharingHint,
                AutoSize=true,MaximumSize=new Size(420,0),ForeColor=Theme.Muted};
            filesAllowed.CheckedChanged+=(_,_)=>{
                if(!TrySaveClipboardFilePermission(filesAllowed.Checked)){
                    filesAllowed.Checked=allowClipboardFiles;
                    fileHint.Text="Η ρύθμιση μεταφοράς αρχείων δεν αποθηκεύτηκε.";
                }
            };
            var relay=new SettingsToggle{Name="RelayOnly",Text="Εξερχόμενες συνδέσεις μόνο μέσω Cloudflare relay",
                AutoSize=true,Checked=preferRelay};
            relay.CheckedChanged+=(_,_)=>{
                if(relay.Checked==preferRelay)return;
                try{
                    Registry.SetValue(RegistryPath,"PreferRelay",relay.Checked?1:0,RegistryValueKind.DWord);
                    preferRelay=relay.Checked;
                }catch(Exception ex){
                    relay.Checked=preferRelay;
                    MessageBox.Show(form,"Η ρύθμιση σύνδεσης δεν αποθηκεύτηκε. "+ex.Message);
                }
            };
            var access=box.AddPage("access","Πρόσβαση","Πρόσβαση σε αυτό το PC",
                "Ρύθμισε ποιος μπορεί να συνδέεται σε αυτόν τον υπολογιστή.",MenuSymbol.Shield);
            var general=box.AddPage("general","Γενικά","Γενικές ρυθμίσεις",
                "Εκκίνηση και καθημερινή χρήση του FlameDesk.",MenuSymbol.Settings);
            var display=box.AddPage("display","Οθόνη & Ροή","Οθόνη & Ροή",
                "Διαχείριση του κωδικοποιητή εικόνας.",MenuSymbol.Display);
            var audio=box.AddPage("audio","Ήχος","Ήχος",
                "Δικαιώματα μετάδοσης ήχου συστήματος.",MenuSymbol.Audio);
            var filesPage=box.AddPage("files","Αρχεία","Μεταφορά αρχείων",
                "Μεταφορά αρχείων μεταξύ υπολογιστών.",MenuSymbol.Folder);
            var advanced=box.AddPage("advanced","Για προχωρημένους","Για προχωρημένους",
                "Επιλογές διαδρομής σύνδεσης.",MenuSymbol.Balance);
            var about=box.AddPage("about","Σχετικά","Σχετικά με το FlameDesk",
                "Απομακρυσμένη υποστήριξη για Windows.",MenuSymbol.Info);
            var passwordCard=SettingsWorkspace.Card("Κωδικός πρόσβασης","Ο κωδικός που θα ζητείται για σύνδεση.",MenuSymbol.Key);
            SettingsWorkspace.Add(passwordCard,field,show);SettingsWorkspace.Add(access,passwordCard);
            var peersCard=SettingsWorkspace.Card("Επιτρεπόμενα ID",accepted?"Για αλλαγές στον κωδικό ή στα ID κλείσε τη σύνδεση.":"Για αποκλειστική πρόσβαση βάλε μόνο το ID του τεχνικού και πάτησε «Έγκριση ενός PC».",MenuSymbol.Shield);
            var restricted=new SettingsToggle{Text="Μόνο συγκεκριμένα ID",AutoSize=true,Checked=!any.Checked};
            restricted.CheckedChanged+=(_,_)=>any.Checked=!restricted.Checked;
            any.CheckedChanged+=(_,_)=>{if(restricted.Checked==any.Checked)restricted.Checked=!any.Checked;};
            var actions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,WrapContents=true,Margin=Padding.Empty,BackColor=Color.Transparent};
            save.VioletAccent=true;save.MinimumSize=new Size(132,38);save.Margin=new Padding(0,5,8,0);
            remove.MinimumSize=new Size(0,38);remove.Margin=new Padding(0,5,0,0);
            var approveOne=new ActionButton{Text="Έγκριση ενός PC",AutoSize=true,MinimumSize=new Size(0,38),Margin=new Padding(0,5,8,0)};
            var auditButton=new ActionButton{Text="Ιστορικό πρόσβασης",AutoSize=true,MinimumSize=new Size(0,38),Margin=new Padding(0,5,8,0)};
            auditButton.Click+=(_,_)=>ShowAccessHistory(form);
            if(accepted){save.Enabled=approveOne.Enabled=restricted.Enabled=show.Enabled=ids.Enabled=false;}
            actions.Controls.Add(approveOne);actions.Controls.Add(save);actions.Controls.Add(remove);actions.Controls.Add(auditButton);
            SettingsWorkspace.Add(peersCard,restricted,idField,hint,actions);SettingsWorkspace.Add(access,peersCard);
            var preferences=SettingsWorkspace.Card("Προτιμήσεις","Εκκίνηση, ήχος και αρχεία. Η ανάκληση ενεργού δικαιώματος τερματίζει την εισερχόμενη σύνδεση.",MenuSymbol.Settings);
            SettingsWorkspace.Add(access,preferences);
            var generalCard=SettingsWorkspace.Card("Εκκίνηση Windows","Εμφάνιση στο tray μετά τη σύνδεση στα Windows.",MenuSymbol.Settings);
            var audioCard=SettingsWorkspace.Card("Ήχος συστήματος","Η ανάκληση ενεργού δικαιώματος τερματίζει την εισερχόμενη σύνδεση.",MenuSymbol.Audio);
            var filesCard=SettingsWorkspace.Card("Μεταφορά αρχείων","Η ανάκληση ενεργού δικαιώματος τερματίζει την εισερχόμενη σύνδεση.",MenuSymbol.Folder);
            SettingsWorkspace.Add(general,generalCard);SettingsWorkspace.Add(audio,audioCard);SettingsWorkspace.Add(filesPage,filesCard);
            var serviceCard=SettingsWorkspace.Card("Υπηρεσία Windows","Υπηρεσία LocalSystem για UAC, εγκαταστάτες και εφαρμογές διαχειριστή. Δεν ζητά τον κωδικό Windows.",MenuSymbol.Shield);
            var serviceStatus=Theme.Caption("Έλεγχος υπηρεσίας…",10);
            serviceStatus.Name="WindowsServiceStatus";
            var serviceCheck=new ActionButton{Text="Έλεγχος υπηρεσίας",AutoSize=true};
            var serviceSetup=new ActionButton{Text="Εγκατάσταση / ενημέρωση υπηρεσίας",AutoSize=true};
            // The optional service probe may outlive a quickly closed modal dialog.
            // Do not capture the WinForms synchronization context across the pipe wait.
            using var serviceLifetime=new CancellationTokenSource();
            form.FormClosed+=(_,_)=>serviceLifetime.Cancel();
            var serviceToken=serviceLifetime.Token;
            async Task RefreshServiceStatus(){
                serviceCheck.Enabled=false;
                string result;
                try{result=await WindowsSessionServiceStatus.ReadAsync(serviceToken).ConfigureAwait(false);}
                catch(OperationCanceledException)when(serviceToken.IsCancellationRequested){return;}
                if(serviceToken.IsCancellationRequested)return;
                try{
                    if(form.IsHandleCreated&&!form.IsDisposed)
                        form.BeginInvoke((Action)(()=>{
                            if(serviceToken.IsCancellationRequested||form.IsDisposed)return;
                            serviceStatus.Text=result;
                            serviceCheck.Enabled=true;
                        }));
                }catch(InvalidOperationException)when(serviceToken.IsCancellationRequested||form.IsDisposed||!form.IsHandleCreated){}
            }
            serviceCheck.Click+=(_,_)=>_ = RefreshServiceStatus();
            serviceSetup.Click+=(_,_)=>{
                form.Close();
                // The settings dialog reserves busy until its finally block.
                BeginInvoke((Action)(async ()=>await CheckUpdatesAsync(installService:true)));
            };
            SettingsWorkspace.Add(serviceCard,serviceStatus,serviceCheck,serviceSetup);
            SettingsWorkspace.Add(general,serviceCard);
            form.Shown+=(_,_)=>_ = RefreshServiceStatus();
            var codecCard=SettingsWorkspace.Card("Κωδικοποιητής H.264","Προαιρετικό πρόσθετο για τη ροή εικόνας.",MenuSymbol.Display);
            SettingsWorkspace.Add(codecCard,codec);SettingsWorkspace.Add(display,codecCard);
            var relayCard=SettingsWorkspace.Card("Δίκτυο","Χρησιμοποίησε relay μόνο αν έχεις πρόβλημα με την απευθείας σύνδεση.",MenuSymbol.Balance);
            SettingsWorkspace.Add(relayCard,relay);SettingsWorkspace.Add(advanced,relayCard);
            var aboutCard=SettingsWorkspace.Card(Program.AppName,"Έκδοση v"+Updater.Current.ToString(3),MenuSymbol.Info);
            SettingsWorkspace.Add(about,aboutCard);
            foreach(var check in new[]{show,restricted,startWithWindows,audioAllowed,filesAllowed,relay}){
                check.ForeColor=Theme.Text;check.Margin=new Padding(0,5,0,7);check.Font=new Font("Segoe UI",10);
            }
            // Move the real controls between the overview and dedicated pages.
            // There are no duplicate settings or duplicate registry writes.
            box.PageChanged+=key=>{
                SettingsWorkspace.Move(key=="general"?generalCard:preferences,startWithWindows,startupError);
                SettingsWorkspace.Move(key=="audio"?audioCard:preferences,audioAllowed);
                SettingsWorkspace.Move(key=="files"?filesCard:preferences,filesAllowed,fileHint);
                form.AcceptButton=key=="access"?save:null;
            };
            form.Controls.Add(box);box.SelectPage("access");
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
                        ?$"Το πρόσθετο εγκαταστάθηκε. Βγες από το {Program.AppName} από το εικονίδιο δίπλα στο ρολόι και άνοιξέ το ξανά."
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
            approveOne.Click+=async (_,_)=>await AuthorizeAsync(true);
            save.Click+=async (_,_)=>await AuthorizeAsync(false);
            async Task AuthorizeAsync(bool exclusive){
                if(saving||accepted)return;
                if(exclusive&&any.Checked){
                    restricted.Checked=true;
                    ids.Focus();
                    MessageBox.Show(form,"Βάλε το ID του τεχνικού και πάτησε ξανά «Έγκριση ενός PC».");
                    return;
                }
                string password=pass.Text;
                if(password.Trim().Length<12){MessageBox.Show(form,"Χρειάζονται τουλάχιστον 12 χαρακτήρες.");return;}
                string[] selected;
                try{selected=any.Checked?[]:AccessSettings.ParseIds(ids.Text,directory.Id);}
                catch(ArgumentException ex){MessageBox.Show(form,ex.Message);return;}
                if(exclusive&&selected.Length!=1){MessageBox.Show(form,"Χρειάζεται ακριβώς ένα ID τεχνικού.");return;}
                if(MessageBox.Show(form,selected.Length==1
                    ?$"Επιτρέπεις μόνο στο PC {DeviceDirectory.Format(selected[0])} με τον κωδικό να βλέπει και να χειρίζεται αυτόν τον υπολογιστή χωρίς νέα επιβεβαίωση μέχρι την ανάκληση; Τα προηγούμενα ID αφαιρούνται. Η έγκριση δεν αφορά το UAC."
                    :any.Checked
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
                    SaveSettings(peers,password);paused=false;
                    AccessAudit.Record(selected.Length==1?selected[0]:null,selected.Length switch {
                        1=>"Έγκριση αποκλειστικής πρόσβασης",0=>"Πρόσβαση με κωδικό από οποιοδήποτε ID",
                        _=>"Πρόσβαση με κωδικό από "+selected.Length+" ID"});
                    EndIncomingOnRevocation("Το ID δεν επιτρέπεται πλέον.",
                        active=>peers.Count!=0&&(active.PeerId==null||!peers.ContainsKey(active.PeerId)));
                    saving=false;form.Close();
                }catch(Exception ex){MessageBox.Show(form,"Δεν αποθηκεύτηκαν οι αλλαγές. "+ex.Message);}
                finally{saving=false;if(!form.IsDisposed){box.Enabled=true;save.Text="Αποθήκευση";}}
            }
            remove.Click+=(_,_)=>{
                if(saving||MessageBox.Show(form,"Θα διαγραφούν ο κωδικός και όλες οι εγκρίσεις ID. Η ενεργή πρόσβαση θα τερματιστεί. Συνέχεια;",
                    "Οριστική ανάκληση πρόσβασης",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                try{
                    Registry.SetValue(RegistryPath,"PrivateSettingsV3",Array.Empty<byte>(),RegistryValueKind.Binary);
                    AccessAudit.Record(allowedPeers.Count==1?allowedPeers.Keys.First():null,"Ανάκληση όλων των εγκρίσεων");
                    allowedPeers.Clear();localPassword="";paused=true;
                    EndIncomingOnRevocation("Η εισερχόμενη πρόσβαση απενεργοποιήθηκε.",_=>true);
                    form.Close();
                }catch(Exception ex){MessageBox.Show(form,ex.Message);}
            };
            using var presentation=new WpfSettingsPresentation(box,form);
            presentation.Attach();
            // A minimized modal window still disables its owner. Leave the modal loop
            // before minimizing the workspace so the listener and Join become usable.
            bool minimizeOwner=false;
            form.Resize+=(_,_)=>{
                if(form.WindowState!=FormWindowState.Minimized||!form.IsHandleCreated)return;
                form.BeginInvoke((Action)(()=>{
                    if(form.IsDisposed||!form.Visible||form.WindowState!=FormWindowState.Minimized)return;
                    if(saving){form.WindowState=FormWindowState.Normal;return;}
                    minimizeOwner=true;form.Close();
                }));
            };
            settingsDialog=form;
            form.ShowDialog(this);
            if(minimizeOwner&&!closing)WindowState=FormWindowState.Minimized;
        }finally{settingsDialog=null;busy=false;UpdateButtons();}
        if(accepted&&session is {Host:true})return;
        status.Text=Configured?(paused?"Πρόσβαση σε παύση":OnlineStatus()):"Εισερχόμενη πρόσβαση κλειστή";
        _=ListenAsync();
    }
    void AllowSessionAudio(Session active)
    {
        if(session!=active||!accepted||!active.GrantSessionAudio(localHost:true))return;
        if(accessNotice?.Controls["IncomingAudio"] is Button button){
            button.Enabled=false;
            button.Text="Η μετάδοση ήχου επιτρέπεται";
        }
        _=SafeSend(new Packet("audioAllowed"));
    }

    Session? noticeSession;
    string? lastArrivalPeer;
    long nextArrival;
    void ShowAccessNotice()
    {
        if(!accepted||session is not {Host:true} active)return;
        if(noticeSession==active&&accessNotice is {IsDisposed:false})return;
        HideAccessNotice();
        noticeSession=active;
        var notice = new AccessNoticeForm {
            Text = $"{Program.AppName} • Ενεργή σύνδεση", FormBorderStyle = FormBorderStyle.FixedSingle,
            ControlBox = true, MinimizeBox = true, MaximizeBox = false, ShowInTaskbar = true, TopMost = false, StartPosition = FormStartPosition.CenterScreen,
            Icon=FlameMark.AppIcon,
            BackColor = Theme.Card, ForeColor = Color.White, ClientSize = new Size(380,213),
            Font = new Font("Segoe UI Semibold",10)
        };
        var label = new Label { Text = "Ο υπολογιστής ελέγχεται απομακρυσμένα\nID: " + DeviceDirectory.Format(active.PeerId!),
            Dock = DockStyle.Top, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
        var closeHint=new Label{Name="IncomingDisconnectHint",Text="Κλείσε το παράθυρο για αποσύνδεση.",Dock=DockStyle.Fill,
            TextAlign=ContentAlignment.MiddleCenter,ForeColor=Theme.Muted,Font=new Font("Segoe UI",9)};
        var disconnect = new ActionButton { Name="IncomingStop",Text = "ΔΙΑΚΟΠΗ ΠΡΟΣΒΑΣΗΣ", Dock = DockStyle.Bottom, Height = 38,
            BackColor = Color.FromArgb(171,43,73), ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
        var files=new ActionButton{Name="IncomingClipboardFiles",Dock=DockStyle.Bottom,Height=35,
            BackColor=Theme.Button,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
        files.Click+=(_,_)=>{
            if(session!=active||accessNotice!=notice||allowClipboardFiles)return;
            if(!TrySaveClipboardFilePermission(true))files.Text="Η ενεργοποίηση απέτυχε. Δοκίμασε ξανά.";
        };
        disconnect.Click += (_,_) => { if(session==active&&accessNotice==notice){paused=true;End("Η πρόσβαση διακόπηκε.");} };
        notice.FormClosed+=(_,_)=>{
            if(accessNotice!=notice||closing||session!=active||!accepted)return;
            accessNotice=null;
            End("Η σύνδεση τερματίστηκε.");
        };
        accessNoticeText=label;
        accessNoticeFiles=files;
        notice.Controls.Add(closeHint);
        notice.Controls.Add(label);
        if(active.AudioOptIn&&!active.LiveAudio){
            notice.ClientSize=new Size(380,251);
            var grant=new ActionButton{Name="IncomingAudio",Text="Επίτρεψε ήχο για αυτή τη σύνδεση",
                Dock=DockStyle.Bottom,Height=38,BackColor=Theme.Button,
                ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
            grant.Click+=(_,_)=>{if(accessNotice==notice)AllowSessionAudio(active);};
            notice.Controls.Add(grant);
        }
        if(active.Conversation){
            notice.ClientSize=new Size(380,notice.ClientSize.Height+38);
            chatNotice=new ActionButton{Text="Συνομιλία",Dock=DockStyle.Bottom,Height=38,FlatStyle=FlatStyle.Flat,
                BackColor=Theme.SessionRail,ForeColor=Theme.Text};
            chatNotice.Click+=(_,_)=>OpenConversation();
            notice.Controls.Add(chatNotice);
        }
        notice.Controls.Add(files);
        notice.Controls.Add(disconnect);
        accessNotice = notice;
        RefreshClipboardFilePermission(active,notify:false);
        notice.StartOnTaskbar();
        // Keep taskbar attention and auditing for every connection, even if a
        // short reconnect would otherwise queue another Windows notification.
        long now=Environment.TickCount64;
        if(active.PeerId!=lastArrivalPeer||now>=nextArrival){
            try{
                notice.ShowArrival(DeviceDirectory.Format(active.PeerId!),RestoreAccessNotice);
                lastArrivalPeer=active.PeerId;
                nextArrival=now+8000;
            }catch(Exception ex){StreamTrace.Write("notification unavailable: "+ex.GetType().Name);}
        }
        RefreshTray();
    }
    Task SetAudioNoticeAsync(Session active,bool on)=>InvokeAsync(()=>{
        if(session!=active||!accepted||accessNotice is not {IsDisposed:false}||accessNoticeText==null)return;
        accessNoticeAudio=on;
        if(accessNotice is AccessNoticeForm notice)notice.SetAudio(on);
        accessNoticeText.Text="Ο υπολογιστής ελέγχεται απομακρυσμένα\nID: "+DeviceDirectory.Format(active.PeerId!) +
            (on?" · Μετάδοση ήχου":"");
        RefreshTray();
    },active.Token);

    void HideAccessNotice()
    {
        noticeSession=null;
        var notice=accessNotice;accessNotice=null;accessNoticeText=null;accessNoticeFiles=null;
        accessNoticeAudio=false;
        if(notice!=null&&!notice.IsDisposed){notice.Close();notice.Dispose();}
        RefreshTray();
    }
}
