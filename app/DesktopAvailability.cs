using System.Runtime.InteropServices;

internal enum DesktopAvailability
{
    Unknown,
    Interactive,
    Protected
}

internal static class DesktopAvailabilityCheck
{
    const uint DesktopReadObjects = 0x0001;
    const int ErrorAccessDenied = 5;
    const int ObjectName = 2;
    const int ObjectReceivesInput = 6;
    const int NameCapacity = 256;
    static int warmStarted;

    // Host-side probe for the stream gate.
    //
    // IMPORTANT: never report Protected. That state only published the viewer
    // overlay "UAC must be answered locally" and froze the session. UAC and
    // Winlogon stay Interactive so capture/input keep running (helper when
    // available, best-effort otherwise).
    internal static unsafe DesktopAvailability Read()
    {
        if (!OperatingSystem.IsWindows()) return DesktopAvailability.Unknown;

        if (Interlocked.Exchange(ref warmStarted, 1) == 0)
            SecureDesktopBridge.StartHostHeartbeat(CancellationToken.None);

        // Always keep the gate open on Windows. A secure desktop must not
        // tear down the negotiated stream epoch or block remote input routing.
        _ = ProbeRaw();
        return DesktopAvailability.Interactive;
    }

    // Raw desktop probe retained for diagnostics / helper warming only.
    internal static unsafe DesktopAvailability ProbeRaw()
    {
        if (!OperatingSystem.IsWindows()) return DesktopAvailability.Unknown;

        nint input = OpenInputDesktop(0, false, DesktopReadObjects);
        if (input == 0)
        {
            if (Marshal.GetLastPInvokeError() == ErrorAccessDenied)
                return DesktopAvailability.Protected;
            return DesktopAvailability.Unknown;
        }

        try
        {
            var inputName = CheckDesktopName(input);
            if (inputName != DesktopAvailability.Interactive)
                return DesktopAvailability.Protected;

            nint attached = GetThreadDesktop(GetCurrentThreadId());
            if (attached == 0) return DesktopAvailability.Unknown;
            var attachedName = CheckDesktopName(attached);
            if (attachedName != DesktopAvailability.Interactive)
                return DesktopAvailability.Protected;

            int receivesInput = 0;
            if (!GetUserObjectInformation(attached, ObjectReceivesInput, &receivesInput, sizeof(int), out _))
                return DesktopAvailability.Unknown;
            return receivesInput != 0 ? DesktopAvailability.Interactive : DesktopAvailability.Protected;
        }
        finally
        {
            CloseDesktop(input);
        }
    }

    internal static async Task<DesktopAvailability> ReadAsync(CancellationToken token = default)
    {
        // Same policy as Read: never surface Protected to the session gate.
        _ = await SecureDesktopBridge.ProbeAsync(token).ConfigureAwait(false);
        return DesktopAvailability.Interactive;
    }

    static unsafe DesktopAvailability CheckDesktopName(nint desktop)
    {
        char* buffer = stackalloc char[NameCapacity];
        const int bufferBytes = NameCapacity * sizeof(char);
        if (!GetUserObjectInformation(desktop, ObjectName, buffer, bufferBytes, out uint bytes) ||
            bytes < sizeof(char) || bytes > bufferBytes || bytes % sizeof(char) != 0)
            return DesktopAvailability.Unknown;

        var name = new ReadOnlySpan<char>(buffer, (int)bytes / sizeof(char));
        int end = name.IndexOf('\0');
        if (end < 0) return DesktopAvailability.Unknown;

        return name[..end].Equals("Default".AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? DesktopAvailability.Interactive
            : DesktopAvailability.Protected;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    static extern nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint desiredAccess);

    [DllImport("user32.dll", ExactSpelling = true)]
    static extern nint GetThreadDesktop(uint threadId);

    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern unsafe bool GetUserObjectInformation(nint handle, int index, void* value, uint size, out uint needed);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseDesktop(nint desktop);
}

internal static class WindowsSessionLock
{
    const int WTSSessionInfoEx = 25;
    const uint CurrentSession = 0xffffffff;

    [StructLayout(LayoutKind.Explicit, Size=20)]
    internal struct InfoHeader
    {
        [FieldOffset(0)] internal uint Level;
        [FieldOffset(8)] internal uint SessionId;
        [FieldOffset(12)] internal int SessionState;
        [FieldOffset(16)] internal int SessionFlags;
    }

    internal static bool? IsLocked()
    {
        if (!OperatingSystem.IsWindows() ||
            !WTSQuerySessionInformationW(0, CurrentSession, WTSSessionInfoEx, out var buffer, out uint size))
            return null;
        try
        {
            if (buffer == 0 || size < Marshal.SizeOf<InfoHeader>()) return null;
            var info = Marshal.PtrToStructure<InfoHeader>(buffer);
            if (info.Level != 1 || info.SessionState != 0) return null;
            return info.SessionFlags switch { 0 => true, 1 => false, _ => null };
        }
        finally
        {
            if (buffer != 0) WTSFreeMemory(buffer);
        }
    }

    [DllImport("wtsapi32.dll", ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool WTSQuerySessionInformationW(nint server, uint session, int kind, out nint buffer, out uint size);

    [DllImport("wtsapi32.dll", ExactSpelling=true)]
    static extern void WTSFreeMemory(nint buffer);
}
