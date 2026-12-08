using System.Drawing.Imaging;

internal static class StreamChecks {
[STAThread] public static void Main(){
ApplicationConfiguration.Initialize();
static void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
Task.Run(async ()=>{
    int calls=0;
    var second=new TaskCompletionSource<(System.Net.WebSockets.WebSocketMessageType Type,byte[] Data)?>(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var ahead=new ViewerReceiveAhead(token=>Interlocked.Increment(ref calls) switch {
        1=>Task.FromResult<(System.Net.WebSockets.WebSocketMessageType Type,byte[] Data)?>((System.Net.WebSockets.WebSocketMessageType.Binary,new byte[]{1})),
        2=>second.Task.WaitAsync(token),
        _=>Task.FromResult<(System.Net.WebSockets.WebSocketMessageType Type,byte[] Data)?>(null)
    },CancellationToken.None);
    var first=await ahead.ReadAsync();
    Check(first.Message!.Value.Data[0]==1&&calls==2,"viewer starts exactly one next receive while processing");
    second.SetResult((System.Net.WebSockets.WebSocketMessageType.Binary,new byte[]{2}));
    var next=await ahead.ReadAsync();
    Check(next.Message!.Value.Data[0]==2&&calls==3&&next.At>=first.At,"viewer receives in order with arrival timestamps");
    Check((await ahead.ReadAsync()).Message==null&&calls==3,"viewer prefetch stops at EOF");
}).GetAwaiter().GetResult();
Check(WindowsKeyCapture.IsWindowsKey(91)&&WindowsKeyCapture.IsWindowsKey(92)&&!WindowsKeyCapture.IsWindowsKey(17),"only Windows keys are captured by the hook");
Check(RemoteSystemActions.IsPowerAction("restartPC")&&RemoteSystemActions.IsPowerAction("shutdownPC")&&!RemoteSystemActions.IsPowerAction("cmd"),"only fixed power actions accepted");
// Signed failure signals are specific to one handshake and one ciphertext, not password material.
using(var signing=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256)){
    byte[] binding=new byte[32],digest=new byte[32];
    binding[0]=1;digest[0]=2;
    var rejection=Session.PasswordRejectionProof(binding,digest);
    var signature=Convert.ToBase64String(signing.SignData(rejection,System.Security.Cryptography.HashAlgorithmName.SHA256));
    var publicKey=signing.ExportSubjectPublicKeyInfo();
    Check(Identity.Verify(publicKey,rejection,signature),"host identity signs a password rejection");
    digest[1]=3;
    Check(!Identity.Verify(publicKey,Session.PasswordRejectionProof(binding,digest),signature),"rejection cannot be transplanted to modified auth ciphertext");
    digest[1]=0;binding[1]=4;
    Check(!Identity.Verify(publicKey,Session.PasswordRejectionProof(binding,digest),signature),"rejection cannot be replayed across handshakes");
}
using(var host=new Session("test",true))
using(var viewer=new Session("test",false)){
    Check(!host.CanRejectPassword(new byte[64])&&!viewer.CanRejectPassword(new byte[64])&&
        !viewer.IsSignedPasswordRejection(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Packet("passwordRejected",Signature:"fake"))),
        "unauthenticated or unsigned rejection is ignored");
}
var desktopGate=new DesktopSessionGate();
Check(!desktopGate.AllowsInput(0,false)&&!desktopGate.AllowsInput(0,true),"desktop input starts blocked");
var firstDesktop=desktopGate.Observe(DesktopAvailability.Interactive);
Check(firstDesktop is {Epoch:1,Available:true}&&desktopGate.AllowsInput(1,true)&&
    !desktopGate.AllowsInput(0,true)&&desktopGate.AllowsInput(0,false),"desktop capability requires matching epoch");
var pausedDesktop=desktopGate.Observe(DesktopAvailability.Protected);
Check(pausedDesktop is {Epoch:2,Available:false}&&!desktopGate.AllowsInput(1,true)&&
    !desktopGate.AllowsInput(0,false)&&desktopGate.Observe(DesktopAvailability.Unknown)==null,
    "protected or unknown desktop blocks both new and legacy input");
var restoredDesktop=desktopGate.Observe(DesktopAvailability.Interactive);
Check(restoredDesktop is {Epoch:3,Available:true}&&!desktopGate.AllowsInput(1,true)&&
    desktopGate.AllowsInput(3,true),"desktop resume rejects previously queued input");
var statusPacket=new Packet("desktopState",DesktopStatus:true,DesktopState:restoredDesktop,DesktopEpoch:3);
Check(System.Text.Json.JsonSerializer.Deserialize<Packet>(System.Text.Json.JsonSerializer.Serialize(statusPacket))==statusPacket&&
    System.Text.Json.JsonSerializer.Deserialize<Packet>("{\"Type\":\"auth\"}") is {DesktopStatus:false,DesktopEpoch:0},
    "desktop state packet roundtrips and legacy peers can omit it");
using(var desktopFrames=new LatestDesktopFrame()){
    desktopFrames.SetDesktop(firstDesktop!);
    desktopFrames.Publish(new Bitmap(2,2),5);
    desktopFrames.SetDesktop(pausedDesktop!);
    Check(desktopFrames.Take(out var pausedSnapshot)==null&&pausedSnapshot==pausedDesktop,"desktop pause discards queued frame");
    desktopFrames.SetDesktop(restoredDesktop!);
    desktopFrames.Publish(new Bitmap(2,2),5);
    var resumedFrame=desktopFrames.Take(out var resumedSnapshot)!.Value;
    using(resumedFrame.Image)Check(resumedFrame.DesktopEpoch==3&&resumedSnapshot==restoredDesktop,"resumed frame is stamped with the current desktop epoch");
}
using(var started=new ManualResetEventSlim())
using(var completed=new ManualResetEventSlim()){
    var resumeClipboard=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var clipboardResults=new System.Collections.Concurrent.ConcurrentQueue<string>();
    using var worker=new LatestViewerClipboard(async value=>{
        if(value=="first"){
            started.Set();
            await resumeClipboard.Task;
        }
        clipboardResults.Enqueue(value);
        if(value=="latest")completed.Set();
    },CancellationToken.None);
    worker.Post("first");
    Check(started.Wait(TimeSpan.FromSeconds(5)),"viewer clipboard starts without waiting on the receiver");
    worker.Post("obsolete");worker.Post("latest");
    resumeClipboard.SetResult();
    Check(completed.Wait(TimeSpan.FromSeconds(5))&&clipboardResults.SequenceEqual(new[]{"first","latest"}),
        "viewer clipboard keeps only the newest queued update");
}
Check(RemoteForm.PointerButton(MouseButtons.XButton1)==4&&RemoteForm.PointerButton(MouseButtons.XButton2)==5,"side mouse button mapping");
Check(RemoteForm.MouseButtonEvent(4,false)==(0x0080u,1)&&RemoteForm.MouseButtonEvent(4,true)==(0x0100u,1),"back button press and release");
Check(RemoteForm.MouseButtonEvent(5,false)==(0x0080u,2)&&RemoteForm.MouseButtonEvent(5,true)==(0x0100u,2),"forward button press and release");
Check(RemoteForm.MouseButtonEvent(1,false)==(2u,0)&&RemoteForm.MouseButtonEvent(1,true)==(4u,0),"left button unchanged");
var virtualScreen=new Rectangle(-1920,-240,4480,1680);
var pointerPositions=new[]{virtualScreen.Location,new Point(-1600,100),new Point(0,0),
    new Point(virtualScreen.Right-1,virtualScreen.Bottom-1)};
foreach(var point in pointerPositions){
    var normalized=RemotePointer.ToAbsolute(point,virtualScreen);
    var restored=new Point(
        virtualScreen.Left+(int)((long)normalized.X*virtualScreen.Width/65536),
        virtualScreen.Top+(int)((long)normalized.Y*virtualScreen.Height/65536));
    Check(point==restored,"native Windows pointer mapping preserves the virtual desktop pixel");
}
Check(DeviceDirectory.RelayStatus(new Exception("The server returned status code '409' when status code '101' was expected."),0)==System.Net.HttpStatusCode.Conflict,"failed upgrade status fallback");
Check(DeviceDirectory.RelayStatus(new HttpRequestException("rate limited",null,System.Net.HttpStatusCode.TooManyRequests),0)==System.Net.HttpStatusCode.TooManyRequests,"structured rate limit status");
Check(!DeviceDirectory.RetryableStatus(System.Net.HttpStatusCode.TooManyRequests)&&DeviceDirectory.RetryableStatus(System.Net.HttpStatusCode.Conflict),"retry conflict but respect rate limits");
Check(DeviceDirectory.RetryDelay(0)==500&&DeviceDirectory.RetryDelay(10)==3000,"bounded reconnect backoff");
// LAN route selection and framed encrypted records do not require a live relay.
var lanA=System.Net.IPAddress.Parse("192.168.1.12");
var lanB=System.Net.IPAddress.Parse("192.168.1.25");
var lanMask=System.Net.IPAddress.Parse("255.255.255.0");
Check(DirectLanTransport.IsPrivate(lanA)&&DirectLanTransport.SameSubnet(lanA,lanB,lanMask)&&
    !DirectLanTransport.SameSubnet(lanA,System.Net.IPAddress.Parse("192.168.2.25"),lanMask)&&
    !DirectLanTransport.IsPrivate(System.Net.IPAddress.Parse("8.8.8.8"))&&
    !DirectLanTransport.IsPrivate(System.Net.IPAddress.Loopback),"LAN only probes matching private IPv4 subnets");
var lanKey=new byte[32];var lanChallenge=new byte[32];lanChallenge[0]=1;
Check(!DirectLanTransport.Proof(lanKey,lanChallenge,true).SequenceEqual(DirectLanTransport.Proof(lanKey,lanChallenge,false)),
    "LAN proof separates host and viewer roles");
Task.Run(async ()=>{
    using var wire=new MemoryStream();
    byte[] first=new byte[37],second=new byte[500036];second[^1]=77;
    await DirectLanTransport.WriteRecordAsync(wire,first,CancellationToken.None);
    await DirectLanTransport.WriteRecordAsync(wire,second,CancellationToken.None);
    wire.Position=0;
    Check((await DirectLanTransport.ReadRecordAsync(wire,CancellationToken.None))!.SequenceEqual(first)&&
        (await DirectLanTransport.ReadRecordAsync(wire,CancellationToken.None))!.SequenceEqual(second)&&
        await DirectLanTransport.ReadRecordAsync(wire,CancellationToken.None)==null,"LAN records preserve packet boundaries and EOF");
    using var invalid=new MemoryStream(new byte[4]);
    try{await DirectLanTransport.ReadRecordAsync(invalid,CancellationToken.None);throw new Exception("Invalid length accepted");}
    catch(InvalidDataException){}
}).GetAwaiter().GetResult();
// Verify native memory layout, GDI+ sharing, and repeated use without a live peer.
using(var buffer=new NativeDesktopBuffer(64,48)){
    buffer.Image.SetPixel(0,0,Color.Red);
    buffer.Image.SetPixel(63,47,Color.Blue);
    var raw=buffer.Pixels;
    Check(raw.Length==64*48*4&&raw[2]==255&&raw[0]==0&&raw[^4]==255&&raw[^2]==0,"native DIB shared top-down pixels");
}
Check(ViewerBox.ImageBounds(new Size(1000,800),new Size(1920,1080),0)==new Rectangle(0,119,1000,562),"fit geometry");
Check(ViewerBox.ImageBounds(new Size(1920,1080),new Size(1920,1080),1)==new Rectangle(0,0,1920,1080),"native image geometry");
Check(ViewerBox.ImageBounds(new Size(1000,800),new Size(1920,1080),2)==new Rectangle(0,0,1000,800),"stretch geometry");
Check(ViewerBox.RemotePoint(new Point(500,400),new Rectangle(0,0,1000,800))==new Point(5000,5000),"stretch pointer coordinates");
Check(AccessSettings.ParseIds("123 456 789\n987-654-321\n123456789",null).SequenceEqual(new[]{"123456789","987654321"}),"multiple allowed IDs");
try{AccessSettings.ParseIds("123456789","123456789");throw new Exception("self allowed");}catch(ArgumentException){}
Check(AccessSettings.TryRead(new AccessSettings("123456789","key","abcdefghijkl"),out var migrated)&&migrated.Count==1&&migrated["123456789"]=="key","legacy pinned peer migration");
Check(AccessSettings.TryRead(new AccessSettings("","", "abcdefghijkl"),out var unrestricted)&&unrestricted.Count==0,"legacy unrestricted migration");
Check(!AccessSettings.TryRead(new AccessSettings("123456789","key","abcdefghijkl",new()),out _),"invalid migration cannot widen access");
Check(AccessSettings.TryRead(new AccessSettings("123456789","key","abcdefghijkl",new(){{"123456789","key"},{"987654321","key2"}}),out var multi)&&multi.Count==2,"multiple pinned peers");
TimingSamples samples=default;
samples.Add(2);samples.Add(6);
Check(samples.Count==2&&samples.Mean==4&&samples.Max==6&&samples.Take()=="4.00/6.00"&&samples.Count==0,
    "pipeline timing sample reports mean and spike and resets");
var ackTimings=new DesktopFrameWindow();
ackTimings.Add(100,50,1000);ackTimings.Add(120,50,1200);
Check(ackTimings.Ack(130,out long firstStamp)==30&&firstStamp==1000
    &&ackTimings.Ack(140,out long secondStamp)==20&&secondStamp==1200,"ACK timing preserves send order");
const long tickPeriod=333_334;
var pacer=new CapturePacer();
int stableStarts=0,previousStarts=0;
long previous=-340_000;
for(long wake=1;wake<=10_000_001;wake+=156_250){
    if(pacer.TryStart(wake,tickPeriod))stableStarts++;
    if(wake-previous>=340_000){previous=wake;previousStarts++;}
}
Check(stableStarts>=28&&stableStarts<=31&&stableStarts>previousStarts,
    "absolute frame deadlines avoid accumulating coarse timer delay");
Check(pacer.TryStart(50_000_000,tickPeriod)&&!pacer.TryStart(50_000_001,tickPeriod)
    &&pacer.TryStart(50_000_000+tickPeriod,tickPeriod),"capture does not burst after prolonged backpressure");
var idlePacer=new CapturePacer();
Check(idlePacer.TryStart(1000,333334),"idle capture starts");
idlePacer.RetryIdle(1010,20000);
Check(!idlePacer.TryStart(21009,333334)&&idlePacer.TryStart(21010,333334)&&!idlePacer.TryStart(21011,333334),
    "DXGI idle polling retries promptly without a burst");
var fastPacer=new CapturePacer();
int fastStarts=0;
for(long wake=1;wake<=10_000_001;wake+=10_000){
    if(fastPacer.TryStart(wake,166_667))fastStarts++;
}
Check(fastStarts==60,"capture pacer reaches 60 FPS without sending a burst");
Check(fastPacer.TargetFps(60,0,50,12)==60&&fastPacer.TargetFps(60,500,50,23)==30
    &&fastPacer.TargetFps(60,1500,50,12)==30&&fastPacer.TargetFps(60,1800,50,12)==60
    &&fastPacer.TargetFps(60,1900,180,12)==30&&fastPacer.TargetFps(30,3200,50,12)==30,
    "capture cadence drops under load and recovers after the hold interval");
var severePacer=new CapturePacer();
Check(severePacer.TargetFps(30,0,350,10)==20&&severePacer.TargetFps(30,1199,50,10)==20&&severePacer.TargetFps(30,1201,50,10)==30,
    "severe congestion lowers cadence without changing resolution, then recovers");
Check(DesktopFrameWindow.ResponseWindowAllows(true,2,170000,150)&&!DesktopFrameWindow.ResponseWindowAllows(true,3,4000,150)&&
    !DesktopFrameWindow.ResponseWindowAllows(true,1,190000,150)&&DesktopFrameWindow.ResponseWindowAllows(false,3,190000,150),
    "response profile bounds stale-frame backlog independently from quality profiles");
Task.Run(async ()=>{
    using var cts=new CancellationTokenSource();
    using var timer=new CaptureWait(cts.Token);
    await timer.WaitAsync();
    cts.Cancel();
    try { await timer.WaitAsync(); }
    catch(OperationCanceledException) { return; }
    throw new Exception("Capture wait ignored cancellation");
}).GetAwaiter().GetResult();
Check(true,"Windows capture wait completes and respects cancellation");
Check(DesktopFrameWindow.WindowAllows(4,4000,400)&&!DesktopFrameWindow.WindowAllows(6,6000,400),"small patches high RTT pipeline");
Check(!DesktopFrameWindow.WindowAllows(2,200000,400)&&!DesktopFrameWindow.WindowAllows(4,400000,100),"large frame backlog bounded");
Check(RemoteForm.TrayState(true,false,false,true,false)=="Ενεργή εισερχόμενη σύνδεση","tray active host");
Check(RemoteForm.TrayState(false,true,false,true,false)=="Ενεργή εξερχόμενη σύνδεση","tray active viewer");
Check(RemoteForm.TrayState(false,false,false,true,true)=="Διαθέσιμο για σύνδεση","tray returns to idle after disconnect");
Check(RemoteForm.TrayState(false,false,true,true,false)=="Πρόσβαση σε παύση","tray paused status");
Check(RemoteForm.TrayState(false,false,false,false,false)=="Πρόσβαση απενεργοποιημένη","tray disabled status");
var fullHd=new Size(1920,1080);
var balancedSize=new Size(1600,900);
var speedSize=new Size(1280,720);
Size[] profileSizes=[balancedSize,speedSize,balancedSize,fullHd];
Check(Enumerable.Range(0,profileSizes.Length).All(mode=>Enumerable.Range(0,3).All(level=>{
    var expected=profileSizes[mode];
    var avc=VideoSpec.Select(mode,level,450,fullHd);
    int expectedFps=mode==3?30:60;
    return new Size(avc.Width,avc.Height)==expected&&avc.Fps==expectedFps;
})), "Speed, Balanced and Auto target 60 FPS; Detail keeps 1080p at 30 FPS");
var smallDisplay=new Size(1024,576);
Check(VirtualDesktop.ForMode(1,new Size(3840,2160))==speedSize
    &&VirtualDesktop.ForMode(2,new Size(3840,2160))==balancedSize
    &&VirtualDesktop.ForMode(3,new Size(3840,2160))==fullHd,
    "4K displays use the selected resolution limit");
Check(VirtualDesktop.ForMode(0,smallDisplay)==smallDisplay
    &&VirtualDesktop.ForMode(2,smallDisplay)==smallDisplay
    &&VirtualDesktop.ForMode(3,balancedSize)==balancedSize,
    "higher-resolution profiles preserve smaller displays without upscaling");
Check(VirtualDesktop.Content(fullHd,fullHd)==new Rectangle(Point.Empty,fullHd),
    "Detail captures a Full HD monitor without resampling");
var videoDetail=VideoSpec.Select(3,1,0,fullHd);
Check(ViewerBox.ImageBounds(new Size(1920,1080),new Size(1280,720),0)==new Rectangle(320,180,1280,720),
    "fit centers a small frame without adding a blurry enlargement");
Check(VirtualDesktop.Content(new Size(3840,2160))==new Rectangle(0,0,1280,720),"4K fits the 720p canvas");
Check(VirtualDesktop.Content(new Size(1920,1200))==new Rectangle(64,0,1152,720),"16:10 display fits without stretching");
Check(VirtualDesktop.Content(new Size(1080,1920))==new Rectangle(437,0,405,720),"portrait display is centered");
var sideDisplay=new Rectangle(-1920,0,1920,1200);
Check(VirtualDesktop.ToDesktopPoint(new Point(500,0),sideDisplay)==sideDisplay.Location
    &&VirtualDesktop.ToDesktopPoint(new Point(9500,10_000),sideDisplay)==new Point(-1,1199),
    "pointer maps the padded image to the selected display bounds");
unsafe{
    uint[] sourcePixels=[1,2,3,4];
    var surface=new byte[6*4*4];
    fixed(uint* sourcePtr=sourcePixels)
        DxgiDesktopCapture.CopyPixels((nint)sourcePtr,16,new Size(4,1),new Size(6,4),
            new Rectangle(1,1,4,1),surface);
    var copied=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,uint>(surface);
    Check(copied[7]==1&&copied[10]==4&&copied[6]==0&&copied[11]==0,
        "DXGI native-sized pixels are copied without resampling or changing canvas padding");

    uint[] checkerboard=Enumerable.Range(0,64)
        .Select(index=>(index/8+index%8)%2==0?0xff000000u:0xffffffffu).ToArray();
    var downscaled=new byte[6*6*4];
    fixed(uint* sourcePtr=checkerboard)
        DxgiDesktopCapture.CopyPixels((nint)sourcePtr,32,new Size(8,8),new Size(6,6),new Rectangle(1,1,4,4),downscaled);
    var blended=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,uint>(downscaled);
    Check((blended[14]&255) is >55 and <200&&(blended[15]&255) is >55 and <200,
        "downscaled DXGI pixels preserve fine alternating detail instead of point sampling");
    Check(blended[0]==0&&blended[12]==0&&blended[17]==0&&blended[35]==0,
        "resampling only updates the desktop content rectangle");
}
var speed=VideoSpec.Select(1,1,0);
var balanced=VideoSpec.Select(2,1,0,fullHd);
Check(speed==new VideoSpec(1280,720,60,2_000_000,EncoderTuning.Speed),"H264 Speed profile and 60 FPS cap");
Check(balanced==new VideoSpec(1600,900,60,3_200_000,EncoderTuning.Balanced),
    "H264 Balanced uses fast encoder tuning and a moderate bitrate");
Check(videoDetail==new VideoSpec(1920,1080,30,5_200_000),"H264 Detail keeps Full HD with a lower bitrate");
var requestedOptions=new LiveStreamOptions(Encoder:2,Chroma:444,Height:540,Fps:24,BitrateKbps:1200,Adaptive:false,Audio:true);
var jsonOptions=System.Text.Json.JsonSerializer.Serialize(new Packet("streamOptions",StreamOptions:requestedOptions));
Check(System.Text.Json.JsonSerializer.Deserialize<Packet>(jsonOptions)?.StreamOptions==requestedOptions,
    "live stream options survive the authenticated packet format");
Check(requestedOptions.SelectEncoder(true,true,true)==(H264Backend.X264,true)
    &&(requestedOptions with {Chroma=420}).SelectEncoder(true,true,true)==(H264Backend.X264,false)
    &&(requestedOptions with {Encoder=1}).SelectEncoder(true,true,true)==(H264Backend.Windows,false)
    &&requestedOptions.SelectEncoder(true,false,false)==(H264Backend.Windows,false),
    "live codec selection switches FFmpeg 444, FFmpeg 420 and Windows 420 within the negotiated capabilities");
var automaticEncoder=new LiveStreamOptions();
int nvenc=1<<(int)H264Backend.Nvenc,quickSync=1<<(int)H264Backend.QuickSync;
Check(automaticEncoder.SelectEncoder(true,true,true,nvenc)==(H264Backend.Nvenc,false)&&
    automaticEncoder.SelectEncoder(true,true,true)==(H264Backend.Windows,false)&&
    automaticEncoder.SelectEncoder(false,true,true)==(H264Backend.X264,false),
    "automatic H264 prefers verified GPU and falls back to Windows or x264 in 4:2:0");
Check((automaticEncoder with {Chroma=444}).SelectEncoder(true,true,true,nvenc)==(H264Backend.X264,true),
    "4:4:4 is an explicit H264 choice");
var encoderPolicy=new SessionEncoders(true,true,true,nvenc|quickSync);
Check(encoderPolicy.TryReject(H264Backend.Nvenc)&&encoderPolicy.Select(automaticEncoder)==(H264Backend.QuickSync,false)&&
    encoderPolicy.TryReject(H264Backend.QuickSync)&&encoderPolicy.Select(automaticEncoder)==(H264Backend.Windows,false)&&
    encoderPolicy.TryReject(H264Backend.Windows)&&encoderPolicy.Select(automaticEncoder)==(H264Backend.X264,false)&&
    !encoderPolicy.TryReject(H264Backend.X264),"session stops retrying broken encoders and retains the last encoder");
foreach(var backend in H264Backends.Hardware){
    var hardwareOptions=requestedOptions with {Encoder=(int)backend};
    Check(hardwareOptions.Normalize().Encoder==(int)backend&&
        hardwareOptions.SelectEncoder(true,true,true,H264Backends.HardwareMask)==(backend,false)&&
        hardwareOptions.SelectEncoder(true,true,true)==(H264Backend.X264,true),
        $"{H264Backends.Name(backend)} uses H264 4:2:0 and is gated by the host's probe");
}
foreach(int profile in new[]{0,1,3}){
    var preset=LiveStreamOptions.ForProfile(profile);
    var video=preset.SelectVideo(0,1,0,fullHd,false,false);
    Check(video.Width==1920&&video.Height==1080&&video.Bitrate==preset.BitrateKbps*1000&&video.Fps==preset.Fps&&
        video.Tuning==(profile==1?EncoderTuning.Speed:profile==3?EncoderTuning.Default:EncoderTuning.Balanced),
        "every complete profile preserves full HD and applies its own bitrate, FPS and encoder tuning");
    Check(preset.SelectVideo(0,1,450,fullHd,false,false).Bitrate==video.Bitrate&&
        preset.SelectVideo(0,1,450,fullHd,false,false).Width==video.Width,"manual profile keeps selected bitrate and resolution");
    Check(LiveStreamOptions.ForProfile(profile,true).Audio&&preset.Normalize()==preset,"profile preserves audio preference and normalizes");
}
var fixedVideo=requestedOptions.SelectVideo(0,1,450,fullHd,true,false);
Check(fixedVideo.Width==960&&fixedVideo.Height==540&&fixedVideo.Fps==24&&fixedVideo.Bitrate==1_200_000
    &&(requestedOptions with {Adaptive=true}).SelectVideo(0,1,450,fullHd,true,false).Bitrate==600_000,
    "live resolution, frame rate, fixed bitrate and adaptive bitrate are applied independently");
var audioPackets=new List<byte[]>();
var sampleConverter=new RemoteAudioResampler(new NAudio.Wave.WaveFormat(48_000,16,2),audioPackets.Add);
var inputPcm=new byte[48_000*4/10];
for(int offset=0;offset<inputPcm.Length;offset+=2)
    System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(inputPcm.AsSpan(offset),8192);
sampleConverter.Push(inputPcm.AsSpan(0,3200));
sampleConverter.Push(inputPcm.AsSpan(3200));
Check(audioPackets.Count==5&&audioPackets.All(x=>RemoteAudioWire.IsFrame(x))&&
    System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(audioPackets[0].AsSpan(1)) is >=8000 and <=8300,
    "audio resampling preserves sample cadence and produces bounded 20 ms frames");
var invalidOptions=new LiveStreamOptions(Encoder:99,Chroma:422,Height:4320,Fps:120,BitrateKbps:100_000);
Check(invalidOptions.Normalize()==new LiveStreamOptions(BitrateKbps:8000),"host bounds authenticated live tuning input");
Check(VideoSpec.Select(1,1,450).Bitrate==1_000_000
    &&VideoSpec.Select(2,1,139).Bitrate==3_200_000&&VideoSpec.Select(2,1,140).Bitrate==2_720_000
    &&VideoSpec.Select(2,1,250).Bitrate==2_080_000&&VideoSpec.Select(2,1,450).Bitrate==1_600_000
    &&VideoSpec.Select(3,1,450).Bitrate==2_600_000,"H264 bitrate steps down early as acknowledgments slow");
var autoLow=VideoSpec.Select(0,0,0);
var autoHigh=VideoSpec.Select(0,2,0);
Check(autoLow.Bitrate<autoHigh.Bitrate&&(autoLow with {Bitrate=autoHigh.Bitrate})==autoHigh,
    "Auto changes bitrate without changing canvas or encoder tuning");
var videoPacket=VideoWire.Pack(new byte[]{0,0,0,1,0x65},new Size(1280,720),2);
Check(VideoWire.Read(videoPacket)==(new Size(1280,720),2),"H264 packet dimensions and generation");
var moreVideo=VideoWire.Pack(new byte[]{0,0,0,1,0x65},new Size(1280,720),2,true);
Check(moreVideo[0]==VideoWire.MoreMarker&&VideoWire.Read(moreVideo)==VideoWire.Read(videoPacket),"H264 multiple access units share batch ACK");
var rgb=new byte[4*4*4];var yuv=new byte[16*16*3/2];
for(int i=0;i<rgb.Length;i+=4)rgb[i+2]=255;
MfVideo.ToNv12(rgb,new Size(4,4),yuv,16,16);
using(var decodedRed=MfVideo.ToBitmap(yuv,new Size(4,4),16,16)){
    var color=decodedRed.GetPixel(2,2);
    Check(color.R>240&&color.G<15&&color.B<15,"NV12 conversion and padded frame");
}
var slowProbe=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var waitForProbe=MfVideo.WaitForProbeAsync(slowProbe.Task,TimeSpan.FromSeconds(2),CancellationToken.None);
Check(!waitForProbe.IsCompleted,"pending H264 probe gets a chance to finish");
slowProbe.SetResult(true);
Check(waitForProbe.GetAwaiter().GetResult(),"probe completing during authentication selects H264");
Check(!MfVideo.WaitForProbeAsync(Task.FromResult(false),TimeSpan.Zero,CancellationToken.None).GetAwaiter().GetResult(),
    "unavailable H264 is reported to the handshake");
var stalledProbe=new TaskCompletionSource<bool>();
Check(!MfVideo.WaitForProbeAsync(stalledProbe.Task,TimeSpan.Zero,CancellationToken.None).GetAwaiter().GetResult(),
    "stalled H264 probe does not block authentication");
bool h264Available=Task.Run(()=>MfVideo.Probe(new VideoSpec(64,64,30,500_000,EncoderTuning.Speed))).GetAwaiter().GetResult();
if(h264Available||Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"){
    Check(h264Available,"Media Foundation H264 capability probe");
    Check(Task.Run(MfVideo.ProbeDecoder).GetAwaiter().GetResult(),"720p H264 decoder initializes without a local encoder");
    Check(Task.Run(()=>MfVideo.Probe(speed with {Fps=30},roundtrip:false)).GetAwaiter().GetResult(),
        "720p H264 encoder probe produces output without a local decoder");
    Check(Task.Run(()=>MfVideo.Probe(speed)).GetAwaiter().GetResult(),
        "Media Foundation H264 Speed 720p60 roundtrip");
    Check(Task.Run(()=>MfVideo.Probe(balanced)).GetAwaiter().GetResult(),
        "Media Foundation H264 Balanced 900p60 roundtrip");
    Check(Task.Run(()=>MfVideo.Probe(balanced with {Fps=VideoWire.RetryFps})).GetAwaiter().GetResult(),
        "Media Foundation H264 Balanced 900p30 retry roundtrip");
    Check(Task.Run(()=>MfVideo.Probe(videoDetail)).GetAwaiter().GetResult(),
        "Media Foundation H264 Detail 1080p30 roundtrip");
}else Console.WriteLine("SKIP Media Foundation H264 unavailable on this machine");
if(Environment.GetEnvironmentVariable("FLAMESUPPORT_TEST_AVC444")=="1"){
    Check(!Avc444.CanEncodeAsync(CancellationToken.None).GetAwaiter().GetResult(),
        "missing optional codec leaves the process ready for a later installation");
    using(var startup=new RemoteForm(startServices:false)){
        startup.Show();
        var prepared=startup.PrepareCodecOnStartupAsync();
        Check(!prepared.IsCompleted,"first launch starts downloading the codec automatically");
        while(!prepared.IsCompleted){
            Application.DoEvents();
            Thread.Sleep(10);
        }
        prepared.GetAwaiter().GetResult();
        Check(AvcAddon.IsInstalled,"first launch installs the verified H.264 add-on");
        Check(startup.PrepareCodecOnStartupAsync().IsCompletedSuccessfully,
            "an installed add-on is reused on subsequent launches");
    }
    Check(Avc444.CanEncodeAsync(CancellationToken.None).GetAwaiter().GetResult(),"automatic startup prepares the AVC 4:4:4 encoder");
    Check(Avc444.CanDecodeAsync(CancellationToken.None).GetAwaiter().GetResult(),"automatic startup prepares the AVC 4:4:4 decoder");
    foreach(var backend in H264Backends.Hardware)
        Check(Avc444.IsEncoderInAddon(backend),$"{H264Backends.Name(backend)} is registered in the verified FFmpeg add-on");
    var spec=balanced with {Fps=30};
    var pixels=new byte[spec.Width*spec.Height*4];
    for(int i=0;i<pixels.Length;i+=4)pixels[i+2]=240;
    using var encoder=new Avc444Encoder(spec);
    using var decoder=new Avc444Decoder();
    using var compatEncoder=new Avc444Encoder(spec,chroma444:false);
    using var compatDecoder=new Avc444Decoder(chroma444:false);
    using var windowsDecoder=new MfVideoDecoder();
    bool ffmpegDecoded=false,windowsDecoded=false;
    for(int i=0;i<8;i++){
        var compatPacket=VideoWire.Pack(compatEncoder.Encode(pixels),balancedSize,1);
        using var compatImage=compatDecoder.Decode(compatPacket);
        using var windowsImage=windowsDecoder.Decode(compatPacket);
        ffmpegDecoded|=compatImage?.Size==balancedSize;
        windowsDecoded|=windowsImage?.Size==balancedSize;
    }
    Check(ffmpegDecoded&&windowsDecoded,"host-only add-on produces H264 4:2:0 for a Windows viewer");
    var lightweight=requestedOptions.SelectVideo(0,1,0,fullHd,true,false);
    var liteSize=new Size(lightweight.Width,lightweight.Height);
    using var liteEncoder=new Avc444Encoder(lightweight,chroma444:false);
    var liteBytes=liteEncoder.Encode(new byte[liteSize.Width*liteSize.Height*4]);
    using(var liteImage=compatDecoder.Decode(VideoWire.Pack(liteBytes,liteSize,2)))
        Check(liteImage?.Size==liteSize,"FFmpeg live 540p24 settings decode after a generation switch");
    Check(Task.Run(()=>MfVideo.Probe(spec,ffmpegDecoder:true)).GetAwaiter().GetResult(),
        "viewer-only add-on decodes a padded Windows H264 frame");
    for(int i=0;i<8;i++){
        var coded=encoder.Encode(pixels);
        using var image=decoder.Decode(VideoWire.Pack(coded,balancedSize,1));
        Check(image!=null&&image.Size==balancedSize&&image.GetPixel(300,300).R>210,
            $"AVC 4:4:4 900p30 frame {i+1} roundtrip");
    }
}
using(var ready=new LatestDesktopFrame()){
    int signals=0;ready.FrameAvailable=()=>signals++;
    ready.Publish(new Bitmap(2,2),1);
    ready.Publish(new Bitmap(3,3),2);
    var newestReady=ready.Take(out _)!.Value;using(newestReady.Image)Check(signals==2&&newestReady.Image.Width==3,"immediate presentation signal keeps latest frame");
}
var largeVideoPayload=new byte[600_000];
new Random(42).NextBytes(largeVideoPayload);
largeVideoPayload[0]=0;largeVideoPayload[1]=0;largeVideoPayload[2]=0;largeVideoPayload[3]=1;largeVideoPayload[4]=0x65;
var packet=VideoWire.Pack(largeVideoPayload,fullHd,3);
using var assembler=new ImageParts();
byte[]? received=null;
foreach(var part in ImageParts.Split(packet)){
    if(part.Length+36>524288)throw new Exception("relay limit");
    received=assembler.Add(part);
}
Check(received!=null&&packet.SequenceEqual(received),"exact reassembly");
Check(!VideoWire.IsVideo(0xF1)&&!VideoWire.IsVideo(0xF2)&&!VideoWire.IsVideo(0xF3),
    "legacy JPEG markers are rejected by the H264 stream");
var flow=new DesktopFrameWindow();
for(int i=0;i<4;i++)flow.Add(1000+i,100000);
Check(!flow.CanCapture&&flow.Pending==4,"bounded frame window");
Check(flow.Ack(1100)==100&&flow.CanCapture&&flow.Pending==3,"background acknowledgement");
Check(flow.Expired(12000),"oldest frame watchdog");
var stableWan=new DesktopFrameWindow();
for(int i=0;i<5;i++){stableWan.Add(i*1000,10000);stableWan.Ack(i*1000+150);}
Check(stableWan.BaseDelay==150&&stableWan.ExcessDelay==0&&stableWan.CongestionDelay==60&&
    DesktopFrameWindow.FlightLimit(150,60,0,true)==11,"stable WAN RTT is not mistaken for congestion");
for(int i=0;i<10;i++)stableWan.Add(6000+i,10000);
Check(stableWan.CanCaptureFor(true,60),"adaptive flight window sustains cadence over WAN");
stableWan.Add(6010,10000);
Check(!stableWan.CanCaptureFor(true,60),"adaptive flight window remains bounded");
for(int i=0;i<6;i++)stableWan.Ack(6500+i);
Check(stableWan.ExcessDelay>=70&&stableWan.CongestionDelay>=200&&DesktopFrameWindow.FlightLimit(150,60,100,true)<11,
    "rising ACK delay tightens the window and signals real congestion");
Check(DesktopFrameWindow.FlightLimit(1,60,0,true)==4,"LAN keeps a short in-flight window");
using(var slot=new LatestDesktopFrame()){
    slot.Publish(new Bitmap(2,2),10);
    slot.Publish(new Bitmap(3,3),20);
    var newest=slot.Take(out _)!.Value;
    using(newest.Image)Check(newest.Image.Width==3&&newest.Bytes==20,"latest frame replaces obsolete image");
    Check(slot.Take(out _)==null,"frame slot drained");
    Check(newest.ReadyAt>0&&slot.TakeReplacedCount()==1&&slot.TakeReplacedCount()==0,"pipeline tracks replaced decoded frames");
    slot.SetCursor(1,7);Check(slot.CursorState is {Kind:1,Epoch:7},"cursor state independent of frames");
    Check(RemoteCursor.Valid(1)&&!RemoteCursor.Valid(99)&&RemoteCursor.Resolve(1)==Cursors.Hand,"cursor mapping");
    slot.Publish(new Bitmap(4,4),30,7);
    var switched=slot.Take(out _)!.Value;using(switched.Image)Check(switched.Epoch==7,"monitor frame epoch preserved");
}
Check(MonitorInfo.Valid([new(0,1920,1080),new(1,2560,1440)]),"monitor list validation");
Check(!MonitorInfo.Valid([new(1,1920,1080)])&&!MonitorInfo.Valid([]),"invalid monitor list rejected");
using(var clip=new ClipboardWire()){
    string sample=string.Concat(Enumerable.Repeat("Καλημέρα 😀\r\n",1500));
    string? result=null;
    foreach(var part in ClipboardWire.Split(sample)){
        Check(part.Length+36<=4096,"clipboard relay packet size");
        result=clip.Add(part);
    }
    Check(result==sample,"clipboard Unicode round trip");
    Check(!ClipboardWire.Split(new string('x',ClipboardWire.MaxBytes+1)).Any(),"clipboard size cap");
    Check(ClipboardWire.Split("abc").Single()[1]==3,"single clipboard packet");
}

var dir=Directory.CreateTempSubdirectory();
try{
    string target=Path.Combine(dir.FullName,"old app.exe"),stage=target+".stage";
    File.WriteAllText(target,"old");File.WriteAllText(stage,"new");
    string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(stage)));
    string json=System.Text.Json.JsonSerializer.Serialize(new {draft=false,prerelease=false,tag_name="v1.0.25",assets=new[]{new{name="RemoteConnect.exe",browser_download_url="https://github.com/Andrew201456/remoteconnect/releases/download/v1.0.25/RemoteConnect.exe",size=3,digest="sha256:"+hash}}});
    var release=Updater.Parse(json,new Version(1,0,24,0))!;
    Check(release.Version==new Version(1,0,25,0),"new release");
    Check(Updater.DownloadText(release.Version,42)=="Λήψη νέας έκδοσης v1.0.25 · 42%","update shows version and progress");
    Check(Updater.ConfirmationText(release.Version).Contains("v1.0.25")&&Updater.ConfirmationText(release.Version).Contains("Θέλεις"),"manual update confirmation");
    var renamed=Updater.Parse(json.Replace("RemoteConnect.exe","FlameSupport.exe"),new Version(1,0,24,0))!;
    Check(renamed.Url.AbsolutePath.EndsWith("/FlameSupport.exe"),"renamed update asset");
    Check(Updater.Parse(json,release.Version)==null&&Updater.Parse(json,new Version(1,0,26,0))==null,"no downgrade");
    try{Updater.Parse(json.Replace("github.com","invalid.example"),new Version(1,0));throw new Exception("foreign URL accepted");}catch(InvalidDataException){}
    Updater.Verify(stage,release);
    try{Updater.Verify(target,release);throw new Exception("bad digest accepted");}catch(InvalidDataException){}
    try{Updater.Replace(stage,target,hash,()=>throw new IOException("restart failed"));}catch(IOException){}
    Check(File.ReadAllText(target)=="old","rollback");
    Updater.Replace(stage,target,hash,()=>{});
    Check(File.ReadAllText(target)=="new"&&File.ReadAllText(target+".previous")=="old","replace and backup");
    // A previous backup can still be locked by antivirus or another process.
    // Updating must succeed without deleting it.
    File.WriteAllText(stage,"third");
    string nextHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(stage)));
    using(var locked=new FileStream(target+".previous",FileMode.Open,FileAccess.Read,FileShare.Read)){
        Updater.Replace(stage,target,nextHash,()=>{});
        Check(File.ReadAllText(target)=="third","locked previous backup does not prevent update");
        Check(Directory.GetFiles(dir.FullName,"*.rollback-*").Length==1,"locked backup keeps recovery copy");
    }
    // A transient sharing violation must be retried, not reported as a failed update.
    using(var held=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read)){
        var releaseLock=Task.Run(async()=>{await Task.Delay(750);held.Dispose();});
        Updater.Replace(stage,target,nextHash,()=>{});
        releaseLock.GetAwaiter().GetResult();
        Check(File.ReadAllText(target)=="third","retry temporarily locked executable");
    }
}finally{dir.Delete(true);}

