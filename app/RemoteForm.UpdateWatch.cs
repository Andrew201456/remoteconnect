internal sealed partial class RemoteForm
{
    readonly System.Windows.Forms.Timer releaseTimer=new(){Interval=15*60*1000};
    CancellationTokenSource? releaseCheck;
    Updater.Release? pendingRelease;
    bool updateQueued;

    void StartUpdateWatch(){
        releaseTimer.Tick+=(_,_)=>_=LookForReleaseAsync();
        releaseTimer.Start();
        _=LookForReleaseAsync();
    }
    void StopUpdateWatch(){
        releaseTimer.Dispose();
        releaseCheck?.Cancel();
    }
    async Task LookForReleaseAsync(){
        if(closing||releaseCheck!=null||updateCancel!=null)return;
        using var check=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        releaseCheck=check;
        try{
            // Metadata only. Never claim the busy flag, stop listening, or install here.
            var release=await Task.Run(()=>Updater.CheckAsync(check.Token),check.Token);
            if(!closing&&!IsDisposed&&!check.IsCancellationRequested&&updateCancel==null&&!updateQueued)
                SetRelease(release);
        }catch(Exception ex){
            StreamTrace.Write("Background version check: "+ex.GetType().Name);
        }finally{releaseCheck=null;}
    }
    void SetRelease(Updater.Release? release){
        pendingRelease=release;
        if(!updateQueued)update.Text=release==null?UpdateLabel:"Update Available";
        update.AccessibleName=update.Text;
        monitorTips.SetToolTip(update,release==null?"Έλεγχος νέων εκδόσεων":"FlameDesk v"+release.Version.ToString(3));
        wpfHome?.ShowRelease(release?.Version,false);
        if(accepted){updates.Visible=release!=null;update.Enabled=release!=null&&!busy&&!updateQueued;}
        // Keep the in-session toolbar in sync with the same silent release check.
        RefreshRemoteUpdateButton();
    }
}
