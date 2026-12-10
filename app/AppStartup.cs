using Microsoft.Win32;

internal static class AppStartup
{
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string TrayArgument="--start-in-tray";

    internal static bool IsLogonLaunch(string[] args)=>args is [TrayArgument];
    internal static string Command(string executable)=>$"\"{executable}\" {TrayArgument}";

    internal static bool IsEnabled()
    {
        using var run=Registry.CurrentUser.OpenSubKey(RunKey);
        return IsCurrentCommand(run,Environment.ProcessPath!);
    }

    internal static void SetEnabled(bool enabled)
    {
        string executable=Environment.ProcessPath!;
        if(enabled){
            string command=Command(executable);
            if(command.Length>260)throw new IOException("Η διαδρομή του FlameDesk είναι πολύ μεγάλη για την εκκίνηση των Windows.");
            using var run=Registry.CurrentUser.CreateSubKey(RunKey);
            run.SetValue(Program.AppName,command,RegistryValueKind.String);
        }else{
            using var run=Registry.CurrentUser.OpenSubKey(RunKey,writable:true);
            if(run!=null&&IsCurrentCommand(run,executable))run.DeleteValue(Program.AppName,throwOnMissingValue:false);
        }
    }

    static bool IsCurrentCommand(RegistryKey? run,string executable)=>
        string.Equals(run?.GetValue(Program.AppName) as string,Command(executable),StringComparison.OrdinalIgnoreCase);
}
