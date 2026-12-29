internal enum RemoteUpdateStage { Checking=1, Downloading, Current, Restarting, Unavailable, Failed, Installing }

internal sealed record RemoteUpdateProgress(int RequestId,RemoteUpdateStage Stage,string? Version=null,int? Percent=null)
{
    internal static Version? ParseVersion(string? value) =>
        value is {Length:>=5 and <=20}&&System.Version.TryParse(value,out var version)&&
        version.Build>=0&&version.Revision<0&&version.ToString(3)==value?version:null;
}

internal sealed partial class RemoteForm
{
    const string RemoteUpdateLabel="Ενημέρωση απομακρυσμένου υπολογιστή";
    const string RemoteUpdateDescription=$"Ελέγχει για νέα έκδοση του {Program.AppName} και την εγκαθιστά στο άλλο PC.";
    const string UpdateReconnectMessage="Επανασύνδεση μετά την ενημέρωση…";
    readonly ActionButton remoteUpdateButton=new(){
        Name="RemoteAppUpdate",Text="↻",AccessibleName=RemoteUpdateLabel,Size=new Size(36,34),
        AccessibleDescription=RemoteUpdateDescription,Glyph=ButtonGlyph.Download
    };

    sealed class HostUpdateRequest(Session session,int id)
    {
        internal Session Session {get;}=session;
        internal int Id {get;}=id;
        internal bool WaitingForViewer;
        internal TaskCompletionSource Receipt {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    sealed class ViewerUpdateReconnect(Session source,string peerKey,Version version,int monitor,bool systemRestart=false)
    {
        internal Session? Source {get;private set;}=source;
        internal string PeerKey {get;}=peerKey;
        internal Version Version {get;}=version;
        internal int Monitor {get;}=monitor;
        internal bool SystemRestart {get;}=systemRestart;
        internal bool Installation {get;init;}
        internal bool TaskManager {get;init;}
        internal int? InstallPercent {get;init;}
        internal long Deadline {get;private set;}
        internal void Begin(int seconds=75)
        {
            Deadline=Environment.TickCount64+Math.Clamp(seconds,10,600)*1000L;
            Source=null;
        }
    }

    readonly RemoteUpdatePanel updatePanel=new();

    void PositionUpdatePanel()
    {
        if(!updatePanel.IsOpen||updatePanel.IsDisposed)return;
        if((!CanControl&&!IsReconnectingAfterUpdate)||WindowState==FormWindowState.Minimized){
            updatePanel.Hide();
            return;
        }
        int width=ToolbarWidth(ClientSize.Width);
        int right=(ClientSize.Width+width)/2-LogicalToDeviceUnits(6);
        updatePanel.Place(ClientSize,ResponsiveRailHeight(width)+LogicalToDeviceUnits(6),right);
    }

    HostUpdateRequest? hostUpdate;
    ViewerUpdateReconnect? updateReconnect;
    object? viewerJoin;
    int updateRequestId,remoteUpdatePending;
    int? remoteUpdatePercent;
    bool remoteInstalling;
    Action? refitToolbarActions;
    string? remoteUpdateNotice;
    long remoteUpdateNoticeUntil;

    bool IsReconnectingAfterUpdate=>updateReconnect is {Deadline:>0};

    // The approval packet uses three components, whereas assembly versions
    // have a fourth revision. A peer version is a hint, never a download source.
    static readonly Version ViewerVersion=new(Updater.Current.Major,Updater.Current.Minor,Updater.Current.Build);
    bool ViewerBehind=>CanControl&&session?.HostVersion is Version host&&host>ViewerVersion;
    bool RemoteUpdateEnabled=>CanControl&&session?.RemoteUpdates==true&&remoteUpdatePending==0&&TryDesktopInputEpoch(out _);

    void SyncUpdateGlow(){
        bool mismatch=CanControl&&session?.HostVersion is Version host&&
            (host!=ViewerVersion||(pendingRelease is { Version: var latest }&&host<new Version(latest.Major,latest.Minor,latest.Build)));
        bool glow=mismatch&&remoteUpdatePending==0&&(ViewerBehind||remoteUpdateButton.Enabled);
        bool overflow=sessionBar.ClientSize.Width<LogicalToDeviceUnits(480);
        remoteUpdateButton.SetUpdateGlow(glow&&!overflow);
        islandMore.SetUpdateGlow(glow&&overflow);
    }

    async Task ToolbarUpdateAsync(){
        if(!ViewerBehind){await RequestRemoteUpdateAsync();return;}
        if(!updateQueued&&remoteUpdatePending==0&&!closing){
            QueueViewerUpdate();
            RestoreViewerFocus();
        }
    }

    void RefreshRemoteUpdateButton()
    {
        bool local=ViewerBehind&&remoteUpdatePending==0;
        remoteUpdateButton.Enabled=local?!updateQueued:RemoteUpdateEnabled;
        string label=local?"Ενημέρωση αυτού του PC":RemoteUpdateLabel;
        string description=CanControl&&session?.RemoteUpdates!=true?$"Χρειάζεται νεότερο {Program.AppName} στο άλλο PC.":RemoteUpdateDescription;
        if(CanControl&&session?.HostVersion is Version host&&host!=ViewerVersion&&remoteUpdatePending==0){
            string versions=$"Αυτό το PC v{ViewerVersion} · Άλλο PC v{host}";
            description=versions+"\r\n"+(local
                ? updateQueued?"Εγκατάσταση μετά την αποσύνδεση.":"Λήψη εδώ και επανεκκίνηση μετά την αποσύνδεση."
                : description);
        }
        if(remoteUpdatePercent is int percent&&remoteUpdatePending!=0){
            remoteUpdateButton.Glyph=ButtonGlyph.None;
            remoteUpdateButton.Text=remoteInstalling?$"Εγκατάσταση {percent}%":$"{percent}%";
            description=remoteInstalling?$"Εγκατάσταση στο άλλο PC · {percent}%":$"Λήψη ενημέρωσης στο άλλο PC · {percent}%";
        }else{
            remoteUpdateButton.Glyph=ButtonGlyph.Download;
            remoteUpdateButton.Text="↻";
        }
        bool wasProgress=remoteUpdateButton.ShowsUpdateProgress;
        remoteUpdateButton.SetUpdateIndicator(remoteUpdatePending!=0,remoteUpdatePercent);
        if(wasProgress!=remoteUpdateButton.ShowsUpdateProgress)refitToolbarActions?.Invoke();
        SyncUpdateGlow();
        remoteUpdateButton.AccessibleName=label;
        remoteUpdateButton.AccessibleDescription=description;
        monitorTips.SetToolTip(remoteUpdateButton,label+"\r\n"+description);
    }

    async Task RequestRemoteUpdateAsync()
    {
        if(!CanControl||session is not {RemoteUpdates:true}||remoteUpdatePending!=0)return;
        if(!TryDesktopInputEpoch(out int epoch)){
            ShowRemoteUpdateNotice("Η επιφάνεια εργασίας του άλλου PC δεν είναι διαθέσιμη.");
            return;
        }
        remoteInstalling=false;remoteUpdatePercent=null;
        remoteUpdatePending=checked(++updateRequestId);
        updatePanel.Clear();
        ShowRemoteUpdateNotice("Έλεγχος έκδοσης στο άλλο PC…");
        RefreshRemoteUpdateButton();
        await SafeSend(new Packet("appUpdateRequest",DesktopEpoch:epoch,UpdateRequestId:remoteUpdatePending));
        if(CanControl)RestoreViewerFocus();
    }

    Task HandleHostUpdateAsync(Session active,Packet packet,Func<bool> current) => InvokeAsync(()=>{
        if(session!=active||!accepted||!active.Host||!active.Authenticated||!active.RemoteUpdates)return;
        if(packet.Type=="appUpdateReady"){
            if(hostUpdate is {WaitingForViewer:true} update&&update.Session==active&&update.Id==packet.UpdateRequestId)
                update.Receipt.TrySetResult();
            return;
        }
        if(hostUpdate is { } pending&&pending.Session==active){
            // A duplicate request must not overwrite progress for the active request.
            if(pending.Id!=packet.UpdateRequestId)
                _=SendRemoteUpdateProgressAsync(active,packet.UpdateRequestId,RemoteUpdateStage.Unavailable);
            return;
        }
        var request=new HostUpdateRequest(active,packet.UpdateRequestId);
        AccessAudit.Record(active.PeerId,"Αίτημα ενημέρωσης FlameDesk");
        hostUpdate=request;
        _=RunHostUpdateAsync(request,current);
    },active.Token);

    async Task RunHostUpdateAsync(HostUpdateRequest request,Func<bool> current)
    {
        var active=request.Session;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(active.Token);
        cancel.CancelAfter(TimeSpan.FromMinutes(6));
        bool Allowed()=>session==active&&accepted&&!closing&&!paused&&!active.Token.IsCancellationRequested&&current();
        Task<bool> Send(RemoteUpdateStage stage,string? version=null,int? percent=null)=>
            SendRemoteUpdateProgressAsync(active,request.Id,stage,version,percent);
        try{
            if(!Allowed()){await Send(RemoteUpdateStage.Unavailable);return;}
            if(!await Send(RemoteUpdateStage.Checking))return;
            using var check=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            check.CancelAfter(TimeSpan.FromSeconds(12));
            var release=await Updater.CheckAsync(check.Token,refresh:true);
            if(release==null){await Send(RemoteUpdateStage.Current);return;}
            string version=release.Version.ToString(3);
            if(!await Send(RemoteUpdateStage.Downloading,version,0))return;
            long lastProgress=Environment.TickCount64;
            bool restart=await Updater.InstallAsync(release,_=>{},cancel.Token,UpdateStartup.Tray,async ()=>{
                if(!Allowed())return false;
                request.WaitingForViewer=true;
                if(!await Send(RemoteUpdateStage.Restarting,version))return false;
                await request.Receipt.Task.WaitAsync(TimeSpan.FromSeconds(8),cancel.Token);
                return Allowed();
            },async percent=>{
                if(percent<100&&Environment.TickCount64-lastProgress<250)return;
                if(!await Send(RemoteUpdateStage.Downloading,version,percent))
                    throw new IOException("Unable to send remote update progress.");
                lastProgress=Environment.TickCount64;
            },async percent=>{
                // Report installation milestones and verified byte progress,
                // without flooding the control lane during a fast disk read.
                if(percent!=0&&percent!=90&&Environment.TickCount64-lastProgress<150)return;
                if(!await Send(RemoteUpdateStage.Installing,version,percent))
                    throw new IOException("Unable to send installation progress.");
                lastProgress=Environment.TickCount64;
            });
            if(!restart){await Send(RemoteUpdateStage.Unavailable);return;}
            AccessAudit.Record(active.PeerId,"Έναρξη εγκατάστασης FlameDesk "+version);
            await CloseForUpdateAsync();
        }catch(OperationCanceledException)when(active.Token.IsCancellationRequested){}
        catch(Exception ex){
            StreamTrace.Write($"remote app update failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
            await Send(RemoteUpdateStage.Failed);
        }finally{
            if(ReferenceEquals(hostUpdate,request))hostUpdate=null;
        }
    }

    static async Task<bool> SendRemoteUpdateProgressAsync(Session active,int id,RemoteUpdateStage stage,string? version=null,int? percent=null)
    {
        try{
            await active.SendAsync(new Packet("appUpdateProgress",UpdateProgress:new RemoteUpdateProgress(id,stage,version,percent)))
                .WaitAsync(TimeSpan.FromSeconds(8),active.Token).ConfigureAwait(false);
            return true;
        }catch(Exception){return false;}
    }

    async Task CloseForUpdateAsync()
    {
        busy=true;
        exitRequested=true;
        End($"Επανεκκίνηση {Program.AppName}…");
        await disconnecting;
        if(!IsDisposed)Close();
    }

    Task<bool> ReceiveRemoteUpdateAsync(Session active,RemoteUpdateProgress progress) => InvokeAsync(()=>{
        if(session!=active||!CanControl||remoteUpdatePending==0||remoteUpdatePending!=progress.RequestId)return false;
        var version=RemoteUpdateProgress.ParseVersion(progress.Version);
        switch(progress.Stage){
            case RemoteUpdateStage.Checking when remoteUpdatePercent==null&&!remoteInstalling&&updateReconnect==null:
                ShowRemoteUpdateNotice("Έλεγχος έκδοσης στο άλλο PC…");
                break;
            case RemoteUpdateStage.Downloading when version!=null&&!remoteInstalling&&updateReconnect==null:
                if(progress.Percent is >=0 and <=100 && progress.Percent>= (remoteUpdatePercent??0))
                    remoteUpdatePercent=progress.Percent;
                updatePanel.Present(UpdatePanelStage.Downloading,peerLabel.Text,version,remoteUpdatePercent);
                ShowRemoteUpdateNotice(remoteUpdatePercent is int percent?$"Λήψη v{version} · {percent}%":$"Λήψη v{version} στο άλλο PC…");
                RefreshRemoteUpdateButton();
                break;
            case RemoteUpdateStage.Installing when version!=null&&progress.Percent is >=0 and <=90&&updateReconnect==null:
                if(!remoteInstalling){remoteInstalling=true;remoteUpdatePercent=0;}
                remoteUpdatePercent=Math.Max(remoteUpdatePercent??0,progress.Percent.Value);
                updatePanel.Present(UpdatePanelStage.Installing,peerLabel.Text,version,remoteUpdatePercent);
                ShowRemoteUpdateNotice($"Εγκατάσταση v{version} · {remoteUpdatePercent}%");
                RefreshRemoteUpdateButton();
                refitToolbarActions?.Invoke();
                break;
            case RemoteUpdateStage.Restarting when version!=null&&active.PeerKey is {Length:>0} key&&updateReconnect==null:
                updateReconnect=new ViewerUpdateReconnect(active,key,version,requestedMonitor){InstallPercent=remoteInstalling?remoteUpdatePercent:null};
                if(!remoteInstalling)remoteUpdatePercent=null;
                updatePanel.Present(UpdatePanelStage.Restarting,peerLabel.Text,version,remoteUpdatePercent);
                ShowRemoteUpdateNotice(remoteInstalling?$"Εγκατάσταση · {remoteUpdatePercent}% · Επανεκκίνηση…":
                    $"Επανεκκίνηση του {Program.AppName} στο άλλο PC για v{version}…");
                RefreshRemoteUpdateButton();
                return true;
            case RemoteUpdateStage.Current:
                bool behind=active.HostVersion is Version actual&&(actual<ViewerVersion||
                    (pendingRelease is {Version:var wanted}&&actual<new Version(wanted.Major,wanted.Minor,wanted.Build)));
                FinishRemoteUpdate(behind?"Το άλλο PC δεν βλέπει ακόμη τη νέα έκδοση. Δοκίμασε ξανά σε λίγο.":
                    "Το άλλο PC έχει την τελευταία έκδοση.",UpdatePanelStage.Current);
                break;
            case RemoteUpdateStage.Unavailable:
                FinishRemoteUpdate("Η ενημέρωση δεν μπορεί να ξεκινήσει ή να συνεχιστεί τώρα στο άλλο PC.",UpdatePanelStage.Unavailable);
                break;
            case RemoteUpdateStage.Failed:
                FinishRemoteUpdate("Η ενημέρωση στο άλλο PC απέτυχε.",UpdatePanelStage.Failed);
                break;
        }
        return false;
    },active.Token);

    void FinishRemoteUpdate(string message,UpdatePanelStage result,Version? installed=null)
    {
        updatePanel.Present(result,peerLabel.Text,installed);
        remoteUpdatePending=0;
        remoteInstalling=false;
        remoteUpdatePercent=null;
        updateReconnect=null;
        ShowRemoteUpdateNotice(message,finished:true);
        RefreshRemoteUpdateButton();
    }

    void ShowRemoteUpdateNotice(string message,bool finished=false)
    {
        WakeIsland(2400);
        remoteUpdateNotice=message;
        remoteUpdateNoticeUntil=finished||remoteUpdatePending==0?Environment.TickCount64+8000:long.MaxValue;
        RefreshSessionStatus();
    }

    void RefreshSessionStatus()
    {
        long now=Environment.TickCount64;
        string text=now<remoteUpdateNoticeUntil&&remoteUpdateNotice!=null?remoteUpdateNotice:
            now<sessionNoticeUntil&&sessionNotice!=null?sessionNotice:status.Text;
        if(sessionConnectedAt>0&&CanControl){
            if(!sessionBar.Visible&&now>=remoteUpdateNoticeUntil&&now>=sessionNoticeUntil)return;
            var elapsed=TimeSpan.FromMilliseconds(Math.Max(0,now-sessionConnectedAt));
            if(now>=remoteUpdateNoticeUntil&&now>=sessionNoticeUntil&&islandMetrics!=null)
                text=islandMetrics;
            else if(islandMetrics==null)text=$"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}  ·  "+text;
        }
        if(remoteStats.Text==text)return;
        remoteStats.Text=text;
        if(islandMetrics==null&&(CanControl||IsReconnectingAfterUpdate))monitorTips.SetToolTip(remoteStats,text);
    }
}
