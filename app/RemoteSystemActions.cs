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
    // Launch only the installed Windows client, on an explicit local click.
    // The operator enters the destination and credentials in Windows itself.
    internal static ProcessStartInfo WindowsRemoteDesktopStartInfo(){
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"mstsc.exe")){UseShellExecute=false};
        info.ArgumentList.Add("/public");
        info.ArgumentList.Add("/prompt");
        return info;
    }
    void OpenWindowsRemoteDesktop(){
        if(MessageBox.Show(this,
            "Η είσοδος RDP ανοίγει ξεχωριστή συνεδρία Windows. Απαιτεί ενεργοποιημένο Remote Desktop στο άλλο PC, πρόσβαση μέσω LAN ή VPN και δικά σου διαπιστευτήρια Windows. Θα πληκτρολογήσεις το όνομα ή IP του PC στο παράθυρο των Windows. Δεν χρησιμοποιείται το ID ή ο κωδικός FlameDesk. Συνέχεια;",
            "Είσοδος μέσω Windows RDP",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        try{
            using var process=Process.Start(WindowsRemoteDesktopStartInfo());
            if(process==null)throw new IOException("Δεν ξεκίνησε το Windows Remote Desktop.");
        }catch(Exception ex){
            MessageBox.Show(this,"Αδυναμία εκκίνησης Windows Remote Desktop: "+ex.Message,Program.AppName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }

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
        var sas=new ToolStripMenuItem("Ctrl + Alt + Del"){Enabled=false,ToolTipText="Απαιτείται εγκατεστημένη υπηρεσία Windows με υποστήριξη Secure Attention Sequence."};
        var shutdown=new ToolStripMenuItem("Τερματισμός");
        restart.Click+=async (_,_)=>await RequestPowerAsync("restartPC");
        shutdown.Click+=async (_,_)=>await RequestPowerAsync("shutdownPC");
        var rdp=new ToolStripMenuItem("Είσοδος RDP"){ToolTipText="Ξεχωριστή συνεδρία Windows μέσω LAN ή VPN"};
        rdp.Click+=(_,_)=>OpenWindowsRemoteDesktop();
        items.AddRange([restart,sas,shutdown,new ToolStripSeparator(),rdp]);
        if(restart.Owner is ToolStripDropDown dropdown)dropdown.Opening+=(_,_)=>{
            restart.Enabled=shutdown.Enabled=CanControl&&session?.SystemActions==true;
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
