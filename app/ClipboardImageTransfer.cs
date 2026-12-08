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
    internal const int Header = 22;
    // The existing relay accepts up to 4096 encrypted bytes from the viewer.
    internal const int RelayChunk = 4096 - 36 - Header;
    internal const int DirectChunk = 48 * 1024;
    internal const int Window = 16;
    internal int End => Offset + Data.Length - Header;

    internal static byte[] Pack(byte[] png, int id, int offset, int count, int desktopEpoch, int monitorEpoch, bool receipt)
    {
        var frame = new byte[Header + count];
        frame[0] = Marker;
        frame[1] = receipt ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(2), id);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(6), png.Length);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(10), offset);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(14), desktopEpoch);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(18), monitorEpoch);
        png.AsSpan(offset, count).CopyTo(frame.AsSpan(Header));
        return frame;
    }

    internal static ClipboardImagePart Read(byte[] data, bool direct)
    {
        int limit = direct ? DirectChunk : RelayChunk;
        if (data.Length <= Header || data.Length > Header + limit || data[0] != Marker || data[1] > 1)
            throw new InvalidDataException("Invalid clipboard image packet.");
        var part = new ClipboardImagePart(
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(2)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(6)),
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(10)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(14)),
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(18)), data[1] == 1, data);
        if (part.Id <= 0 || part.Length is < 33 or > ClipboardImageCodec.MaxBytes ||
            part.Offset < 0 || part.Offset > part.Length - (data.Length - Header) ||
            part.DesktopEpoch <= 0 || part.MonitorEpoch < 0 || (part.End == part.Length && !part.WantsReceipt))
            throw new InvalidDataException("Invalid clipboard image range.");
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
                throw new InvalidDataException("Repeated clipboard image transfer.");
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
            throw new InvalidDataException("Out-of-order clipboard image.");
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
    sealed record ImageReceiptWait(int TransferId, int ExpectedBytes, TaskCompletionSource<bool> Completion);
    ImageReceiptWait? pendingImageReceipt;
    int clipboardImageId, sendingClipboardImage;

    internal void AcknowledgeClipboardImage(ClipboardImageReceipt receipt)
    {
        var waiting = Volatile.Read(ref pendingImageReceipt);
        if (waiting?.TransferId == receipt.TransferId &&
            (receipt.ReceivedBytes == waiting.ExpectedBytes || receipt.ReceivedBytes == -1))
            waiting.Completion.TrySetResult(receipt.ReceivedBytes != -1);
    }

    internal async Task<bool> SendClipboardImageAsync(byte[] png, int desktopEpoch, int monitorEpoch, CancellationToken cancellation)
    {
        if (Host || !Authenticated || !ClipboardImages || png.Length is < 33 or > ClipboardImageCodec.MaxBytes ||
            Interlocked.CompareExchange(ref sendingClipboardImage, 1, 0) != 0)
            return false;
        try {
            int id = checked(++clipboardImageId);
            int chunk = IsDirect ? ClipboardImagePart.DirectChunk : ClipboardImagePart.RelayChunk;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token, cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            int offset = 0;
            while (offset < png.Length) {
                int end = Math.Min(png.Length, offset + chunk * ClipboardImagePart.Window);
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref pendingImageReceipt, new ImageReceiptWait(id, end, completion));
                while (offset < end) {
                    deadline.Token.ThrowIfCancellationRequested();
                    int count = Math.Min(chunk, end - offset);
                    await SendPayloadAsync(ClipboardImagePart.Pack(png, id, offset, count, desktopEpoch, monitorEpoch,
                        offset + count == end)).ConfigureAwait(false);
                    offset += count;
                }
                if (!await completion.Task.WaitAsync(deadline.Token).ConfigureAwait(false))
                    return false;
            }
            return true;
        } finally {
            Volatile.Write(ref pendingImageReceipt, null);
            Volatile.Write(ref sendingClipboardImage, 0);
        }
    }
}
