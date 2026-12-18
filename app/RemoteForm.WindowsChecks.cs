internal readonly record struct CheckChoice(CheckOutcome Decision,bool Dism=false,bool Sfc=false);

internal sealed partial class RemoteForm
{
    internal Func<string,Func<bool>,CheckChoice> WindowsCheckDialog=AskForWindowsChecks;

    static CheckChoice AskForWindowsChecks(string peer,Func<bool> current)
    {
        using var form=new Form{
            Name="LocalWindowsCheck",Text="FlameDesk · Αίτημα ελέγχου Windows",StartPosition=FormStartPosition.CenterScreen,
            BackColor=Theme.Night,ForeColor=Theme.Text,Icon=FlameMark.AppIcon,TopMost=true,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,
            AutoScaleMode=AutoScaleMode.Font,Font=new Font("Segoe UI",10),ClientSize=new Size(500,354)
        };
        var description=new Label{Bounds=new Rectangle(22,18,456,110),Text=
            $"Να επιτρέπεται στο ID {peer} ένας έλεγχος Windows;\n\n"+
            "Θα κοινοποιηθούν οι ρυθμίσεις UAC, το πλήθος υπηρεσιών και η κατάσταση Windows Update, BITS, Print Spooler, Windows Audio και FlameDesk Service."};
        var dism=new CheckBox{Bounds=new Rectangle(22,132,456,28),Text="Επιπλέον έλεγχος εικόνας Windows (DISM)"};
        var sfc=new CheckBox{Bounds=new Rectangle(22,162,456,28),Text="Επιπλέον επαλήθευση αρχείων (SFC)"};
        var note=new Label{Bounds=new Rectangle(22,200,456,72),ForeColor=Theme.Accent,Text=
            "Χωρίς επισκευές ή αλλαγές υπηρεσιών. Για κάθε επιπλέον έλεγχο μπορεί να ζητηθεί τοπική έγκριση UAC. Θα κοινοποιηθεί μόνο ο κωδικός εξόδου του εργαλείου."};
        Button Choice(string text,DialogResult result,int x)=>new(){
            Bounds=new Rectangle(x,294,112,40),Text=text,DialogResult=result,FlatStyle=FlatStyle.Flat,
            BackColor=result==DialogResult.Yes?Theme.Accent:Theme.Field,ForeColor=result==DialogResult.Yes?Theme.OnAccent:Theme.Text};
        var no=Choice("Όχι",DialogResult.No,242);
        var yes=Choice("Ναι",DialogResult.Yes,366);
        var remaining=new Label{Bounds=new Rectangle(22,302,210,30)};
        form.Controls.AddRange([no,yes,description,dism,sfc,note,remaining]);
        form.AcceptButton=no;
        form.CancelButton=no;
        form.ActiveControl=no;
        long expires=Environment.TickCount64+60_000;
        using var timer=new System.Windows.Forms.Timer{Interval=200};
        void RefreshTime(){
            long left=expires-Environment.TickCount64;
            remaining.Text=$"Λήξη σε {Math.Max(0,(left+999)/1000)} δευτ.";
            if(left<=0||!current())form.DialogResult=DialogResult.Cancel;
        }
        timer.Tick+=(_,_)=>RefreshTime();
        form.Shown+=(_,_)=>{RefreshTime();timer.Start();};
        var answer=form.ShowDialog();
        timer.Stop();
        if(!current())return new(CheckOutcome.Unavailable);
        if(Environment.TickCount64>=expires)return new(CheckOutcome.Expired);
        return answer==DialogResult.Yes?new(CheckOutcome.Running,dism.Checked,sfc.Checked):new(CheckOutcome.Declined);
    }

    async Task<WindowsCheckReport> RunWindowsChecksAsync(Session active,Func<bool> current,Action resume,CancellationToken token)
    {
        // Evaluate the pin and session on their owning UI thread at each decision.
        bool Authorized()=>session==active&&accepted&&!closing&&!paused&&active.Authenticated&&
            active.WindowsChecks&&IsReviewPeer(active)&&!token.IsCancellationRequested&&
            !active.Token.IsCancellationRequested&&accessNotice is {IsDisposed:false}&&noticeSession==active&&
            hostUpdate==null;
        bool CanAsk()=>Authorized()&&current();
        CheckChoice Ask(){
            if(!CanAsk())return new(CheckOutcome.Unavailable);
            AccessAudit.Record(active.PeerId,"Έλεγχος Windows · αίτημα");
            var choice=WindowsCheckDialog(DeviceDirectory.Format(active.PeerId!),CanAsk);
            return CanAsk()?choice:new(CheckOutcome.Unavailable);
        }
        var approved=await InvokeAsync(Ask,token).ConfigureAwait(false);
        if(approved.Decision!=CheckOutcome.Running){
            var refusal=new WindowsCheckReport(approved.Decision);
            AccessAudit.Record(active.PeerId,"Έλεγχος Windows · "+refusal.Summary);
            return refusal;
        }

        AccessAudit.Record(active.PeerId,"Έλεγχος Windows · τοπική έγκριση UAC και υπηρεσιών"+
            (approved.Dism?" · DISM":"")+(approved.Sfc?" · SFC":""));
        if(!approved.Dism&&!approved.Sfc)resume();
        else await active.SendAsync(new Packet("windowsCheckResult",CheckReport:new(CheckOutcome.Running))).ConfigureAwait(false);
        var report=await Task.Run(WindowsChecks.Snapshot,token).ConfigureAwait(false);
        // Keep the input gate closed until Windows finishes asking for local consent.
        // Once the last tool starts, the session can resume while the scan runs.
        void DismStarted(){if(!approved.Sfc)resume();}
        if(approved.Dism&&await InvokeAsync(CanAsk,token).ConfigureAwait(false)){
            var result=await WindowsChecks.VerifyAsync(DiagnosticTool.Dism,current,DismStarted,token).ConfigureAwait(false);
            report=report with {Dism=result};
        }
        if(approved.Sfc&&(!approved.Dism||report.Dism?.Outcome==ToolOutcome.Exited)&&
            await InvokeAsync(CanAsk,token).ConfigureAwait(false)){
            var result=await WindowsChecks.VerifyAsync(DiagnosticTool.Sfc,current,resume,token).ConfigureAwait(false);
            report=report with {Sfc=result};
        }
        resume();
        if(!await InvokeAsync(Authorized,token).ConfigureAwait(false))return new(CheckOutcome.Unavailable);
        AccessAudit.Record(active.PeerId,"Έλεγχος Windows · αναφορά"+
            (report.Dism is { } d?" · DISM "+d.Describe():"")+(report.Sfc is { } f?" · SFC "+f.Describe():""));
        return report;
    }
}
