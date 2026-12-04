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
    readonly TextBox server = new() { Dock = DockStyle.Fill, PlaceholderText = "https://remoteconnect.…workers.dev" };
    readonly TextBox ownId = new() { Dock = DockStyle.Fill, ReadOnly = true };
    readonly TextBox code = new() { Dock = DockStyle.Fill, PlaceholderText = "Temporary connection code" };
    readonly TextBox password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    readonly TextBox allowed = new() { Dock = DockStyle.Fill, PlaceholderText = "Optional: paste the other computer's device ID" };
    readonly Button host = new() { Text = "Share my screen", AutoSize = true };
    readonly Button join = new() { Text = "Connect", AutoSize = true };
    readonly Button copy = new() { Text = "Copy connection code", AutoSize = true, Enabled = false };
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
        Text = "RemoteConnect";
        Size = new Size(920, 740);
        MinimumSize = new Size(680, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(12, 22, 38);
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Segoe UI", 10);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 13 };
        for (int i = 0; i < 12; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = "RemoteConnect", Font = new Font("Segoe UI", 20, FontStyle.Bold), AutoSize = true }, 0, 0);
        layout.Controls.Add(new Label { Text = "Server URL • same on both PCs", AutoSize = true }, 0, 1);
        layout.Controls.Add(server, 0, 2);
        layout.Controls.Add(new Label { Text = "Your permanent device ID • select and copy", AutoSize = true }, 0, 3);
        ownId.Text = identity.Id;
        layout.Controls.Add(ownId, 0, 4);
        layout.Controls.Add(new Label { Text = "Allowed remote device ID • leave empty to approve any verified device", AutoSize = true }, 0, 5);
        layout.Controls.Add(allowed, 0, 6);
        layout.Controls.Add(new Label { Text = "Connection password • same on both PCs • at least 8 characters", AutoSize = true }, 0, 7);
        layout.Controls.Add(password, 0, 8);
        layout.Controls.Add(code, 0, 9);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        foreach (var b in new[] { host, join, copy, stop, approve, reject })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = b == stop || b == reject ? Color.FromArgb(150, 45, 50) : Color.FromArgb(31, 70, 125);
            b.ForeColor = Color.White; b.Padding = new Padding(4); buttons.Controls.Add(b);
        }
        layout.Controls.Add(buttons, 0, 10);
        layout.Controls.Add(status, 0, 11);
        layout.Controls.Add(screen, 0, 12);
        Controls.Add(layout);
        try {
            server.Text = Registry.GetValue(RegistryPath, "Server", "") as string ?? "";
            allowed.Text = Registry.GetValue(RegistryPath, "AllowedPeer", "") as string ?? "";
        } catch {}
        host.Click += async (_, _) => await StartAsync(true);
        join.Click += async (_, _) => await StartAsync(false);
        stop.Click += (_, _) => End("Disconnected");
        reject.Click += (_, _) => End("Request rejected");
        copy.Click += (_, _) => { try { Clipboard.SetText(code.Text); } catch {} };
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

    async Task StartAsync(bool asHost)
    {
        if (session != null) return;
        Session? current = null;
        try
        {
            if (!Uri.TryCreate(server.Text.Trim(), UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" || uri.UserInfo.Length != 0 || !uri.IsDefaultPort ||
                uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new Exception("Enter your Worker's HTTPS URL without a path.");
            allowedId = allowed.Text.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant();
            if (allowedId.Length != 0 && (allowedId.Length != 64 || !allowedId.All(Uri.IsHexDigit)))
                throw new Exception("Allowed device ID must be the full 64-character ID.");
            if (password.Text.Length < 8 || password.Text.Length > 256)
                throw new Exception("Use a strong password of at least 8 characters.");
            var token = asHost ? Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) :
                code.Text.Trim().Replace(" ", "").Replace("-", "");
            if (token.Length != 32 || !token.All(Uri.IsHexDigit)) throw new Exception("Invalid temporary connection code.");
            bounds = Screen.PrimaryScreen?.Bounds ?? throw new Exception("No display.");
            var secret = Convert.FromHexString(token);
            current = new Session(secret, password.Text, asHost);
            CryptographicOperations.ZeroMemory(secret);
            session = current;
            accepted = false; code.Text = token.ToUpperInvariant();
            server.Enabled = allowed.Enabled = password.Enabled = code.ReadOnly = false;
            code.ReadOnly = true; host.Enabled = join.Enabled = false; stop.Enabled = true; copy.Enabled = asHost;
            status.Text = "Connecting…";
            try {
                Registry.SetValue(RegistryPath, "Server", uri.GetLeftPart(UriPartial.Authority));
                Registry.SetValue(RegistryPath, "AllowedPeer", allowedId);
            } catch {}
            var target = new UriBuilder(uri) { Scheme = "wss", Port = -1, Path = "/room/" + current.Room + "/" + (asHost ? "host" : "viewer") }.Uri;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(current.Token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                await current.Socket.ConnectAsync(target, deadline.Token);
            }
            if (session != current) return;
            status.Text = asHost ? "Waiting • Send your code and password privately" : "Waiting for device verification…";
            var expiry = ExpireUnapproved(current);
            await ReadLoop(current);
            if (session == current) End("Connection ended");
        }
        catch (Exception ex) { if (session == current) End(ex is CryptographicException ? "Rejected: wrong password or invalid device proof." : ex.Message); }
    }

    async Task ExpireUnapproved(Session s)
    {
        try {
            await Task.Delay(TimeSpan.FromMinutes(5), s.Token);
            if (session == s && !accepted) End("Connection request expired.");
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
                await s.SendAsync(new Packet("hello", PublicKey: identity.PublicKey, Challenge: s.Challenge));
                continue;
            }
            var p = s.Open(msg.Value.Data);
            if (!s.Authenticated)
            {
                if (p.Type == "hello" && helloSent && s.PeerKey == null && p.PublicKey != null && p.Challenge != null)
                {
                    if (p.PublicKey.Length > 256 || Convert.FromBase64String(p.Challenge).Length != 32) throw new CryptographicException();
                    s.PeerKey = p.PublicKey; s.PeerChallenge = p.Challenge;
                    s.PeerId = Identity.Fingerprint(Convert.FromBase64String(p.PublicKey));
                    if (allowedId.Length > 0 && s.PeerId != allowedId) { End("Rejected: device ID is not allowed."); return; }
                    await s.SendAsync(new Packet("proof", Signature: identity.Sign(s.Transcript(s.Host, identity.PublicKey))));
                }
                else if (p.Type == "proof" && s.PeerKey != null && p.Signature != null &&
                    Identity.Verify(Convert.FromBase64String(s.PeerKey), s.Transcript(!s.Host, identity.PublicKey), p.Signature))
                {
                    s.Authenticated = true;
                    status.Text = (s.Host ? "Verified connection request from " : "Verified host; awaiting local approval: ") + s.PeerId;
                    if (s.Host) { approve.Visible = reject.Visible = true; Activate(); }
                }
                else throw new CryptographicException("Invalid device proof.");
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
            var data = await Task.Run(() => Capture(b));
            if (session == s && accepted && data != null) await SafeSend(new Packet("frame", Image: data));
        } catch { if (session == s) End("Screen capture failed"); }
        finally { capturing = false; }
    }

    static string? Capture(Rectangle b)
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
        Text = "RemoteConnect"; TopMost = false;
        server.Enabled = allowed.Enabled = password.Enabled = host.Enabled = join.Enabled = true;
        code.ReadOnly = false; stop.Enabled = copy.Enabled = false;
        approve.Visible = reject.Visible = false;
        if (s != null) code.Clear();
        var im = screen.Image; screen.Image = null; im?.Dispose();
        status.Text = message;
    }

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
