using System.Diagnostics;

internal static class RemoteSystemActions
{
    internal static bool IsPowerAction(string type)=>type is "restartPC" or "shutdownPC";
    internal static string? SafeIdentityText(string? value)=>string.IsNullOrWhiteSpace(value)?null:new string(value.Where(c=>!char.IsControl(c)).Take(80).ToArray());
    internal static async Task<string?> ExecuteAsync(string type,CancellationToken token)
    {
        if(!IsPowerAction(type))return "Μη διαθέσιμη ενέργεια.";
        try{
            token.ThrowIfCancellationRequested();
            using var process=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe"),
                type=="restartPC"?"/r /t 0":"/s /t 0"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true});
            if(process==null)return "Δεν ξεκίνησε η ενέργεια.";
            var error=process.StandardError.ReadToEndAsync(token);
            var output=process.StandardOutput.ReadToEndAsync(token);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            string details=((await error.ConfigureAwait(false))+" "+(await output.ConfigureAwait(false))).Trim();
            if(details.Length>400)details=details[..400];
            return process.ExitCode==0?null:"Τα Windows δεν επέτρεψαν την ενέργεια (κωδικός "+process.ExitCode+"). "+details;
        }catch(Exception ex) when(ex is not OperationCanceledException){return "Η ενέργεια απέτυχε: "+ex.Message;}
    }
}

internal sealed partial class RemoteForm
{
    void ConfigureSystemActions(){
        Theme.StyleMenu(systemActionsMenu);
        systemActionsMenu.ShowItemToolTips=true;
        AddSystemActions(systemActionsMenu.Items);
        systemActionsMenu.Closed+=(_,_)=>RestoreViewerFocus();
        systemActionsButton.ContextMenuStrip=systemActionsMenu;
        systemActionsButton.Click+=(_,_)=>systemActionsMenu.Show(systemActionsButton,new Point(0,systemActionsButton.Height));
    }
    void AddSystemActions(ToolStripItemCollection items){
        var restart=new ToolStripMenuItem("Επανεκκίνηση");
        var shutdown=new ToolStripMenuItem("Τερματισμός");
        restart.Click+=async (_,_)=>await RequestPowerAsync("restartPC");
        shutdown.Click+=async (_,_)=>await RequestPowerAsync("shutdownPC");
        var check=new ToolStripMenuItem("Έλεγχος Windows…"){Name="RequestWindowsCheck"};
        var report=new ToolStripMenuItem("Αναφορά ελέγχου"){Name="WindowsCheckReport",Available=false};
        check.Click+=async (_,_)=>{
            if(session is not {WindowsChecks:true}||remoteUpdatePending!=0||!TryDesktopInputEpoch(out int epoch)||latestDesktop is not { } slot)return;
            if(Interlocked.CompareExchange(ref slot.CheckPending,1,0)!=0)return;
            ShowSessionNotice("Αναμονή τοπικής έγκρισης για έλεγχο Windows…");
            await SafeSend(new Packet("windowsCheckRequest",DesktopEpoch:epoch));
        };
        report.Click+=(_,_)=>{
            if(session?.WindowsChecks==true&&latestDesktop is { } slot&&Volatile.Read(ref slot.CheckReport) is { } last)
                MessageBox.Show(this,last.Details(),"FlameDesk · Έλεγχος Windows",MessageBoxButtons.OK,MessageBoxIcon.Information);
        };
        items.AddRange([check,report,new ToolStripSeparator(),restart,shutdown]);
        if(restart.Owner is ToolStripDropDown dropdown)dropdown.Opening+=(_,_)=>{
            restart.Enabled=shutdown.Enabled=session?.SystemActions==true&&TryDesktopInputEpoch(out _);
            bool supported=session?.WindowsChecks==true;
            var slot=latestDesktop;
            bool pending=slot!=null&&Volatile.Read(ref slot.CheckPending)!=0;
            check.Enabled=supported&&restart.Enabled&&!pending&&remoteUpdatePending==0;
            check.Text=pending?"Έλεγχος Windows σε εξέλιξη…":"Έλεγχος Windows…";
            check.ToolTipText=supported?"Ζητά τοπική έγκριση για UAC, υπηρεσίες και προαιρετικά DISM / SFC.":
                "Χρειάζεται ενημέρωση και στα δύο PC και καταχώριση του ID σου στα επιτρεπόμενα ID του άλλου PC.";
            report.Available=supported&&slot!=null&&Volatile.Read(ref slot.CheckReport)!=null;
        };
    }
    async Task RequestPowerAsync(string action){
        if(!CanControl||session is not {SystemActions:true} active)return;
        if(!TryDesktopInputEpoch(out int epoch)){
            ShowSessionNotice("Η ενεργή επιφάνεια εργασίας δεν είναι διαθέσιμη. Απαιτείται τοπική ενέργεια στο άλλο PC.");
            return;
        }
        string label=action=="restartPC"?"επανεκκίνηση":"τερματισμό";
        if(MessageBox.Show(this,$"Να γίνει {label} στο απομακρυσμένο PC {DeviceDirectory.Format(active.PeerId??"")} ({active.HostDescription}); Η σύνδεση θα διακοπεί. Αποθήκευσε την εργασία σου πρώτα.",
            "Επιβεβαίωση απομακρυσμένης ενέργειας",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        if(session==active&&TryDesktopInputEpoch(out int current)&&current==epoch)
            await SafeSend(new Packet(action,DesktopEpoch:epoch));
    }
}
