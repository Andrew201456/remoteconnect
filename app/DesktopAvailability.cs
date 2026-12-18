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

    // Fast local probe. Prefer this on the hot path.
    // When Windows is on Winlogon/UAC and the SYSTEM helper is alive,
    // report Interactive so the stream gate stays open.
    internal static unsafe DesktopAvailability Read()
    {
        if (!OperatingSystem.IsWindows()) return DesktopAvailability.Unknown;

        long now = Environment.TickCount64;
        bool helperReady = SecureDesktopBridge.RecentlyAvailable(now);

        nint input = OpenInputDesktop(0, false, DesktopReadObjects);
        if (input == 0)
        {
            // Access denied: lock screen or consent desktop without a readable handle.
            if (Marshal.GetLastPInvokeError() == ErrorAccessDenied)
                return helperReady ? DesktopAvailability.Interactive : DesktopAvailability.Protected;
            return helperReady ? DesktopAvailability.Interactive : DesktopAvailability.Unknown;
        }

        try
        {
            var inputName = CheckDesktopName(input);
            if (inputName != DesktopAvailability.Interactive)
            {
                // Winlogon / other secure desktop names. Helper can still capture/input.
                return helperReady ? DesktopAvailability.Interactive : DesktopAvailability.Protected;
            }

            // GetThreadDesktop returns a borrowed handle.
            nint attached = GetThreadDesktop(GetCurrentThreadId());
            if (attached == 0)
                return helperReady ? DesktopAvailability.Interactive : DesktopAvailability.Unknown;
            var attachedName = CheckDesktopName(attached);
            if (attachedName != DesktopAvailability.Interactive)
                return helperReady ? DesktopAvailability.Interactive : DesktopAvailability.Protected;

            // OpenInputDesktop can return the desktop that will become active on reconnect.
            int receivesInput = 0;
            if (!GetUserObjectInformation(attached, ObjectReceivesInput, &receivesInput, sizeof(int), out _))
                return helperReady ? DesktopAvailability.Interactive : DesktopAvailability.Unknown;
            if (receivesInput != 0) return DesktopAvailability.Interactive;
            return helperReady ? DesktopAvailability.Interactive : DesktopAvailability.Protected;
        }
        finally
        {
            CloseDesktop(input);
        }
    }

    // Async probe: when the fast path reports Protected, ask the helper once
    // so the first UAC frame does not publish a permanent local-only pause.
    internal static async Task<DesktopAvailability> ReadAsync(CancellationToken token = default)
    {
        var local = Read();
        if (local != DesktopAvailability.Protected) return local;
        try
        {
            var probe = await SecureDesktopBridge.ProbeAsync(token).ConfigureAwait(false);
            if (probe.Available) return DesktopAvailability.Interactive;
        }
        catch { /* helper unavailable */ }
        return DesktopAvailability.Protected;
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

// A read-only hint for the viewer. Only the desktop probe and the input gate
// decide whether capture and input are allowed, never the session flags.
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
