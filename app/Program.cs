internal static class Program
{
    internal const string AppName="FlameDesk";

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        UpdateStartup? updated=null;
        try {
            // Update helpers do not own the interactive app's mutex.
            if(Updater.Handle(args,out updated))return;
            using var activation=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FlameSupport.Activate.v1");
            using var single=new Mutex(false,@"Local\FlameSupport.Interactive.v1");
            bool owner;
            try{owner=single.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
            if(!owner){if(updated!=UpdateStartup.Tray)activation.Set();return;}
            try{
                using var form=new RemoteForm(startServices:true,updated);
                using var activationTimer=new System.Windows.Forms.Timer{Interval=200};
                activationTimer.Tick+=(_,_)=>{if(activation.WaitOne(0))form.RestoreFromTray();};
                activationTimer.Start();
                if(updated==UpdateStartup.Tray){
                    // Application.Run(Form) always shows its main form.
                    using var context=new ApplicationContext();
                    form.FormClosed+=(_,_)=>context.ExitThread();
                    _=form.Handle;
                    form.BeginInvoke((Action)(async ()=>await form.StartServicesAsync(afterUpdate:true)));
                    Application.Run(context);
                }else Application.Run(form);
            }finally{single.ReleaseMutex();}
        }
        catch (Exception ex) {
            if(updated==UpdateStartup.Tray)StreamTrace.Write($"background restart failed: {ex.GetType().Name}");
            else MessageBox.Show(ex.Message,AppName);
        }
    }
}
