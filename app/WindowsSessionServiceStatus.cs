using System.IO.Pipes;
using System.Text;

internal static class WindowsSessionServiceStatus
{
    const string PipeName = "FlameDesk.SessionStatus.v1";
    internal static bool NeedsUpdate(Version? installed,Version available)=>installed==null||installed<available;

    // The installed service is identified by its SCM registration, not by a
    // version chase. Inno pads the product string, so a name mismatch must
    // not make an existing FlameDesk.Service.exe look missing.
    internal static string? InstalledExecutable(){
        try{
            using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\FlameDeskSessionService");
            if(key?.GetValue("ImagePath") is string image&&image.Length>0){
                string path=image.Trim();
                if(path.StartsWith('"')){
                    int end=path.IndexOf('"',1);
                    path=end>1?path[1..end]:path.Trim('"');
                }else{
                    int exe=path.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
                    if(exe>0)path=path[..(exe+4)];
                }
                if(File.Exists(path))return path;
            }
            string fallback=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "FlameDesk Service","FlameDesk.Service.exe");
            return File.Exists(fallback)?fallback:null;
        }catch{return null;}
    }

    internal static Version? InstalledVersion(){
        try{
            string? file=InstalledExecutable();
            if(file==null)return null;
            var info=System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
            return new Version(Math.Max(0,info.FileMajorPart),Math.Max(0,info.FileMinorPart),Math.Max(0,info.FileBuildPart),Math.Max(0,info.FilePrivatePart));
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