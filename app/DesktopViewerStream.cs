using System.Diagnostics;
using System.Net.WebSockets;

internal static class DesktopViewerStream
{
    internal static async Task RunAsync(Session s,LatestDesktopFrame slot,Func<string,Task> clipboard,
        Func<IReadOnlyList<string>,uint,Task<bool>> pasteFiles,Func<MonitorInfo[],Task> monitors,RemoteAudioPlayback? audio,
        Func<RemoteUpdateProgress,Task<bool>>? updateProgress=null,Func<Task>? filePermissionChanged=null,Func<Task>? audioPermissionChanged=null)
    {
        using var parts=new ImageParts();
        using var video=new MfVideoDecoder();
        await using var incoming=new ViewerReceiveAhead(s.ReceiveAsync,s.Token);
        using var clipboardUpdates=new LatestViewerClipboard(clipboard,s.Token);
        using var files=new ClipboardFileInbox(s,pasteFiles,s.Token);
        Avc444Decoder? avc=null;
        Bitmap? tileCanvas=null;
        int lastFullGeneration=-1;
        try{
            bool retriedVideo=false,retriedDefaults=false;
            int missingVideo=0,rejectedGeneration=-1,decodedCount=0,tileCount=0;
            using var clip=new ClipboardWire();
            long lastLog=Environment.TickCount64;
            int epoch=0;
            TimingSamples receive=default,decode=default,arrivalGap=default;
            double batchReceiveMs=0,batchDecodeMs=0;
            long lastArrival=0;
            using var cpu=new StreamCpuMeter();
            cpu.Sample();
            Task? pendingAck=null;
            bool listed=false,chroma444=s.Avc444;
            int configuredGeneration=0;
            StreamTrace.Write("v3 background viewer started");
            while(!s.Token.IsCancellationRequested){
                if(pendingAck is {IsCompleted:true}){await pendingAck.ConfigureAwait(false);pendingAck=null;}
                var received=await incoming.ReadAsync().ConfigureAwait(false);
                var message=received.Message;
                if(message==null){if(pendingAck!=null)await pendingAck.ConfigureAwait(false);return;}
                long receivedAt=received.At;
                if(message.Value.Type!=WebSocketMessageType.Binary)throw new InvalidDataException();
                long processingStarted=Stopwatch.GetTimestamp();
                byte[]? data=s.OpenPayload(message.Value.Data);
                if(data[0]==ClipboardWire.Marker){
                    if(!s.ClipboardText)throw new InvalidDataException();
                    var text=clip.Add(data);if(text!=null)clipboardUpdates.Post(text);
                    continue;
                }
                if(data[0]==ClipboardImagePart.FileMarker){
                    await files.AcceptAsync(data).ConfigureAwait(false);
                    continue;
                }
                if(data[0]==RemoteAudioWire.Marker){
                    if(!s.LiveAudio||audio==null||!RemoteAudioWire.IsFrame(data))throw new InvalidDataException("Invalid audio frame.");
                    audio.Accept(data);
                    continue;
                }
                if(data[0]==(byte)'{'){
                    var packet=System.Text.Json.JsonSerializer.Deserialize<Packet>(data)??throw new InvalidDataException();
                    if(s.IdleProbe&&s.IsDirect&&packet.Type=="idleProbe"){
                        await s.SendAsync(new Packet("idleReply")).WaitAsync(TimeSpan.FromSeconds(10),s.Token).ConfigureAwait(false);
                        continue;
                    }
                    if(s.ReadChat(packet))continue;
                    if(packet.Type=="videoError")throw new IOException("Αποτυχία κωδικοποίησης H.264 στο άλλο PC.");
                    if(packet.Type=="desktopState"&&s.DesktopStatus&&packet.DesktopState is { } state&&
                        state.Epoch==slot.Desktop.Epoch+1&&(state.Epoch==1||state.Available!=slot.Desktop.Available)){
                        video.Dispose();
                        avc?.Dispose();avc=null;
                        tileCanvas?.Dispose();tileCanvas=null;lastFullGeneration=-1;
                        missingVideo=0;retriedVideo=retriedDefaults=false;rejectedGeneration=-1;
                        lastArrival=0;
                        slot.SetDesktop(state);
                    }else if(packet.Type=="desktopState"&&s.DesktopStatus&&s.PauseNoticeUpdates&&
                        packet.DesktopState is { } correction&&correction.IsPauseCorrectionFor(slot.Desktop)){
                        slot.SetDesktop(correction);
                    }else if(packet.Type=="keyboardLayoutState"&&s.KeyboardLayoutSync){
                        if(KeyboardLayouts.Valid(packet.KeyboardLayout)&&slot.Desktop.Available&&
                            packet.DesktopEpoch==slot.Desktop.Epoch)
                            slot.KeyboardLayoutState=new KeyboardLayoutSnapshot(packet.KeyboardLayout,packet.DesktopEpoch);
                    }else if(packet.Type=="installationUnavailable"&&s.CanAskForInstallation){
                        Interlocked.Exchange(ref slot.InstallationUnavailable,1);
                        slot.FrameAvailable?.Invoke();
                    }else if(packet.Type=="clickRejected"&&s.ClickFeedback){
                        int reason=packet.ClickFailure is >=2 and <=7?packet.ClickFailure:1;
                        StreamTrace.Write($"viewer received host click rejection reason={reason}");
                        Interlocked.Exchange(ref slot.ClickRejected,reason);
                        slot.FrameAvailable?.Invoke();
                    }else if(packet.Type=="inputAck"&&packet.InputStamp>0){
                        if(packet.ClickFeedback&&s.ClickFeedback)StreamTrace.Write("viewer host submitted button release to Windows");
                        else slot.RecordInputEcho(packet.InputStamp,Stopwatch.GetTimestamp());
                    }else if(packet.Type=="clipboardImageAck"&&s.ClipboardImages&&packet.ClipboardImageResult is { } receipt){
                        s.AcknowledgeClipboardImage(receipt);
                    }else if(packet.Type=="audioAllowed"){
                        if(s.GrantSessionAudio(localHost:false)&&audioPermissionChanged!=null)
                            await audioPermissionChanged().ConfigureAwait(false);
                    }else if(packet.Type==Session.ClipboardFilePermissionType){
                        if(s.ReceiveClipboardFilePermission()&&filePermissionChanged!=null)
                            await filePermissionChanged().ConfigureAwait(false);
                    }else if(packet.Type=="clipboardFilesAck"&&s.ClipboardFiles&&packet.ClipboardImageResult is { } fileReceipt){
                        s.AcknowledgeClipboardFiles(fileReceipt);
                    }else if(packet.Type=="appUpdateProgress"&&s.RemoteUpdates&&s.Authenticated&&
                        packet.UpdateProgress is {RequestId:>0} progress&&updateProgress!=null){
                        if(await updateProgress(progress).ConfigureAwait(false))
                            await s.SendAsync(new Packet("appUpdateReady",UpdateRequestId:progress.RequestId)).ConfigureAwait(false);
                    }else if(packet.Type=="systemActionResult"&&s.SystemActions){
                        slot.SystemActionResult=packet.SystemActionError??"Η εντολή έγινε αποδεκτή.";
                        slot.FrameAvailable?.Invoke();
                    }else if(packet.Type=="cursor"&&s.CursorSync&&RemoteCursor.Valid(packet.CursorKind)){
                        slot.SetCursor(packet.CursorKind,packet.MonitorEpoch);
                    }else if(packet.Type=="streamStats"&&s.LiveTuning&&packet.StreamStats is { } stats){
                        var previous=slot.HostStats;
                        if(previous==null||previous.Width!=stats.Width||previous.Height!=stats.Height||
                            previous.TargetKbps!=stats.TargetKbps||previous.TargetFps!=stats.TargetFps)
                            StreamTrace.Write($"viewer remote video {stats.Width}x{stats.Height} target_fps={stats.TargetFps} bitrate_kbps={stats.TargetKbps} upload_limit_kbps={stats.UploadBudgetKbps}");
                        slot.HostStats=stats;
                        Interlocked.Exchange(ref slot.HostStatsAt,Environment.TickCount64);
                    }else if(packet.Type=="streamIdle"&&s.LiveTuning){
                        Interlocked.Exchange(ref slot.IdleAt,Environment.TickCount64);
                    }else if(packet.Type=="videoConfig"&&s.LiveTuning&&packet.VideoConfig is { } config&&
                        config.Generation>configuredGeneration&&(!config.Chroma444||s.Avc444)){
                        configuredGeneration=config.Generation;
                        if(config.Chroma444!=chroma444){avc?.Dispose();avc=null;chroma444=config.Chroma444;}
                        slot.VideoConfig=config;
                        var backend=config.Encoder==H264Backend.Auto?(config.Ffmpeg?H264Backend.X264:H264Backend.Windows):config.Encoder;
                        StreamTrace.Write($"viewer encoder={H264Backends.Name(backend)} chroma={(config.Chroma444?"444":"420")} generation={configuredGeneration}");
                    }else if(packet.Type=="monitors"&&s.MultiMonitor&&!listed&&MonitorInfo.Valid(packet.Monitors)){
                        listed=true;await monitors(packet.Monitors!).ConfigureAwait(false);
                    }else if(packet.Type=="monitorChanged"&&s.MultiMonitor&&listed&&packet.MonitorEpoch>=epoch){
                        epoch=packet.MonitorEpoch;
                    }else throw new InvalidDataException("Invalid monitor control.");
                    continue;
                }
                if(data[0] is 0xF4 or 0xF5){
                    data=parts.Add(data);
                    if(data==null){
                        batchReceiveMs+=Stopwatch.GetElapsedTime(processingStarted).TotalMilliseconds;
                        continue;
                    }
                }
                bool tilePatch=data[0]==DirtyTileWire.Marker;
                if(tilePatch&&!s.DirtyTiles)throw new InvalidDataException("Unnegotiated tile update.");
                if(!tilePatch&&!VideoWire.IsVideo(data[0]))throw new InvalidDataException($"Το άλλο PC δεν στέλνει H.264. Ενημέρωσε το {Program.AppName} και στα δύο PC.");
                if(s.DesktopStatus&&!slot.Desktop.Available)throw new InvalidDataException("Video arrived for an unavailable desktop.");
                long decodeStarted=Stopwatch.GetTimestamp();
                batchReceiveMs+=Stopwatch.GetElapsedTime(processingStarted,decodeStarted).TotalMilliseconds;
                int generation=tilePatch?DirtyTileWire.Read(data).Generation:VideoWire.Read(data).Generation;
                if(s.LiveTuning&&generation!=configuredGeneration)throw new InvalidDataException("Missing video configuration.");
                if(generation!=rejectedGeneration){
                    try{
                        Bitmap? image;
                        if(tilePatch){
                            if(avc==null||lastFullGeneration!=generation||missingVideo!=0)throw new InvalidDataException("Tile baseline unavailable.");
                            tileCanvas??=avc.CopyLastBitmap();
                            DirtyTileWire.Apply(data,tileCanvas);
                            image=tileCanvas.Clone(new Rectangle(Point.Empty,tileCanvas.Size),System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                            tileCount++;
                        }else{
                            tileCanvas?.Dispose();tileCanvas=null;
                            image=s.UseFfmpeg?(avc??=new Avc444Decoder(chroma444)).Decode(data):video.Decode(data);
                            lastFullGeneration=image==null?-1:generation;
                        }
                        batchDecodeMs+=Stopwatch.GetElapsedTime(decodeStarted).TotalMilliseconds;
                        if(image!=null){decodedCount++;missingVideo=0;retriedVideo=retriedDefaults=false;slot.Publish(image,data.Length,epoch);}
                        else if(++missingVideo>=12)throw new IOException("H264 decoder produced no frame.");
                    }catch(Exception ex){
                        StreamTrace.Write($"H264 viewer decode failure: {ex.GetType().Name} {ex.Message}");
                        bool useDefaults=retriedVideo&&s.LiveTuning&&!retriedDefaults;
                        if(retriedVideo&&!useDefaults)throw new IOException("Αποτυχία αποκωδικοποίησης H.264 σε αυτό το PC.",ex);
                        retriedVideo=true;
                        retriedDefaults|=useDefaults;
                        rejectedGeneration=generation;
                        missingVideo=0;
                        video.Dispose();
                        avc?.Dispose();avc=null;
                        tileCanvas?.Dispose();tileCanvas=null;lastFullGeneration=-1;
                        await s.SendAsync(useDefaults?new Packet("videoDefaults"):new Packet("videoFallback",Quality:VideoWire.RetryFps)).ConfigureAwait(false);
                    }
                }
                if(data[0]==VideoWire.MoreMarker)continue;
                // ACK is sent even if the viewer window is minimized or not repainting.
                if(pendingAck!=null)await pendingAck.ConfigureAwait(false);
                pendingAck=s.SendAsync(new Packet("frameAck"));
                receive.Add(batchReceiveMs);
                decode.Add(batchDecodeMs);
                batchReceiveMs=batchDecodeMs=0;
                if(lastArrival!=0)arrivalGap.Add(Stopwatch.GetElapsedTime(lastArrival,receivedAt).TotalMilliseconds);
                lastArrival=receivedAt;
                long now=Environment.TickCount64;
                if(now-lastLog>=1000){
                    int dropped=slot.TakeReplacedCount();
                    double seconds=Math.Max(0.001,(now-lastLog)/1000d);
                    string cpuSample=cpu.Sample();
                    slot.ViewerStats=new LiveViewerStats(receive.Mean,decode.Mean,dropped,arrivalGap.Mean,arrivalGap.Max,decode.Max,receive.Count/seconds,decodedCount/seconds,
                        cpu.LastTotalCpuPercent,cpu.WorkingSetMiB,cpu.LastGen2Collections);
                    decodedCount=0;
                    StreamTrace.Write($"pipeline viewer codec=h264 count={receive.Count} window_ms={now-lastLog} "+
                        $"receive_ms={receive.Take()} decode_ms={decode.Take()} arrival_gap_ms={arrivalGap.Take()} "+
                        $"tile_frames={tileCount} replaced_frames={dropped} process_cpu_pct={cpuSample}");
                    tileCount=0;
                    lastLog=now;
                }
            }
            if(pendingAck!=null)await pendingAck.ConfigureAwait(false);
        }finally{avc?.Dispose();tileCanvas?.Dispose();}
    }
}
