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
        systemActionsMenu.Items.Add(new ToolStripSeparator());
        systemActionsMenu.Items.Add(reviewButton);
        reviewButton.Click+=async (_,_)=>await RequestLocalReviewAsync();
        systemActionsMenu.Opening+=(_,_)=>RefreshReviewButton();
        systemActionsMenu.Closed+=(_,_)=>RestoreViewerFocus();
        systemActionsButton.ContextMenuStrip=systemActionsMenu;
        systemActionsButton.Click+=(_,_)=>systemActionsMenu.Show(systemActionsButton,new Point(0,systemActionsButton.Height));
    }
    void AddSystemActions(ToolStripItemCollection items){
        var restart=new ToolStripMenuItem("Επανεκκίνηση");
        var shutdown=new ToolStripMenuItem("Τερματισμός");
        restart.Click+=async (_,_)=>await RequestPowerAsync("restartPC");
        shutdown.Click+=async (_,_)=>await RequestPowerAsync("shutdownPC");
        items.AddRange([restart,shutdown]);
        if(restart.Owner is ToolStripDropDown dropdown)dropdown.Opening+=(_,_)=>{
            restart.Enabled=shutdown.Enabled=session?.SystemActions==true&&TryDesktopInputEpoch(out _);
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
