using System.Diagnostics;
using System.Net.WebSockets;

internal static class DesktopHostStream
{
    internal const int MaxSourceRetries=4;
    // All capture, encoding, socket I/O and ACK bookkeeping happen on background threads.
    internal static async Task RunAsync(Session s,Rectangle[] displays,int initialMode,Func<Packet,Rectangle,Func<bool>,Task<bool>> input,
        Func<string,Task> clipboard,Func<Bitmap,Func<bool>,Task<bool>> pasteImage,
        Func<IReadOnlyList<string>,uint,Task<bool>> pasteFiles,Func<bool,Task> audioStatus,
        Func<DesktopAvailability>? probeDesktop=null,Func<Packet,Func<bool>,Task>? updateApp=null,Func<Task>? filePermissionChanged=null,
        Func<bool?>? lockHint=null,Func<Func<bool>,Task<bool>>? localReview=null,
        Func<Func<bool>,Action,CancellationToken,Task<WindowsCheckReport>>? windowsChecks=null)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(s.Token);
        var token=stop.Token;
        probeDesktop??=DesktopAvailabilityCheck.Read;
        lockHint??=WindowsSessionLock.IsLocked;
        var flow=new DesktopFrameWindow();
        var upload=new ScreenUploadBudget(s.IsDirectLan);
        var engine=s.HasRtcVideoLane?new DesktopStreamEngine():null;
        var desktopGate=new DesktopSessionGate();
        int mode=initialMode,videoRestart=0;
        long lastInputAt=0,lastActionAt=0,lastMotionAt=0;
        var options=s.LiveTuning?LiveStreamOptions.ForProfile(initialMode):new LiveStreamOptions();
        var selection=new MonitorSelection(0,0);
        if(s.MultiMonitor)await s.SendAsync(new Packet("monitors",Monitors:displays.Select((r,i)=>new MonitorInfo(i,r.Width,r.Height)).ToArray())).WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
        // Only the capture worker changes desktop epochs. The dialog cannot
        // open until it has paused capture and invalidated every prior input.
        TaskCompletionSource<bool>? reviewPause=null;
        async Task CheckWindows(int epoch)
        {
            var pause=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Resume()=>Interlocked.CompareExchange(ref reviewPause,null,pause);
            bool Current()=>!token.IsCancellationRequested&&s.Authenticated&&s.WindowsChecks&&
                ReferenceEquals(Volatile.Read(ref reviewPause),pause)&&
                desktopGate.State is {Available:false} state&&state.Epoch==epoch+1&&
                probeDesktop()==DesktopAvailability.Interactive;
            var result=new WindowsCheckReport(CheckOutcome.Unavailable);
            try{
                Volatile.Write(ref reviewPause,pause);
                if(await pause.Task.WaitAsync(TimeSpan.FromSeconds(5),token).ConfigureAwait(false)&&Current())
                    result=await windowsChecks!(Current,Resume,token).ConfigureAwait(false);
            }catch(OperationCanceledException)when(token.IsCancellationRequested){return;}
            catch(Exception ex){StreamTrace.Write("Windows checks unavailable: "+ex.GetType().Name);}
            finally{Resume();}
            if(!token.IsCancellationRequested){
                try{await s.SendAsync(new Packet("windowsCheckResult",CheckReport:result)).ConfigureAwait(false);}
                catch(Exception ex){StreamTrace.Write("Windows checks result unavailable: "+ex.GetType().Name);}
            }
        }
        async Task Read()
        {
            long lastLog=Environment.TickCount64;
            TimingSamples acknowledgments=default;
            using var clip=new ClipboardWire();
            using var images=new ClipboardImageReceiver();
            using var files=new ClipboardFileInbox(s,(paths,sequence)=>desktopGate.State.Available
                ?pasteFiles(paths,sequence):Task.FromResult(false),token);
            // Clipboard/OLE may stall the STA. Never gate input or frame ACKs on it.
            using var clipboardUpdates=new LatestViewerClipboard(clipboard,token);
            Task? inputEcho=null, imagePaste=null;
            Task<bool>? clipboardApplied=null;
            long lastEcho=0,lastInputRejected=0,lastInputReceived=0,lastInputApplied=0,lastInputFailed=0;
            bool requestedVideoRestart=false;
            long nextReview=0,nextCheck=0;
            Task? checking=null;
            while(!token.IsCancellationRequested){
                if(inputEcho is {IsCompleted:true}){await inputEcho.ConfigureAwait(false);inputEcho=null;}
                var message=await s.ReceiveAsync(token).ConfigureAwait(false);
                if(message==null)return;
                if(message.Value.Type!=WebSocketMessageType.Binary)throw new InvalidDataException();
                var payload=s.OpenPayload(message.Value.Data);
                if(payload[0]==ClipboardWire.Marker){
                    if(!s.ClipboardText)throw new InvalidDataException();
                    var text=clip.Add(payload);if(text!=null)clipboardApplied=clipboardUpdates.Post(text);
                    continue;
                }
                if(payload[0]==ClipboardImagePart.FileMarker){
                    await files.AcceptAsync(payload).ConfigureAwait(false);
                    continue;
                }
                if(payload[0]==ClipboardImagePart.Marker){
                    if(!s.ClipboardImages)throw new InvalidDataException("Clipboard images were not negotiated.");
                    var part=ClipboardImagePart.Read(payload,s.IsDirect);
                    var png=images.Add(part);
                    if(png==null){
                        if(part.WantsReceipt)await ReplyToImage(part.Id,part.End).ConfigureAwait(false);
                    }else if(imagePaste is {IsCompleted:false}){
                        await ReplyToImage(part.Id,-1).ConfigureAwait(false);
                    }else{
                        // Decoding and clipboard access must not delay input or frame ACKs.
                        imagePaste=DecodeAndPaste(part,png);
                    }
                    continue;
                }
                var packet=System.Text.Json.JsonSerializer.Deserialize<Packet>(payload)??throw new InvalidDataException();
                if(packet.Type==Session.ClipboardFilePermissionType){
                    if(s.ReceiveClipboardFilePermission()&&filePermissionChanged!=null)
                        await filePermissionChanged().ConfigureAwait(false);
                }else if(packet.Type=="clipboardFilesAck"){
                    if(!s.ClipboardFiles||packet.ClipboardImageResult is not { } receipt)throw new InvalidDataException();
                    s.AcknowledgeClipboardFiles(receipt);
                }else if(packet.Type=="frameAck"){
                    long now=Environment.TickCount64;
                    long delay=flow.Ack(now,out long sentAt,out int receivedBytes);
                    if(receivedBytes==0)continue;
                    if(engine==null)upload.Acknowledge(now,receivedBytes,Math.Max(0,delay-flow.BaseDelay));
                    acknowledgments.Add(Stopwatch.GetElapsedTime(sentAt).TotalMilliseconds);
                    if(now-lastLog>=1000){
                        lastLog=now;
                        StreamTrace.Write($"pipeline host ack count={acknowledgments.Count} ack_rtt_ms={acknowledgments.Take()} pending={flow.Pending}");
                    }
                }else if(packet.Type=="videoDefaults"&&s.LiveTuning){
                    Interlocked.Exchange(ref videoRestart,2);
                }else if(packet.Type=="videoFallback"){
                    if(packet.Quality!=VideoWire.RetryFps)throw new IOException("Το άλλο PC δεν μπόρεσε να αποκωδικοποιήσει το H.264.");
                    if(!requestedVideoRestart||s.LiveTuning){
                        requestedVideoRestart=true;
                        Interlocked.Exchange(ref videoRestart,1);
                    }
                }
                else if(packet.Type=="windowsCheckRequest"){
                    if(windowsChecks==null||!s.Host||!s.WindowsChecks||!s.Authenticated||!s.DesktopStatus)continue;
                    long now=Environment.TickCount64;
                    if(checking is {IsCompleted:false}||now<nextCheck){
                        await s.SendAsync(new Packet("windowsCheckResult",CheckReport:new(CheckOutcome.Busy))).ConfigureAwait(false);
                        continue;
                    }
                    // Release held keys in receive order before any local dialog can be shown.
                    bool Ready()=>!token.IsCancellationRequested&&desktopGate.AllowsInput(packet.DesktopEpoch,true)
                        &&probeDesktop()==DesktopAvailability.Interactive;
                    var display=displays[Volatile.Read(ref selection).Index];
                    if(!Ready()||!await input(new Packet("release"),display,Ready).ConfigureAwait(false)||!Ready()){
                        await s.SendAsync(new Packet("windowsCheckResult",CheckReport:new(CheckOutcome.Unavailable))).ConfigureAwait(false);
                        continue;
                    }
                    nextCheck=now+LocalReviewNotice.CooldownMs;
                    // Never block frame acknowledgments or disconnection on a human response.
                    checking=CheckWindows(packet.DesktopEpoch);
                }
                else if(Volatile.Read(ref reviewPause)!=null&&
                    (packet.Type is "localReviewRequest" or "appUpdateRequest" or "appUpdateReady" or
                    "keyboardLayoutRequest" or "move" or "down" or "up" or "wheel" or "keyDown" or "keyUp"||
                    RemoteSystemActions.IsPowerAction(packet.Type)))continue;
                else if(packet.Type=="localReviewRequest"){
                    // Notification only. No command, supplied text, or privilege change.
                    if(!s.LocalReview||!s.Authenticated||!s.Host||!s.DesktopStatus||localReview==null)continue;
                    long now=Environment.TickCount64;
                    if(now<nextReview)continue;
                    nextReview=now+LocalReviewNotice.CooldownMs;
                    bool Current()=>!token.IsCancellationRequested&&desktopGate.AllowsInput(packet.DesktopEpoch,true)
                        &&probeDesktop()==DesktopAvailability.Interactive;
                    bool shown=Current()&&await localReview(Current).ConfigureAwait(false);
                    await s.SendAsync(new Packet(shown?"localReviewShown":"localReviewUnavailable")).ConfigureAwait(false);
                }
                else if(packet.Type is "appUpdateRequest" or "appUpdateReady"){
                    if(s.RemoteUpdates&&s.Authenticated&&packet.UpdateRequestId>0&&updateApp!=null)
                        await updateApp(packet,()=>desktopGate.AllowsInput(packet.DesktopEpoch,s.DesktopStatus)&&
                            probeDesktop()==DesktopAvailability.Interactive).ConfigureAwait(false);
                }
                else if(packet.Type=="streamOptions"&&s.LiveTuning&&packet.StreamOptions is { } requested){
                    var next=requested.Normalize();
                    Volatile.Write(ref options,next with {Audio=s.LiveAudio&&next.Audio});
                }
                else if(s.SystemActions&&RemoteSystemActions.IsPowerAction(packet.Type)){
                    if(!desktopGate.AllowsInput(packet.DesktopEpoch,s.DesktopStatus)||probeDesktop()!=DesktopAvailability.Interactive){
                        await s.SendAsync(new Packet("systemActionResult",SystemActionError:"Η επιφάνεια εργασίας δεν είναι διαθέσιμη.")).ConfigureAwait(false);
                        continue;
                    }
                    string action=packet.Type=="restartPC"?"Επανεκκίνηση":"Τερματισμός";
                    AccessAudit.Record(s.PeerId,action+" · αίτημα");
                    string? error=await RemoteSystemActions.ExecuteAsync(packet.Type,token).ConfigureAwait(false);
                    AccessAudit.Record(s.PeerId,action+(error==null?" · αποδοχή από Windows":" · αποτυχία"));
                    await s.SendAsync(new Packet("systemActionResult",SystemActionError:error)).ConfigureAwait(false);
                }
                else if(packet.Type=="keyboardLayoutRequest"){
                    var current=Volatile.Read(ref selection);
                    if(s.KeyboardLayoutSync&&s.Authenticated&&KeyboardLayouts.Valid(packet.KeyboardLayout)){
                        bool CurrentLayoutRequest()=>!token.IsCancellationRequested&&
                            desktopGate.AllowsInput(packet.DesktopEpoch,s.DesktopStatus);
                        if(CurrentLayoutRequest())
                            await input(packet,displays[current.Index],CurrentLayoutRequest).ConfigureAwait(false);
                    }
                }
                else if(packet.Type=="quality") Interlocked.Exchange(ref mode,Math.Clamp(packet.Quality,0,3));
                else if(packet.Type=="monitorSelect" && s.MultiMonitor){
                    var current=Volatile.Read(ref selection);
                    if(packet.Monitor>=0&&packet.Monitor<displays.Length&&packet.MonitorEpoch>current.Epoch){
                        await input(new Packet("release"),displays[current.Index],
                            ()=>!token.IsCancellationRequested&&desktopGate.State.Available).ConfigureAwait(false);
                        Volatile.Write(ref selection,new MonitorSelection(packet.Monitor,packet.MonitorEpoch));
                    }
                }else {
                    var current=Volatile.Read(ref selection);
                    bool userInput=packet.Type is "move" or "down" or "up" or "wheel" or "keyDown" or "keyUp";
                    if(userInput){
                        long now=Environment.TickCount64;
                        if(lastInputReceived==0||now-lastInputReceived>=2000){
                            lastInputReceived=now;
                            StreamTrace.Write($"host input received via {s.TransportLabel}");
                        }
                    }
                    bool CurrentInput() => !token.IsCancellationRequested&&
                        desktopGate.AllowsInput(packet.DesktopEpoch,s.DesktopStatus)&&
                        (!s.MultiMonitor||packet.Type=="release"||
                            packet.MonitorEpoch==Volatile.Read(ref selection).Epoch);
                    if(CurrentInput()){
                        if(packet.Type is "move" or "down" or "up" or "wheel" or "keyDown" or "keyUp"){
                            long occurred=Environment.TickCount64;
                            Interlocked.Exchange(ref lastInputAt,occurred);
                            if(packet.Type!="move")Interlocked.Exchange(ref lastActionAt,occurred);
                        }
                        if(packet.Type=="keyDown"&&packet.Key==(int)Keys.V&&clipboardApplied is { } apply){
                            // Only a possible paste waits for its preceding clipboard
                            // write. Ordinary input and streaming ACKs never wait on OLE.
                            clipboardApplied=null;
                            bool ready=false;
                            try{ready=await apply.WaitAsync(TimeSpan.FromMilliseconds(650),token).ConfigureAwait(false);}
                            catch(TimeoutException){}
                            if(!ready&&packet.ClipboardPaste){
                                StreamTrace.Write("clipboard paste skipped: destination not ready");
                                continue;
                            }
                            if(!desktopGate.AllowsInput(packet.DesktopEpoch,s.DesktopStatus)||
                                probeDesktop()!=DesktopAvailability.Interactive)continue;
                        }
                        bool applied=await input(packet,displays[current.Index],CurrentInput).ConfigureAwait(false);
                        // Do not acknowledge motion rejected by the local desktop check.
                        long now=Environment.TickCount64;
                        if(userInput&&applied&&(lastInputApplied==0||now-lastInputApplied>=2000)){
                            lastInputApplied=now;
                            StreamTrace.Write("host input submitted");
                        }else if(userInput&&!applied&&(lastInputFailed==0||now-lastInputFailed>=2000)){
                            lastInputFailed=now;
                            StreamTrace.Write("host input dispatch rejected");
                        }
                        if(applied&&packet.Type=="move")Interlocked.Exchange(ref lastMotionAt,now);
                        if(applied&&packet.Type=="move"&&packet.InputStamp>0&&inputEcho==null&&now-lastEcho>=150){
                            lastEcho=now;
                            inputEcho=s.SendAsync(new Packet("inputAck",InputStamp:packet.InputStamp));
                        }
                    }else if(packet.Type is "move" or "down" or "up" or "wheel" or "keyDown" or "keyUp"){
                        long now=Environment.TickCount64;
                        if(lastInputRejected==0||now-lastInputRejected>=2000){
                            lastInputRejected=now;
                            var state=desktopGate.State;
                            StreamTrace.Write($"host input rejected by stream gate available={state.Available} frame_ready={desktopGate.AllowsInput(state.Epoch,true)} desktop_epoch={state.Epoch}/{packet.DesktopEpoch} monitor_epoch={current.Epoch}/{packet.MonitorEpoch}");
                        }
                    }
                }
            }
        }

