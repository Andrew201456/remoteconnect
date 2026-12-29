using System.Runtime.InteropServices;

// Medium-integrity SendInput is dropped by UIPI when the target is High
// (Task Manager auto-elevate, installers, consent UI that has returned to
// the Default desktop). The SYSTEM helper is not subject to that filter.
internal static class PrivilegeInput
{
    const int TokenIntegrityLevel = 25;
    const uint TokenQuery = 0x0008;
    const uint ProcessQueryLimitedInformation = 0x1000;
    const int HighIntegrity = 0x3000;

    static long foregroundCheckedAt;
    static bool foregroundNeeds;

    internal static bool PointNeedsHelper(Point screen)
    {
        if (!OperatingSystem.IsWindows()) return false;
        return WindowNeedsHelper(WindowFromPoint(screen));
    }

    internal static bool ForegroundNeedsHelper()
    {
        if (!OperatingSystem.IsWindows()) return false;
        long now = Environment.TickCount64;
        if (now - foregroundCheckedAt < 80) return foregroundNeeds;
        foregroundCheckedAt = now;
        foregroundNeeds = WindowNeedsHelper(GetForegroundWindow());
        return foregroundNeeds;
    }

    static bool WindowNeedsHelper(nint hwnd)
    {
        if (hwnd == 0) return false;
        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return false;
        int target = IntegrityRid(pid);
        if (target < HighIntegrity) return false;
        return target > IntegrityRid((uint)Environment.ProcessId);
    }

    static int IntegrityRid(uint pid)
    {
        nint process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == 0) return 0;
        try
        {
            if (!OpenProcessToken(process, TokenQuery, out nint token)) return 0;
            try
            {
                GetTokenInformation(token, TokenIntegrityLevel, nint.Zero, 0, out int size);
                if (size < IntPtr.Size) return 0;
                nint buffer = Marshal.AllocHGlobal(size);
                try
                {
                    if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, size, out _)) return 0;
                    nint sid = Marshal.ReadIntPtr(buffer);
                    if (sid == 0) return 0;
                    nint countPtr = GetSidSubAuthorityCount(sid);
                    if (countPtr == 0) return 0;
                    byte count = Marshal.ReadByte(countPtr);
                    if (count == 0) return 0;
                    return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern nint OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool OpenProcessToken(nint process, uint access, out nint token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetTokenInformation(nint token, int infoClass, nint buffer, int length, out int needed);

    [DllImport("advapi32.dll")]
    static extern nint GetSidSubAuthority(nint sid, uint index);

    [DllImport("advapi32.dll")]
    static extern nint GetSidSubAuthorityCount(nint sid);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseHandle(nint handle);
}
