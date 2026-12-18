using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;

// FlameDesk session service.
// - Local status pipe (v1) remains read-only for Settings.
// - When running as SYSTEM, spawns a helper inside the active console
//   session that can follow the input desktop (Default and Winlogon).
// - The helper exposes a local control pipe used only by the interactive
//   FlameDesk host process for secure-desktop capture and input.
// Native remote login / pre-logon still require the helper path; without
// SYSTEM the status service behaves as before.

internal static class Native
{
    internal const uint DesktopReadObjects = 0x0001;
    internal const uint DesktopWriteObjects = 0x0002;
    internal const uint DesktopSwitchDesktop = 0x0100;
    internal const uint DesktopCreateWindow = 0x0008;
    internal const uint DesktopGenericAll = 0x000F01FF;
    internal const int ObjectName = 2;
    internal const int ErrorAccessDenied = 5;
    internal const uint TokenAssignPrimary = 0x0001;
    internal const uint TokenDuplicate = 0x0002;
    internal const uint TokenQuery = 0x0008;
    internal const uint TokenAdjustSessionId = 0x0100;
    internal const uint TokenAllAccess = 0x000F01FF;
    internal const uint CreateUnicodeEnvironment = 0x00000400;
    internal const uint CreateNoWindow = 0x08000000;
    internal const uint DetachedProcess = 0x00000008;
    internal const uint NormalPriorityClass = 0x00000020;
    internal const int SecurityImpersonation = 2;
    internal const int TokenPrimary = 1;
    internal const uint ProcessQueryLimited = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2;
        public IntPtr Reserved3, StdInput, StdOutput, StdError;
    }

    [DllImport("kernel32.dll")]
    internal static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attributes,
        int impersonation, int type, out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetTokenInformation(IntPtr token, int infoClass, ref uint value, int size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CreateProcessAsUserW(IntPtr token, string? application, string command,
        IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment,
        string? directory, ref StartupInfo startup, out ProcessInformation process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint desiredAccess);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr OpenDesktopW(string name, uint flags, bool inherit, uint desiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetThreadDesktop(IntPtr desktop);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetUserObjectInformation(IntPtr handle, int index, byte[] info, uint size, out uint needed);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetThreadDesktop(uint threadId);

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyInput Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public UIntPtr ExtraInfo;
    }
}

