using System.Diagnostics;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

internal sealed partial class RemoteForm
{
    async Task JoinAsync()
    {
        if(busy||startupCodecCancel!=null||(session!=null&&!listening)||directory.Id==null)return;
        if(Environment.TickCount64<nextJoinAt){status.Text=$"Προσωρινός περιορισμός · {Math.Ceiling((nextJoinAt-Environment.TickCount64)/1000.0):F0}s";return;}
        var id=Normalize(targetId.Text);
        if(!DeviceDirectory.ValidId(id)||id==directory.Id){status.Text="Γράψε ένα έγκυρο ID άλλου PC.";return;}
        var pass=remotePassword.Text;
        if(pass.Length==0){status.Text="Συμπλήρωσε τον κωδικό του άλλου PC.";remotePassword.Focus();return;}
        if(pass.Length<12){ShowWrongPassword();return;}
        if(listening)End("Σύνδεση…");
        remotePassword.Clear();
        await StartAsync(false,pass,id,relayOnly.Checked);
    }
    void ShowWrongPassword()
    {
        const string message="Έχεις εισαγάγει λάθος κωδικό πρόσβασης. Δοκίμασε ξανά.";
        status.Text=message;
        MessageBox.Show(this,message,"Λάθος κωδικός",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        remotePassword.Focus();remotePassword.SelectAll();
    }
    async Task ListenAsync()
    {
        if(closing||paused||busy||startupCodecCancel!=null||session!=null||directory.Id==null||!Configured||!disconnecting.IsCompleted||Environment.TickCount64<nextListenAt)return;
        await StartAsync(true,localPassword,directory.Id);
    }
    async Task StartAsync(bool asHost,string password,string hostId,bool preferRelay=false)
    {
        if(session!=null||busy||closing)return;
        Session? current=null;
        try {
            if(directory.Id==null||(asHost&&!Configured))return;
            bounds=Screen.PrimaryScreen?.Bounds??throw new Exception("No display.");
            var previousClose=disconnecting;
            long relayStarted=Stopwatch.GetTimestamp();
            string role=asHost?"host":"viewer";
            using var relayDeadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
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
                _=ExpirePendingConnection(current,TimeSpan.FromSeconds(25),
                    "Το άλλο PC δεν ολοκλήρωσε τη σύνδεση. Έλεγξε ότι είναι Online.");
            }
            await ReadLoop(current,password,hostId,preferRelay);
            if(session==current){
                StreamTrace.Write($"connection {role} reached end of stream via {current.TransportLabel} accepted={accepted}");
                End(!asHost&&!accepted
                    ?"Το άλλο PC έκλεισε τη σύνδεση. Έλεγξε τον κωδικό και τα επιτρεπόμενα ID."
                    :!asHost&&current.IsDirect
                        ?"Η απευθείας σύνδεση έκλεισε. Αν επαναληφθεί, δοκίμασε «Σύνδεση μέσω relay»."
                        :"Η σύνδεση τερματίστηκε.");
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
                if(asHost){hostFailures=Math.Min(hostFailures+1,6);nextListenAt=Environment.TickCount64+Math.Min(60000,2000*(1<<hostFailures));}
                StreamTrace.Write($"connection {(asHost?"host":"viewer")} failed status={(int)code} {ex.GetType().Name}");
                End(code==System.Net.HttpStatusCode.Conflict
                    ? (asHost?"Αναμονή λήξης παλιάς σύνδεσης…":"Το άλλο PC είναι απασχολημένο ή δεν είναι ακόμη διαθέσιμο.")
                    :!asHost&&ex is OperationCanceledException?"Ο server δεν απάντησε έγκαιρα. Δοκίμασε ξανά."
                    :!asHost&&ex is WebSocketException?"Το PC δεν είναι διαθέσιμο. Έλεγξε το ID ή δοκίμασε αργότερα."
                    :ex is CryptographicException?"Απορρίφθηκε: λάθος κωδικός ή μη έγκυρη συσκευή.":"Σύνδεση: "+ex.Message);
            }
        }
    }
    async Task ExpirePendingConnection(Session s,TimeSpan delay,string message)
    {
        try{
            await Task.Delay(delay,s.Token);
            if(session==s&&!accepted){
                StreamTrace.Write($"connection {(s.Host?"host":"viewer")} timed out while waiting for approval");
                End(message);
            }
        }catch(OperationCanceledException){}
    }
    async Task ReadLoop(Session s, string password,string hostId,bool preferRelay)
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
                            Quality:qualityMode,StreamV3:true,StreamV4:true,ClipboardText:true,ClipboardImages:true,ClipboardFiles:allowClipboardFiles,
                            MultiMonitor:true,CursorSync:true,VideoH264:viewerVideoAvailable,Avc444:viewerAvc444Available,LiveTuning:true,LiveAudio:true,DesktopStatus:true,LanTransport:!preferRelay,SystemActions:true,RtcTransport:!preferRelay,DirtyTiles:viewerAvc444Available));
                    }
                }
                else throw new CryptographicException("Invalid peer identity.");
                continue;
            }
            if(!s.Host&&!s.Authenticated&&s.IsSignedPasswordRejection(msg.Value.Data)){
                End("Λάθος κωδικός πρόσβασης.");
                ShowWrongPassword();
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
                s.LanCapable=s.StreamV4&&p.LanTransport;
                s.RtcCapable=s.StreamV4&&p.RtcTransport;
                s.SystemActions=s.StreamV4&&p.SystemActions;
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
                    await s.SendAsync(new Packet("auth",BinaryFrames:true,DeltaFrames:true,StreamV2:s.StreamV2,StreamV3:s.StreamV3,StreamV4:s.StreamV4,ClipboardText:s.ClipboardText,MultiMonitor:s.MultiMonitor,CursorSync:s.CursorSync,VideoH264:s.VideoH264,Avc444:s.Avc444,LiveTuning:s.LiveTuning,LiveAudio:s.LiveAudio,
                        WindowsEncoder:s.WindowsEncoder,FfmpegEncoder:s.FfmpegEncoder,HardwareEncoders:s.HardwareEncoders,DesktopStatus:s.DesktopStatus,LanTransport:s.LanCapable,SystemActions:s.SystemActions,RtcTransport:s.RtcCapable,DirtyTiles:s.DirtyTiles,ClipboardImages:s.ClipboardImages,ClipboardFiles:s.ClipboardFiles));
                if(session!=s)return;
                if(!s.VideoH264){
                    End(!s.StreamV4?"Απαιτείται ενημερωμένο FlameSupport και στα δύο PC για H.264."
                        :s.Host?(p.VideoH264?"Ο κωδικοποιητής H.264 δεν είναι διαθέσιμος σε αυτό το PC."
                            :"Ο αποκωδικοποιητής H.264 δεν είναι διαθέσιμος στο άλλο PC.")
                        :viewerVideoAvailable?"Στο άλλο PC, πάτησε Ρυθμίσεις → Εγκατάσταση κωδικοποιητή H.264."
                            :"Ο αποκωδικοποιητής H.264 δεν είναι διαθέσιμος σε αυτό το PC.");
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
                        Rectangle desktop=bounds; int mode=Math.Clamp(p.Quality,0,3);
                        Rectangle[] displays=s.MultiMonitor?Screen.AllScreens.OrderByDescending(x=>x.Primary).ThenBy(x=>x.Bounds.Left).ThenBy(x=>x.Bounds.Top).Take(16).Select(x=>x.Bounds).ToArray():[desktop];
                        if(displays.Length==0)displays=[desktop];
                        await Task.Run(()=>DesktopHostStream.RunAsync(s,displays,mode,(packet,display)=>{
                            lock(inputGate){
                                if(inputSession==s&&!s.Token.IsCancellationRequested&&
                                    DesktopAvailabilityCheck.Read()==DesktopAvailability.Interactive)ApplyInput(packet,display);
                            }
                            return Task.CompletedTask;
                        },text=>ReceiveClipboardAsync(s,text),
                            (bitmap,current)=>ReceiveClipboardImageAsync(s,bitmap,current),
                            (paths,sequence)=>ReceiveClipboardFilesAsync(s,paths,sequence),
                            active=>SetAudioNoticeAsync(s,active)));
                        return;
                    }
                }
                continue;
            }
            if (s.Host || p.Type != "approved" || accepted) throw new InvalidDataException("Unexpected session packet.");
            StreamTrace.Write($"connect viewer approved_ms={Stopwatch.GetElapsedTime(pairedAt).TotalMilliseconds:F2}");
            s.HostComputer=RemoteSystemActions.SafeIdentityText(p.HostComputer);
            s.HostUser=RemoteSystemActions.SafeIdentityText(p.HostUser);
            s.HostWindowsSession=p.HostWindowsSession;
            accepted = true; status.Text = "Αναμονή εικόνας…";
            RememberConnection(s.PeerId??hostId);
            lastReceivedAt=lastStatsAt=Environment.TickCount64;receivedFrames=lastImageBytes=0;
            homeSize=Size; Size = new Size(1200,800); screen.Visible = true;
            peerLabel.Text="PC "+DeviceDirectory.Format(s.PeerId??hostId);
            monitorTips.SetToolTip(peerLabel,"Κρυπτογραφημένη σύνδεση · "+s.TransportLabel+"\r\n"+s.HostDescription);
            viewerMode=0;
            UpdateButtons(); ApplyViewerLayout(); screen.Focus(); timer.Start();
            StartClipboard(s);
            var slot=new LatestDesktopFrame(); latestDesktop=slot;
            using var audio=s.LiveAudio?new RemoteAudioPlayback():null;
            viewerAudio=audio;
            viewerVolume=100;
            streamOptions=s.LiveTuning?LiveStreamOptions.ForAutomatic():new LiveStreamOptions();
            if(s.LiveTuning)await SafeSend(new Packet("streamOptions",StreamOptions:streamOptions));
            if(session!=s)return;
            nint presentationWindow=Handle;
            slot.FrameAvailable=()=>{
                if(s.Token.IsCancellationRequested||presentationSuspended||Interlocked.Exchange(ref presentationPosted,1)!=0)return;
                if(!PostPresentation(presentationWindow,PresentFrameMessage,0,0))Interlocked.Exchange(ref presentationPosted,0);
            };
            try { await Task.Run(()=>DesktopViewerStream.RunAsync(s,slot,text=>ReceiveClipboardAsync(s,text),
                (paths,sequence)=>ReceiveClipboardFilesAsync(s,paths,sequence),
                monitors=>InvokeAsync(()=>{if(session==s&&accepted)SetMonitors(monitors);},s.Token),audio)); }
            finally { if(ReferenceEquals(viewerAudio,audio))viewerAudio=null;slot.Dispose(); }
            return;
        }
    }

    async Task ApproveAsync()
    {
        if (session is not { Host: true, Authenticated: true } s || accepted) return;
        accepted = true; listening = false; lock(inputGate)inputSession=s; UpdateButtons();
        Text = "FlameSupport — ΕΝΕΡΓΟΣ ΑΠΟΜΑΚΡΥΣΜΕΝΟΣ ΧΕΙΡΙΣΜΟΣ";
        status.Text = "Ενεργή πρόσβαση από "+DeviceDirectory.Format(s.PeerId!);
        ShowAccessNotice();
        StreamTrace.Write($"host windows_client_animations={RemotePointer.ClientAnimationsEnabled() switch {true=>"on",false=>"off",_=>"unknown"}}");
        using var hostProcess=Process.GetCurrentProcess();
        await SafeSend(new Packet("approved",HostComputer:Environment.MachineName,HostUser:Environment.UserName,HostWindowsSession:hostProcess.SessionId));
        if(session==s){StartClipboard(s);_=directory.CreditAuthenticatedAsync(s);}
    }

    void StartClipboard(Session s)
    {
        if(!s.ClipboardText || !s.Authenticated || session!=s || !accepted)return;
        clipboardBridge=new ClipboardBridge(s,ShowClipboardFileMessage);clipboardTimer.Start();
    }

    Task ReceiveClipboardAsync(Session s,string text) => InvokeAsync(()=>{
        if(session==s && accepted && s.ClipboardText)clipboardBridge?.ApplyRemote(text);
    },s.Token);

    Task<bool> ReceiveClipboardFilesAsync(Session s,IReadOnlyList<string> paths,uint sequence) => InvokeAsync(()=>{
        if(session!=s||!accepted||!s.Authenticated||!s.ClipboardFiles||
            DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive||
            clipboardBridge?.TryApplyRemoteFiles(paths,sequence)!=true)return false;
        ShowClipboardFileMessage("Τα αρχεία είναι έτοιμα για επικόλληση.");
        return true;
    });

    void ShowClipboardFileMessage(string message)
    {
        if(CanControl&&screen.ContainsFocus)ShowClipboardImageMessage(message);
        else appTray?.ShowBalloonTip(3500,"FlameSupport",message,ToolTipIcon.Info);
    }

    void End(string message)
    {
        var s = session; session = null; accepted = false; listening=false;
        systemActionsMenu.Close();
        CancelClipboardImagePaste();
        timer.Stop(); clipboardTimer.Stop(); clipboardBridge?.Dispose(); clipboardBridge=null;
        streamMenu.Close();streamMenu.SetDiagnostics(null);
        viewerAudio?.SetEnabled(false);viewerAudio=null;
        keyboardSend=Task.CompletedTask;
        lastInputProbe=0;
        SetMonitors([]);monitorShortcutDown=false;displayedCursor=-1;screen.Cursor=Cursors.Default;
        lock(inputGate){inputSession=null;ReleaseInput();}
        if(s!=null)disconnecting=Task.WhenAll(disconnecting,s.CloseGracefullyAsync());
        latestDesktop?.Dispose(); latestDesktop=null;
        HideAccessNotice();
        if (fullscreen) ToggleFullscreen();
        if (s is {Host:false} && WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        Text = "FlameSupport"; TopMost = false; listening = false;
        latestMove=null;if(s is {Host:false}&&!homeSize.IsEmpty){Size=homeSize;homeSize=Size.Empty;}
        presentedDesktopEpoch=-1;shownDesktopStateEpoch=0;desktopPaused.Hide();
        screen.Visible = false; UpdateButtons(); ApplyViewerLayout();
        screen.FrameReadyAt=0;screen.RenderWait=screen.RenderDraw=default;
        var im = screen.Image; screen.Image = null; im?.Dispose();
        status.Text = message;
        if(s is {Host:true}&&!paused&&!closing&&!busy)_=ReconnectListenerAsync();
    }

    async Task ReconnectListenerAsync()
    {
        await disconnecting;
        await Task.Delay(250);
        if(!closing&&!paused&&!busy&&session==null)await ListenAsync();
    }
}
