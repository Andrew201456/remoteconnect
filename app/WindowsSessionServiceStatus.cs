using System.IO.Pipes;
using System.Text;

internal static class WindowsSessionServiceStatus
{
    const string PipeName = "FlameDesk.SessionStatus.v1";
    internal static async Task<string> ReadAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(900));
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
            return detail == null ? "Μη αναγνωρίσιμη υπηρεσία." : "Ενεργή υπηρεσία · " + detail;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return "Η υπηρεσία δεν ανταποκρίνεται ή δεν είναι εγκατεστημένη.";
        }
    }
}