using var form=new RemoteForm(startServices:false);
static IEnumerable<Control> Children(Control root){
    foreach(Control c in root.Controls){
        yield return c;
        foreach(var child in Children(c))yield return child;
    }
}
static void WaitForHover(ActionButton button,float expected)
{
    long stop=Environment.TickCount64+1_500;
    while(button.HoverAmount!=expected&&Environment.TickCount64<stop){
        Application.DoEvents();
        Thread.Sleep(5);
    }
    Check(button.HoverAmount==expected,expected==1?"hover animates into its highlight":"hover fades back to rest");
}

form.Show();
Application.DoEvents();
if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"){
    var profile=Children(form).OfType<Button>().Single(b=>b.Text=="Αντιγραφή");
    var previousCursor=Cursor.Position;
    var nativeBounds=SystemInformation.VirtualScreen;
    var probePoint=profile.PointToScreen(new Point(profile.Width/2,profile.Height/2));
    if(nativeBounds.Contains(probePoint)&&RemotePointer.Send(probePoint,nativeBounds)){
        try{
            long deadline=Environment.TickCount64+1_000;
            while(Cursor.Position!=probePoint&&Environment.TickCount64<deadline){
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Check(Cursor.Position==probePoint,"Windows accepts native pointer movement in a live window");
        }finally{
            RemotePointer.Send(previousCursor,nativeBounds);
            Application.DoEvents();
        }
    }else Console.WriteLine("SKIP native pointer movement: no interactive input desktop");
    if(!SystemInformation.HighContrast){
        var hoverButton=(ActionButton)profile;
        var enter=typeof(ActionButton).GetMethod("OnMouseEnter",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        var leave=typeof(ActionButton).GetMethod("OnMouseLeave",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        hoverButton.Enabled=false;
        hoverButton.Enabled=true;
        enter.Invoke(hoverButton,[EventArgs.Empty]);
        Check(hoverButton.HoverAmount==0,"hover starts at the resting color");
        WaitForHover(hoverButton,1);
        leave.Invoke(hoverButton,[EventArgs.Empty]);
        Check(hoverButton.HoverAmount==1,"hover exit starts at its current color");
        WaitForHover(hoverButton,0);
    }

}
var streamButton=Children(form).OfType<Button>().Single(b=>b.Name=="LiveStreamOptionsButton");
Check(streamButton.AccessibleName=="Ρυθμίσεις συνεδρίας"&&streamButton.Text.EndsWith("▾"),"remote toolbar offers a stream dropdown");
var optionEvents=new List<LiveStreamOptions>();
var volumeEvents=new List<int>();
using(var streamMenu=new LiveSessionMenu(optionEvents.Add,volumeEvents.Add)){
    streamMenu.Configure(LiveSessionMenu.BalancedProfile,84,true,true,true,true);
    ToolStripMenuItem Group(string label)=>streamMenu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text==label);
    ToolStripMenuItem Choice(string group,string label)=>Group(group).DropDownItems.OfType<ToolStripMenuItem>()
        .Single(i=>i.Text==label);
    void Pick(string group,string label){
        if(!streamMenu.Visible)streamMenu.Show(form,new Point(20,35));
        Group(group).ShowDropDown();
        Application.DoEvents();
        Check(Group(group).DropDown.Visible,"stream choices open as a native submenu");
        Check(Screen.FromControl(form).WorkingArea.Contains(Group(group).DropDown.Bounds),
            "stream submenu remains inside the session display");
        Choice(group,label).PerformClick();
        Application.DoEvents();
    }
    Check(!streamMenu.Items.OfType<ToolStripMenuItem>().Any(item=>item.Text=="Ανάλυση")&&Group("Προφίλ ροής").DropDownItems.OfType<ToolStripMenuItem>().Select(item=>item.Text).SequenceEqual(new[]{LiveSessionMenu.DetailLabel,LiveSessionMenu.BalancedLabel,LiveSessionMenu.FastLabel})&&Choice("Προφίλ ροής",LiveSessionMenu.BalancedLabel).Checked,
        "resolution menu uses descriptive choices and reflects the starting profile");
    Pick("Προφίλ ροής",LiveSessionMenu.DetailLabel);
    Check(optionEvents.Count==1&&optionEvents[0]==LiveSessionMenu.DetailProfile&&Choice("Προφίλ ροής",LiveSessionMenu.DetailLabel).Checked,
        "selecting resolution applies immediately and stays checked");
    Pick("Bitrate","1,2 Mbps");
    Pick("Χρώμα","4:4:4");
    Pick("Κωδικοποιητής H.264","Windows Media Foundation");
    Check(optionEvents.Count==4&&optionEvents[3] is {Height:1080,BitrateKbps:1200,Encoder:1,Chroma:0}
        &&!Choice("Χρώμα","4:4:4").Enabled,"successive picks retain earlier options and resolve incompatible chroma");
    Pick("Ήχος","Ήχος συστήματος");
    Check(optionEvents.Count==5&&optionEvents[4].Audio,"audio toggle applies without a separate button");
    var slider=(TrackBar)Group("Ήχος").DropDownItems.OfType<ToolStripControlHost>().Single().Control;
    Check(slider.Value==84&&volumeEvents.Count==0,"opening the volume slider preserves local volume");
    slider.Value=35;
    Check(volumeEvents.SequenceEqual(new[]{35}),"volume updates immediately in the dropdown");
    streamMenu.SetDiagnostics("Κωδικοποίηση 5,0 ms");
    Check(Choice("Μετρήσεις συνεδρίας","Αντιγραφή μετρήσεων").Enabled,"diagnostics are available in the same dropdown");
    Group("Επαναφορά προφίλ").PerformClick();
    Check(optionEvents.Count==6&&optionEvents[^1]==LiveStreamOptions.ForProfile(3,true)&&volumeEvents.SequenceEqual(new[]{35,100}),
        "reset applies default options and volume immediately");
    streamMenu.Configure(new LiveStreamOptions(Chroma:444,Adaptive:false),100,true,true,true,true,1<<(int)H264Backend.Nvenc);
    Check(Choice("Κωδικοποιητής H.264","NVIDIA NVENC").Enabled
        &&!Choice("Κωδικοποιητής H.264","Intel Quick Sync").Enabled
        &&!Choice("Κωδικοποιητής H.264","AMD AMF").Enabled,
        "hardware dropdown reflects the individual host capabilities");
    Pick("Κωδικοποιητής H.264","NVIDIA NVENC");
    Check(optionEvents.Count==7&&optionEvents[^1].Encoder==(int)H264Backend.Nvenc&&optionEvents[^1].Chroma==0
        &&!Choice("Χρώμα","4:4:4").Enabled,"hardware selection applies immediately and switches to compatible chroma");
    Pick("Προφίλ ροής",LiveSessionMenu.FastLabel);
    Check(optionEvents.Count==8&&optionEvents[^1]==LiveSessionMenu.FastProfile&&
        optionEvents[^1] is {Encoder:0,Chroma:420,Height:1080,Fps:30,BitrateKbps:1600,Adaptive:false,Audio:false,Profile:1}&&
        Choice("Χρώμα","4:2:0").Checked&&Choice("Προφίλ ροής",LiveSessionMenu.FastLabel).Checked,
        "fast profile applies all low-latency settings together");
    Pick("Προφίλ ροής",LiveSessionMenu.BalancedLabel);
    Check(optionEvents[^1]==LiveSessionMenu.BalancedProfile&&Choice("Προφίλ ροής",LiveSessionMenu.BalancedLabel).Checked,"balanced profile applies in one click");
    Pick("Προφίλ ροής",LiveSessionMenu.DetailLabel);
    Check(optionEvents[^1]==LiveSessionMenu.DetailProfile&&Choice("Προφίλ ροής",LiveSessionMenu.DetailLabel).Checked,"resolution priority applies in one click");
    Group("Αυτόματη προσαρμογή").PerformClick();
    Check(optionEvents[^1].IsAutomatic&&Group("Αυτόματη προσαρμογή").Checked&&!Choice("Προφίλ ροής",LiveSessionMenu.DetailLabel).Checked,"automatic mode clears manual profile selection");
    Pick("Bitrate","1,2 Mbps");
    Check(optionEvents[^1] is {Adaptive:false,BitrateKbps:1200}&&!Group("Αυτόματη προσαρμογή").Checked,"manual adjustment immediately exits automatic mode");
    Group("Αυτόματη προσαρμογή").PerformClick();
    Pick("Προφίλ ροής",LiveSessionMenu.FastLabel);
    Check(optionEvents[^1]==LiveSessionMenu.FastProfile&&!Group("Αυτόματη προσαρμογή").Checked,"manual preset exits automatic mode");
    streamMenu.Close();
}
var autoMode=LiveStreamOptions.ForAutomatic();
var autoVideo=autoMode.SelectVideo(3,2,0,fullHd,false,false);
var congestedVideo=autoMode.SelectVideo(1,0,450,fullHd,false,false);
Check(autoMode.IsAutomatic&&autoVideo.Width==1920&&autoVideo.Height==1080&&autoVideo.Fps==60&&autoVideo.Tuning==EncoderTuning.Speed&&congestedVideo.Width==1920&&congestedVideo.Bitrate<autoVideo.Bitrate,"automatic mode owns resolution, bitrate and encoder tuning independently of the previous preset");
Check(!MfDesktopCapture.BitrateRestartNeeded(3200000,3000000)&&MfDesktopCapture.BitrateRestartNeeded(3200000,2000000),"hardware encoder ignores small bitrate fluctuations");
Check(LiveSessionMenu.ClampMenuLocation(new Rectangle(1850,1010,300,200),new Rectangle(0,0,1920,1040))==new Point(1620,840)&&
    LiveSessionMenu.ClampMenuLocation(new Rectangle(-2000,-50,300,200),new Rectangle(-1920,0,1920,1040))==new Point(-1920,0),
    "stream menus clamp to their own display even with negative monitor coordinates");
Check(typeof(FlameMark).Assembly.GetManifestResourceInfo("FlameSupport.Icon")!=null,"preview includes the real application icon");
foreach(int width in new[]{780,460,740}){
    form.ClientSize=new Size(width,530);
    // Reproduce layout invalidations from minimize/restore and a large window.
    int originalHeight=Children(form).OfType<Button>().Single(b=>b.Text=="Σύνδεση").Height;
    form.WindowState=FormWindowState.Minimized;
    form.WindowState=FormWindowState.Normal;
    form.ClientSize=new Size(width,900);form.PerformLayout();
    Check(Children(form).OfType<Button>().Single(b=>b.Text=="Σύνδεση").Height==originalHeight,"connect height after restore and resize");
    form.ClientSize=new Size(width,530);form.PerformLayout();
    using var preview=new Bitmap(form.Width,form.Height);
    form.DrawToBitmap(preview,new Rectangle(Point.Empty,preview.Size));
    var controls=Children(form).ToList();
    Check(controls.OfType<Button>().Count(b=>b.Text=="Έλεγχος για ενημερώσεις")==1,"single home updater");
    var inputs=controls.OfType<TextBox>().ToList();
    Check(inputs.Count==3,"ID and connection inputs");
    Check(inputs.Count(b=>b.ReadOnly)==1&&inputs.Count(b=>b.UseSystemPasswordChar)==1,
        "read-only device ID and masked password");
    var connectionForm=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="ConnectionForm");
    var devicePanel=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="DevicePanel");
    var workspace=(TableLayoutPanel)connectionForm.Parent!;
    var connectCell=workspace.GetCellPosition(connectionForm);
    var deviceCell=workspace.GetCellPosition(devicePanel);
    Check(width>=700
        ?deviceCell.Column==0&&connectCell.Column==1&&connectCell.Row==deviceCell.Row
        :connectCell.Column==deviceCell.Column&&deviceCell.Row==0&&connectCell.Row==1,
        "home workspace reflows between side-by-side panels and a compact stack");
    Check(controls.OfType<ActionButton>().Single(b=>b.Text=="Αντιγραφή").AccessibleName=="Αντιγραφή του ID μου",
        "copy icon has an accessible name");
    Check(connectionForm.Controls.OfType<Label>().Any(l=>l.Text=="ID υπολογιστή")
        &&connectionForm.Controls.OfType<Label>().Any(l=>l.Text=="Κωδικός πρόσβασης"),
        "input labels stay visible independently of the field content");
    Check(!controls.OfType<Button>().Any(b=>b.Name=="ProfileButton"),"home has no pre-connection quality selector");
    var sessionToolbar=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="SessionToolbar");
    var sessionRoot=(TableLayoutPanel)sessionToolbar.Parent!;
    var settingsButton=(Button)sessionToolbar.GetControlFromPosition(3,0)!;
    var systemButton=(Button)sessionToolbar.GetControlFromPosition(2,0)!;
    Check(systemButton.Name=="SessionSystemActions"&&systemButton.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Select(i=>i.Text).SequenceEqual(new[]{"Επανεκκίνηση","Ctrl + Alt + Del","Τερματισμός"}),"system actions are on the top toolbar");
    Check(sessionToolbar.RowCount==1&&sessionToolbar.ColumnCount==5&&sessionToolbar.GetControlFromPosition(4,0)?.Name=="SessionDisconnect",
        "session uses one toolbar row with a fixed disconnect position");
    var settingsItems=settingsButton.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Select(i=>i.Text).ToArray();
    Check(settingsButton.Name=="LiveStreamOptionsButton"&&settingsItems.Contains("Οθόνη 1")&&settingsItems.Contains("Μέγεθος εικόνας")&&settingsItems.Contains("Πλήρης οθόνη")&&
        settingsItems.Count(i=>i=="Προφίλ ροής")==1&&!settingsItems.Contains("Ανάλυση")&&!settingsItems.Contains("Προφίλ ποιότητας"),
        "one session dropdown contains monitor, view, fullscreen and a single profile selector");
    var connect=controls.OfType<Button>().Single(b=>b.Text=="Σύνδεση");
    var connectionStatus=controls.OfType<Label>().Single(label=>label.Name=="ConnectionStatus");
    var sessionLayout=(TableLayoutPanel)connectionStatus.Parent!;
    var sessionButtons=sessionLayout.GetControlFromPosition(0,0)!;
    connectionStatus.Text="Το άλλο PC δεν ολοκλήρωσε τη σύνδεση. Έλεγξε ότι είναι Online.";
    sessionLayout.PerformLayout();
    form.PerformLayout();
    Check(sessionLayout.GetRow(connectionStatus)==1&&connectionStatus.Top>=sessionButtons.Bottom
        &&sessionLayout.ClientRectangle.Contains(connectionStatus.Bounds),"connection status stays visible below session controls");
    Check(connect.Width>150,"full width connect button");
    Check(connect.Height==connect.MinimumSize.Height&&connect.Height==connect.MaximumSize.Height,"fixed connect button height");
    var updateButton=controls.OfType<Button>().Single(b=>b.Text=="Έλεγχος για ενημερώσεις");
    Check(updateButton.Visible&&updateButton.Bottom<=updateButton.Parent!.ClientSize.Height
        &&form.PointToClient(updateButton.PointToScreen(new Point(0,updateButton.Height))).Y<=form.ClientSize.Height,
        "update action fits in the compact home window");
    var progress=controls.OfType<Label>().Single(l=>l.Name=="UpdateProgress");
    var footer=(TableLayoutPanel)progress.Parent!;
    var content=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="MainContent");
    Check(content.Parent==footer.Parent&&content.Bottom<=footer.Top,"footer is outside the scrollable home content");

    const string progressText="Λήψη νέας έκδοσης v1.0.60 · 52%";
    updateButton.Enabled=false;
    connectionStatus.Text="Προσωρινή παύση πρόσβασης";
    form.SetUpdateProgress(progressText);
    footer.PerformLayout();
    form.PerformLayout();
    Application.DoEvents();
    var measured=TextRenderer.MeasureText(progressText,progress.Font,Size.Empty,TextFormatFlags.SingleLine);
    var screenBounds=new Rectangle(form.PointToClient(progress.PointToScreen(Point.Empty)),progress.Size);
    Check(progress.Visible&&progress.Text==progressText&&progress.Width>=measured.Width&&progress.Height>=measured.Height
        &&footer.ClientRectangle.Contains(progress.Bounds)&&form.ClientRectangle.Contains(screenBounds)
        &&content.Bottom<=footer.Top&&updateButton.Text=="Έλεγχος για ενημερώσεις",
        "download progress remains fully visible in the compact updater footer");

    if(width==460){
        var connectionBounds=new Rectangle(content.PointToClient(connectionForm.PointToScreen(Point.Empty)),connectionForm.Size);
        Check(content.ClientRectangle.Contains(connectionBounds),"compact connection card remains fully visible during an update");
        if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1"){
            form.DrawToBitmap(preview,new Rectangle(Point.Empty,preview.Size));
            using var buffer=new MemoryStream();
            preview.Save(buffer,ImageFormat.Png);
            string encoded=Convert.ToBase64String(buffer.ToArray());
            for(int i=0;i<encoded.Length;i+=1_000)
                Console.WriteLine("UI_UPDATE_PREVIEW_PNG "+encoded.Substring(i,Math.Min(1_000,encoded.Length-i)));
        }
    }
    form.SetUpdateProgress(null);
    updateButton.Enabled=true;
    Check(!progress.Visible,"updater footer releases its progress row after the download");
    if((width==780||width==460)&&Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1"){
        inputs.Single(b=>b.ReadOnly).Text="123 456 789";
        foreach(var input in inputs.Where(b=>!b.ReadOnly))input.Enabled=true;
        connect.Enabled=true;
        controls.OfType<Button>().Single(b=>b.Text=="Αντιγραφή").Enabled=true;
        controls.OfType<Button>().Single(b=>b.Text=="Επανάληψη").Visible=false;
        connectionStatus.Text="Online";
        form.PerformLayout();
        Application.DoEvents();
        form.DrawToBitmap(preview,new Rectangle(Point.Empty,preview.Size));
        var buttonOrigin=form.PointToClient(connect.PointToScreen(Point.Empty));
        var buttonSamplePoint=connect.PointToScreen(new Point(14,10));
        var sourcePoint=new Point(buttonSamplePoint.X-form.Left,buttonSamplePoint.Y-form.Top);
        Check(form.ClientRectangle.Contains(buttonOrigin)&&connect.Visible&&
            new Rectangle(Point.Empty,preview.Size).Contains(sourcePoint)&&
            preview.GetPixel(sourcePoint.X,sourcePoint.Y).R>150,"WinForms preview paints the primary action");
        using var buffer=new MemoryStream();
        preview.Save(buffer,ImageFormat.Png);
        string encoded=Convert.ToBase64String(buffer.ToArray());
        for(int i=0;i<encoded.Length;i+=1_000)
            Console.WriteLine((width==780?"UI_WIDE_PREVIEW_PNG ":"UI_COMPACT_PREVIEW_PNG ")+
                encoded.Substring(i,Math.Min(1_000,encoded.Length-i)));
    }
    if(width==780||width==460){
        var homeRoot=content.Parent!;
        homeRoot.Hide();
        sessionRoot.Show();
        sessionRoot.PerformLayout();
        sessionToolbar.PerformLayout();
        Application.DoEvents();
        var viewport=sessionRoot.GetControlFromPosition(0,1)!;
        Check(sessionToolbar.Height<=sessionToolbar.LogicalToDeviceUnits(46)&&viewport.Top==sessionToolbar.Bottom&&
            viewport.Height>form.ClientSize.Height*0.8&&
            sessionToolbar.ClientRectangle.Contains(sessionToolbar.GetControlFromPosition(4,0)!.Bounds),
            "connected layout gives the remaining space to the viewport at wide and compact widths");
        if(width==780&&Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1"){
            form.DrawToBitmap(preview,new Rectangle(Point.Empty,preview.Size));
            using var buffer=new MemoryStream();
            preview.Save(buffer,ImageFormat.Png);
            string encoded=Convert.ToBase64String(buffer.ToArray());
            for(int i=0;i<encoded.Length;i+=1_000)
                Console.WriteLine("UI_SESSION_PREVIEW_PNG "+encoded.Substring(i,Math.Min(1_000,encoded.Length-i)));
        }
        sessionRoot.Hide();
        homeRoot.Show();
    }

}
}}
