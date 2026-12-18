internal sealed partial class RemoteForm
{
    // Secure-desktop input path used when OpenInputDesktop fails (UAC / Winlogon)
    // but the SYSTEM helper can attach to that desktop.
    async Task<bool> DispatchSecureDesktopInputAsync(Session active, Packet packet, Rectangle display, Func<bool> current)
    {
        if (active.Token.IsCancellationRequested || !current()) return false;
        if (packet.Type == "release") return true;

        try
        {
            var probe = await SecureDesktopBridge.ProbeAsync(active.Token).ConfigureAwait(false);
            if (!probe.Available || !current()) return false;

            if (packet.Type is "keyDown" or "keyUp")
            {
                if (packet.Key is < 1 or > 254) return false;
                bool up = packet.Type == "keyUp";
                return await SecureDesktopBridge.KeyAsync(packet.Key, up, active.Token).ConfigureAwait(false);
            }

            if (packet.Type is not ("move" or "down" or "up" or "wheel")) return false;
            if (packet.X is < 0 or > 10000 || packet.Y is < 0 or > 10000) return false;

            var point = VirtualDesktop.ToDesktopPoint(new Point(packet.X, packet.Y), display);

            if (packet.Type == "move")
                return await SecureDesktopBridge.MoveAsync(point.X, point.Y, active.Token).ConfigureAwait(false);

            if (packet.Type == "wheel")
            {
                int delta = Math.Clamp(packet.Delta, -1200, 1200);
                return await SecureDesktopBridge.ButtonAsync(0x0800, delta, point.X, point.Y, active.Token).ConfigureAwait(false);
            }

            if (packet.Button is < 1 or > 5) return false;
            bool down = packet.Type == "down";
            var (flag, data) = MouseButtonEvent(packet.Button, !down);
            if (flag == 0) return false;
            return await SecureDesktopBridge.ButtonAsync(flag, data, point.X, point.Y, active.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (active.Token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            StreamTrace.Write("secure desktop input failed: " + ex.GetType().Name);
            return false;
        }
    }
}
