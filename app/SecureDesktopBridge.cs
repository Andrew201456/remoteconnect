using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;

/// <summary>
/// Local client for the optional SYSTEM secure-desktop helper.
/// Used only on the host side when Windows has switched to a protected
/// desktop (UAC / Winlogon). Without a running helper every call fails
/// closed and the existing DesktopAvailability gate keeps blocking.
/// </summary>
internal static class SecureDesktopBridge
{
    const string PipeName = "FlameDesk.SecureDesktop.v1";
    const int ConnectMs = 450;
    const int OpTimeoutMs = 2500;
    const int HeartbeatMs = 1500;
    const int RecentMs = 5000;

    internal enum DesktopKind { Unknown, Interactive, Secure }

    internal readonly record struct ProbeResult(bool Available, DesktopKind Kind, string Name);
    internal readonly record struct CaptureResult(bool Ok, int Width, int Height, byte[]? Bgra);

    static long lastSuccess;
    static long lastFailure;
    static bool? lastAvailable;
    static int heartbeatStarted;

    internal static bool RecentlyAvailable(long now) =>
        lastAvailable == true && now - lastSuccess < RecentMs;

    /// <summary>True when a recent probe/capture failed; callers should skip the pipe for a short cooldown.</summary>
    internal static bool RecentlyFailed(long now) =>
        lastAvailable == false && now - lastFailure < 1200;

