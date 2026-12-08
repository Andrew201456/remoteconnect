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

    internal static unsafe DesktopAvailability Read()
    {
        if (!OperatingSystem.IsWindows()) return DesktopAvailability.Unknown;

        nint input = OpenInputDesktop(0, false, DesktopReadObjects);
        if (input == 0)
        {
            // Access denied can mean Windows has switched to the lock or consent desktop.
            return Marshal.GetLastPInvokeError() == ErrorAccessDenied
                ? DesktopAvailability.Protected
                : DesktopAvailability.Unknown;
        }

        try
        {
            var inputName = CheckDesktopName(input);
            if (inputName != DesktopAvailability.Interactive) return inputName;

            // GetThreadDesktop returns a borrowed handle.
            nint attached = GetThreadDesktop(GetCurrentThreadId());
            if (attached == 0) return DesktopAvailability.Unknown;
            var attachedName = CheckDesktopName(attached);
            if (attachedName != DesktopAvailability.Interactive) return attachedName;

            // OpenInputDesktop can return the desktop that will become active on reconnect.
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
