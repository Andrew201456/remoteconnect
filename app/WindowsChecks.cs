using System.ComponentModel;
using System.Diagnostics;
using System.ServiceProcess;
using Microsoft.Win32;

internal enum CheckOutcome { Unavailable, Busy, Declined, Expired, Running, Report }
internal enum DiagnosticTool { Dism, Sfc }
internal enum ToolOutcome { Skipped, Cancelled, Failed, TimedOut, Exited }
internal sealed record ToolResult(ToolOutcome Outcome,int ExitCode=0)
{
    internal string Describe()=>Outcome switch {
        ToolOutcome.Exited=>$"Κωδικός εξόδου {ExitCode}",
        ToolOutcome.Cancelled=>"Ακυρώθηκε τοπικά στα Windows",
        ToolOutcome.Failed=>"Δεν ήταν δυνατή η εκτέλεση ή η ανάγνωση του αποτελέσματος",
        ToolOutcome.TimedOut=>"Έληξε η αναμονή. Ο έλεγχος μπορεί να συνεχίζεται τοπικά.",
        _=>"Δεν εκτελέστηκε"
    };
}

// No command output, registry paths, full service inventory or peer-supplied text on the wire.
internal sealed record ServiceSummary(int Total,int Running,ServiceControllerStatus? Update,
    ServiceControllerStatus? Bits,ServiceControllerStatus? Print,ServiceControllerStatus? Audio,
    ServiceControllerStatus? FlameDesk)
{
    static string State(ServiceControllerStatus? status)=>status switch {
        ServiceControllerStatus.Running=>"Σε λειτουργία",
        ServiceControllerStatus.Stopped=>"Σταματημένη",
        ServiceControllerStatus.Paused=>"Σε παύση",
        null=>"Μη διαθέσιμη",
        _=>"Σε μετάβαση"
    };
    internal string Describe()=>$"Υπηρεσίες σε λειτουργία    {Running} / {Total}\n\n"+
        $"Windows Update    {State(Update)}\nBITS    {State(Bits)}\n"+
        $"Print Spooler    {State(Print)}\nWindows Audio    {State(Audio)}\nFlameDesk Service    {State(FlameDesk)}";
}

internal sealed record WindowsCheckReport(CheckOutcome Outcome,bool? Uac=null,bool? SecurePrompt=null,
    ServiceSummary? Services=null,ToolResult? Dism=null,ToolResult? Sfc=null)
{
    internal string Summary=>Outcome switch {
        CheckOutcome.Busy=>"Υπάρχει ενεργός ή πρόσφατος έλεγχος. Δοκίμασε ξανά σε ένα λεπτό.",
        CheckOutcome.Expired=>"Έληξε η αναμονή για τοπική έγκριση.",
        CheckOutcome.Declined=>"Ο χρήστης αρνήθηκε τον έλεγχο Windows.",
        CheckOutcome.Running=>"Ο έλεγχος Windows εγκρίθηκε και εκτελείται.",
        CheckOutcome.Report=>"Η αναφορά είναι διαθέσιμη στο μενού τροφοδοσίας.",
        _=>"Δεν ήταν διαθέσιμος ο τοπικός έλεγχος Windows."
    };
    static string State(bool? value)=>value switch {true=>"Ενεργό",false=>"Ανενεργό",_=>"Άγνωστο"};
    internal string Details()=>Outcome!=CheckOutcome.Report?Summary:
        $"UAC    {State(Uac)}\nΠροτροπές σε προστατευμένη οθόνη    {State(SecurePrompt)}\n\n"+
        (Services?.Describe()??"Υπηρεσίες    Άγνωστη κατάσταση")+"\n\n"+
        $"DISM    {Dism?.Describe()??"Δεν εκτελέστηκε"}\nSFC    {Sfc?.Describe()??"Δεν εκτελέστηκε"}\n\n"+
        "Οι κωδικοί αφορούν την εκτέλεση των εργαλείων. Τα αναλυτικά αποτελέσματα παραμένουν στο άλλο PC.";
}

internal static class WindowsChecks
{
    internal static WindowsCheckReport Snapshot()
    {
        bool? uac=null,secure=null;
        ServiceSummary? summary=null;
        try{
            using var policy=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",false);
            bool? Read(string name)=>policy?.GetValue(name) switch {1=>true,0=>false,_=>(bool?)null};
            uac=Read("EnableLUA");
            secure=Read("PromptOnSecureDesktop");
        }catch(Exception ex){StreamTrace.Write("UAC status unavailable: "+ex.GetType().Name);}
        try{
            var services=ServiceController.GetServices();
            try{
                ServiceControllerStatus? Status(string name)=>services.FirstOrDefault(
                    item=>string.Equals(item.ServiceName,name,StringComparison.OrdinalIgnoreCase))?.Status;
                summary=new(services.Length,services.Count(item=>item.Status==ServiceControllerStatus.Running),
                    Status("wuauserv"),Status("BITS"),Status("Spooler"),Status("Audiosrv"),Status("FlameDeskSessionService"));
            }finally{foreach(var item in services)item.Dispose();}
        }catch(Exception ex){StreamTrace.Write("Service status unavailable: "+ex.GetType().Name);}
        return new(CheckOutcome.Report,uac,secure,summary);
    }

    // Only the two inbox verification tools can prompt for local administrator
    // consent. FlameDesk itself and its session service are never elevated here.
    internal static ProcessStartInfo Verification(DiagnosticTool tool)
    {
        var (file,args)=tool switch {
            DiagnosticTool.Dism=>("Dism.exe","/Online /Cleanup-Image /CheckHealth"),
            DiagnosticTool.Sfc=>("sfc.exe","/verifyonly"),
            _=>throw new ArgumentOutOfRangeException(nameof(tool))
        };
        return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,file),args){
            UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory
        };
    }

    internal static async Task<ToolResult> VerifyAsync(DiagnosticTool tool,Func<bool> current,Action started,CancellationToken token)
    {
        try{
            using var process=await Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                return current()?Process.Start(Verification(tool)):null;
            },token).ConfigureAwait(false);
            if(process==null)return new(ToolOutcome.Failed);
            started();
            var limit=tool==DiagnosticTool.Dism?TimeSpan.FromMinutes(2):TimeSpan.FromMinutes(45);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(limit);
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            return new(ToolOutcome.Exited,process.ExitCode);
        }catch(Win32Exception ex)when(ex.NativeErrorCode==1223){return new(ToolOutcome.Cancelled);}
        catch(OperationCanceledException)when(!token.IsCancellationRequested){return new(ToolOutcome.TimedOut);}
        catch(Exception ex)when(ex is not OperationCanceledException){return new(ToolOutcome.Failed);}
    }
}
