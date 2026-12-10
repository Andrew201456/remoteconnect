using System.Text;
using System.Text.Json;

internal static class ClipboardFileBundle
{
    internal const int MaxFiles = 16;
    internal const int MaxBytes = ClipboardImageCodec.MaxBytes;
    static readonly UTF8Encoding Utf8 = new(false, true);

    internal static byte[] Pack(string[] paths, CancellationToken token)
    {
        if (paths.Length is < 1 or > MaxFiles)
            throw new InvalidDataException("Invalid clipboard file count.");

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Utf8, leaveOpen: true);
        writer.Write((byte)paths.Length);
        foreach (string path in paths) {
            token.ThrowIfCancellationRequested();
            if (!Path.IsPathFullyQualified(path) || Path.GetPathRoot(path) is not { Length: 3 } ||
                (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidDataException("The clipboard must contain regular local files.");
            string name = Path.GetFileName(path);
            ValidateName(name);
            // Read the captured length even if a log writer keeps appending or rotates the file.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            writer.Write(name);
            long length = file.Length;
            if (length > MaxBytes - buffer.Length - sizeof(int))
                throw new InvalidDataException("Clipboard files exceed the byte limit.");
            writer.Write((int)length);
            int offset = checked((int)buffer.Position);
            buffer.SetLength(offset + length);
            file.ReadExactly(buffer.GetBuffer().AsSpan(offset, (int)length));
            buffer.Position += length;
        }
        return buffer.ToArray();
    }

    internal static StagedClipboardFiles Stage(byte[] bytes, CancellationToken token)
    {
        if (bytes.Length is < 1 or > MaxBytes)
            throw new InvalidDataException("Invalid clipboard file size.");
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream, Utf8);
        int count = reader.ReadByte();
        if (count is < 1 or > MaxFiles)
            throw new InvalidDataException("Invalid clipboard file count.");

        var files = new List<(string Name, int Offset, int Size)>(count);
        for (int i = 0; i < count; i++) {
            string name = reader.ReadString();
            ValidateName(name);
            int size = reader.ReadInt32();
            if (size < 0 || size > stream.Length - stream.Position)
                throw new InvalidDataException("Invalid clipboard file length.");
            files.Add((name, (int)stream.Position, size));
            stream.Position += size;
        }
        if (stream.Position != stream.Length)
            throw new InvalidDataException("Trailing data in clipboard file transfer.");

        token.ThrowIfCancellationRequested();
        var staged = new StagedClipboardFiles();
        try {
            foreach (var file in files) {
                token.ThrowIfCancellationRequested();
                staged.Write(file.Name, bytes.AsSpan(file.Offset, file.Size));
            }
            return staged;
        } catch {
            staged.Dispose();
            throw;
        }
    }

    static void ValidateName(string name)
    {
        if (name.Length is < 1 or > 180 || name[^1] is ' ' or '.' ||
            name.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Invalid clipboard file name.");
        string stem = name.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[^1])))
            throw new InvalidDataException("Reserved clipboard file name.");
    }
}

internal sealed class StagedClipboardFiles : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("FlameSupport-files-").FullName;
    readonly List<string> paths = new();
    bool published;

    internal IReadOnlyList<string> Paths => paths;
    internal void KeepForClipboard() => published = true;

    internal void Write(string name, ReadOnlySpan<byte> bytes)
    {
        // Separate directories also handle a selection with duplicate file names.
        string folder = Path.Combine(root, paths.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        paths.Add(path);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
    }

    public void Dispose()
    {
        // Explorer reads file drops by path, including after the session closes.
        if (published) return;
        try {
            foreach (string path in paths) {
                File.Delete(path);
                Directory.Delete(Path.GetDirectoryName(path)!);
            }
            Directory.Delete(root);
        } catch (IOException) {
        } catch (UnauthorizedAccessException) {
        }
    }
}

internal sealed class ClipboardFileInbox(Session session, Func<IReadOnlyList<string>, uint, Task<bool>> apply,
    CancellationToken token) : IDisposable
{
    readonly ClipboardImageReceiver receiver = new();
    Task? applying;
    uint sequence;

    internal async Task AcceptAsync(byte[] payload)
    {
        if (!session.Authenticated || !session.ClipboardFiles)
            throw new InvalidDataException("Clipboard files were not negotiated.");

        var part = ClipboardImagePart.Read(payload, session.IsDirect, ClipboardImagePart.FileMarker);
        if (part.Offset == 0) {
            sequence = ClipboardBridge.GetClipboardSequenceNumber();
            StreamTrace.Write($"clipboard file wire receive bytes={part.Length} host={session.Host}");
        }
        var files = receiver.Add(part);
        if (files == null) {
            if (part.WantsReceipt) await ReplyAsync(part.Id, part.End).ConfigureAwait(false);
        } else if (applying is { IsCompleted: false }) {
            await ReplyAsync(part.Id, -1).ConfigureAwait(false);
        } else {
            // Disk and OLE work stay off the stream receive loop.
            uint before = sequence;
            applying = Task.Run(() => ApplyAsync(part.Id, files, before), token);
        }
    }

    async Task ApplyAsync(int id, byte[] bytes, uint before)
    {
        bool ready = false;
        try {
            using var staged = ClipboardFileBundle.Stage(bytes, token);
            ready = await apply(staged.Paths, before).ConfigureAwait(false);
            if (ready) staged.KeepForClipboard();
        } catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or OperationCanceledException or System.Runtime.InteropServices.ExternalException) {
            if (!token.IsCancellationRequested)
                StreamTrace.Write($"Clipboard file staging failed: {ex.GetType().Name}");
        }
        if (!token.IsCancellationRequested) {
            StreamTrace.Write($"clipboard file receive completed bytes={bytes.Length} applied={ready}");
            try { await ReplyAsync(id, ready ? bytes.Length : -1).ConfigureAwait(false); }
            catch (Exception) { /* The session reader handles connection loss. */ }
        }
    }

    Task ReplyAsync(int id, int bytes) =>
        session.SendAsync(new Packet("clipboardFilesAck", ClipboardImageResult: new ClipboardImageReceipt(id, bytes)));

    public void Dispose() => receiver.Dispose();
}

internal sealed partial class Session
{
    internal const string ClipboardFilePermissionType="clipboardFilesEnabled";
    const int LocalFilePermission=1,PeerFilePermission=2;
    int clipboardFilePermissions;

    internal Task PublishClipboardFilePermissionAsync()
    {
        if(!Authenticated||!ClipboardFileOptIn||ClipboardFiles||
            (Volatile.Read(ref clipboardFilePermissions)&LocalFilePermission)!=0)return Task.CompletedTask;
        // Mark our consent while holding the send lock so file records cannot
        // overtake the permission announcement on the ordered stream.
        return SendPayloadAsync(JsonSerializer.SerializeToUtf8Bytes(new Packet(ClipboardFilePermissionType)),
            beforeWrite:()=>RecordFilePermission(LocalFilePermission));
    }

    internal bool ReceiveClipboardFilePermission()
    {
        if(!Authenticated||!ClipboardFileOptIn)throw new InvalidDataException("Clipboard file permissions were not negotiated.");
        return RecordFilePermission(PeerFilePermission);
    }

    bool RecordFilePermission(int permission)
    {
        int previous=Interlocked.Or(ref clipboardFilePermissions,permission);
        if((previous|permission)==(LocalFilePermission|PeerFilePermission))ClipboardFiles=true;
        return (previous&permission)==0;
    }
}