        Task ReplyToImage(int id,int bytes) =>
            s.SendAsync(new Packet("clipboardImageAck",ClipboardImageResult:new ClipboardImageReceipt(id,bytes)));

        async Task DecodeAndPaste(ClipboardImagePart part,byte[] png)
        {
            bool CurrentDesktop() => !token.IsCancellationRequested &&
                desktopGate.AllowsInput(part.DesktopEpoch,s.DesktopStatus) &&
                (!s.MultiMonitor||part.MonitorEpoch==Volatile.Read(ref selection).Epoch);
            bool pasted=false;
            try{
                if(CurrentDesktop()){
                    using var image=await Task.Run(()=>ClipboardImageCodec.Decode(png),token).ConfigureAwait(false);
                    if(image!=null&&CurrentDesktop())
                        pasted=await pasteImage(image,CurrentDesktop).ConfigureAwait(false);
                }
            }catch(Exception ex){
                if(token.IsCancellationRequested)return;
                StreamTrace.Write($"Clipboard image paste failed: {ex.GetType().Name}");
            }
            if(!token.IsCancellationRequested){
                try{await ReplyToImage(part.Id,pasted?png.Length:-1).ConfigureAwait(false);}
                catch(Exception){/* The session reader handles connection loss. */}
            }
        }

