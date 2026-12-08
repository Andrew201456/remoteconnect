internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try {
            // Update helpers do not own the interactive app's mutex.
            if(Updater.Handle(args))return;
            using var activation=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FlameSupport.Activate.v1");
            using var single=new Mutex(false,@"Local\FlameSupport.Interactive.v1");
            bool owner;
            try{owner=single.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
            if(!owner){activation.Set();return;}
            try{
                using var form=new RemoteForm();
                using var activationTimer=new System.Windows.Forms.Timer{Interval=200};
                activationTimer.Tick+=(_,_)=>{if(activation.WaitOne(0))form.RestoreFromTray();};
                activationTimer.Start();
                Application.Run(form);
            }finally{single.ReleaseMutex();}
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "FlameSupport"); }
    }
}
