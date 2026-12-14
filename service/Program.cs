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
        if (console == uint.MaxValue || (uint)change.SessionId != console) return;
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
        var current = Volatile.Read(ref state);
        uint console = WTSGetActiveConsoleSessionId();
        return "v1|" + (console != uint.MaxValue && current.Session == console ? current.State : "unknown") + "\n";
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

    [DllImport("kernel32.dll")]
    static extern uint WTSGetActiveConsoleSessionId();

    static void Main() => Run(new SessionStatusService());
}
