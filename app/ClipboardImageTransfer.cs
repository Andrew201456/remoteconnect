using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class ClipboardImageCodec
{
    internal const int MaxBytes = 12 * 1024 * 1024;
    internal const int MaxPixels = 16 * 1024 * 1024;

    static bool ValidSize(int width, int height) =>
        width is > 0 and <= 8192 && height is > 0 and <= 8192 && (long)width * height <= MaxPixels;

    internal static byte[] Encode(Image image)
    {
        if (!ValidSize(image.Width, image.Height))
            throw new InvalidDataException("Clipboard image dimensions exceed the limit.");
        using var buffer = new MemoryStream();
        image.Save(buffer, ImageFormat.Png);
        if (buffer.Length > MaxBytes)
            throw new InvalidDataException("Clipboard image exceeds the byte limit.");
        return buffer.ToArray();
    }

    internal static Bitmap? Decode(byte[] png)
    {
        ReadOnlySpan<byte> prefix = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        if (png.Length < 33 || png.Length > MaxBytes || !png.AsSpan().StartsWith(prefix))
            return null;
        int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        if (!ValidSize(width, height))
            return null;
        try {
            using var stream = new MemoryStream(png, writable: false);
            using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            return image.RawFormat.Guid == ImageFormat.Png.Guid && image.Width == width && image.Height == height
                ? new Bitmap(image)
                : null;
        } catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException) {
            return null;
        }
    }
}

internal sealed record ClipboardImageReceipt(int TransferId, int ReceivedBytes);

internal readonly record struct ClipboardImagePart(int Id, int Length, int Offset, int DesktopEpoch, int MonitorEpoch,
    bool WantsReceipt, byte[] Data)
{
    internal const byte Marker = 0xFA;
    internal const byte FileMarker = 0xFB;
    internal const int Header = 22;
    // The existing relay accepts up to 4096 encrypted bytes from the viewer.
    internal const int RelayChunk = 4096 - 36 - Header;
    internal const int DirectChunk = 48 * 1024;
    internal const int Window = 16;
    internal int End => Offset + Data.Length - Header;

    internal static byte[] Pack(byte[] payload, int id, int offset, int count, int desktopEpoch, int monitorEpoch,
        bool receipt, byte marker = Marker)
    {
        var frame = new byte[Header + count];
        frame[0] = marker;
        frame[1] = receipt ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(2), id);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(6), payload.Length);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(10), offset);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(14), desktopEpoch);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(18), monitorEpoch);
        payload.AsSpan(offset, count).CopyTo(frame.AsSpan(Header));
        return frame;
    }

    internal static ClipboardImagePart Read(byte[] data, bool direct, byte marker = Marker)
    {
        int limit = direct ? DirectChunk : RelayChunk;
        if (data.Length <= Header || data.Length > Header + limit || data[0] != marker || data[1] > 1)
            throw new InvalidDataException("Invalid clipboard packet.");
        var part = new ClipboardImagePart(
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(2)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(6)),
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(10)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(14)),
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(18)), data[1] == 1, data);
        bool files = marker == FileMarker;
        if (part.Id <= 0 || part.Length < (files ? 1 : 33) || part.Length > ClipboardImageCodec.MaxBytes ||
            part.Offset < 0 || part.Offset > part.Length - (data.Length - Header) ||
            (files ? part.DesktopEpoch != 0 || part.MonitorEpoch != 0 : part.DesktopEpoch <= 0 || part.MonitorEpoch < 0) ||
            (part.End == part.Length && !part.WantsReceipt))
            throw new InvalidDataException("Invalid clipboard range.");
        return part;
    }
}

internal sealed class ClipboardImageReceiver : IDisposable
{
    MemoryStream? pending;
    int id, length, desktopEpoch, monitorEpoch;

    internal byte[]? Add(ClipboardImagePart part)
    {
        if (part.Offset == 0) {
            // A new paste can replace one interrupted between windows.
            if (part.Id <= id)
                throw new InvalidDataException("Repeated clipboard transfer.");
            id = part.Id;
            length = part.Length;
            desktopEpoch = part.DesktopEpoch;
            monitorEpoch = part.MonitorEpoch;
            pending?.Dispose();
            // Grow with received bytes rather than allocating the advertised size up front.
            pending = new MemoryStream();
        }
        if (pending == null || part.Id != id || part.Length != length || part.Offset != pending.Length ||
            part.DesktopEpoch != desktopEpoch || part.MonitorEpoch != monitorEpoch)
            throw new InvalidDataException("Out-of-order clipboard transfer.");
        pending.Write(part.Data.AsSpan(ClipboardImagePart.Header));
        if (part.End != length)
            return null;
        var completed = pending.ToArray();
        Dispose();
        return completed;
    }