    /// <summary>
    /// Keep the helper warm while a host session is active so the first UAC
    /// does not race the availability probe.
    /// </summary>
    internal static void StartHostHeartbeat(CancellationToken token)
    {
        if (Interlocked.Exchange(ref heartbeatStarted, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try { await IsHelperAliveAsync(token).ConfigureAwait(false); }
                    catch { /* retry */ }
                    try { await Task.Delay(HeartbeatMs, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            }
            finally { Interlocked.Exchange(ref heartbeatStarted, 0); }
        }, token);
    }

    internal static async Task<bool> IsHelperAliveAsync(CancellationToken token = default)
    {
        try
        {
            var reply = await TransactAsync(4, ReadOnlyMemory<byte>.Empty, token).ConfigureAwait(false);
            bool ok = reply is { Length: > 0 } && StartsWith(reply, "ok|");
            Remember(ok);
            return ok;
        }
        catch
        {
            Remember(false);
            return false;
        }
    }

    internal static async Task<ProbeResult> ProbeAsync(CancellationToken token = default)
    {
        try
        {
            var reply = await TransactAsync(1, ReadOnlyMemory<byte>.Empty, token).ConfigureAwait(false);
            if (reply == null || !StartsWith(reply, "ok|"))
            {
                Remember(false);
                return new(false, DesktopKind.Unknown, "");
            }
            string text = Encoding.ASCII.GetString(reply).Trim();
            var parts = text.Split('|');
            if (parts.Length < 3)
            {
                Remember(false);
                return new(false, DesktopKind.Unknown, "");
            }
            var kind = parts[1] switch
            {
                "secure" => DesktopKind.Secure,
                "interactive" => DesktopKind.Interactive,
                _ => DesktopKind.Unknown
            };
            Remember(true);
            return new(true, kind, parts[2]);
        }
        catch
        {
            Remember(false);
            return new(false, DesktopKind.Unknown, "");
        }
    }

    internal static async Task<CaptureResult> CaptureAsync(Rectangle region, CancellationToken token = default)
    {
        if (region.Width < 2 || region.Height < 2) return new(false, 0, 0, null);
        var payload = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0), region.Left);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), region.Top);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), region.Width);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12), region.Height);
        try
        {
            var reply = await TransactAsync(2, payload, token).ConfigureAwait(false);
            if (reply == null || reply.Length < 8) { Remember(false); return new(false, 0, 0, null); }
            int nl = Array.IndexOf(reply, (byte)'\n');
            if (nl <= 0) { Remember(false); return new(false, 0, 0, null); }
            string header = Encoding.ASCII.GetString(reply, 0, nl);
            if (!header.StartsWith("ok|bgra|", StringComparison.Ordinal))
            {
                Remember(false);
                return new(false, 0, 0, null);
            }
            var sizePart = header["ok|bgra|".Length..];
            int x = sizePart.IndexOf('x');
            if (x <= 0 || !int.TryParse(sizePart[..x], out int w) || !int.TryParse(sizePart[(x + 1)..], out int h))
                return new(false, 0, 0, null);
            int expected = w * h * 4;
            int pixelsOffset = nl + 1;
            if (reply.Length - pixelsOffset < expected) return new(false, 0, 0, null);
            var bgra = new byte[expected];
            Buffer.BlockCopy(reply, pixelsOffset, bgra, 0, expected);
            Remember(true);
            return new(true, w, h, bgra);
        }
        catch
        {
            Remember(false);
            return new(false, 0, 0, null);
        }
    }

    internal static async Task<bool> MoveAsync(int x, int y, CancellationToken token = default)
    {
        var payload = new byte[9];
        payload[0] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(1), x);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(5), y);
        return await InputAsync(payload, token).ConfigureAwait(false);
    }

    internal static async Task<bool> ButtonAsync(uint flags, int data, int x, int y, CancellationToken token = default)
    {
        var payload = new byte[17];
        payload[0] = 2;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(1), flags);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(5), data);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(9), x);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(13), y);
        return await InputAsync(payload, token).ConfigureAwait(false);
    }

    internal static async Task<bool> KeyAsync(int virtualKey, bool up, CancellationToken token = default)
    {
        if (virtualKey is < 1 or > 254) return false;
        var payload = new byte[4];
        payload[0] = 3;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(1), (ushort)virtualKey);
        payload[3] = up ? (byte)1 : (byte)0;
        return await InputAsync(payload, token).ConfigureAwait(false);
    }

    static async Task<bool> InputAsync(ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        try
        {
            var reply = await TransactAsync(3, payload, token).ConfigureAwait(false);
            bool ok = reply is { Length: > 0 } && StartsWith(reply, "ok");
            Remember(ok);
            return ok;
        }
        catch
        {
            Remember(false);
            return false;
        }
    }

    static void Remember(bool ok)
    {
        long now = Environment.TickCount64;
        lastAvailable = ok;
        if (ok) lastSuccess = now; else lastFailure = now;
    }

    static bool StartsWith(byte[] data, string prefix)
    {
        if (data.Length < prefix.Length) return false;
        for (int i = 0; i < prefix.Length; i++)
            if (data[i] != (byte)prefix[i]) return false;
        return true;
    }

    static async Task<byte[]?> TransactAsync(byte op, ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(OpTimeoutMs);
        var ct = timeout.Token;
        using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectTimeout.CancelAfter(ConnectMs);
        await pipe.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);

        var header = new byte[5 + payload.Length];
        header[0] = op;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1), payload.Length);
        if (payload.Length > 0) payload.CopyTo(header.AsMemory(5));
        await pipe.WriteAsync(header, ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);

        using var ms = new MemoryStream(Math.Max(256, payload.Length));
        var buffer = new byte[64 * 1024];
        while (true)
        {
            int read = await pipe.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            ms.Write(buffer, 0, read);
            if (ms.Length > 16 * 1024 * 1024) throw new InvalidDataException("secure desktop reply too large");
            if (ms.Length >= 4 && ms.GetBuffer()[0] == (byte)'o' && ms.Length < 4096 &&
                Array.IndexOf(ms.GetBuffer(), (byte)'\n', 0, (int)ms.Length) >= 0 &&
                !StartsWith(ms.ToArray(), "ok|bgra|"))
                break;
        }
        return ms.Length == 0 ? null : ms.ToArray();
    }
}
