using System.IO.Pipes;
using System.Text;

internal static class WindowsSessionServiceStatus
{
    const string PipeName = "FlameDesk.SessionStatus.v1";
    internal static bool NeedsUpdate(Version? installed,Version available)=>installed==null||installed<available;

    internal static Version? InstalledVersion(){
        try{
            using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\FlameDeskSessionService");
            if(key==null)return null;
            string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "FlameDesk Service","FlameDesk.Service.exe");
            if(!File.Exists(file))return null;
            var info=System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
            if(info.ProductName!="FlameDesk Session Service")return null;
            return new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart);
        }catch{return null;}
    }

    internal static async Task<string> ReadAsync(CancellationToken cancellationToken=default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(1200));
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.In,
                PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            byte[] data = new byte[64];
            int length = 0;
            while (length < data.Length)
            {
                int read = await pipe.ReadAsync(data.AsMemory(length), timeout.Token).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
                if (Array.IndexOf(data, (byte)'\n', 0, length) >= 0) break;
            }
            string response = Encoding.ASCII.GetString(data, 0, length).Trim();
            string? detail = response switch
            {
                "v1|unknown" => "Αναμονή αλλαγής κατάστασης Windows",
                "v1|locked" => "Η κονσόλα είναι κλειδωμένη",
                "v1|unlocked" => "Η κονσόλα είναι ξεκλείδωτη",
                "v1|logon" => "Είσοδος στη συνεδρία Windows",
                "v1|logoff" => "Έξοδος από τη συνεδρία Windows",
                "v1|connected" => "Η κονσόλα συνδέθηκε",
                "v1|disconnected" => "Η κονσόλα αποσυνδέθηκε",
                _ => null
            };
            if (detail == null) return "Μη αναγνωρίσιμη υπηρεσία.";

            bool helper = false;
            try { helper = await SecureDesktopBridge.IsHelperAliveAsync(timeout.Token).ConfigureAwait(false); }
            catch { helper = false; }

            string helperText = helper
                ? "Βοηθός UAC ενεργός"
                : "Βοηθός UAC όχι ενεργός (κάνε επανεκκίνηση υπηρεσίας)";
            return "Ενεργή υπηρεσία · " + detail + " · " + helperText;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return "Η υπηρεσία δεν ανταποκρίνεται ή δεν είναι εγκατεστημένη.";
        }
    }
}