        async Task Send()
        {
            using var video=new MfDesktopCapture();
            var encoders=new SessionEncoders(s.WindowsEncoder,s.FfmpegEncoder,s.Avc444,s.HardwareEncoders);
            using var audio=s.LiveAudio?new RemoteAudioCapture():null;
            var userVideo=Volatile.Read(ref options);
            var activeVideo=userVideo;
            // Video state excludes audio so audio toggles never restart the encoder.
            userVideo=userVideo with {Audio=false};activeVideo=userVideo;
            bool audioWanted=false,audioActive=false,restored=false;
            Task? audioOutgoing=null;
            long nextAudio=0,lastStats=0,lastVideo=0,lastIdle=0;
            int sentGeneration=0;
            var pacer=new CapturePacer();
            using var captureWait=new CaptureWait(token);
            bool videoAt60=true,tilesEnabled=s.DirtyTiles&&s.IsDirect;
            long lastAdapt=Environment.TickCount64;
            long reportAt=lastAdapt;
            long sentBytes=0,lastSentAt=0,flowWaitTicks=0;
            int idlePolls=0,emptyEncodes=0,gdiProbes=0,tileFrames=0;
            TimingSamples sendGap=default;
            TimingSamples setup=default,copy=default,prepare=default,encode=default,queue=default,send=default;
            using var cpu=new StreamCpuMeter();
            using var resources=new ProcessResourceMonitor();
            cpu.Sample();
            string? lastBackend=null;
            // Begin Auto at a conservative bitrate, then ramp up when the connection proves healthy.
            int adaptive=0,cost=0,previousMode=initialMode;
            Task? outgoing=null,cursorOutgoing=null;
            long engineSendStarted=0;
            int sentEpoch=-1,sourceRetries=0;
            int lastCursor=-1,lastCursorEpoch=-1;
            long lastCursorPoll=0,nextDesktopProbe=0;
            uint lastKeyboardLayout=0;
            long lastLayoutPoll=0,lastLayoutReport=0;
            LiveHostStats? latestStats=null;
            Task? statsOutgoing=null;
            DesktopControlState? lastNotice=null;
            long nextNoticeCheck=0;
            async Task SendNotice(DesktopControlState notice,long now){
                await s.SendAsync(new Packet("desktopState",DesktopState:notice))
                    .WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
                lastNotice=notice;
                nextNoticeCheck=now+600;
            }
            async Task ObserveDesktop(DesktopAvailability availability,long now){
                var pending=Volatile.Read(ref reviewPause);
                bool localApproval=pending!=null&&availability==DesktopAvailability.Interactive;
                if(localApproval)availability=DesktopAvailability.Unknown;
                DesktopControlState Describe(DesktopControlState state)=>localApproval
                    ?state with {Reason=DesktopPauseReason.LocalApproval}:state.DescribePause(availability,lockHint());
                nextDesktopProbe=now+120;
                if(desktopGate.Observe(availability,now) is not { } desktopState){
                    // Lock notifications may lag the first pause. Only update the
                    // viewer's text. Never reset video or mutate desktop readiness.
                    if(s.PauseNoticeUpdates&&lastNotice is {Available:false} previous&&
                        availability!=DesktopAvailability.Interactive&&now>=nextNoticeCheck){
                        nextNoticeCheck=now+600;
                        var correction=Describe(previous);
                        if(correction.IsPauseCorrectionFor(previous))
                            await SendNotice(correction,now).ConfigureAwait(false);
                    }
                    return;
                }
                flow.SetDesktopAvailable(desktopState.Available,now);
                if(availability==DesktopAvailability.Protected)sourceRetries=0;
                if(outgoing!=null){await outgoing.ConfigureAwait(false);outgoing=null;}
                video.Reset();
                Interlocked.Exchange(ref lastMotionAt,0);
                Interlocked.Exchange(ref latestStats,null);
                sentEpoch=-1;
                lastVideo=lastIdle=lastSentAt=0;
                cost=0;
                if(desktopState.Available&&desktopState.Epoch>1)
                    video.VerifyAfterResume(Environment.TickCount64);
                lastCursor=lastCursorEpoch=-1;
                lastKeyboardLayout=0;lastLayoutReport=0;
                if(desktopState.Available){
                    var currentDisplay=Volatile.Read(ref selection);
                    await input(new Packet("release"),displays[currentDisplay.Index],
                        ()=>!token.IsCancellationRequested&&desktopGate.State==desktopState).ConfigureAwait(false);
                }else if(audio!=null){
                    audio.SetEnabled(false);
                    audioWanted=false;
                }
                if(s.DesktopStatus){
                    var notice=desktopState.Available?desktopState:Describe(desktopState);
                    await SendNotice(notice,now).ConfigureAwait(false);
                }
                pending?.TrySetResult(localApproval&&!desktopState.Available);
                if(!desktopState.Available&&audioActive){
                    audioActive=false;
                    await audioStatus(false).ConfigureAwait(false);
                }
                StreamTrace.Write($"host desktop available={desktopState.Available} epoch={desktopState.Epoch} probe={availability}");
            }
            StreamTrace.Write($"host started path={s.TransportLabel} engine={(engine!=null?DesktopStreamEngine.Name:"legacy")} split_video={s.HasRtcVideoLane} version={Updater.Current.ToString(3)}");
            while(!token.IsCancellationRequested){
                if(outgoing is {IsCompleted:true}){await outgoing.ConfigureAwait(false);outgoing=null;}
                if(cursorOutgoing is {IsCompleted:true}){await cursorOutgoing.ConfigureAwait(false);cursorOutgoing=null;}
                if(audioOutgoing is {IsCompleted:true}){await audioOutgoing.ConfigureAwait(false);audioOutgoing=null;}
                if(statsOutgoing is {IsCompleted:true}){await statsOutgoing.ConfigureAwait(false);statsOutgoing=null;}
                long now=Environment.TickCount64;
                if(now>=nextDesktopProbe||flow.Expired(now)){
                    await ObserveDesktop(probeDesktop(),now).ConfigureAwait(false);
                    if(engine==null)upload.ObserveAckWait(now,flow.AckAge(now),flow.BaseDelay);
                }
                if(flow.Expired(now))throw new IOException("Δεν επιβεβαιώνονται τα frames.");
                if(!desktopGate.State.Available){
                    await Task.Delay(TimeSpan.FromMilliseconds(120),token).ConfigureAwait(false);
                    continue;
                }
                if(statsOutgoing==null&&
                    Interlocked.Exchange(ref latestStats,null) is { } stats){
                    statsOutgoing=s.SendAsync(new Packet("streamStats",StreamStats:stats))
                        .WaitAsync(TimeSpan.FromSeconds(10),token);
                }
                var requested=Volatile.Read(ref options);
                if(audio!=null){
                    if(audioWanted!=requested.Audio){audioWanted=requested.Audio;audio.SetEnabled(audioWanted);}
                    bool transmitting=audioWanted&&audio.IsActive;
                    if(transmitting!=audioActive){audioActive=transmitting;await audioStatus(audioActive).ConfigureAwait(false);}
                    long audioClock=Stopwatch.GetTimestamp();
                    if(audioOutgoing==null&&audioClock>=nextAudio&&audio.Take() is { } packet){
                        nextAudio=Math.Max(nextAudio+Stopwatch.Frequency/50,audioClock-Stopwatch.Frequency/100);
                        audioOutgoing=s.SendAudioAsync(packet);
                    }
                }
                var videoOnly=requested.Audio?requested with {Audio=false}:requested;
                if(videoOnly!=userVideo){
                    if(activeVideo.BitrateKbps!=videoOnly.BitrateKbps||activeVideo.Adaptive!=videoOnly.Adaptive)video.ResetCodec();
                    userVideo=activeVideo=videoOnly;
                    adaptive=0;lastAdapt=now;
                    restored=false;videoAt60=true;
                }
                if(s.CursorSync&&cursorOutgoing==null&&now-lastCursorPoll>=25){
                    lastCursorPoll=now;var cursorSelection=Volatile.Read(ref selection);
                    int kind=RemoteCursor.ReadKind();
                    if(kind!=lastCursor||cursorSelection.Epoch!=lastCursorEpoch){
                        lastCursor=kind;lastCursorEpoch=cursorSelection.Epoch;
                        cursorOutgoing=s.SendAsync(new Packet("cursor",CursorKind:kind,MonitorEpoch:cursorSelection.Epoch));
                    }
                }
                if(s.KeyboardLayoutSync&&cursorOutgoing==null&&now-lastLayoutPoll>=200){
                    lastLayoutPoll=now;
                    uint layout=probeDesktop()==DesktopAvailability.Interactive?KeyboardLayouts.ReadForeground():0;
                    if(KeyboardLayouts.Valid(layout)&&(layout!=lastKeyboardLayout||now-lastLayoutReport>=1000)){
                        lastKeyboardLayout=layout;lastLayoutReport=now;
                        cursorOutgoing=s.SendAsync(new Packet("keyboardLayoutState",KeyboardLayout:layout,
                            DesktopEpoch:desktopGate.State.Epoch));
                    }
                }
                if(s.LiveTuning&&lastVideo!=0&&outgoing==null&&cursorOutgoing==null&&flow.Pending==0&&
                    now-lastVideo>=1500&&now-lastIdle>=1500){
                    lastIdle=now;
                    cursorOutgoing=s.SendAsync(new Packet("streamIdle"));
                }
                int selected=activeVideo.IsAutomatic?0:Volatile.Read(ref mode);
                if(selected!=previousMode){previousMode=selected;adaptive=0;}
                if(engine==null&&selected==0&&activeVideo.Adaptive&&now-lastAdapt>=1800&&flow.Delay>0){
                    if(flow.ExcessDelay>80||cost>42)adaptive=Math.Max(0,adaptive-1);
                    else if(flow.ExcessDelay<20&&cost<20)adaptive=Math.Min(2,adaptive+1);
                    lastAdapt=now;
                }
                int restart=Interlocked.Exchange(ref videoRestart,0);
                if(restart!=0){
                    if(restart==2){activeVideo=new LiveStreamOptions();restored=true;}
                    StreamTrace.Write(restart==2?"H264 viewer requested default settings":"H264 host retry at 30 FPS requested by viewer");
                    videoAt60=false;tilesEnabled=false;
                    video.ResetCodec();
                }
                var current=Volatile.Read(ref selection);
                Rectangle desktop=displays[current.Index];
                var (backend,chroma444)=s.LiveTuning
                    ?encoders.Select(activeVideo,constrainedPath:!s.IsDirect)
                    :(s.UseFfmpeg?H264Backend.X264:H264Backend.Windows,s.Avc444);
                if(s.LiveTuning&&engine==null)
                    upload.ConfigureProfile(activeVideo.BitrateKbps==0?4200:activeVideo.BitrateKbps,
                        activeVideo.Profile==3,s.IsDirect,now);
                var videoSpec=activeVideo.SelectVideo(selected,engine!=null?2:adaptive,s.LiveTuning?0:flow.CongestionDelay,desktop.Size,backend==H264Backend.X264,!videoAt60);
                if(engine!=null){
                    // Complete the previous frame before applying a new profile.
                    if(outgoing==null)engine.Configure(videoSpec.Bitrate,DesktopStreamEngine.ClockMs);
                    videoSpec=engine.FitEncoder(videoSpec);
                }else videoSpec=upload.FitEncoder(videoSpec,now);
                int fps=engine!=null?engine.CaptureFps(videoSpec.Fps,cost):
                    activeVideo.Adaptive||activeVideo.Profile==1?pacer.TargetFps(videoSpec.Fps,now,flow.CongestionDelay,cost):videoSpec.Fps;
                long period=(Stopwatch.Frequency+fps-1)/fps;
                bool response=engine==null&&(activeVideo.IsAutomatic||activeVideo.Profile==1);
                bool sending=outgoing is {IsCompleted:false};
                bool readyToCapture=engine!=null
                    ?engine.CanPrepare(DesktopStreamEngine.ClockMs,sending,
                        sending?DesktopStreamEngine.ClockMs-engineSendStarted:0,s.RtcVideoBackpressured,cost)
                        &&flow.CanCaptureFor(false,fps,now)
                    :flow.CanCaptureFor(response,fps,now)&&flow.CanPrepare(sending,response);
                if(!readyToCapture){
                    long blocked=Stopwatch.GetTimestamp();
                    await captureWait.WaitAsync().ConfigureAwait(false);
                    Interlocked.Add(ref flowWaitTicks,Stopwatch.GetTimestamp()-blocked);
                    continue;
                }
                long captureStarted=Stopwatch.GetTimestamp();
                if(!pacer.TryStart(captureStarted,period)){
                    await captureWait.WaitAsync(pacer.Remaining(captureStarted)).ConfigureAwait(false);continue;
                }
                var beforeCapture=probeDesktop();
                if(beforeCapture!=DesktopAvailability.Interactive){
                    await ObserveDesktop(beforeCapture,Environment.TickCount64).ConfigureAwait(false);
                    continue;
                }
                bool switched=current.Epoch!=sentEpoch;
                long lastInput=Interlocked.Read(ref lastInputAt);
                bool interacting=lastInput!=0&&now-lastInput<750;
                video.VerifyHover(Interlocked.Read(ref lastMotionAt));
                List<VideoFrame>? frames;
                DesktopAvailability failedDesktop=DesktopAvailability.Interactive;
                try{
                    bool roomForDetail=outgoing==null&&flow.Pending==0;
                    // Bound optional bytes to about 80 ms of upload when piggybacking
                    // on a change. Pointer movement alone does not pause detail.
                    long lastAction=Interlocked.Read(ref lastActionAt);
                    bool quiet=lastAction==0||now-lastAction>=180;
                    // During interaction, send changed pixels first. Optional
                    // lossless refinement resumes as soon as the desktop settles.
                    bool refineStillImage=roomForDetail&&quiet;
                    int extraDetailLimit=refineStillImage?Math.Min(ScreenUploadBudget.RecordBytes,(engine?.Kbps??upload.Kbps)*10):0;
                    frames=video.Capture(desktop,videoSpec,current.Epoch,backend,chroma444,interacting,
                        tilesEnabled&&backend!=H264Backend.Windows,refineStillImage,extraDetailLimit);
                    if(video.UsedGdiProbe)Interlocked.Increment(ref gdiProbes);
                }catch(Exception) when((failedDesktop=probeDesktop())!=DesktopAvailability.Interactive){
                    await ObserveDesktop(failedDesktop,Environment.TickCount64).ConfigureAwait(false);
                    continue;
                }catch(DesktopSourceException ex){
                    // The desktop name can already be interactive while GDI still
                    // has no readable surface. Drop both capture paths and wait
                    // for the normal stable-desktop gate instead of demoting H.264.
                    await ObserveDesktop(DesktopAvailability.Unknown,Environment.TickCount64).ConfigureAwait(false);
                    if(++sourceRetries>MaxSourceRetries)
                        throw new IOException("Δεν επανήλθε η λήψη εικόνας της επιφάνειας εργασίας.",ex);
                    StreamTrace.Write($"desktop source retry {sourceRetries}/{MaxSourceRetries}: {ex.Message}");
                    continue;
                }catch(Exception ex) when(videoSpec.Fps>VideoWire.RetryFps){
                    StreamTrace.Write("H264 retry at 30 FPS: "+ex.GetType().Name+" "+ex.Message);
                    videoAt60=false;
                    video.ResetCodec();
                    continue;
                }catch(Exception ex) when(s.LiveTuning&&encoders.TryReject(backend)){
                    StreamTrace.Write($"H264 fallback from {backend}: {ex.GetType().Name} {ex.Message}");
                    activeVideo=activeVideo with {Encoder=0,Chroma=420};
                    restored=true;videoAt60=false;
                    video.ResetCodec();
                    continue;
                }catch(Exception ex) when(s.LiveTuning&&activeVideo!=new LiveStreamOptions()){
                    StreamTrace.Write("H264 test settings failed: "+ex.GetType().Name+" "+ex.Message);
                    activeVideo=new LiveStreamOptions();
                    restored=true;videoAt60=false;
                    video.ResetCodec();
                    continue;
                }catch(Exception ex){
                    StreamTrace.Write("H264 capture failed: "+ex.GetType().Name+" "+ex.Message);
                    try {
                        await s.SendAsync(new Packet("videoError")).WaitAsync(TimeSpan.FromSeconds(1),token).ConfigureAwait(false);
                    }catch(Exception sendError){
                        StreamTrace.Write("H264 error notification: "+sendError.GetType().Name);
                    }
                    throw new IOException("Αποτυχία κωδικοποίησης H.264 σε αυτό το PC.",ex);
                }
                cost=(int)Math.Min(500,Stopwatch.GetElapsedTime(captureStarted).TotalMilliseconds);
                if(frames==null){
                    if(video.WaitingForDesktopFrame){
                        Interlocked.Increment(ref idlePolls);
                        pacer.RetryIdle(Stopwatch.GetTimestamp(),Math.Max(1,Stopwatch.Frequency/(interacting?250:125)));
                        await captureWait.WaitAsync(pacer.Remaining(Stopwatch.GetTimestamp())).ConfigureAwait(false);
                    }else Interlocked.Increment(ref emptyEncodes);
                    continue;
                }
                token.ThrowIfCancellationRequested();
                var timing=video.Timing;
                long readyAt=Stopwatch.GetTimestamp();
                // At most one prepared batch plus the batch being written to the socket.
                // All batches are sent in capture order, so patch dependencies stay intact.
                if(outgoing!=null)await outgoing.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                // Capture may overlap a short send, but keep the byte budget at
                // the actual transmission boundary. Never send out of order.
                if(engine!=null){
                    long waitMs;
                    while((waitMs=engine.SendWaitMs(DesktopStreamEngine.ClockMs))>0)
                        await captureWait.WaitAsync(Math.Max(1,Math.Min(waitMs,8)*Stopwatch.Frequency/1000)).ConfigureAwait(false);
                }
                DesktopAvailability? interrupted=null;
                long blockedAt;
                while(!flow.CanCaptureFor(response,fps,blockedAt=Environment.TickCount64)){
                    bool expired=flow.Expired(blockedAt);
                    if(blockedAt>=nextDesktopProbe||expired){
                        var availability=probeDesktop();
                        if(availability!=DesktopAvailability.Interactive){interrupted=availability;break;}
                        nextDesktopProbe=blockedAt+120;
                        if(engine==null)upload.ObserveAckWait(blockedAt,flow.AckAge(blockedAt),flow.BaseDelay);
                    }
                    if(expired)throw new IOException("Frame acknowledgment timeout.");
                    long blocked=Stopwatch.GetTimestamp();
                    await captureWait.WaitAsync().ConfigureAwait(false);
                    Interlocked.Add(ref flowWaitTicks,Stopwatch.GetTimestamp()-blocked);
                }
                var afterCapture=interrupted??probeDesktop();
                if(afterCapture!=DesktopAvailability.Interactive){
                    // The discarded batch can be a reference for later H.264 frames.
                    await ObserveDesktop(afterCapture,Environment.TickCount64).ConfigureAwait(false);
                    continue;
                }
                sourceRetries=0;
                // Monitor selection and desktop readiness have independent epochs.
                // A later full batch must also recover readiness after a patch-only batch.
                if(!frames[0].IsTilePatch)desktopGate.FrameReady(desktopGate.State.Epoch);
                int size=frames.Sum(f=>f.Bytes.Length);
                long sendStarted=Stopwatch.GetTimestamp();
                lastVideo=Environment.TickCount64;
                var pending=flow.Add(lastVideo,size,sendStarted,paced:true);
                sentEpoch=current.Epoch;
                var config=new LiveVideoConfig(frames[0].Generation,backend!=H264Backend.Windows,chroma444,backend);
                engineSendStarted=DesktopStreamEngine.ClockMs;
                outgoing=Transmit(frames,size,timing,readyAt,sendStarted,switched,current,config,videoSpec,fps,audioActive,restored,pending);
            }
            if(outgoing!=null)await outgoing.ConfigureAwait(false);
            if(cursorOutgoing!=null)await cursorOutgoing.ConfigureAwait(false);
            if(audioOutgoing!=null)await audioOutgoing.ConfigureAwait(false);
            if(statsOutgoing!=null)await statsOutgoing.ConfigureAwait(false);
            async Task Transmit(List<VideoFrame> frames,int size,CaptureTiming timing,long readyAt,long started,
                bool switched,MonitorSelection current,LiveVideoConfig config,VideoSpec spec,int fps,bool audioOn,bool reverted,
                DesktopFrameWindow.PendingFrame pending)
            {
                if(switched&&s.MultiMonitor)await s.SendAsync(new Packet("monitorChanged",Monitor:current.Index,MonitorEpoch:current.Epoch)).WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
                if(s.LiveTuning&&config.Generation!=sentGeneration){
                    await s.SendAsync(new Packet("videoConfig",VideoConfig:config)).WaitAsync(TimeSpan.FromSeconds(10),token).ConfigureAwait(false);
                    sentGeneration=config.Generation;
                    StreamTrace.Write($"host encoder {spec.Width}x{spec.Height} fps={spec.Fps} bitrate_kbps={spec.Bitrate/1000} tuning={spec.Tuning}");
                }
                if(frames[0].IsTilePatch)Interlocked.Increment(ref tileFrames);
                for(int i=0;i<frames.Count;i++){
                    bool more=i+1<frames.Count;
                    await s.SendVideoAsync(frames[i],more,upload,token,more?null:
                        ()=>flow.MarkTail(pending,Environment.TickCount64,Stopwatch.GetTimestamp()),
                        framePaced:engine!=null).ConfigureAwait(false);
                }
                double sendMs=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                engine?.FrameSent(DesktopStreamEngine.ClockMs,size,sendMs,s.RtcVideoBackpressured,flow.ExcessDelay);
                string codec=$"{(config.Chroma444?"h264-444":"h264-420")}/{H264Backends.Name(config.Encoder)}";
                string backend=$"{timing.Backend}/{codec}";
                lastBackend=backend;
                setup.Add(timing.SetupMs);
                copy.Add(timing.CaptureMs);
                prepare.Add(timing.PrepareMs);
                encode.Add(timing.EncodeMs);
                queue.Add(Stopwatch.GetElapsedTime(readyAt,started).TotalMilliseconds);
                send.Add(sendMs);
                long sentAt=Stopwatch.GetTimestamp();
                if(lastSentAt!=0)sendGap.Add(Stopwatch.GetElapsedTime(lastSentAt,sentAt).TotalMilliseconds);
                lastSentAt=sentAt;
                sentBytes+=size;
                long now=Environment.TickCount64;
                if(now-reportAt>=1000){
                    string cpuSample=cpu.Sample();
                    if(s.LiveTuning&&now-lastStats>=1000){
                        lastStats=now;
                        int kbps=(int)Math.Min(int.MaxValue,sentBytes*8/Math.Max(1,now-reportAt));
                        var stats=new LiveHostStats(timing.Backend,spec.Width,spec.Height,fps,spec.Bitrate/1000,kbps,
                            flow.Delay,flow.Pending,copy.Mean,prepare.Mean,encode.Mean,queue.Mean,send.Mean,audioOn,reverted,flow.BaseDelay,flow.ExcessDelay,
                            setup.Max,copy.Max,encode.Max,send.Max,send.Count*1000d/Math.Max(1,now-reportAt),sendGap.Max,
                            Interlocked.Exchange(ref idlePolls,0),Interlocked.Exchange(ref emptyEncodes,0),
                            Stopwatch.GetElapsedTime(0,Interlocked.Exchange(ref flowWaitTicks,0)).TotalMilliseconds,
                            cpu.LastTotalCpuPercent,cpu.WorkingSetMiB,cpu.LastGen2Collections,Interlocked.Exchange(ref gdiProbes,0),
                            Interlocked.Exchange(ref tileFrames,0),engine?.Kbps??upload.Kbps,resources.Current.GpuPercent,
                            engine!=null?DesktopStreamEngine.Name:"Legacy");
                        Interlocked.Exchange(ref latestStats,stats);
                    }
                    Report(now,cpuSample);
                }
            }

            void Report(long now,string? cpuSample=null)
            {
                if(send.Count>0){
                    StreamTrace.Write($"pipeline host path={lastBackend} count={send.Count} window_ms={now-reportAt} bytes={sentBytes} "+
                        $"setup_ms={setup.Take()} capture_ms={copy.Take()} prep_ms={prepare.Take()} encode_ms={encode.Take()} "+
                        $"send_queue_ms={queue.Take()} send_ms={send.Take()} pending={flow.Pending} upload_limit_kbps={engine?.Kbps??upload.Kbps} process_cpu_pct={cpuSample??cpu.Sample()}");
                    sentBytes=0;
                    sendGap=default;
                }
                reportAt=now;
            }
        }
        var reader=Read();
        var sender=Task.Run(Send,token);
        var first=await Task.WhenAny(reader,sender).ConfigureAwait(false);
        stop.Cancel();
        try{s.Socket.Abort();}catch{}
        try{await first.ConfigureAwait(false);}
        catch(Exception ex) when(!s.Token.IsCancellationRequested){
            StreamTrace.Write($"host stream {((first==sender)?"send":"receive")} failed via {s.TransportLabel}: {ex.GetType().Name} 0x{ex.HResult:X8}");
            throw;
        }
        finally{try{await Task.WhenAll(reader,sender).ConfigureAwait(false);}catch{}}
    }
}