    public void Dispose()
    {
        pending?.Dispose();
        pending = null;
    }
}

internal sealed partial class Session
{
    sealed record ClipboardReceiptWait(byte Marker, int TransferId, int ExpectedBytes, TaskCompletionSource<bool> Completion);
    ClipboardReceiptWait? pendingClipboardReceipt;
    int clipboardTransferId, sendingClipboardPayload;

    internal void AcknowledgeClipboardImage(ClipboardImageReceipt receipt) =>
        AcknowledgeClipboardPayload(ClipboardImagePart.Marker, receipt);

    internal void AcknowledgeClipboardFiles(ClipboardImageReceipt receipt) =>
        AcknowledgeClipboardPayload(ClipboardImagePart.FileMarker, receipt);

    void AcknowledgeClipboardPayload(byte marker, ClipboardImageReceipt receipt)
    {
        var waiting = Volatile.Read(ref pendingClipboardReceipt);
        if (waiting?.TransferId == receipt.TransferId && waiting.Marker == marker &&
            (receipt.ReceivedBytes == waiting.ExpectedBytes || receipt.ReceivedBytes == -1))
            waiting.Completion.TrySetResult(receipt.ReceivedBytes != -1);
    }

    internal Task<bool> SendClipboardImageAsync(byte[] png, int desktopEpoch, int monitorEpoch, CancellationToken cancellation) =>
        !Host && ClipboardImages && png.Length >= 33
            ? SendClipboardPayloadAsync(png, ClipboardImagePart.Marker, desktopEpoch, monitorEpoch, cancellation)
            : Task.FromResult(false);

    internal Task<bool> SendClipboardFilesAsync(byte[] files, CancellationToken cancellation) =>
        ClipboardFiles
            ? SendClipboardPayloadAsync(files, ClipboardImagePart.FileMarker, 0, 0, cancellation)
            : Task.FromResult(false);

    async Task<bool> SendClipboardPayloadAsync(byte[] payload, byte marker, int desktopEpoch, int monitorEpoch,
        CancellationToken cancellation)
    {
        if (!Authenticated || payload.Length is < 1 or > ClipboardImageCodec.MaxBytes ||
            Interlocked.CompareExchange(ref sendingClipboardPayload, 1, 0) != 0)
            return false;
        try {
            int id = checked(++clipboardTransferId);
            bool files = marker == ClipboardImagePart.FileMarker;
            // Smaller file records let interactive traffic share the ordered connection.
            int chunk = IsDirect ? (files ? 8 * 1024 : ClipboardImagePart.DirectChunk) : ClipboardImagePart.RelayChunk;
            int window = files ? 8 : ClipboardImagePart.Window;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token, cancellation);
            deadline.CancelAfter(files ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(30));
            if(files)StreamTrace.Write($"clipboard file wire send bytes={payload.Length} direct={IsDirect}");
            int offset = 0;
            while (offset < payload.Length) {
                int end = Math.Min(payload.Length, offset + chunk * window);
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref pendingClipboardReceipt, new ClipboardReceiptWait(marker, id, end, completion));
                while (offset < end) {
                    deadline.Token.ThrowIfCancellationRequested();
                    int count = Math.Min(chunk, end - offset);
                    await SendPayloadAsync(ClipboardImagePart.Pack(payload, id, offset, count, desktopEpoch, monitorEpoch,
                        offset + count == end, marker)).ConfigureAwait(false);
                    offset += count;
                }
                // A slow but advancing file copy is not a failed transfer.
                if (!await completion.Task.WaitAsync(TimeSpan.FromSeconds(30),deadline.Token).ConfigureAwait(false)) {
                    if(files)StreamTrace.Write($"clipboard file rejected offset={offset}");
                    return false;
                }
            }
            if(files)StreamTrace.Write($"clipboard file wire acknowledged bytes={payload.Length}");
            return true;
        } finally {
            Volatile.Write(ref pendingClipboardReceipt, null);
            Volatile.Write(ref sendingClipboardPayload, 0);
        }
    }
}
