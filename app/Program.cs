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
    readonly TextBox ownId = new() { Dock = DockStyle.Fill, ReadOnly = true, Text = "…" };
    readonly TextBox targetId = new() { Dock = DockStyle.Fill, PlaceholderText = "123 456 789" };
    readonly Button settings = new() { Text = "Ρυθμίσεις", AutoSize = true };
    readonly Button join = new() { Text = "Σύνδεση", AutoSize = true };
    readonly Button copy = new() { Text = "Αντιγραφή", AutoSize = true };
    readonly Button stop = new() { Text = "Αποσύνδεση", AutoSize = true, Visible = false };
    readonly Button resume = new() { Text = "Ενεργοποίηση πρόσβασης", AutoSize = true, Visible = false };
    readonly Button retry = new() { Text = "Επανάληψη", AutoSize = true, Visible = false };
    readonly Label status = new() { Text = "Σύνδεση στον server…", AutoSize = true, MaximumSize = new Size(380,0) };
    readonly ViewerBox screen = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(8,15,26), Visible = false };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };
    readonly System.Windows.Forms.Timer listener = new() { Interval = 5000 };
    readonly HashSet<int> heldKeys = new(), heldButtons = new();
    Session? session;
    bool accepted, capturing, moving, busy, listening, paused, closing;
    int mouseTick;
    int pendingFrames;
    long lastFrameAt;
    long lastAckAt;
    long ackDelayMs;
    readonly Queue<long> frameSentAt = new();
    FastCapture? fastCapture;
    long lastCaptureAt;
    int captureCostMs;
    int idleCaptures;
    int streamWidth = 1024;
    Form? accessNotice;
    bool fullscreen;
    Rectangle windowedBounds;
    FormWindowState windowedState;
    TableLayoutPanel? mainLayout;
    readonly Button fullscreenButton = new() { Text = "Πλήρης οθόνη (F11)", AutoSize = true, Visible = false };
    Rectangle bounds;
    string allowedId = "", localPassword = "";
    string? pinnedKey;
    const string RegistryPath = @"HKEY_CURRENT_USER\Software\RemoteConnect";
    sealed record Saved(string Id, string PublicKey, string Password);
    static string Normalize(string s) => s.Replace(" ", "").Replace("-", "").Trim();

    public RemoteForm()
    {
        directory = new DeviceDirectory(identity);
        Text = "RemoteConnect";
        Size = new Size(475, 320);
        MinimumSize = new Size(420, 300);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(12,22,38);
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Segoe UI", 10);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 7 };
        mainLayout = layout;
        for (int i = 0; i < 6; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var heading = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        heading.Controls.Add(new Label { Text = "RemoteConnect", Font = new Font("Segoe UI",20,FontStyle.Bold), AutoSize = true });
        heading.Controls.Add(settings);
        layout.Controls.Add(heading,0,0);
        layout.Controls.Add(new Label { Text = "Το ID μου", AutoSize = true },0,1);
        ownId.Font = new Font("Segoe UI",20,FontStyle.Bold);
        var identityRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        identityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        identityRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        identityRow.Controls.Add(ownId,0,0); identityRow.Controls.Add(copy,1,0);
        layout.Controls.Add(identityRow,0,2);
        layout.Controls.Add(new Label { Text = "Σύνδεση σε:", AutoSize = true, Margin = new Padding(3,12,3,3) },0,3);
        targetId.Font = new Font("Segoe UI",14);
        var connectRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        connectRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        connectRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        connectRow.Controls.Add(targetId,0,0); connectRow.Controls.Add(join,1,0);
        layout.Controls.Add(connectRow,0,4);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        foreach (var b in new[] { stop, resume, retry, fullscreenButton }) bottom.Controls.Add(b);
        bottom.Controls.Add(status); layout.Controls.Add(bottom,0,5);
        layout.Controls.Add(screen,0,6);
        foreach (var b in new[] { settings,copy,join,stop,resume,retry,fullscreenButton }) {
            b.FlatStyle = FlatStyle.Flat; b.BackColor = b == stop ? Color.FromArgb(150,45,50) : Color.FromArgb(31,70,125);
            b.ForeColor = Color.White; b.Padding = new Padding(4);
        }
        Controls.Add(layout);
        fullscreenButton.Click += (_,_) => ToggleFullscreen();
        Resize += (_,_) => ApplyViewerLayout();
        LoadSettings();
        UpdateButtons();
        Shown += async (_,_) => await RegisterAsync();
        retry.Click += async (_,_) => await RegisterAsync();
        settings.Click += async (_,_) => await OpenSettingsAsync();
        join.Click += async (_,_) => await JoinAsync();
        targetId.KeyDown += async (_,e) => { if(e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await JoinAsync(); } };
        copy.Click += (_,_) => { try { Clipboard.SetText(ownId.Text); } catch {} };
        stop.Click += (_,_) => { paused = true; End("Η πρόσβαση διακόπηκε."); };
        resume.Click += (_,_) => { paused = false; UpdateButtons(); _ = ListenAsync(); };
        listener.Tick += async (_,_) => await ListenAsync();
        listener.Start();
        timer.Tick += async (_,_) => await CaptureAsync();
        screen.MouseMove += async (_,e) => {
            if(moving || unchecked(Environment.TickCount-mouseTick)<16) return;
            moving=true; mouseTick=Environment.TickCount;
            try { await Pointer(e,"move"); } finally { moving=false; }
        };
        screen.MouseDown += async (_,e) => { screen.Focus(); await Pointer(e,"down"); };
        screen.MouseUp += async (_,e) => await Pointer(e,"up");
        screen.MouseWheel += async (_,e) => await Pointer(e,"wheel");
        screen.KeyDown += async (_,e) => { if(CanControl) { e.Handled=true; await SafeSend(new Packet("keyDown",Key:e.KeyValue)); } };
        screen.KeyUp += async (_,e) => { if(CanControl) { e.Handled=true; await SafeSend(new Packet("keyUp",Key:e.KeyValue)); } };
        screen.LostFocus += async (_,_) => { if(CanControl) await SafeSend(new Packet("release")); };
        FormClosing += (_,_) => { closing=true; listener.Stop(); End("Closed"); identity.Dispose(); };
    }
    bool CanControl => session is { Host:false, Authenticated:true } && accepted;
    bool Configured => DeviceDirectory.ValidId(allowedId) && pinnedKey != null && localPassword.Length >= 12;
    void LoadSettings()
    {
        try {
            var stored = Registry.GetValue(RegistryPath,"PrivateSettingsV3",null) as byte[];
            if(stored == null) return;
            var bytes = ProtectedData.Unprotect(stored,null,DataProtectionScope.CurrentUser);
            try {
                var value = System.Text.Json.JsonSerializer.Deserialize<Saved>(bytes);
                if(value != null && DeviceDirectory.ValidId(value.Id) && value.PublicKey.Length>0 && value.Password.Length>=12) {
                    allowedId=value.Id; pinnedKey=value.PublicKey; localPassword=value.Password;
                    targetId.Text=DeviceDirectory.Format(allowedId);
                }
            } finally { CryptographicOperations.ZeroMemory(bytes); }
        } catch { status.Text="Οι τοπικές ρυθμίσεις χρειάζονται επαναφορά."; }
    }
    void SaveSettings(string id,string key,string password)
    {
        var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Saved(id,key,password));
        try { Registry.SetValue(RegistryPath,"PrivateSettingsV3",ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser),RegistryValueKind.Binary); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        allowedId=id; pinnedKey=key; localPassword=password; targetId.Text=DeviceDirectory.Format(id);
    }
    void UpdateButtons()
    {
        bool idle=!busy&&(session==null||listening);
        bool registered=directory.Id!=null;
        retry.Visible=!registered&&!busy; retry.Enabled=idle;
        copy.Enabled=registered;
        settings.Enabled=registered&&idle;
        join.Enabled=registered&&idle;
        targetId.Enabled=idle;
        stop.Visible=session!=null&&!listening;
        fullscreenButton.Visible=CanControl && !fullscreen;
        resume.Visible=paused&&Configured&&session==null&&!busy;
    }
    async Task RegisterAsync()
    {
        if(busy||closing||directory.Id!=null)return;
        busy=true; UpdateButtons();
        try {
            status.Text="Σύνδεση στον server…";
            if(!await directory.RegisterAsync()) { status.Text="Αποτυχία εγγραφής. Πάτα Επανάληψη."; return; }
            ownId.Text=DeviceDirectory.Format(directory.Id!);
            status.Text=Configured?"Online":"Online • Όρισε πρόσβαση στις Ρυθμίσεις.";
        } catch(Exception ex) { status.Text="Αδυναμία σύνδεσης: "+ex.Message; }
        finally { busy=false; UpdateButtons(); }
        _=ListenAsync();
    }
    async Task OpenSettingsAsync()
    {
        if(busy||(session!=null&&!listening))return;
        busy=true; if(listening)End("Ρυθμίσεις"); UpdateButtons();
        try {
            using var form=new Form { Text="Ρυθμίσεις", Width=470, Height=300, StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false };
            var box=new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(14), ColumnCount=1, RowCount=7 };
            var id=new TextBox { Dock=DockStyle.Fill, Text=DeviceDirectory.Format(allowedId), PlaceholderText="123 456 789" };
            var pass=new TextBox { Dock=DockStyle.Fill, UseSystemPasswordChar=true, Text=localPassword };
            var save=new Button { Text="Αποθήκευση", AutoSize=true };
            var remove=new Button { Text="Απενεργοποίηση πρόσβασης", AutoSize=true };
            var note=new Label { Text="Μόνο το συγκεκριμένο PC μπορεί να συνδεθεί με τον κωδικό, χωρίς νέα αποδοχή, όσο το RemoteConnect είναι ανοιχτό.", AutoSize=true, MaximumSize=new Size(420,0) };
            box.Controls.Add(new Label {Text="Επιτρεπόμενο ID",AutoSize=true});
            box.Controls.Add(id);
            box.Controls.Add(new Label {Text="Κωδικός αυτού του PC (τουλάχιστον 12 χαρακτήρες)",AutoSize=true});
            box.Controls.Add(pass);box.Controls.Add(note);
            var row=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true}; row.Controls.Add(save);row.Controls.Add(remove);box.Controls.Add(row);
            form.Controls.Add(box);form.AcceptButton=save;
            save.Click+=async (_,_)=>{
                var other=Normalize(id.Text);
                if(!DeviceDirectory.ValidId(other)||other==directory.Id||pass.Text.Length<12||pass.Text.Length>256) {
                    MessageBox.Show(form,"Έλεγξε το ID και βάλε κωδικό 12–256 χαρακτήρων.");return;
                }
                save.Enabled=remove.Enabled=false;form.ControlBox=false;
                try {
                    var key=await directory.LookupAsync(other);
                    if(other==allowedId&&pinnedKey!=null&&key!=pinnedKey) {
                        MessageBox.Show(form,"Το κλειδί του υπολογιστή άλλαξε. Απενεργοποίησε πρώτα την παλιά πρόσβαση και επαλήθευσε τη συσκευή.");return;
                    }
                    if(MessageBox.Show(form,"Επιτρέπεις στο PC "+DeviceDirectory.Format(other)+" να χειρίζεται αυτόν τον υπολογιστή με τον κωδικό, χωρίς επιπλέον αποδοχή;","Ενεργοποίηση πρόσβασης",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
                    SaveSettings(other,key,pass.Text);
                    paused=false;form.DialogResult=DialogResult.OK;form.Close();
                } catch(Exception ex) {MessageBox.Show(form,ex.Message);}
                finally {if(!form.IsDisposed){save.Enabled=remove.Enabled=true;form.ControlBox=true;}}
            };
            remove.Click+=(_,_)=>{
                if(MessageBox.Show(form,"Να αφαιρεθεί η πρόσβαση;","Ανάκληση",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                try {
                    Registry.SetValue(RegistryPath,"PrivateSettingsV3",Array.Empty<byte>(),RegistryValueKind.Binary);
                    allowedId="";pinnedKey=null;localPassword="";targetId.Clear();paused=true;
                    form.DialogResult=DialogResult.OK;form.Close();
                } catch(Exception ex){MessageBox.Show(form,ex.Message);}
            };
            form.ShowDialog(this);
        } finally {busy=false;UpdateButtons();}
        status.Text=Configured?"Online • Πρόσβαση μόνο από "+DeviceDirectory.Format(allowedId):"Online • Η εισερχόμενη πρόσβαση είναι κλειστή.";
        _=ListenAsync();
        await Task.CompletedTask;
    }
    string? PromptPassword()
    {
        using var form=new Form {Text="Σύνδεση",Width=375,Height=165,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=3};
        layout.Controls.Add(new Label {Text="Κωδικός απομακρυσμένου PC",AutoSize=true});
        var field=new TextBox {Dock=DockStyle.Fill,UseSystemPasswordChar=true};layout.Controls.Add(field);
        var ok=new Button {Text="Σύνδεση",DialogResult=DialogResult.OK,AutoSize=true};layout.Controls.Add(ok);form.Controls.Add(layout);form.AcceptButton=ok;
        return form.ShowDialog(this)==DialogResult.OK?field.Text:null;
    }
    async Task JoinAsync()
    {
        if(busy||(session!=null&&!listening)||directory.Id==null)return;
        var id=Normalize(targetId.Text);
        if(!DeviceDirectory.ValidId(id)||id==directory.Id){status.Text="Γράψε ένα έγκυρο ID άλλου PC.";return;}
        if(!Configured||id!=allowedId){status.Text="Όρισε αυτό το PC στις Ρυθμίσεις πρώτα.";return;}
        busy=true;
        if(listening)End("Σύνδεση…");
        UpdateButtons();
        string? pass;
        try {pass=PromptPassword();}
        finally {busy=false;UpdateButtons();}
        if(pass==null){_=ListenAsync();return;}
        if(pass.Length<12||pass.Length>256){status.Text="Μη έγκυρος κωδικός.";return;}
        await StartAsync(false,pass);
    }
    async Task ListenAsync()
    {
        if(closing||paused||busy||session!=null||directory.Id==null||!Configured)return;
        await StartAsync(true,localPassword);
    }
    async Task StartAsync(bool asHost,string password)
    {
        if(session!=null||busy||closing)return;
        Session? current=null;
        try {
            if(directory.Id==null||!Configured)return;
            bounds=Screen.PrimaryScreen?.Bounds??throw new Exception("No display.");
            var hostId=asHost?directory.Id:allowedId;var viewerId=asHost?allowedId:directory.Id;
            current=new Session(hostId+"/"+viewerId,asHost);
            session=current;accepted=false;listening=asHost;UpdateButtons();
            status.Text=asHost?"Online • Αναμονή σύνδεσης":"Σύνδεση…";
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(current.Token)){
                deadline.CancelAfter(TimeSpan.FromSeconds(15));await directory.ConnectAsync(current,hostId,viewerId,deadline.Token);
            }
            if(session!=current)return;
            if(!asHost)_=Expire(current,TimeSpan.FromSeconds(60),true);
            await ReadLoop(current,password);
            if(session==current)End("Η σύνδεση τερματίστηκε.");
        } catch(Exception ex) {
            if(session==current)End(ex is CryptographicException?"Απορρίφθηκε: λάθος κωδικός ή μη έγκυρη συσκευή.":"Σύνδεση: "+ex.Message);
        }
    }
    async Task Expire(Session s,TimeSpan delay,bool onlyUnapproved)
    {
        try{await Task.Delay(delay,s.Token);if(session==s&&(!onlyUnapproved||!accepted))End("Η σύνδεση έληξε.");}
        catch(OperationCanceledException){}
    }
    async Task ReadLoop(Session s, string password)
    {
        bool helloSent = false;
        while (!s.Token.IsCancellationRequested)
        {
            var msg = await s.ReceiveAsync();
            if (session != s || msg == null) return;
            if (msg.Value.Type == WebSocketMessageType.Text)
            {
                if (helloSent || Encoding.UTF8.GetString(msg.Value.Data) != "paired") throw new InvalidDataException("Unexpected server message.");
                helloSent = true; listening = false; UpdateButtons();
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
                    s.EstablishKeys(password, identity.PublicKey);
                    await s.SendAsync(new Packet("auth", BinaryFrames: true, DeltaFrames: true));
                }
                else throw new CryptographicException("Invalid peer identity.");
                continue;
            }
            var payload = s.OpenPayload(msg.Value.Data);
            if (payload.Length > 1 && payload[0] == 0xF2)
            {
                if (s.Host || !s.Authenticated || !accepted || !s.DeltaFrames || payload.Length < 10 || screen.Image is not Bitmap canvas) throw new InvalidDataException("Unexpected patch.");
                int x = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(1));
                int y = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(3));
                int w = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(5));
                int h = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(7));
                if(w<1||h<1||x+w>canvas.Width||y+h>canvas.Height)throw new InvalidDataException("Invalid patch bounds.");
                using var patchStream = new MemoryStream(payload,9,payload.Length-9,false);
                using var patch = Image.FromStream(patchStream,false,true);
                if(patch.Width!=w||patch.Height!=h)throw new InvalidDataException("Invalid patch size.");
                using(var graphics=Graphics.FromImage(canvas)) graphics.DrawImageUnscaled(patch,x,y);
                screen.Invalidate();
                await SafeSend(new Packet("frameAck"));
                continue;
            }
            if (payload.Length > 1 && payload[0] == 0xF1)
            {
                if (s.Host || !s.Authenticated || !accepted || !s.BinaryFrames) throw new InvalidDataException("Unexpected binary frame.");
                using var stream = new MemoryStream(payload, 1, payload.Length - 1, false);
                using var source = Image.FromStream(stream, false, true);
                if (source.Width > 1600 || source.Height > 1000) throw new InvalidDataException();
                var previous = screen.Image; screen.Image = new Bitmap(source); previous?.Dispose();
                await SafeSend(new Packet("frameAck"));
                continue;
            }
            var p = System.Text.Json.JsonSerializer.Deserialize<Packet>(payload) ?? throw new InvalidDataException();
            if (!s.Authenticated)
            {
                if (p.Type != "auth") throw new CryptographicException("Password confirmation failed.");
                s.BinaryFrames = p.BinaryFrames;
                s.DeltaFrames = p.BinaryFrames && p.DeltaFrames;
                s.Authenticated = true;
                status.Text = (s.Host ? "Verified connection request from " : "Verified host; awaiting local approval: ") + DeviceDirectory.Format(allowedId);
                if (s.Host) await ApproveAsync();
                continue;
            }
            if (s.Host)
            {
                if (!accepted) throw new InvalidDataException("No local approval.");
                if (p.Type == "frameAck" && s.BinaryFrames) {
                    if (frameSentAt.Count == 0) throw new InvalidDataException("Unexpected frame acknowledgment.");
                    long sample = Environment.TickCount64 - frameSentAt.Dequeue();
                    ackDelayMs = ackDelayMs == 0 ? sample : (ackDelayMs * 3 + sample) / 4;
                    pendingFrames = frameSentAt.Count;
                    lastAckAt = Environment.TickCount64;
                } else ApplyInput(p);
            }
            else
            {
                if (p.Type == "approved" && !accepted) { accepted = true; status.Text = "Συνδέθηκε • F11 για πλήρη οθόνη"; Size = new Size(1050,760); screen.Visible = true; UpdateButtons(); ApplyViewerLayout(); screen.Focus(); }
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
        accepted = true; listening = false; UpdateButtons();
        Text = "RemoteConnect — ΕΝΕΡΓΟΣ ΑΠΟΜΑΚΡΥΣΜΕΝΟΣ ΧΕΙΡΙΣΜΟΣ";
        status.Text = "Ενεργή πρόσβαση από "+DeviceDirectory.Format(allowedId);
        pendingFrames = 0; frameSentAt.Clear(); ackDelayMs = 0; lastFrameAt = 0; lastCaptureAt = 0; captureCostMs = 0; idleCaptures = 0; streamWidth = 1024; lastAckAt = Environment.TickCount64;
        fastCapture = new FastCapture();
        ShowAccessNotice();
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

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (CanControl && keyData == Keys.F11) { ToggleFullscreen(); return true; }
        if (CanControl && (fullscreen || WindowState == FormWindowState.Maximized) && keyData == (Keys.Control | Keys.Alt | Keys.Escape))
        {
            if (fullscreen) ToggleFullscreen(); else WindowState = FormWindowState.Normal;
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    void ToggleFullscreen()
    {
        if (!CanControl && !fullscreen) return;
        if (!fullscreen)
        {
            windowedState = WindowState; windowedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            var display = Screen.FromControl(this);
            fullscreen = true; WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None; Bounds = display.Bounds;
        }
        else
        {
            fullscreen = false; FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Normal; Bounds = windowedBounds; WindowState = windowedState;
        }
        ApplyViewerLayout();
        if (CanControl) screen.Focus();
    }
    void ApplyViewerLayout()
    {
        if (mainLayout == null) return;
        bool clean = CanControl && (fullscreen || WindowState == FormWindowState.Maximized);
        mainLayout.SuspendLayout();
        for (int i = 0; i < 6; i++)
        {
            var control = mainLayout.GetControlFromPosition(0,i);
            if (control != null) control.Visible = !clean;
            mainLayout.RowStyles[i].SizeType = clean ? SizeType.Absolute : SizeType.AutoSize;
            if (clean) mainLayout.RowStyles[i].Height = 0;
        }
        mainLayout.Padding = clean ? Padding.Empty : new Padding(18);
        screen.Margin = clean ? Padding.Empty : new Padding(3);
        mainLayout.ResumeLayout(true);
        fullscreenButton.Visible = CanControl && !clean;
    }
    sealed class AccessNoticeForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }
    void ShowAccessNotice()
    {
        var notice = new AccessNoticeForm {
            Text = "RemoteConnect • Ενεργή πρόσβαση", FormBorderStyle = FormBorderStyle.FixedToolWindow,
            ControlBox = false, ShowInTaskbar = true, TopMost = true, StartPosition = FormStartPosition.Manual,
            BackColor = Color.FromArgb(155,35,45), ForeColor = Color.White, ClientSize = new Size(350,100),
            Font = new Font("Segoe UI",10,FontStyle.Bold)
        };
        var label = new Label { Text = "Ο υπολογιστής ελέγχεται απομακρυσμένα\nID: " + DeviceDirectory.Format(allowedId),
            Dock = DockStyle.Top, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
        var disconnect = new Button { Text = "Διακοπή πρόσβασης", Dock = DockStyle.Bottom, Height = 38,
            BackColor = Color.White, ForeColor = Color.FromArgb(140,25,35), FlatStyle = FlatStyle.Flat };
        disconnect.Click += (_,_) => { paused = true; End("Η πρόσβαση διακόπηκε."); };
        notice.FormClosing += (_,e) => { if (accessNotice == notice && !closing) { e.Cancel = true; } };
        notice.Controls.Add(label); notice.Controls.Add(disconnect);
        var area = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromControl(this).WorkingArea;
        notice.Location = new Point(area.Right - notice.Width - 12, area.Top + 12);
        accessNotice = notice; notice.Show();
    }
    void HideAccessNotice()
    {
        var notice = accessNotice; accessNotice = null;
        if (notice != null) { notice.Close(); notice.Dispose(); }
    }
    async Task CaptureAsync()
    {
        if (capturing || !accepted || session is not { Host: true } s || fastCapture is not FastCapture capture) return;
        long now = Environment.TickCount64;
        if (s.BinaryFrames && pendingFrames >= 2)
        {
            if (now - lastAckAt > 15000) End("Η μετάδοση εικόνας διακόπηκε.");
            return;
        }
        // Keep CPU headroom and avoid continually encoding frames when the desktop is idle.
        int interval = !s.BinaryFrames ? 200 : ackDelayMs > 300 ? 125 : ackDelayMs > 160 ? 95 : 65;
        interval = Math.Max(interval, captureCostMs * 2);
        if (idleCaptures >= 5) interval = Math.Max(interval, 150);
        if (now - lastCaptureAt < interval) return;
        capturing = true;
        lastCaptureAt = now;
        try {
            var b = bounds;
            if (ackDelayMs > 300 || captureCostMs > 50) streamWidth = 768;
            else if (ackDelayMs < 120 && captureCostMs < 22) streamWidth = 1024;
            int width = streamWidth;
            int quality = width == 768 ? 38 : 52;
            var data = await Task.Run(() => capture.Capture(b,width,quality,s.DeltaFrames));
            if (session != s || !accepted) return;
            int cost = (int)Math.Min(500,Environment.TickCount64-now);
            captureCostMs = captureCostMs == 0 ? cost : (captureCostMs * 3 + cost) / 4;
            if (data == null) { idleCaptures = Math.Min(20,idleCaptures+1); return; }
            idleCaptures=0;
            lastFrameAt = Environment.TickCount64;
            if (s.BinaryFrames)
            {
                if (frameSentAt.Count == 0) lastAckAt = lastFrameAt;
                frameSentAt.Enqueue(lastFrameAt); pendingFrames = frameSentAt.Count;
                if(s.DeltaFrames) await s.SendPatchAsync(data);
                else await s.SendFrameAsync(data.Jpeg);
            }
            else await SafeSend(new Packet("frame", Image: Convert.ToBase64String(data.Jpeg)));
        } catch { if (session == s) End("Η μετάδοση εικόνας διακόπηκε."); }
        finally { capturing = false; }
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
        idleCaptures = 0;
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
        HideAccessNotice(); pendingFrames = 0; frameSentAt.Clear();
        var capture = fastCapture; fastCapture = null;
        if(capture != null) _ = Task.Run(capture.Dispose);
        if (fullscreen) ToggleFullscreen();
        if (s is {Host:false} && WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        Text = "RemoteConnect"; TopMost = false; listening = false;
        screen.Visible = false; UpdateButtons(); ApplyViewerLayout();
        var im = screen.Image; screen.Image = null; im?.Dispose();
        status.Text = message;
    }

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
