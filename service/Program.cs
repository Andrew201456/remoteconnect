using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;

internal sealed class SessionStatusService : ServiceBase
{
    internal const string Name = "FlameDeskSessionService";
    const string PipeName = "FlameDesk.SessionStatus.v1";
    sealed record ConsoleState(uint Session, string State);
    ConsoleState state = new(uint.MaxValue, "unknown");
    CancellationTokenSource? stopping;
    Task? server;
    readonly object pipeGate = new();
    NamedPipeServerStream? activePipe;

    internal SessionStatusService()
    {
        ServiceName = Name;
        CanStop = true;
        CanShutdown = true;
        CanHandleSessionChangeEvent = true;
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        Volatile.Write(ref state, new ConsoleState(WTSGetActiveConsoleSessionId(), "unknown"));
        stopping = new CancellationTokenSource();
        var token = stopping.Token;
        server = Task.Run(() => ServeAsync(token), token);
    }

    protected override void OnSessionChange(SessionChangeDescription change)
    {
        uint console = WTSGetActiveConsoleSessionId();
        // Disconnect can be delivered after Windows has detached the physical console.
        // Never carry a lock hint from a different session across that transition.
        if (console == uint.MaxValue)
        {
            Volatile.Write(ref state, new ConsoleState(uint.MaxValue, "unknown"));
            return;
        }
        if ((uint)change.SessionId != console) return;
        string? value = change.Reason switch
        {
            SessionChangeReason.SessionLock => "locked",
            SessionChangeReason.SessionUnlock => "unlocked",
            SessionChangeReason.SessionLogon => "logon",
            SessionChangeReason.SessionLogoff => "logoff",
            SessionChangeReason.ConsoleConnect => "connected",
            SessionChangeReason.ConsoleDisconnect => "disconnected",
            _ => null
        };
        if (value != null) Volatile.Write(ref state, new ConsoleState(console, value));
    }

    string Snapshot()
    {
        var before = Volatile.Read(ref state);
        uint console = WTSGetActiveConsoleSessionId();
        if (console == uint.MaxValue) return "v1|unknown\n";

        // A service started after a lock/unlock event has no event history.
        // Ask Windows for a fresh read-only hint, falling back to session events
        // when the LocalService account cannot query the console.
        string? queried = QueryConsoleState(console);
        var after = Volatile.Read(ref state);
        if (WTSGetActiveConsoleSessionId() != console) return "v1|unknown\n";
        string fallback = after.Session == console ? after.State : "unknown";
        if (!ReferenceEquals(before, after)) return "v1|" + fallback + "\n";
        return "v1|" + (queried ?? fallback) + "\n";
    }

    static NamedPipeServerStream CreateStatusPipe()
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        // Only local interactive clients and administrators can read status.
        // Network logon tokens are denied, even if they have other memberships.
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.Read, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.Read, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.Out, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 256, acl);
    }

    async Task ServeAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = CreateStatusPipe();
                lock (pipeGate) {
                    if (token.IsCancellationRequested) return;
                    activePipe = pipe;
                }
                try
                {
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    // No reads or commands; one small fixed vocabulary status per connection.
                    byte[] message = Encoding.ASCII.GetBytes(Snapshot());
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(2));
                    await pipe.WriteAsync(message, timeout.Token).ConfigureAwait(false);
                    await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
                }
                finally
                {
                    lock (pipeGate) if (ReferenceEquals(activePipe, pipe)) activePipe = null;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (ObjectDisposedException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                if (token.IsCancellationRequested) break;
                try { await Task.Delay(250, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    protected override void OnStop() => StopServer();
    protected override void OnShutdown() => StopServer();
    void StopServer()
    {
        var cancel = stopping;
        if (cancel == null) return;
        stopping = null;
        cancel.Cancel();
        lock (pipeGate) activePipe?.Dispose();
        try { server?.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        finally { cancel.Dispose(); server = null; }
    }

    // WTSINFOEXW level 1 has a union aligned to 8 bytes on Windows x64.
    // Read only the fixed numeric prefix; never marshal or transmit user names.
    const int WTSSessionInfoEx = 25;
    const int WtsActive = 0;
    const int WtsDisconnected = 4;
    const int WtsInfoExPrefixBytes = 20;
    static string? QueryConsoleState(uint session)
    {
        if (!Environment.Is64BitProcess) return null;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero, session, WTSSessionInfoEx,
                out buffer, out uint bytes) || buffer == IntPtr.Zero || bytes < WtsInfoExPrefixBytes)
                return null;
            if (Marshal.ReadInt32(buffer, 0) != 1 ||
                unchecked((uint)Marshal.ReadInt32(buffer, 8)) != session)
                return null;
            int connection = Marshal.ReadInt32(buffer, 12);
            if (connection == WtsDisconnected) return "disconnected";
            if (connection != WtsActive) return null;
            return Marshal.ReadInt32(buffer, 16) switch
            {
                0 => "locked",
                1 => "unlocked",
                _ => null
            };
        }
        finally
        {
            if (buffer != IntPtr.Zero) WTSFreeMemory(buffer);
        }
    }

    [DllImport("wtsapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool WTSQuerySessionInformationW(IntPtr server, uint session,
        int infoClass, out IntPtr buffer, out uint bytesReturned);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    static extern void WTSFreeMemory(IntPtr buffer);

    [DllImport("kernel32.dll")]
    static extern uint WTSGetActiveConsoleSessionId();

    static void Main() => Run(new SessionStatusService());
}
