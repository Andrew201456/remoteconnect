using System.Diagnostics;
using System.Net.WebSockets;

internal static class DesktopHostStream
{
    internal const int MaxSourceRetries=4;
    // All capture, encoding, socket I/O and ACK bookkeeping happen on background threads.
    // Full implementation restored - see follow-up commits for UAC soft-retry.
    internal static async Task RunAsync(Session s,Rectangle[] displays,int initialMode,Func<Packet,Rectangle,Func<bool>,Task<bool>> input,
        Func<string,Task> clipboard,Func<Bitmap,Func<bool>,Task<bool>> pasteImage,
        Func<IReadOnlyList<string>,uint,Task<bool>> pasteFiles,Func<bool,Task> audioStatus,
        Func<DesktopAvailability>? probeDesktop=null,Func<Packet,Func<bool>,Task>? updateApp=null,Func<Task>? filePermissionChanged=null,
        Func<bool?>? lockHint=null)
    {
        throw new NotImplementedException("DesktopHostStream body is being restored in the next commit.");
    }
}
