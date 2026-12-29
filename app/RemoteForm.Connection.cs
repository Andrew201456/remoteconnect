using System.Diagnostics;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

internal sealed partial class RemoteForm
{
    string? failedRtcPeer;
    long retryViaRelayUntil;
    bool UseRelayFor(string id)=>preferRelay||(failedRtcPeer==id&&Environment.TickCount64<retryViaRelayUntil);

    async Task JoinAsync()
    {
        if(busy||IsReconnectingAfterUpdate||startupCodecCancel!=null||(session!=null&&!listening)||directory.Id==null)return;
        if(Environment.TickCount64<nextJoinAt){status.Text=$"Προσωρινός περιορισμός · {Math.Ceiling((nextJoinAt-Environment.TickCount64)/1000.0):F0}s";return;}
        var id=Normalize(targetId.Text);
        if(!DeviceDirectory.ValidId(id)||id==directory.Id){status.Text="Γράψε ένα έγκυρο ID άλλου PC.";return;}
        var pass=remotePassword.Text;
        if(pass.Length==0){status.Text="Συμπλήρωσε τον κωδικό του άλλου PC.";remotePassword.Focus();return;}
        if(pass.Length<12){ShowWrongPassword();return;}
        if(listening)End("Σύνδεση…");
        remotePassword.Clear();
        bool relay=UseRelayFor(id);
        bool skipPreference=(Control.ModifierKeys&Keys.Shift)!=0;
        var joinRun=new object();
        viewerJoin=joinRun;
        try{
            await StartAsync(false,pass,id,relay,skipPreference:skipPreference);
            while(ReferenceEquals(viewerJoin,joinRun)&&updateReconnect is {Deadline:>0} reconnect){
                long remaining=reconnect.Deadline-Environment.TickCount64;
                if(remaining<=0){updateReconnect=null;End("Το άλλο PC δεν επανήλθε εγκαίρως. Η αυτόματη επανασύνδεση σταμάτησε.");break;}
                await Task.Delay((int)Math.Min(1000,remaining));
                if(closing||!ReferenceEquals(updateReconnect,reconnect))break;
                if(Environment.TickCount64<reconnect.Deadline)await StartAsync(false,pass,id,relay,reconnect);
            }
        }finally{
            if(ReferenceEquals(viewerJoin,joinRun))viewerJoin=null;
        }
    }
    void ShowWrongPassword()
    {
        const string message="Λάθος κωδικός πρόσβασης. Δοκίμασε ξανά.";
        status.Text=message;
        if(wpfHome!=null){wpfHome.ShowPasswordError(message);return;}
        maskNativePassword?.Invoke();
        remotePassword.Focus();remotePassword.SelectAll();
        MessageBox.Show(this,message,"FlameDesk",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    bool initialDesktopChecked,waitingForInitialDesktop;
    async Task ListenAsync()
    {
        if(closing||paused||busy||IsReconnectingAfterUpdate||startupCodecCancel!=null||session!=null||directory.Id==null||!Configured||!disconnecting.IsCompleted||Environment.TickCount64<nextListenAt)return;
        await StartAsync(true,localPassword,directory.Id);
    }
    async Task StartAsync(bool asHost,string password,string hostId,bool preferRelay=false,ViewerUpdateReconnect? reconnect=null,bool skipPreference=false)
    {
        if(session!=null||busy||closing||(!asHost&&Program.InstallationSession))return;
        Session? current=null;
        try {
            if(directory.Id==null||(asHost&&!Configured))return;
            if(asHost&&waitingForInitialDesktop)return;
            if(asHost&&!initialDesktopChecked&&!Visible){
                waitingForInitialDesktop=true;
                try{
                    // Bound the startup delay even when the console remains locked.
                    int stable=0;
                    for(int i=0;i<40&&!closing&&!IsDisposed;i++){
                        bool ready=DesktopAvailabilityCheck.Read()==DesktopAvailability.Interactive
                            &&Screen.PrimaryScreen is { Bounds.Width: > 0, Bounds.Height: > 0 };
                        stable=ready?stable+1:0;
                        if(stable>=3)break;
                        await Task.Delay(250);
                    }
                    StreamTrace.Write($"host initial desktop stable={stable>=3}");
                }finally{waitingForInitialDesktop=false;initialDesktopChecked=true;}
                if(closing||IsDisposed||paused||busy||session!=null||!Configured)return;
            }
            bounds=Screen.PrimaryScreen?.Bounds??throw new Exception("No display.");
            var previousClose=disconnecting;
            long relayStarted=Stopwatch.GetTimestamp();
            string role=asHost?"host":"viewer";
            int relayMs=reconnect==null?15000:(int)Math.Clamp(reconnect.Deadline-Environment.TickCount64,1,15000);
            using var relayDeadline=new CancellationTokenSource(relayMs);
            for(int attempt=0;;attempt++){
                current=new Session("direct/"+hostId,asHost);
                session=current;accepted=false;listening=asHost;UpdateButtons();
                if(attempt==0)status.Text=asHost?"Ενεργοποίηση πρόσβασης…":"Σύνδεση στον server…";
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(current.Token,relayDeadline.Token);
                try{
                    await previousClose.WaitAsync(deadline.Token);
                    await directory.ConnectAsync(current,hostId,deadline.Token);
                    break;
                }catch(Exception ex) when(session==current && !deadline.IsCancellationRequested && attempt<5 &&
                    DeviceDirectory.RetryableStatus(DeviceDirectory.RelayStatus(ex,current.Socket.HttpStatusCode))){
                    var code=DeviceDirectory.RelayStatus(ex,current.Socket.HttpStatusCode);
                    status.Text=code==System.Net.HttpStatusCode.Conflict
                        ? $"Αναμονή διαθεσιμότητας PC… ({attempt+1}/5)"
                        : $"Επανασύνδεση στον server… ({attempt+1}/5)";
                    await Task.Delay(DeviceDirectory.RetryDelay(attempt),deadline.Token);
                    if(session!=current)return;
                    current.Dispose();
                }
            }
            if(session!=current)return;
            StreamTrace.Write($"connect {role} relay_open_ms={Stopwatch.GetElapsedTime(relayStarted).TotalMilliseconds:F2}");
            if(asHost){hostFailures=0;nextListenAt=0;status.Text=OnlineStatus();RefreshTray();}
            if(!asHost){
                status.Text="Αναμονή απάντησης από το άλλο PC…";
                int pendingMs=reconnect==null?25000:(int)Math.Clamp(reconnect.Deadline-Environment.TickCount64,1,reconnect.Installation?90000:25000);
                _=ExpirePendingConnection(current,TimeSpan.FromMilliseconds(pendingMs),
                    "Το άλλο PC δεν ολοκλήρωσε τη σύνδεση. Έλεγξε ότι είναι Online.");
            }
            current.PendingInstallPreference=!asHost&&reconnect==null&&!skipPreference;
            await ReadLoop(current,password,hostId,preferRelay,reconnect);
            if(session==current){
                StreamTrace.Write($"connection {role} reached end of stream via {current.TransportLabel} accepted={accepted}");
                End(!asHost&&!accepted
                    ?"Το άλλο PC έκλεισε τη σύνδεση. Έλεγξε τον κωδικό και τα επιτρεπόμενα ID."
                    :!asHost&&current.IsDirect
                        ?"Η απευθείας σύνδεση έκλεισε. Στις Ρυθμίσεις μπορείς να δοκιμάσεις Cloudflare relay."
                        :"Η σύνδεση τερματίστηκε.",connectionLost:!asHost);
            }
        } catch(Exception ex) {
            if(session!=current)return;
            var code=DeviceDirectory.RelayStatus(ex,current?.Socket.HttpStatusCode??0);
            bool limited=code==System.Net.HttpStatusCode.TooManyRequests;
            if(limited){
                // Stop automatic retries during server rate limiting, including old servers without Retry-After.
                int seconds=300;
                if(current?.Socket.HttpResponseHeaders is { } headers&&headers.TryGetValue("Retry-After",out var values)&&int.TryParse(values.FirstOrDefault(),out int retry))
                    seconds=Math.Clamp(retry,5,300);
                if(asHost)nextListenAt=Environment.TickCount64+seconds*1000L;
                else nextJoinAt=Environment.TickCount64+seconds*1000L;
                End($"Προσωρινός περιορισμός server · {seconds}s");
            }else{
                if(asHost&&accepted){hostFailures=0;nextListenAt=0;}
                else if(asHost){hostFailures=Math.Min(hostFailures+1,6);nextListenAt=Environment.TickCount64+Math.Min(60000,2000*(1<<hostFailures));}
                StreamTrace.Write($"connection {(asHost?"host":"viewer")} failed status={(int)code} {ex.GetType().Name}");
                bool rejectedPassword=!asHost&&ex is CryptographicException;
                End(code==System.Net.HttpStatusCode.Conflict
                    ? (asHost?"Αναμονή λήξης παλιάς σύνδεσης…":"Το άλλο PC είναι απασχολημένο ή δεν είναι ακόμη διαθέσιμο.")
                    :!asHost&&ex is OperationCanceledException?"Ο server δεν απάντησε έγκαιρα. Δοκίμασε ξανά."
                    :!asHost&&ex is WebSocketException?"Το PC δεν είναι διαθέσιμο. Έλεγξε το ID ή δοκίμασε αργότερα."
                    :rejectedPassword?"Λάθος κωδικός πρόσβασης. Δοκίμασε ξανά.":"Σύνδεση: "+ex.Message,
                    connectionLost:!asHost&&!rejectedPassword);
                if(rejectedPassword)ShowWrongPassword();
            }
        }
    }
    async Task ExpirePendingConnection(Session s,TimeSpan delay,string message)
    {
        try{
            await Task.Delay(delay,s.Token);
            if(session==s&&!accepted){
                string stage=status.Text;
                StreamTrace.Write($"connection {(s.Host?"host":"viewer")} timed out before approval; authenticated={s.Authenticated} stage={stage}");
                if(!s.Host&&s.Authenticated&&(s.LanCapable||s.RtcCapable)&&!s.IsDirect)
                    message="Η διαπραγμάτευση σύνδεσης δεν ολοκληρώθηκε. Δοκίμασε Cloudflare relay στις Ρυθμίσεις.";
                End(message,connectionLost:!s.Host);
            }
        }catch(OperationCanceledException){}
    }
    async Task ReadLoop(Session s,string password,string hostId,bool preferRelay,ViewerUpdateReconnect? reconnect)
    {
        bool helloSent = false;
        bool viewerVideoAvailable=false,viewerAvc444Available=false;
        string? expectedKey=null;
        string role=s.Host?"host":"viewer";
        long relayOpenedAt=Stopwatch.GetTimestamp(),pairedAt=0;
        while (!s.Token.IsCancellationRequested)
        {
            var msg = await s.ReceiveAsync();
            if (session != s || msg == null) return;
            if (msg.Value.Type == WebSocketMessageType.Text)
            {
                var notice=Encoding.UTF8.GetString(msg.Value.Data);
                if(helloSent||!notice.StartsWith("paired:",StringComparison.Ordinal))throw new InvalidDataException();
                var peer=notice[7..];
                if(!DeviceDirectory.ValidId(peer)||peer==directory.Id||(!s.Host&&peer!=hostId))throw new CryptographicException();
                if(s.Host&&Program.InstallationPeer is string onlyPeer&&peer!=onlyPeer)
                    throw new CryptographicException("Η έγκριση αφορά άλλο ID.");
                if(s.Host&&allowedPeers.Count!=0&&!allowedPeers.ContainsKey(peer))throw new CryptographicException("Το ID δεν επιτρέπεται.");
                pairedAt=Stopwatch.GetTimestamp();
                StreamTrace.Write($"connect {role} relay_pair_wait_ms={Stopwatch.GetElapsedTime(relayOpenedAt,pairedAt).TotalMilliseconds:F2}");
                helloSent=true;listening=false;UpdateButtons();
                if(s.Host){
                    status.Text="Έλεγχος ταυτότητας καλούντος…";
                    _=ExpirePendingConnection(s,TimeSpan.FromSeconds(25),"Ο καλών δεν ολοκλήρωσε τη σύνδεση.");
                }else status.Text="Έλεγχος ταυτότητας του άλλου PC…";
                long lookupStarted=Stopwatch.GetTimestamp();
                expectedKey=await directory.LookupAsync(peer);
                if(session!=s)return;
                StreamTrace.Write($"connect {role} directory_ms={Stopwatch.GetElapsedTime(lookupStarted).TotalMilliseconds:F2}");
                if(allowedPeers.TryGetValue(peer,out var pinnedKey)&&expectedKey!=pinnedKey)throw new CryptographicException("Η ταυτότητα του PC άλλαξε.");
                if(reconnect!=null&&expectedKey!=reconnect.PeerKey)throw new CryptographicException("Η ταυτότητα του PC άλλαξε.");
                s.PeerId=peer;
                await s.SendHandshakeAsync(new Packet("hello", PublicKey: identity.PublicKey, Challenge: s.Challenge, EphemeralKey: s.EphemeralKey));
                continue;
            }
            if (!s.KeysReady)
            {
                if (!helloSent || msg.Value.Data.Length > 4096) throw new CryptographicException();
                var handshake = System.Text.Json.JsonSerializer.Deserialize<Packet>(msg.Value.Data) ?? throw new CryptographicException();
                if (handshake.Type == "hello" && s.PeerKey == null && expectedKey != null && handshake.PublicKey == expectedKey &&
                    handshake.Challenge != null && handshake.EphemeralKey != null)
                {
                    if (Convert.FromBase64String(handshake.Challenge).Length != 32 || handshake.EphemeralKey.Length > 256) throw new CryptographicException();
                    s.PeerKey = handshake.PublicKey; s.PeerChallenge = handshake.Challenge; s.PeerEphemeral = handshake.EphemeralKey;

                    await s.SendHandshakeAsync(new Packet("proof", Signature: identity.Sign(s.Transcript(s.Host, identity.PublicKey))));
                }
                else if (handshake.Type == "proof" && s.PeerKey != null && handshake.Signature != null &&
                    Identity.Verify(Convert.FromBase64String(s.PeerKey), s.Transcript(!s.Host, identity.PublicKey), handshake.Signature))
                {
                    long keyStarted=Stopwatch.GetTimestamp();
                    s.EstablishKeys(password, identity.PublicKey);
                    StreamTrace.Write($"connect {role} key_setup_ms={Stopwatch.GetElapsedTime(keyStarted).TotalMilliseconds:F2} handshake_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2}");
                    // A caller must prove password knowledge before receiving any password-bound ciphertext.
                    if(!s.Host){
                        status.Text="Έλεγχος κωδικού στο άλλο PC…";
                        var windowsDecoder=MfVideo.CanDecodeAsync(s.Token);
                        viewerAvc444Available=await Avc444.CanDecodeAsync(s.Token);
                        viewerVideoAvailable=viewerAvc444Available||await windowsDecoder;
                        StreamTrace.Write($"H264 viewer decoder ready={viewerVideoAvailable}");
                        await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:true,
                            Quality:qualityMode,StreamV3:true,StreamV4:true,ClipboardText:true,ClipboardImages:true,ClipboardFiles:allowClipboardFiles,ClipboardFileOptIn:true,
                            MultiMonitor:true,CursorSync:true,VideoH264:viewerVideoAvailable,Avc444:viewerAvc444Available,LiveTuning:true,LiveAudio:true,AudioOptIn:true,IdleProbe:true,Conversation:true,DesktopStatus:true,LanTransport:!preferRelay,SystemActions:true,RtcTransport:!preferRelay,DirtyTiles:viewerAvc444Available,RemoteUpdates:true,RtcVideoLane:!preferRelay,KeyboardLayoutSync:true,PauseNoticeUpdates:true,ClickFeedback:true));
                    }
                }
                else throw new CryptographicException("Invalid peer identity.");
                continue;
            }
            if(!s.Host&&!s.Authenticated&&s.IsSignedPasswordRejection(msg.Value.Data)){
                End("Λάθος κωδικός πρόσβασης.");
                if(reconnect==null)ShowWrongPassword();
                return;
            }
            byte[] payload;
            try{
                payload=msg.Value.Data.Length>=65536
                    ?await Task.Run(()=>s.OpenPayload(msg.Value.Data)):s.OpenPayload(msg.Value.Data);
            }catch(AuthenticationTagMismatchException) when(s.CanRejectPassword(msg.Value.Data)){
                // Keep the existing listener backoff and relay rate limits; do not credit failed authentication.
                await s.SendPasswordRejectionAsync(identity,msg.Value.Data);
                throw;
            }
            if (session != s) return;
            var p = System.Text.Json.JsonSerializer.Deserialize<Packet>(payload) ?? throw new InvalidDataException();
            if (!s.Authenticated)
            {
                if (p.Type != "auth") throw new CryptographicException("Password confirmation failed.");
                s.BinaryFrames = p.BinaryFrames;
                s.DeltaFrames = p.BinaryFrames && p.DeltaFrames;
                s.StreamV2=s.DeltaFrames&&p.StreamV2;
                s.StreamV3=s.StreamV2&&p.StreamV3;
                s.StreamV4=s.StreamV3&&p.StreamV4;
                s.ClipboardText=s.StreamV3&&p.ClipboardText;
                s.MultiMonitor=s.StreamV3&&p.MultiMonitor;
                s.CursorSync=s.StreamV3&&p.CursorSync;
                // Start independent local codec checks together after password verification.
                // No capability is advertised until its own probe has succeeded.
                var ffmpegProbe=s.Host&&s.StreamV4&&(p.VideoH264||p.Avc444)
                    ?Avc444.CanEncodeAsync(s.Token):Task.FromResult(false);
                var windowsProbe=s.Host&&s.StreamV4&&p.VideoH264
                    ?MfVideo.CanEncodeAsync(s.Token):Task.FromResult(false);
                var hardwareProbe=s.Host&&s.StreamV4&&p.LiveTuning&&p.VideoH264
                    ?Avc444.HardwareEncodersAsync(s.Token):Task.FromResult(0);
                s.UseFfmpeg=s.StreamV4&&(s.Host?await ffmpegProbe:viewerAvc444Available);
                s.Avc444=s.UseFfmpeg&&p.Avc444;
                s.LiveTuning=s.StreamV4&&p.LiveTuning;
                s.DirtyTiles=s.LiveTuning&&p.DirtyTiles;
                s.DesktopStatus=s.StreamV4&&p.DesktopStatus;
                s.ClipboardImages=s.ClipboardText&&s.DesktopStatus&&p.ClipboardImages;
                s.ClipboardFiles=s.ClipboardText&&s.DesktopStatus&&allowClipboardFiles&&p.ClipboardFiles;
                s.ClipboardFileOptIn=s.ClipboardText&&s.DesktopStatus&&p.ClipboardFileOptIn;
                s.LanCapable=s.StreamV4&&p.LanTransport;
                s.RtcCapable=s.StreamV4&&p.RtcTransport;
                s.RtcVideoLane=s.RtcCapable&&p.RtcVideoLane;
                s.SystemActions=s.StreamV4&&p.SystemActions;
                s.RemoteUpdates=!Program.InstallationSession&&s.DesktopStatus&&p.RemoteUpdates;
                s.KeyboardLayoutSync=s.DesktopStatus&&p.KeyboardLayoutSync;
                s.PauseNoticeUpdates=s.DesktopStatus&&p.PauseNoticeUpdates;
                s.ClickFeedback=s.DesktopStatus&&p.ClickFeedback;
                s.IdleProbe=s.StreamV4&&p.IdleProbe;
                s.Conversation=s.StreamV4&&p.Conversation;
                BindConversation(s);
                s.AudioOptIn=s.LiveTuning&&p.AudioOptIn&&(!s.Host||p.LiveAudio);
                s.LiveAudio=s.LiveTuning&&p.LiveAudio&&(!s.Host||allowSystemAudio);
                s.FfmpegEncoder=s.LiveTuning&&(s.Host?s.UseFfmpeg:p.FfmpegEncoder);
                s.WindowsEncoder=s.LiveTuning&&(s.Host?p.VideoH264&&await windowsProbe:p.WindowsEncoder);
                s.HardwareEncoders=s.LiveTuning
                    ?s.Host?(p.VideoH264?await hardwareProbe:0):p.HardwareEncoders&H264Backends.HardwareMask
                    :0;
                s.VideoH264=s.Avc444||(s.StreamV4&&p.VideoH264&&(s.Host
                    ?s.UseFfmpeg||s.HardwareEncoders!=0||await windowsProbe
                    :viewerVideoAvailable));
                if(!s.VideoH264)
                    StreamTrace.Write($"H264 {role} not negotiated: stream_v4={s.StreamV4} peer_video={p.VideoH264}");
                s.Authenticated = true;
                if(s.Host)
                    await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:s.StreamV2,StreamV3:s.StreamV3,StreamV4:s.StreamV4,ClipboardText:s.ClipboardText,MultiMonitor:s.MultiMonitor,CursorSync:s.CursorSync,VideoH264:s.VideoH264,Avc444:s.Avc444,LiveTuning:s.LiveTuning,LiveAudio:s.LiveAudio,AudioOptIn:s.AudioOptIn,IdleProbe:s.IdleProbe,Conversation:s.Conversation,
                        WindowsEncoder:s.WindowsEncoder,FfmpegEncoder:s.FfmpegEncoder,HardwareEncoders:s.HardwareEncoders,DesktopStatus:s.DesktopStatus,LanTransport:s.LanCapable,SystemActions:s.SystemActions,RtcTransport:s.RtcCapable,DirtyTiles:s.DirtyTiles,ClipboardImages:s.ClipboardImages,ClipboardFiles:s.ClipboardFiles,RemoteUpdates:s.RemoteUpdates,ClipboardFileOptIn:s.ClipboardFileOptIn,RtcVideoLane:s.RtcVideoLane,KeyboardLayoutSync:s.KeyboardLayoutSync,PauseNoticeUpdates:s.PauseNoticeUpdates,ClickFeedback:s.ClickFeedback));
                if(session!=s)return;
                if(!s.VideoH264){
                    End(!s.StreamV4?$"Απαιτείται ενημερωμένο {Program.AppName} και στα δύο PC για H.264."
                        :s.Host?(p.VideoH264?"Ο κωδικοποιητής H.264 δεν είναι διαθέσιμος σε αυτό το PC."
                            :"Ο αποκωδικοποιητής H.264 δεν είναι διαθέσιμος στο άλλο PC.")
                        :viewerVideoAvailable?"Στο άλλο PC, πάτησε Ρυθμίσεις → Εγκατάσταση κωδικοποιητή H.264."
                            :"Ο αποκωδικοποιητής H.264 δεν είναι διαθέσιμος σε αυτό το PC.",
                        connectionLost:reconnect!=null&&s.StreamV4);
                    return;
                }
                StreamTrace.Write($"connect {role} authenticated_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2} video={(s.Avc444?"h264-444":"h264-420")}");
                if(s.LanCapable){
                    status.Text="Έλεγχος απευθείας σύνδεσης…";
                    await s.NegotiateLanAsync();
                    if(session!=s)return;
                }
                if(!s.IsDirect&&s.RtcCapable){
                    status.Text="Έλεγχος WebRTC P2P…";
                    await Task.Run(s.NegotiateRtcAsync);
                    if(session!=s)return;
                }
                StreamTrace.Write($"connect {role} transport={s.TransportLabel}");
                if(s.Host){
                    await ApproveAsync();
                    if(session==s&&accepted) {
                        // Refresh display geometry after pairing, potentially hours after startup.
                        var primary=Screen.PrimaryScreen?.Bounds??throw new InvalidOperationException("No display.");
                        StreamTrace.Write($"host desktop at pairing changed={bounds!=primary} state={DesktopAvailabilityCheck.Read()}");
                        bounds=primary;
                        Rectangle desktop=bounds; int mode=Math.Clamp(p.Quality,0,3);
                        Rectangle[] displays=s.MultiMonitor?Screen.AllScreens.OrderByDescending(x=>x.Primary).ThenBy(x=>x.Bounds.Left).ThenBy(x=>x.Bounds.Top).Take(16).Select(x=>x.Bounds).ToArray():[desktop];
                        if(displays.Length==0)displays=[desktop];
                        await Task.Run(()=>DesktopHostStream.RunAsync(s,displays,mode,
                            (packet,display,current)=>DispatchDesktopInputAsync(s,packet,display,current),
                            text=>ReceiveClipboardAsync(s,text),
                            (bitmap,current)=>ReceiveClipboardImageAsync(s,bitmap,current),
                            (paths,sequence)=>ReceiveClipboardFilesAsync(s,paths,sequence),
                            active=>SetAudioNoticeAsync(s,active),
                            updateApp:(packet,current)=>HandleHostUpdateAsync(s,packet,current),
                            filePermissionChanged:()=>FilePermissionChangedAsync(s),
                            endInput:()=>EndHostInput(s),restoreFocus:()=>RequestHostFocusReset(s)));
                        return;
                    }
                }
                continue;
            }
            if (s.Host || p.Type != "approved" || accepted) throw new InvalidDataException("Unexpected session packet.");
            s.HostInstallationMode=p.InstallationMode;
            s.CanAskForInstallation=p.InstallationRequest&&p.InstallationMode==false;
            s.PendingInstallPreference=s.PendingInstallPreference&&s.CanAskForInstallation&&ReadInstallPreference(s);
            StreamTrace.Write($"viewer host installation_mode={p.InstallationMode?.ToString()??"unknown"}");
            var installed=s.HostVersion=RemoteUpdateProgress.ParseVersion(p.AppVersion);
            StreamTrace.Write($"connect viewer approved_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2} local_version={Updater.Current.ToString(3)} host_version={installed?.ToString(3)??"unknown"}");
            s.HostComputer=RemoteSystemActions.SafeIdentityText(p.HostComputer);
            s.HostUser=RemoteSystemActions.SafeIdentityText(p.HostUser);
            s.HostWindowsSession=p.HostWindowsSession;
            accepted = true; sessionConnectedAt=Environment.TickCount64; s.EnableRtcVideoReceive(); status.Text = "Αναμονή εικόνας…";
            lastReceivedAt=lastStatsAt=Environment.TickCount64;receivedFrames=lastImageBytes=0;
            if(reconnect==null){
                RememberConnectedPeer(s.PeerId??hostId);
                homeSize=Size;Size=new Size(1200,800);
                viewerMode=0;
            }
            screen.Visible=true;
            peerLabel.Text=s.HostComputer??("PC "+DeviceDirectory.Format(s.PeerId??hostId));
            monitorTips.SetToolTip(peerLabel,"Κρυπτογραφημένη σύνδεση · "+s.TransportLabel+"\r\n"+s.HostDescription);
            UpdateButtons(); ApplyViewerLayout(); screen.Focus(); timer.Start();
            if(reconnect!=null){
                if(reconnect.SystemRestart){
                    bool support=reconnect.Installation;
                    updateReconnect=null;
                    updatePanel.Clear();
                    desktopPaused.Hide();
                    status.Text="Η σύνδεση επανήλθε.";
                    if(support)ShowSessionNotice(s.HostInstallationMode==true?
                        "Σύνδεση για εγκαταστάσεις":"Κανονική σύνδεση · Δεν δόθηκε έγκριση");
                    StreamTrace.Write($"viewer reconnected installation_request={support}");
                }else if(installed!=null&&installed>=reconnect.Version)
                    FinishRemoteUpdate($"Εγκατάσταση 100% · v{installed} · Η σύνδεση επανήλθε.",UpdatePanelStage.Installed,installed);
                else FinishRemoteUpdate("Η σύνδεση επανήλθε. Η εγκατάσταση της νέας έκδοσης δεν επιβεβαιώθηκε.",UpdatePanelStage.Unconfirmed);
            }
            StartClipboard(s);
            var slot=new LatestDesktopFrame(); latestDesktop=slot;
            using var audio=s.CanEnableAudio?new RemoteAudioPlayback():null;
            viewerAudio=audio;
            if(reconnect==null){
                viewerVolume=100;
                streamOptions=s.LiveTuning?LiveStreamOptions.ForAutomatic():new LiveStreamOptions();
            }
            else {
                streamOptions=streamOptions with {Audio=s.LiveAudio&&streamOptions.Audio};
                audio?.SetVolume(viewerVolume);
                audio?.SetEnabled(streamOptions.Audio);
            }
            RefreshToolbarShortcuts();
            if(s.LiveTuning)await SafeSend(new Packet("streamOptions",StreamOptions:streamOptions));
            if(session!=s)return;
            slot.FrameAvailable=()=>{
                if(s.Token.IsCancellationRequested||presentationSuspended||Interlocked.Exchange(ref presentationPosted,1)!=0)return;
                // Fullscreen and DPI changes can recreate the viewer window.
                nint window=Volatile.Read(ref presentationWindow);
                if(window==0||!PostPresentation(window,PresentFrameMessage,0,0))Interlocked.Exchange(ref presentationPosted,0);
            };
            try { await Task.Run(()=>DesktopViewerStream.RunAsync(s,slot,text=>ReceiveClipboardAsync(s,text),
                (paths,sequence)=>ReceiveClipboardFilesAsync(s,paths,sequence),
                monitors=>InvokeAsync(()=>{
                    if(session!=s||!accepted)return;
                    SetMonitors(monitors);
                    if(reconnect is {Monitor:>0}&&reconnect.Monitor<monitors.Length)_=SelectMonitorAsync(reconnect.Monitor);
                },s.Token),audio,progress=>ReceiveRemoteUpdateAsync(s,progress),
                filePermissionChanged:()=>FilePermissionChangedAsync(s),
                audioPermissionChanged:()=>InvokeAsync(()=>{
                    if(session!=s||!CanControl)return;
                    RefreshToolbarShortcuts();
                    if(streamMenu.Visible)ConfigureStreamMenu(s);
                    ShowSessionNotice("Ο ήχος επιτράπηκε · Πάτησε το ηχείο για ακρόαση");
                },s.Token))); }
            finally { if(ReferenceEquals(viewerAudio,audio))viewerAudio=null;slot.Dispose(); }
            return;
        }
    }

    async Task ApproveAsync()
    {
        if (session is not { Host: true, Authenticated: true } s || accepted) return;
        if(Program.InstallationSession){
            if(closing||s.Token.IsCancellationRequested||string.IsNullOrEmpty(s.PeerId))return;
            RestoreFromTray();
            var choice=MessageBox.Show(this,
                $"Το ID {DeviceDirectory.Format(s.PeerId)} ζητά πλήρη έλεγχο με δικαιώματα διαχειριστή. "+
                "Επιβεβαίωσε το ID με τον χειριστή. Να επιτραπεί η σύνδεση;",
                "FlameDesk · Έγκριση εγκαταστάσεων",MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
            if(session!=s||closing||s.Token.IsCancellationRequested)return;
            if(choice!=DialogResult.Yes){End("Η πρόσβαση απορρίφθηκε.");return;}
            AccessAudit.Record(s.PeerId,"Τοπική έγκριση μίας σύνδεσης διαχειριστή");
        }
        accepted = true; listening = false; lock(inputGate)inputSession=s; UpdateButtons();
        Text = $"{Program.AppName} — ΕΝΕΡΓΟΣ ΑΠΟΜΑΚΡΥΣΜΕΝΟΣ ΧΕΙΡΙΣΜΟΣ";
        status.Text = "Ενεργή πρόσβαση από "+DeviceDirectory.Format(s.PeerId!);
        AccessAudit.Record(s.PeerId,"Έναρξη εισερχόμενης σύνδεσης");
        s.CanAskForInstallation=!Program.InstallationSession&&Configured&&!paused;
        if(s.CanAskForInstallation)BindInstallationRequest(s);
        ShowAccessNotice();
        if(session!=s||!accepted)return;
        StreamTrace.Write($"host windows_client_animations={RemotePointer.ClientAnimationsEnabled() switch {true=>"on",false=>"off",_=>"unknown"}}");
        using var hostProcess=Process.GetCurrentProcess();
        await SafeSend(new Packet("approved",HostComputer:Environment.MachineName,HostUser:Environment.UserName,
            HostWindowsSession:hostProcess.SessionId,AppVersion:Updater.Current.ToString(3),InstallationMode:Program.InstallationSession,InstallationRequest:s.CanAskForInstallation));
        if(session==s){StartClipboard(s);_=directory.CreditAuthenticatedAsync(s);}
    }

    void StartClipboard(Session s)
    {
        if(!s.ClipboardText || !s.Authenticated || session!=s || !accepted)return;
        StreamTrace.Write($"clipboard files enabled_here={allowClipboardFiles} negotiated={s.ClipboardFiles}");
        clipboardBridge=new ClipboardBridge(s,ShowClipboardFileMessage);clipboardTimer.Start();
        if(allowClipboardFiles&&s.ClipboardFileOptIn&&!s.ClipboardFiles)
            _=PublishClipboardFilePermissionAsync(s,notify:false);
    }

    async Task PublishClipboardFilePermissionAsync(Session active,bool notify)
    {
        if(session!=active||!accepted||!allowClipboardFiles)return;
        try{
            bool wasReady=active.ClipboardFiles;
            await active.PublishClipboardFilePermissionAsync();
            if(session!=active||!accepted)return;
            if(!wasReady&&active.ClipboardFiles)RefreshClipboardFilePermission(active,notify:true);
            else if(notify&&!active.ClipboardFiles){
                RefreshClipboardFilePermission(active,notify:false);
                ShowClipboardFileMessage(active.ClipboardFileOptIn?ClipboardBridge.FileSharingWaiting:ClipboardBridge.FileSharingHint);
            }
        }catch(Exception ex) when(ex is IOException or WebSocketException or OperationCanceledException or ObjectDisposedException){
            if(session==active&&!active.Token.IsCancellationRequested)
                End("Η σύνδεση διακόπηκε κατά την ενεργοποίηση των αρχείων.",connectionLost:!active.Host);
        }
    }

    Task FilePermissionChangedAsync(Session active)=>InvokeAsync(()=>{
        if(session==active&&accepted)RefreshClipboardFilePermission(active,notify:active.ClipboardFiles);
    },active.Token);

    void RefreshClipboardFilePermission(Session active,bool notify)
    {
        streamMenu.ConfigureFileClipboard(allowClipboardFiles,active.ClipboardFiles,active.ClipboardFileOptIn,
            ()=>TrySaveClipboardFilePermission(true));
        if(accessNoticeFiles!=null){
            accessNoticeFiles.Enabled=!allowClipboardFiles;
            accessNoticeFiles.Text=active.ClipboardFiles?"Αρχεία · Ενεργά":
                !allowClipboardFiles?"Ενεργοποίηση μεταφοράς αρχείων":
                active.ClipboardFileOptIn?"Αρχεία · Αναμονή άλλου PC":"Αρχεία · Χρειάζεται νέα σύνδεση";
        }
        if(notify){
            StreamTrace.Write("clipboard files enabled during session");
            ShowClipboardFileMessage("Μεταφορά αρχείων ενεργή · Κάνε αντιγραφή στον Explorer");
        }
    }

    async Task ReceiveClipboardAsync(Session s,string text)
    {
        uint? before=null;
        for(int attempt=0;attempt<10;attempt++){
            int result=await InvokeAsync(()=>{
                if(session!=s||!accepted||!s.Authenticated||!s.ClipboardText||clipboardBridge==null||
                    DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive)return -1;
                uint current=ClipboardBridge.GetClipboardSequenceNumber();
                before??=current;
                if(current!=before.Value)return -1;
                return clipboardBridge.TryApplyRemoteText(text,before.Value)?1:0;
            },s.Token);
            if(result==1)return;
            if(result<0)break;
            await Task.Delay(40,s.Token).ConfigureAwait(false);
        }
        throw new IOException("Clipboard text could not be applied.");
    }

    async Task<bool> ReceiveClipboardFilesAsync(Session s,IReadOnlyList<string> paths,uint sequence)
    {
        // Explorer and clipboard managers can hold the OLE clipboard briefly.
        // Retry on the STA without blocking streaming, but never replace a newer copy.
        for(int attempt=0;attempt<12;attempt++){
            int result=await InvokeAsync(()=>{
                if(session!=s||!accepted||!s.Authenticated||!s.ClipboardFiles||
                    DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive||clipboardBridge==null){
                    StreamTrace.Write("clipboard file apply rejected: session or desktop unavailable");
                    return -1;
                }
                if(ClipboardBridge.GetClipboardSequenceNumber()!=sequence){
                    StreamTrace.Write("clipboard file apply rejected: newer destination clipboard");
                    return -1;
                }
                if(!clipboardBridge.TryApplyRemoteFiles(paths,sequence))return 0;
                StreamTrace.Write($"clipboard file apply success count={paths.Count} host={s.Host}");
                ShowClipboardFileMessage(s.Host?"Τα αρχεία είναι έτοιμα για επικόλληση.":"Αρχεία έτοιμα · Ctrl+V στον δικό σου Explorer");
                return 1;
            },s.Token);
            if(result!=0)return result>0;
            await Task.Delay(100,s.Token).ConfigureAwait(false);
        }
        StreamTrace.Write("clipboard file apply failed: Windows clipboard remained busy");
        return false;
    }

    void ShowClipboardFileMessage(string message)
    {
        if(CanControl)ShowSessionNotice(message);
        else status.Text=message;
        if(clipboardNoticeItem!=null){
            clipboardNoticeItem.Text=message;
            clipboardNoticeItem.Available=true;
        }
    }

    void RequestHostFocusReset(Session active)
    {
        if(!IsHandleCreated||active.Token.IsCancellationRequested)return;
        try{
            BeginInvoke((Action)(()=>{
                if(session!=active||!active.Host||!active.Authenticated||!accepted||closing||
                    active.Token.IsCancellationRequested||DesktopAvailabilityCheck.ProbeRaw()!=DesktopAvailability.Interactive)return;
                // Only request activation of our own visible session window. Windows decides focus.
                RestoreAccessNotice();
                StreamTrace.Write("host focus reset requested on local access notice");
            }));
        }catch(InvalidOperationException){}
    }

    void End(string message,bool connectionLost=false)
    {
        if(connectionLost&&accepted&&session is {Host:false,Authenticated:true,PeerKey:{Length:>0} key} active&&
            viewerJoin!=null&&updateReconnect==null&&!closing){
            updateReconnect=new ViewerUpdateReconnect(active,key,ViewerVersion,requestedMonitor,systemRestart:true){Installation=active.AskedForInstallation};
            updateReconnect.Begin(300);
            StreamTrace.Write("viewer reconnect armed after remote connection loss");
        }
        bool hadViewer=session is {Host:false}||IsReconnectingAfterUpdate;
        bool keepViewer=connectionLost&&hadViewer&&!closing&&updateReconnect!=null&&
            (IsReconnectingAfterUpdate||updateReconnect.Source==session);
        if(keepViewer){
            if(!IsReconnectingAfterUpdate)updateReconnect!.Begin();
        }else updateReconnect=null;
        remoteUpdatePending=0;remoteUpdatePercent=null;remoteInstalling=false;remoteUpdateNotice=null;remoteUpdateNoticeUntil=0;
        sessionNotice=null;sessionNoticeUntil=0;sessionConnectedAt=0;
        if(clipboardNoticeItem!=null)clipboardNoticeItem.Available=false;
        if(accepted&&session is {Host:true,Authenticated:true} ended)
            AccessAudit.Record(ended.PeerId,"Λήξη εισερχόμενης σύνδεσης");
        var s=session;
        if(Program.InstallationSession&&accepted&&s is {Host:true}&&!closing){
            // No second connection or elevated background listener.
            paused=true;busy=true;
            BeginInvoke((Action)RequestAppExit);
        }
        if(connectionLost&&!keepViewer&&s is {Host:false,UsingRtc:true,PeerId:{ } peer}){
            failedRtcPeer=peer;retryViaRelayUntil=Environment.TickCount64+120_000;
            message="Η σύνδεση WebRTC έκλεισε. Δοκίμασε ξανά μέσω relay.";
        }
        if(accepted&&s is {Host:true}&&settingsDialog is {IsDisposed:false} dialog&&dialog.IsHandleCreated){
            // A disconnected host must not remain busy behind an unattended modal.
            dialog.BeginInvoke((Action)(()=>{if(!dialog.IsDisposed&&settingsDialog==dialog)dialog.Close();}));
        }
        if(s!=null)EndHostInput(s);
        session = null; accepted = false; listening=false;
        systemActionsMenu.Close();islandMenu.Close();CloseConversation();islandMetrics=null;
        CancelClipboardImagePaste();
        timer.Stop(); clipboardTimer.Stop(); clipboardBridge?.Dispose(); clipboardBridge=null;
        streamMenu.Close();streamMenu.SetDiagnostics(null);
        viewerAudio?.SetEnabled(false);viewerAudio=null;
        keyboardSend=Task.CompletedTask;
        ResetKeyboardLayoutSync();
        moveOwner=null;
        pointerSend=Task.CompletedTask;
        presentationYield.Stop();
        Interlocked.Exchange(ref presentationPosted,0);
        lastInputProbe=0;
        lastHostInputRejected=0;
        lastViewerInputEvent=lastViewerInputBlocked=lastViewerInputSent=0;
        SetMonitors([]);monitorShortcutDown=false;displayedCursor=-1;screen.Cursor=Cursors.Default;
        if(s!=null){
            var cleanup=s.CloseGracefullyAsync();
            disconnecting=disconnecting.IsCompleted?cleanup:Task.WhenAll(disconnecting,cleanup);
        }
        latestDesktop?.Dispose(); latestDesktop=null;
        HideAccessNotice();
        desktopPaused.UpdateBackdrop=keepViewer;
        if(keepViewer){
            if(updateReconnect!.Installation)updatePanel.Clear();
            else updatePanel.Present(UpdatePanelStage.Reconnecting,peerLabel.Text,
                updateReconnect.SystemRestart?null:updateReconnect.Version);
            desktopPaused.SetState(DesktopWaitState.Reconnecting,
                (updateReconnect?.InstallPercent is int installPercent?$"Εγκατάσταση · {installPercent}%\r\n":"")+
                (updateReconnect!.SystemRestart
                    ?updateReconnect.Installation?"Αναμονή τοπικής έγκρισης στο άλλο PC…":"Ο υπολογιστής επανεκκινείται. Περιμένουμε να επανέλθει η σύνδεση…"
                    :UpdateReconnectMessage)+"\r\nEsc για ακύρωση");desktopPaused.Show();
        }else{
            updatePanel.Clear();
            if(fullscreen)ToggleFullscreen();
            if(hadViewer&&WindowState==FormWindowState.Maximized)WindowState=FormWindowState.Normal;
            if(hadViewer&&!homeSize.IsEmpty){Size=homeSize;homeSize=Size.Empty;}
            desktopPaused.Hide();
        }
        Text=Program.AppName;TopMost=false;listening=false;
        latestMove=null;presentedDesktopEpoch=-1;shownDesktopStateEpoch=0;
        screen.Visible=keepViewer;UpdateButtons();ApplyViewerLayout();
        screen.FrameReadyAt=0;screen.RenderWait=screen.RenderDraw=default;
        var im = screen.Image; screen.Image = null; im?.Dispose();
        status.Text=keepViewer?(updateReconnect?.Installation==true?"Αναμονή τοπικής έγκρισης…":UpdateReconnectMessage):message;
        RefreshSessionStatus();
        // A delayed async continuation could post to a torn-down WinForms context.
        // Keep the short retry on the owning form and never arm it in preview mode.
        listenerRetry.Stop();
        if(s is {Host:true}&&servicesStarted&&!paused&&!closing&&!busy&&!Disposing&&!IsDisposed)
            listenerRetry.Start();
    }
}
