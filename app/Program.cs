internal static class Program
{
    internal const string AppName="FlameDesk";

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        UpdateStartup? updated=null;
        bool atLogon=AppStartup.IsLogonLaunch(args);
        bool inTray=atLogon;
        try {
            // Update helpers do not own the interactive app's mutex.
            if(Updater.Handle(args,out updated))return;
            inTray|=updated==UpdateStartup.Tray;
            using var activation=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FlameSupport.Activate.v1");
            using var single=new Mutex(false,@"Local\FlameSupport.Interactive.v1");
            bool owner;
            try{owner=single.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
            if(!owner){if(!inTray)activation.Set();return;}
            try{
                // Give interactive capture, encoding and presentation a scheduling
                // preference over ordinary background processes; never use realtime.
                try{
                    using var process=System.Diagnostics.Process.GetCurrentProcess();
                    if(process.PriorityClass==System.Diagnostics.ProcessPriorityClass.Normal)
                        process.PriorityClass=System.Diagnostics.ProcessPriorityClass.AboveNormal;
                }catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException){}
                using var form=new RemoteForm(startServices:true,updated);
                using var activationTimer=new System.Windows.Forms.Timer{Interval=200};
                activationTimer.Tick+=(_,_)=>{if(activation.WaitOne(0))form.RestoreFromTray();};
                activationTimer.Start();
                if(inTray)RunInTray(form,async ()=>await form.StartServicesAsync(afterUpdate:updated.HasValue,atLogon:atLogon));
                else Application.Run(form);
            }finally{single.ReleaseMutex();}
        }
        catch (Exception ex) {
            if(inTray)StreamTrace.Write($"background startup failed: {ex.GetType().Name}");
            else MessageBox.Show(ex.Message,AppName);
        }
    }

    internal static void RunInTray(Form form,Action start)
    {
        // Application.Run(Form) always shows its main form.
        using var context=new ApplicationContext();
        form.FormClosed+=(_,_)=>context.ExitThread();
        _=form.Handle;
        form.BeginInvoke(start);
        Application.Run(context);
    }
}
