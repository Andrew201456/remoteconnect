using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        try { Application.Run(new RemoteForm()); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "RemoteConnect"); }
    }
}

internal sealed class ViewerBox : PictureBox
{
    public ViewerBox() { SetStyle(ControlStyles.Selectable, true); TabStop = true; }
    protected override bool IsInputKey(Keys keyData) => true;
}

internal sealed class RemoteForm : Form
{
    readonly Identity identity = new();
    readonly DeviceDirectory directory;
    string? pinnedKey;
    bool busy;
    bool allowWithoutPrompt;
    readonly Button register = new() { Text = "Register device", AutoSize = true };
    readonly Button pair = new() { Text = "Save allowed ID", AutoSize = true, Enabled = false };
    readonly Button revoke = new() { Text = "Revoke access", AutoSize = true, Enabled = false };
    readonly Button fingerprint = new() { Text = "Copy verification fingerprint", AutoSize = true };
    readonly CheckBox automatic = new() { Text = "Allow verified peer without confirmation while app stays open", AutoSize = true };
    readonly TextBox ownId = new() { Dock = DockStyle.Fill, ReadOnly = true };
    
    readonly TextBox password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    readonly TextBox allowed = new() { Dock = DockStyle.Fill, PlaceholderText = "123 456 789" };
    readonly Button host = new() { Text = "Share my screen", AutoSize = true };
    readonly Button join = new() { Text = "Connect", AutoSize = true };
    readonly Button copy = new() { Text = "Copy my ID", AutoSize = true, Enabled = false };
    readonly Button stop = new() { Text = "Disconnect", AutoSize = true, Enabled = false };
    readonly Button approve = new() { Text = "Allow screen & control", AutoSize = true, Visible = false };
    readonly Button reject = new() { Text = "Reject", AutoSize = true, Visible = false };
    readonly Label status = new() { Text = "Ready • No active connection", AutoSize = true, MaximumSize = new Size(1000, 0) };
    readonly ViewerBox screen = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(8, 15, 26) };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 200 };
    readonly HashSet<int> heldKeys = new(), heldButtons = new();
    Session? session;
    bool accepted, capturing, moving;
    int mouseTick;
    Rectangle bounds;
    string allowedId = "";
    const string RegistryPath = @"HKEY_CURRENT_USER\Software\RemoteConnect";

    public RemoteForm()
    {
        directory = new DeviceDirectory(identity);
        Text = "RemoteConnect v2";
        Size = new Size(920, 740);
        MinimumSize = new Size(680, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(12, 22, 38);
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Segoe UI", 10);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 11 };
        for (int i = 0; i < 10; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = "RemoteConnect", Font = new Font("Segoe UI", 20, FontStyle.Bold), AutoSize = true }, 0, 0);
        layout.Controls.Add(new Label { Text = "Your unique device ID", AutoSize = true }, 0, 1);
        ownId.Text = "Not registered";
        layout.Controls.Add(ownId, 0, 2);
        layout.Controls.Add(new Label { Text = "Settings • only this remote ID may connect", AutoSize = true }, 0, 3);
        layout.Controls.Add(allowed, 0, 4);
        layout.Controls.Add(new Label { Text = "Connection password • same on both PCs • at least 12 characters", AutoSize = true }, 0, 5);
        layout.Controls.Add(password, 0, 6);
        layout.Controls.Add(automatic, 0, 7);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        foreach (var b in new[] { register, copy, fingerprint, pair, revoke, host, join, stop, approve, reject })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = b == stop || b == reject ? Color.FromArgb(150, 45, 50) : Color.FromArgb(31, 70, 125);
            b.ForeColor = Color.White; b.Padding = new Padding(4); buttons.Controls.Add(b);
        }
        layout.Controls.Add(buttons, 0, 8);
        layout.Controls.Add(status, 0, 9);
        layout.Controls.Add(screen, 0, 10);
        Controls.Add(layout);
        try {
            var saved = Registry.GetValue(RegistryPath, "PinnedPeerV2", "") as string ?? "";
            var parts = saved.Split('|');
            if (parts.Length == 2 && DeviceDirectory.ValidId(parts[0])) { allowedId = parts[0]; pinnedKey = parts[1]; allowed.Text = DeviceDirectory.Format(allowedId); }
        } catch {}
        host.Enabled = join.Enabled = false;
        Shown += async (_, _) => await RegisterAsync(false);
        register.Click += async (_, _) => await RegisterAsync(true);
        pair.Click += async (_, _) => await PairAsync();
        revoke.Click += (_, _) => Revoke();
        fingerprint.Click += (_, _) => { try { Clipboard.SetText(identity.Id); status.Text = "Verification fingerprint copied. Share it directly with your trusted peer."; } catch {} };
        host.Click += async (_, _) => await StartAsync(true);
        join.Click += async (_, _) => await StartAsync(false);
        stop.Click += (_, _) => End("Disconnected");
        reject.Click += (_, _) => End("Request rejected");
        copy.Click += (_, _) => { try { Clipboard.SetText(ownId.Text); } catch {} };
        approve.Click += async (_, _) => await ApproveAsync();
        timer.Tick += async (_, _) => await CaptureAsync();
        screen.MouseMove += async (_, e) => {
            if (moving || unchecked(Environment.TickCount - mouseTick) < 40) return;
            moving = true; mouseTick = Environment.TickCount;
            try { await Pointer(e, "move"); } finally { moving = false; }
        };
        screen.MouseDown += async (_, e) => { screen.Focus(); await Pointer(e, "down"); };
        screen.MouseUp += async (_, e) => await Pointer(e, "up");
        screen.MouseWheel += async (_, e) => await Pointer(e, "wheel");
        screen.KeyDown += async (_, e) => { if (CanControl) { e.Handled = true; await SafeSend(new Packet("keyDown", Key: e.KeyValue)); } };
        screen.KeyUp += async (_, e) => { if (CanControl) { e.Handled = true; await SafeSend(new Packet("keyUp", Key: e.KeyValue)); } };
        screen.LostFocus += async (_, _) => { if (CanControl) await SafeSend(new Packet("release")); };
        FormClosing += (_, _) => { End("Closed"); identity.Dispose(); };
    }

    bool CanControl => session is { Host: false, Authenticated: true } && accepted;

    static string? Prompt(string title, string label, bool secret = false)
    {
        using var form = new Form { Text = title, Width = 580, Height = 190, StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 3 };
        layout.Controls.Add(new Label { Text = label, AutoSize = true, MaximumSize = new Size(530, 0) });
        var field = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = secret };
        layout.Controls.Add(field);
        var ok = new Button { Text = "Confirm", DialogResult = DialogResult.OK, AutoSize = true };
        layout.Controls.Add(ok); form.Controls.Add(layout); form.AcceptButton = ok;
        return form.ShowDialog() == DialogResult.OK ? field.Text.Trim() : null;
    }
    void UpdateButtons()
    {
        bool idle = !busy && session == null;
        bool registered = directory.Id != null;
        register.Enabled = idle && !registered;
        copy.Enabled = registered;
        pair.Enabled = idle && registered;
        revoke.Enabled = idle && pinnedKey != null;
        host.Enabled = join.Enabled = idle && registered && pinnedKey != null;
        allowed.Enabled = password.Enabled = automatic.Enabled = idle;
    }
    async Task RegisterAsync(bool interactive)
    {
        if (busy || session != null || directory.Id != null) return;
        busy = true; UpdateButtons();
        try {
            status.Text = "Checking device registration…";
            bool ok = await directory.RegisterAsync();
            if (!ok && interactive) {
                var secret = Prompt("Private enrollment", "Enter the private enrollment key configured in Cloudflare.", true);
                if (secret != null) ok = await directory.RegisterAsync(secret);
            }
            if (!ok) { status.Text = "New device • click Register device to enroll privately."; return; }
            ownId.Text = DeviceDirectory.Format(directory.Id!);
            status.Text = pinnedKey == null ? "Registered • set your allowed peer ID" : "Registered • access restricted to saved peer";
        } catch (Exception ex) { status.Text = ex.Message; }
        finally { busy = false; UpdateButtons(); }
    }
    async Task PairAsync()
    {
        if (busy || session != null || directory.Id == null) return;
        string id = allowed.Text.Replace(" ", "").Replace("-", "").Trim();
        if (!DeviceDirectory.ValidId(id) || id == directory.Id) { status.Text = "Enter a different valid 9-digit device ID."; return; }
        busy = true; UpdateButtons();
        try {
            var key = await directory.LookupAsync(id);
            if (id == allowedId && key == pinnedKey) { status.Text = "This peer is already pinned."; return; }
            var expected = Identity.Fingerprint(Convert.FromBase64String(key));
            var supplied = Prompt("Verify trusted device",
                "On the other PC click Copy verification fingerprint. Paste the 64-character fingerprint received directly from that PC. Do not copy it from an untrusted message.");
            if (supplied == null) return;
            supplied = supplied.Replace(" ", "").Replace("-", "").ToUpperInvariant();
            if (supplied != expected) { status.Text = "Fingerprint does not match. Pairing rejected."; return; }
            if (MessageBox.Show("Only device " + DeviceDirectory.Format(id) + " will be allowed. Replace any previous peer?", "Restrict access", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Registry.SetValue(RegistryPath, "PinnedPeerV2", id + "|" + key);
            allowedId = id; pinnedKey = key; allowed.Text = DeviceDirectory.Format(id);
            status.Text = "Saved • only " + DeviceDirectory.Format(id) + " is allowed.";
        } catch (Exception ex) { status.Text = ex.Message; }
        finally { busy = false; UpdateButtons(); }
    }
    void Revoke()
    {
        if (session != null || busy) return;
        if (MessageBox.Show("Remove the saved peer? No device will be allowed until a new peer is verified.", "Revoke access", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try {
            Registry.SetValue(RegistryPath, "PinnedPeerV2", "");
            pinnedKey = null; allowedId = ""; allowed.Clear(); automatic.Checked = false;
            status.Text = "Access revoked. No peer is allowed."; UpdateButtons();
        } catch (Exception ex) { status.Text = ex.Message; }
    }
    async Task StartAsync(bool asHost)
    {
        if (session != null || busy) return;
        Session? current = null;
        try
        {
            if (directory.Id == null || pinnedKey == null || !DeviceDirectory.ValidId(allowedId))
                throw new Exception("Register and verify the allowed device first.");
            if (allowed.Text.Replace(" ", "").Replace("-", "").Trim() != allowedId)
                throw new Exception("Save and verify the changed allowed ID first.");
            if (password.Text.Length < 12 || password.Text.Length > 256)
                throw new Exception("Use a strong password of at least 12 characters.");
            allowWithoutPrompt = false;
            if (asHost && automatic.Checked) {
                if (MessageBox.Show("Allow only the saved device to view and control this PC without another prompt, while this app remains open? Screen sharing is always indicated and Disconnect stops access.", "Explicit remote access", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                allowWithoutPrompt = true;
            }
            bounds = Screen.PrimaryScreen?.Bounds ?? throw new Exception("No display.");
            var hostId = asHost ? directory.Id : allowedId;
            var viewerId = asHost ? allowedId : directory.Id;
            current = new Session(hostId + "/" + viewerId, asHost);
            session = current;
            accepted = false; UpdateButtons(); stop.Enabled = true;
            status.Text = "Connecting…";
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(current.Token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                await directory.ConnectAsync(current, hostId, viewerId, deadline.Token);
            }
            if (session != current) return;
            status.Text = asHost ? "Ready for " + DeviceDirectory.Format(allowedId) + " • Disconnect to stop listening" : "Waiting for device verification…";
            _ = Expire(current, asHost ? TimeSpan.FromHours(8) : TimeSpan.FromMinutes(1), true);
            await ReadLoop(current);
            if (session == current) End("Connection ended");
        }
        catch (Exception ex) { if (session == current) End(ex is CryptographicException ? "Rejected: wrong password or invalid device proof." : ex.Message); }
    }

    async Task Expire(Session s, TimeSpan delay, bool onlyUnapproved)
    {
        try {
            await Task.Delay(delay, s.Token);
            if (session == s && (!onlyUnapproved || !accepted)) End("Connection request expired.");
        } catch (OperationCanceledException) {}
    }

    async Task ReadLoop(Session s)
    {
        bool helloSent = false;
        while (!s.Token.IsCancellationRequested)
        {
            var msg = await s.ReceiveAsync();
            if (session != s || msg == null) return;
            if (msg.Value.Type == WebSocketMessageType.Text)
            {
                if (helloSent || Encoding.UTF8.GetString(msg.Value.Data) != "paired") throw new InvalidDataException("Unexpected server message.");
                helloSent = true;
                _ = Expire(s, TimeSpan.FromMinutes(1), true);
                await s.SendHandshakeAsync(new Packet("hello", PublicKey: identity.PublicKey, Challenge: s.Challenge, EphemeralKey: s.EphemeralKey));
                continue;
            }
            if (!s.KeysReady)
            {
                if (!helloSent || msg.Value.Data.Length > 4096) throw new CryptographicException();
                var handshake = System.Text.Json.JsonSerializer.Deserialize<Packet>(msg.Value.Data) ?? throw new CryptographicException();
                if (handshake.Type == "hello" && s.PeerKey == null && handshake.PublicKey == pinnedKey &&
                    handshake.Challenge != null && handshake.EphemeralKey != null)
                {
                    if (Convert.FromBase64String(handshake.Challenge).Length != 32 || handshake.EphemeralKey.Length > 256) throw new CryptographicException();
                    s.PeerKey = handshake.PublicKey; s.PeerChallenge = handshake.Challenge; s.PeerEphemeral = handshake.EphemeralKey;
                    s.PeerId = allowedId;
                    await s.SendHandshakeAsync(new Packet("proof", Signature: identity.Sign(s.Transcript(s.Host, identity.PublicKey))));
                }
                else if (handshake.Type == "proof" && s.PeerKey != null && handshake.Signature != null &&
                    Identity.Verify(Convert.FromBase64String(s.PeerKey), s.Transcript(!s.Host, identity.PublicKey), handshake.Signature))
                {
                    s.EstablishKeys(password.Text, identity.PublicKey);
                    await s.SendAsync(new Packet("auth"));
                }
                else throw new CryptographicException("Invalid peer identity.");
                continue;
            }
            var p = s.Open(msg.Value.Data);
            if (!s.Authenticated)
            {
                if (p.Type != "auth") throw new CryptographicException("Password confirmation failed.");
                s.Authenticated = true;
                status.Text = (s.Host ? "Verified connection request from " : "Verified host; awaiting local approval: ") + DeviceDirectory.Format(allowedId);
                if (s.Host) {
                    if (allowWithoutPrompt) await ApproveAsync();
                    else { approve.Visible = reject.Visible = true; Activate(); }
                }
                continue;
            }
            if (s.Host)
            {
                if (!accepted) throw new InvalidDataException("No local approval.");
                ApplyInput(p);
            }
            else
            {
                if (p.Type == "approved" && !accepted) { accepted = true; status.Text = "Connected • click the remote screen to control"; screen.Focus(); }
                else if (p.Type == "frame" && accepted && p.Image != null)
                {
                    var bytes = Convert.FromBase64String(p.Image);
                    if (bytes.Length > 365000) throw new InvalidDataException();
                    using var stream = new MemoryStream(bytes);
                    using var source = Image.FromStream(stream, false, true);
                    if (source.Width > 1280 || source.Height > 900) throw new InvalidDataException();
                    var old = screen.Image; screen.Image = new Bitmap(source); old?.Dispose();
                }
                else throw new InvalidDataException("Unexpected host packet.");
            }
        }
    }

    async Task ApproveAsync()
    {
        if (session is not { Host: true, Authenticated: true } s || accepted) return;
        accepted = true; approve.Visible = reject.Visible = false;
        Text = "RemoteConnect — SCREEN SHARING & CONTROL ACTIVE";
        status.Text = "Screen and control active • Disconnect to stop";
        TopMost = true;
        await SafeSend(new Packet("approved"));
        if (session == s) timer.Start();
    }

    async Task SafeSend(Packet p)
    {
        var s = session;
        if (s == null) return;
        try { await s.SendAsync(p); }
        catch { if (session == s) End("Connection lost"); }
    }

    async Task CaptureAsync()
    {
        if (capturing || !accepted || session is not { Host: true } s) return;
        capturing = true;
        try {
            var b = bounds;
            var data = await Task.Run(() => CaptureFrame(b));
            if (session == s && accepted && data != null) await SafeSend(new Packet("frame", Image: data));
        } catch { if (session == s) End("Screen capture failed"); }
        finally { capturing = false; }
    }

    static string? CaptureFrame(Rectangle b)
    {
        using var original = new Bitmap(b.Width, b.Height);
        using (var g = Graphics.FromImage(original)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
        double scale = Math.Min(1, Math.Min(1280.0 / b.Width, 900.0 / b.Height));
        using var reduced = new Bitmap(Math.Max(1, (int)(b.Width * scale)), Math.Max(1, (int)(b.Height * scale)));
        using (var g = Graphics.FromImage(reduced)) { g.InterpolationMode = InterpolationMode.Bilinear; g.DrawImage(original, 0, 0, reduced.Width, reduced.Height); }
        var encoder = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);
        foreach (long q in new long[] { 55, 35, 18 })
        {
            using var stream = new MemoryStream();
            using var ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
            reduced.Save(stream, encoder, ep);
            if (stream.Length <= 350000) return Convert.ToBase64String(stream.ToArray());
        }
        return null;
    }

    async Task Pointer(MouseEventArgs e, string type)
    {
        if (!CanControl || screen.Image == null) return;
        var im = screen.Image;
        double scale = Math.Min(screen.ClientSize.Width / (double)im.Width, screen.ClientSize.Height / (double)im.Height);
        if (scale <= 0) return;
        double w = im.Width * scale, h = im.Height * scale;
        int x = (int)Math.Clamp((e.X - (screen.ClientSize.Width - w) / 2) / w * 10000, 0, 10000);
        int y = (int)Math.Clamp((e.Y - (screen.ClientSize.Height - h) / 2) / h * 10000, 0, 10000);
        int button = e.Button == MouseButtons.Left ? 1 : e.Button == MouseButtons.Right ? 2 : e.Button == MouseButtons.Middle ? 3 : 0;
        if ((type == "down" || type == "up") && button == 0) return;
        await SafeSend(new Packet(type, X: x, Y: y, Button: button, Delta: e.Delta));
    }

    void ApplyInput(Packet p)
    {
        if (p.Type == "release") { ReleaseInput(); return; }
        if (p.Type is "keyDown" or "keyUp")
        {
            if (p.Key is < 1 or > 254) return;
            bool down = p.Type == "keyDown";
            if (down) heldKeys.Add(p.Key); else heldKeys.Remove(p.Key);
            Key(p.Key, !down); return;
        }
        if (p.Type is not ("move" or "down" or "up" or "wheel")) throw new InvalidDataException();
        if (p.X is < 0 or > 10000 || p.Y is < 0 or > 10000) return;
        SetCursorPos(bounds.Left + (int)(p.X / 10000.0 * (bounds.Width - 1)), bounds.Top + (int)(p.Y / 10000.0 * (bounds.Height - 1)));
        if (p.Type == "wheel") mouse_event(0x0800, 0, 0, Math.Clamp(p.Delta, -1200, 1200), UIntPtr.Zero);
        if ((p.Type is "down" or "up") && p.Button is >= 1 and <= 3)
        {
            bool down = p.Type == "down";
            if (down) heldButtons.Add(p.Button); else heldButtons.Remove(p.Button);
            MouseButton(p.Button, !down);
        }
    }

    static void MouseButton(int button, bool up)
    {
        uint flag = button switch { 1 => up ? 4u : 2u, 2 => up ? 16u : 8u, 3 => up ? 64u : 32u, _ => 0u };
        if (flag != 0) mouse_event(flag, 0, 0, 0, UIntPtr.Zero);
    }
    static void Key(int key, bool up)
    {
        uint flags = up ? 2u : 0u;
        if (key is 33 or 34 or 35 or 36 or 37 or 38 or 39 or 40 or 45 or 46 or 91 or 92 or 163 or 165) flags |= 1;
        keybd_event((byte)key, 0, flags, UIntPtr.Zero);
    }
    void ReleaseInput()
    {
        foreach (int k in heldKeys) Key(k, true);
        foreach (int b in heldButtons) MouseButton(b, true);
        heldKeys.Clear(); heldButtons.Clear();
    }
    void End(string message)
    {
        var s = session; session = null; accepted = false;
        timer.Stop(); ReleaseInput(); s?.Dispose();
        Text = "RemoteConnect v2"; TopMost = false;
        allowWithoutPrompt = false; automatic.Checked = false;
        stop.Enabled = false; approve.Visible = reject.Visible = false;
        password.Clear(); UpdateButtons();
        var im = screen.Image; screen.Image = null; im?.Dispose();
        status.Text = message;
    }

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