internal sealed class SessionStatusService : ServiceBase
{
    internal const string Name = "FlameDeskSessionService";
    const string StatusPipe = "FlameDesk.SessionStatus.v1";
    const string ControlPipe = "FlameDesk.SecureDesktop.v1";
    sealed record ConsoleState(uint Session, string State);
    ConsoleState state = new(uint.MaxValue, "unknown");
    CancellationTokenSource? stopping;
    Task? statusServer;
    Task? helperWatch;
    readonly object pipeGate = new();
    NamedPipeServerStream? activeStatusPipe;
    Process? helperProcess;
    readonly object helperGate = new();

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
        Volatile.Write(ref state, new ConsoleState(Native.WTSGetActiveConsoleSessionId(), "unknown"));
        stopping = new CancellationTokenSource();
        var token = stopping.Token;
        statusServer = Task.Run(() => ServeStatusAsync(token), token);
        if (IsSystemAccount())
            helperWatch = Task.Run(() => MaintainHelperAsync(token), token);
    }

    static bool IsSystemAccount()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User is { } sid && sid.IsWellKnown(WellKnownSidType.LocalSystemSid);
        }
        catch { return false; }
    }

    protected override void OnSessionChange(SessionChangeDescription change)
    {
        uint console = Native.WTSGetActiveConsoleSessionId();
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
        // Force helper refresh on session transitions that affect the interactive desktop.
        if (change.Reason is SessionChangeReason.SessionLogon or SessionChangeReason.SessionLogoff
            or SessionChangeReason.ConsoleConnect or SessionChangeReason.ConsoleDisconnect)
            RestartHelper();
    }

    string Snapshot()
    {
        var before = Volatile.Read(ref state);
        uint console = Native.WTSGetActiveConsoleSessionId();
        if (console == uint.MaxValue) return "v1|unknown\n";

        string? queried = QueryConsoleState(console);
        var after = Volatile.Read(ref state);
        if (Native.WTSGetActiveConsoleSessionId() != console) return "v1|unknown\n";
        string fallback = after.Session == console ? after.State : "unknown";
        if (!ReferenceEquals(before, after)) return "v1|" + fallback + "\n";
        return "v1|" + (queried ?? fallback) + "\n";
    }

    static NamedPipeServerStream CreateStatusPipe()
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.Read, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.Read, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(StatusPipe, PipeDirection.Out, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 256, acl);
    }

    async Task ServeStatusAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = CreateStatusPipe();
                lock (pipeGate)
                {
                    if (token.IsCancellationRequested) return;
                    activeStatusPipe = pipe;
                }
                try
                {
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    byte[] message = Encoding.ASCII.GetBytes(Snapshot());
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(2));
                    await pipe.WriteAsync(message, timeout.Token).ConfigureAwait(false);
                    await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
                }
                finally
                {
                    lock (pipeGate) if (ReferenceEquals(activeStatusPipe, pipe)) activeStatusPipe = null;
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

    async Task MaintainHelperAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                EnsureHelper();
                await Task.Delay(2000, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch
            {
                try { await Task.Delay(1500, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    void RestartHelper()
    {
        lock (helperGate)
        {
            try { helperProcess?.Kill(true); } catch { }
            try { helperProcess?.Dispose(); } catch { }
            helperProcess = null;
        }
    }

    void EnsureHelper()
    {
        lock (helperGate)
        {
            if (helperProcess is { HasExited: false }) return;
            try { helperProcess?.Dispose(); } catch { }
            helperProcess = null;

            uint session = Native.WTSGetActiveConsoleSessionId();
            if (session == uint.MaxValue) return;

            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return;

            if (!TryLaunchHelper(session, exe, out var process) || process == null) return;
            helperProcess = process;
        }
    }

    static bool TryLaunchHelper(uint session, string exe, out Process? process)
    {
        process = null;
        IntPtr userToken = IntPtr.Zero, primary = IntPtr.Zero;
        try
        {
            // Prefer a SYSTEM-capable token from winlogon in the target session
            // so the helper can open the Winlogon desktop.
            if (!TryTokenFromWinlogon(session, out primary))
            {
                if (!Native.WTSQueryUserToken(session, out userToken))
                    return false;
                if (!Native.DuplicateTokenEx(userToken, Native.TokenAllAccess, IntPtr.Zero,
                        Native.SecurityImpersonation, Native.TokenPrimary, out primary))
                    return false;
            }

            var startup = new Native.StartupInfo
            {
                Size = Marshal.SizeOf<Native.StartupInfo>(),
                Desktop = "winsta0\\Default"
            };
            string command = "\"" + exe + "\" --secure-desktop-helper";
            if (!Native.CreateProcessAsUserW(primary, null, command, IntPtr.Zero, IntPtr.Zero, false,
                    Native.CreateUnicodeEnvironment | Native.CreateNoWindow | Native.DetachedProcess | Native.NormalPriorityClass,
                    IntPtr.Zero, Path.GetDirectoryName(exe), ref startup, out var info))
                return false;

            try
            {
                process = Process.GetProcessById((int)info.ProcessId);
            }
            catch
            {
                process = null;
            }
            finally
            {
                if (info.Process != IntPtr.Zero) Native.CloseHandle(info.Process);
                if (info.Thread != IntPtr.Zero) Native.CloseHandle(info.Thread);
            }
            return process != null;
        }
        finally
        {
            if (userToken != IntPtr.Zero) Native.CloseHandle(userToken);
            if (primary != IntPtr.Zero) Native.CloseHandle(primary);
        }
    }

    static bool TryTokenFromWinlogon(uint session, out IntPtr primary)
    {
        primary = IntPtr.Zero;
        try
        {
            foreach (var candidate in Process.GetProcessesByName("winlogon"))
            {
                using (candidate)
                {
                    try
                    {
                        if ((uint)candidate.SessionId != session) continue;
                        IntPtr handle = Native.OpenProcess(Native.ProcessQueryLimited, false, (uint)candidate.Id);
                        if (handle == IntPtr.Zero) continue;
                        try
                        {
                            if (!Native.OpenProcessToken(handle, Native.TokenDuplicate | Native.TokenQuery, out var token))
                                continue;
                            try
                            {
                                if (!Native.DuplicateTokenEx(token, Native.TokenAllAccess, IntPtr.Zero,
                                        Native.SecurityImpersonation, Native.TokenPrimary, out primary))
                                {
                                    primary = IntPtr.Zero;
                                    continue;
                                }
                                // Keep session id aligned with the console.
                                uint sessionId = session;
                                Native.SetTokenInformation(primary, 12 /* TokenSessionId */, ref sessionId, sizeof(uint));
                                return primary != IntPtr.Zero;
                            }
                            finally { Native.CloseHandle(token); }
                        }
                        finally { Native.CloseHandle(handle); }
                    }
                    catch { /* try next winlogon */ }
                }
            }
        }
        catch { }
        return false;
    }

    protected override void OnStop() => StopServer();
    protected override void OnShutdown() => StopServer();

    void StopServer()
    {
        var cancel = stopping;
        if (cancel == null) return;
        stopping = null;
        cancel.Cancel();
        lock (pipeGate) activeStatusPipe?.Dispose();
        RestartHelper();
        try { statusServer?.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        try { helperWatch?.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        finally { cancel.Dispose(); statusServer = null; helperWatch = null; }
    }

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

    static void Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--secure-desktop-helper", StringComparison.Ordinal))
        {
            SecureDesktopHelper.Run();
            return;
        }
        Run(new SessionStatusService());
    }
}

/// <summary>
/// Session-bound helper launched by the SYSTEM service.
/// Follows the active input desktop and serves local control requests
/// for secure-desktop capture and input injection.
/// </summary>
internal static class SecureDesktopHelper
{
    const string ControlPipe = "FlameDesk.SecureDesktop.v1";
    static IntPtr currentDesktop;
    static string currentName = "";
    static readonly object desktopGate = new();

    internal static void Run()
    {
        using var stopping = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopping.Cancel(); };
        try
        {
            ServeControlAsync(stopping.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { }
    }

    static async Task ServeControlAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = CreateControlPipe();
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                await HandleClientAsync(pipe, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch
            {
                try { await Task.Delay(200, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    static NamedPipeServerStream CreateControlPipe()
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(ControlPipe, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64 * 1024, 64 * 1024, acl);
    }

    static async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];
        while (!token.IsCancellationRequested && pipe.IsConnected)
        {
            int header = await ReadExactAsync(pipe, buffer, 0, 5, token).ConfigureAwait(false);
            if (header < 5) return;
            byte op = buffer[0];
            int length = BitConverter.ToInt32(buffer, 1);
            if (length < 0 || length > buffer.Length - 5) return;
            if (length > 0 && await ReadExactAsync(pipe, buffer, 5, length, token).ConfigureAwait(false) < length)
                return;

            byte[] reply = op switch
            {
                1 => HandleProbe(),
                2 => HandleCapture(buffer.AsSpan(5, length)),
                3 => HandleInput(buffer.AsSpan(5, length)),
                4 => HandlePing(),
                _ => EncodeStatus("error|unknown-op")
            };
            await pipe.WriteAsync(reply, token).ConfigureAwait(false);
            await pipe.FlushAsync(token).ConfigureAwait(false);
        }
    }

    static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken token)
    {
        int total = 0;
        while (total < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset + total, count - total), token).ConfigureAwait(false);
            if (read == 0) return total;
            total += read;
        }
        return total;
    }

    static byte[] HandlePing() => EncodeStatus("ok|helper");

    static byte[] HandleProbe()
    {
        if (!AttachInputDesktop(out string name))
            return EncodeStatus("error|desktop");
        bool secure = !name.Equals("Default", StringComparison.OrdinalIgnoreCase);
        return EncodeStatus("ok|" + (secure ? "secure" : "interactive") + "|" + name);
    }

    // Capture request payload: left, top, width, height (Int32 each) of virtual desktop region.
    // Reply: status line then optional raw BGRA pixels (width*height*4).
    static byte[] HandleCapture(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 16) return EncodeStatus("error|args");
        if (!AttachInputDesktop(out _)) return EncodeStatus("error|desktop");

        int left = BitConverter.ToInt32(payload);
        int top = BitConverter.ToInt32(payload[4..]);
        int width = BitConverter.ToInt32(payload[8..]);
        int height = BitConverter.ToInt32(payload[12..]);
        if (width < 2 || height < 2 || width > 4096 || height > 4096)
            return EncodeStatus("error|size");

        try
        {
            using var bitmap = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(left, top, 0, 0, new System.Drawing.Size(width, height),
                    System.Drawing.CopyPixelOperation.SourceCopy);
            }
            var rect = new System.Drawing.Rectangle(0, 0, width, height);
            var data = bitmap.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try
            {
                int bytes = Math.Abs(data.Stride) * height;
                var pixels = new byte[bytes];
                Marshal.Copy(data.Scan0, pixels, 0, bytes);
                // Normalize to tight BGRA rows if stride differs.
                if (data.Stride != width * 4)
                {
                    var tight = new byte[width * height * 4];
                    for (int y = 0; y < height; y++)
                        Buffer.BlockCopy(pixels, y * Math.Abs(data.Stride), tight, y * width * 4, width * 4);
                    pixels = tight;
                }
                byte[] header = Encoding.ASCII.GetBytes("ok|bgra|" + width + "x" + height + "\n");
                var reply = new byte[header.Length + pixels.Length];
                header.CopyTo(reply, 0);
                pixels.CopyTo(reply, header.Length);
                return reply;
            }
            finally { bitmap.UnlockBits(data); }
        }
        catch (Exception ex)
        {
            return EncodeStatus("error|capture|" + ex.GetType().Name);
        }
    }

    // Input payload: type(1) + fields. Types: 1=move(x,y), 2=button(flags,data,x,y), 3=key(vk,up)
    static byte[] HandleInput(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 1) return EncodeStatus("error|args");
        if (!AttachInputDesktop(out _)) return EncodeStatus("error|desktop");

        try
        {
            byte kind = payload[0];
            if (kind == 1 && payload.Length >= 9)
            {
                int x = BitConverter.ToInt32(payload[1..]);
                int y = BitConverter.ToInt32(payload[5..]);
                if (!Native.SetCursorPos(x, y)) return EncodeStatus("error|cursor");
                var move = new Native.Input
                {
                    Type = 0,
                    Data = new Native.InputUnion
                    {
                        Mouse = new Native.MouseInput { Flags = 0x0001 /* MOVE */ }
                    }
                };
                // Absolute positioning already applied via SetCursorPos; send a move for hover tracking.
                Native.SendInput(1, [move], Marshal.SizeOf<Native.Input>());
                return EncodeStatus("ok");
            }
            if (kind == 2 && payload.Length >= 17)
            {
                uint flags = BitConverter.ToUInt32(payload[1..]);
                int data = BitConverter.ToInt32(payload[5..]);
                int x = BitConverter.ToInt32(payload[9..]);
                int y = BitConverter.ToInt32(payload[13..]);
                Native.SetCursorPos(x, y);
                var inputs = new Native.Input[2];
                inputs[0] = new Native.Input
                {
                    Type = 0,
                    Data = new Native.InputUnion { Mouse = new Native.MouseInput { Flags = 0x0001 } }
                };
                inputs[1] = new Native.Input
                {
                    Type = 0,
                    Data = new Native.InputUnion
                    {
                        Mouse = new Native.MouseInput { Flags = flags, Data = unchecked((uint)data) }
                    }
                };
                uint sent = Native.SendInput(2, inputs, Marshal.SizeOf<Native.Input>());
                return EncodeStatus(sent == 2 ? "ok" : "error|sendinput");
            }
            if (kind == 3 && payload.Length >= 4)
            {
                ushort vk = BitConverter.ToUInt16(payload[1..]);
                bool up = payload[3] != 0;
                var key = new Native.Input
                {
                    Type = 1,
                    Data = new Native.InputUnion
                    {
                        Key = new Native.KeyInput
                        {
                            Vk = vk,
                            Flags = up ? 0x0002u : 0u
                        }
                    }
                };
                uint sent = Native.SendInput(1, [key], Marshal.SizeOf<Native.Input>());
                return EncodeStatus(sent == 1 ? "ok" : "error|sendinput");
            }
            return EncodeStatus("error|args");
        }
        catch (Exception ex)
        {
            return EncodeStatus("error|input|" + ex.GetType().Name);
        }
    }

    static bool AttachInputDesktop(out string name)
    {
        name = "";
        lock (desktopGate)
        {
            IntPtr input = Native.OpenInputDesktop(0, false,
                Native.DesktopGenericAll | Native.DesktopSwitchDesktop | Native.DesktopCreateWindow);
            if (input == IntPtr.Zero)
            {
                // Fallback: try explicit Winlogon desktop when input desktop is inaccessible.
                input = Native.OpenDesktopW("Winlogon", 0, false, Native.DesktopGenericAll);
                if (input == IntPtr.Zero) return false;
            }

            try
            {
                name = ReadDesktopName(input) ?? "";
                if (currentDesktop != IntPtr.Zero && currentName == name)
                {
                    // Already attached to this desktop object name; still ensure thread binding.
                    Native.SetThreadDesktop(input);
                    Native.CloseDesktop(input);
                    return true;
                }

                if (!Native.SetThreadDesktop(input))
                {
                    Native.CloseDesktop(input);
                    return false;
                }

                if (currentDesktop != IntPtr.Zero)
                    Native.CloseDesktop(currentDesktop);
                currentDesktop = input;
                currentName = name;
                return true;
            }
            catch
            {
                Native.CloseDesktop(input);
                return false;
            }
        }
    }

    static string? ReadDesktopName(IntPtr desktop)
    {
        var buffer = new byte[512];
        if (!Native.GetUserObjectInformation(desktop, Native.ObjectName, buffer, (uint)buffer.Length, out uint needed))
            return null;
        int chars = (int)needed / 2;
        if (chars <= 1) return null;
        return Encoding.Unicode.GetString(buffer, 0, (chars - 1) * 2);
    }

    static byte[] EncodeStatus(string text)
    {
        byte[] body = Encoding.ASCII.GetBytes(text + "\n");
        return body;
    }
}
