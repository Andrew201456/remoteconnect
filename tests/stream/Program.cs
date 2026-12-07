using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class StreamChecks {
[STAThread] public static void Main(){
ApplicationConfiguration.Initialize();
static void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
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
// Verify native memory layout, GDI+ sharing, and repeated use without a live peer.
using(var buffer=new NativeDesktopBuffer(64,48)){
    buffer.Image.SetPixel(0,0,Color.Red);
    buffer.Image.SetPixel(63,47,Color.Blue);
    var raw=buffer.Pixels;
    Check(raw.Length==64*48*4&&raw[2]==255&&raw[0]==0&&raw[^4]==255&&raw[^2]==0,"native DIB shared top-down pixels");
    byte[] jpegNative=FastCapture.Encode(buffer.Image,85,true);
    using var jpegStream=new MemoryStream(jpegNative);
    using var decoded=Image.FromStream(jpegStream);
    Check(decoded.Width==64&&decoded.Height==48,"native DIB JPEG encoding");
}
Check(ViewerBox.ImageBounds(new Size(1000,800),new Size(1920,1080),0)==new Rectangle(0,119,1000,562),"fit geometry");
Check(ViewerBox.ImageBounds(new Size(1920,1080),new Size(1920,1080),1)==new Rectangle(0,0,1920,1080),"native image geometry");
Check(ViewerBox.ImageBounds(new Size(1000,800),new Size(1920,1080),2)==new Rectangle(0,0,1000,800),"stretch geometry");
Check(ViewerBox.RemotePoint(new Point(500,400),new Rectangle(0,0,1000,800))==new Point(5000,5000),"stretch pointer coordinates");
Check(FastCapture.ParallelRegions(3,200000,4)&&!FastCapture.ParallelRegions(1,200000,4)&&!FastCapture.ParallelRegions(3,10000,4),"bounded parallel patch encoding");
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
Check(FastCapture.ParallelDegree(8)==4&&FastCapture.ParallelDegree(2)==1,"bounded CPU parallelism");
var big=new Rectangle(16,32,1600,912);
var bands=FastCapture.SplitLargePatch([big],8);
Check(bands.Count==4&&bands.Sum(r=>r.Width*r.Height)==big.Width*big.Height&&bands.All(r=>big.Contains(r))&&bands.Zip(bands.Skip(1)).All(pair=>pair.First.Bottom==pair.Second.Top),"large patch bands cover exactly the original region");
Check(FastCapture.SplitLargePatch([new Rectangle(0,0,64,64)],8).Count==1,"small patch unchanged");
var fullHd=new Size(1920,1080);
var balancedSize=new Size(1600,900);
var speedSize=new Size(1280,720);
Size[] profileSizes=[balancedSize,speedSize,balancedSize,fullHd];
Check(Enumerable.Range(0,profileSizes.Length).All(mode=>Enumerable.Range(0,3).All(level=>{
    var expected=profileSizes[mode];
    var jpegProfile=StreamProfile.SelectV3(mode,level,fullHd);
    var avc=VideoSpec.Select(mode,level,450,fullHd);
    int expectedFps=mode==3?30:60;
    return new Size(jpegProfile.Width,jpegProfile.Height)==expected&&jpegProfile.Interval==1000/expectedFps
        &&new Size(avc.Width,avc.Height)==expected&&avc.Fps==expectedFps;
})), "Speed, Balanced and Auto target 60 FPS; Detail keeps 1080p at 30 FPS on both codecs");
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
Check(speed==new VideoSpec(1280,720,60,2_800_000,EncoderTuning.Speed),"H264 Speed profile and 60 FPS cap");
Check(balanced==new VideoSpec(1600,900,60,4_800_000,EncoderTuning.Balanced),
    "H264 Balanced uses fast encoder tuning and a moderate bitrate");
Check(videoDetail==new VideoSpec(1920,1080,30,8_000_000),"H264 Detail keeps the Full HD bitrate");
Check(VideoSpec.Select(1,1,450).Bitrate==1_500_000
    &&VideoSpec.Select(2,1,250).Bitrate==3_600_000&&VideoSpec.Select(2,1,450).Bitrate==2_400_000
    &&VideoSpec.Select(3,1,450).Bitrate==4_000_000,"H264 bitrate tiers");
var autoLow=VideoSpec.Select(0,0,0);
var autoHigh=VideoSpec.Select(0,2,0);
Check(autoLow.Bitrate<autoHigh.Bitrate&&(autoLow with {Bitrate=autoHigh.Bitrate})==autoHigh,
    "Auto changes bitrate without changing canvas or encoder tuning");
Check(StreamProfile.SelectV3(1,1).Quality==82&&StreamProfile.SelectV3(2,1).Quality==90&&StreamProfile.SelectV3(3,1).Quality==95,
    "JPEG profiles preserve the improved compression quality");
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
    "unavailable H264 leaves JPEG negotiable");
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
}else Console.WriteLine("SKIP Media Foundation H264 unavailable; JPEG fallback remains active");
using(var ready=new LatestDesktopFrame()){
    int signals=0;ready.FrameAvailable=()=>signals++;
    ready.Publish(new Bitmap(2,2),1);
    ready.Publish(new Bitmap(3,3),2);
    var newestReady=ready.Take()!.Value;using(newestReady.Image)Check(signals==2&&newestReady.Image.Width==3,"immediate presentation signal keeps latest frame");
}
const int w=641,h=359;
var old=new byte[w*h*4];var next=new byte[old.Length];
Check(FastCapture.Changes(next,old,w,h,true,true).Count==0,"idle skips encoding");
Check(FastCapture.Changes(next,old,w,h,false,true).Single()==new Rectangle(0,0,w,h),"quality change refreshes full image");
next[0]=next[^1]=1;
var sparse=FastCapture.Changes(next,old,w,h,true,true);
Check(sparse.Count==2 && sparse.Any(r=>r.Contains(0,0)) && sparse.Any(r=>r.Contains(w-1,h-1)),"distant changes and partial edge tiles");
Check(FastCapture.Changes(next,old,w,h,true,false).Count==1,"legacy single patch");
var random=new Random(42);
for(int i=0;i<80;i++){
    Array.Clear(next);
    var points=Enumerable.Range(0,i+1).Select(_=>new Point(random.Next(w),random.Next(h))).ToList();
    foreach(var pt in points)next[4*(pt.Y*w+pt.X)]=1;
    var changes=FastCapture.Changes(next,old,w,h,true,true);
    if(changes.Count>12||points.Any(pt=>!changes.Any(r=>r.Contains(pt))))throw new Exception("lost change");
}
Check(Enumerable.Range(0,4).All(mode=>new[]{true,false}.All(modern=>{
    var jpegProfile=StreamProfile.Select(mode,1,modern);
    return jpegProfile.Width==1280&&jpegProfile.Height==720;
})), "legacy JPEG presets keep the same virtual canvas");
using var image=new Bitmap(1920,1080,PixelFormat.Format32bppRgb);
var bits=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.WriteOnly,image.PixelFormat);
try{var raw=new byte[bits.Stride*image.Height];random.NextBytes(raw);Marshal.Copy(raw,0,bits.Scan0,raw.Length);}
finally{image.UnlockBits(bits);}
var jpeg=FastCapture.Encode(image,91,true);
Check(jpeg.Length>490000,"large JPEG retained");
var packet=new byte[jpeg.Length+1];packet[0]=0xF1;jpeg.CopyTo(packet,1);
using var assembler=new ImageParts();
byte[]? received=null;
foreach(var part in ImageParts.Split(packet)){
    if(part.Length+36>524288)throw new Exception("relay limit");
    received=assembler.Add(part);
}
Check(received!=null&&packet.SequenceEqual(received),"exact reassembly");
using(var detailCanvas=new DesktopCanvas()){
    var decodedDetail=detailCanvas.Apply(packet,true)??throw new InvalidOperationException("Detail JPEG failed to decode.");
    using var detailImage=decodedDetail.Image;
    Check(detailImage.Size==fullHd,"viewer accepts a full 1080p JPEG frame");
}
Check(FastCapture.Encode(image,70,false).Length<=350000,"legacy fallback compression");
Check(FastCapture.Encode(image,84,true,260000).Length<=260000,"single-message JPEG budget");
Check(FastCapture.RegionBudget(260000,100,200)==130000,"dirty area budget");
Check(FastCapture.RegionBudget(260000,1,10000)==12000,"small patch budget floor");
Check(FastCapture.NextQuality(84,800000,260000)==48,"large JPEG skips repeated small quality steps");
Check(FastCapture.InitialQuality(88,260000,64,240000,260000)==64,"reuse successful compression quality");
Check(FastCapture.InitialQuality(88,260000,64,100000,260000)==88,"recover quality on simpler content");
var congested=StreamProfile.SelectV3(2,1);
Check(congested.CongestionBudget(450)<congested.ByteBudget&&congested.CongestionBudget(50)==congested.ByteBudget,"adaptive byte budget");
Check(StreamProfile.NeedsRefresh(5000,0)&&!StreamProfile.NeedsRefresh(5999,5000)&&StreamProfile.NeedsRefresh(6000,5000),"periodic independent refresh");
Check(StreamProfile.Select(2,1,true).Quality>StreamProfile.Select(1,1,true).Quality,"JPEG quality profiles keep their focus");
Check(StreamProfile.SelectV3(0,2).Interval<=33,"fast auto capture interval");
var flow=new DesktopFrameWindow();
for(int i=0;i<4;i++)flow.Add(1000+i,100000);
Check(!flow.CanCapture&&flow.Pending==4,"bounded frame window");
Check(flow.Ack(1100)==100&&flow.CanCapture&&flow.Pending==3,"background acknowledgement");
Check(flow.Expired(12000),"oldest frame watchdog");
using(var slot=new LatestDesktopFrame()){
    slot.Publish(new Bitmap(2,2),10);
    slot.Publish(new Bitmap(3,3),20);
    var newest=slot.Take()!.Value;
    using(newest.Image)Check(newest.Image.Width==3&&newest.Bytes==20,"latest frame replaces obsolete image");
    Check(slot.Take()==null,"frame slot drained");
    Check(newest.ReadyAt>0&&slot.TakeReplacedCount()==1&&slot.TakeReplacedCount()==0,"pipeline tracks replaced decoded frames");
    slot.SetCursor(1,7);Check(slot.CursorState is {Kind:1,Epoch:7},"cursor state independent of frames");
    Check(RemoteCursor.Valid(1)&&!RemoteCursor.Valid(99)&&RemoteCursor.Resolve(1)==Cursors.Hand,"cursor mapping");
    slot.Publish(new Bitmap(4,4),30,7);
    var switched=slot.Take()!.Value;using(switched.Image)Check(switched.Epoch==7,"monitor frame epoch preserved");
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
    var profile=Children(form).OfType<Button>().Single(b=>b.Name=="ProfileButton");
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
    var qualityMenu=profile.ContextMenuStrip
        ??throw new InvalidOperationException("The profile button has no menu.");
    for(int repeat=0;repeat<4;repeat++){
        profile.PerformClick();
        Application.DoEvents();
        Check(qualityMenu.Visible&&!qualityMenu.IsDisposed,"quality menu opens on profile click");
        var items=qualityMenu.Items.OfType<ToolStripMenuItem>().ToArray();
        int current=Array.FindIndex(items,item=>item.Checked);
        Check(current>=0,"current profile is checked when the menu opens");
        var nextProfile=items[(current+1)%items.Length];
        // This uses WinForms' item click and auto-close processing.
        nextProfile.PerformClick();
        Application.DoEvents();
        Check(!qualityMenu.Visible&&!qualityMenu.IsDisposed&&profile.Text.StartsWith(nextProfile.Text,StringComparison.Ordinal),
            "selecting a quality keeps the WinForms menu reusable");
    }
}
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
        ?connectCell.Column==0&&deviceCell.Column==1&&connectCell.Row==deviceCell.Row
        :connectCell.Column==deviceCell.Column&&deviceCell.Row==0&&connectCell.Row==1,
        "home workspace reflows between side-by-side panels and a compact stack");
    Check(controls.OfType<ActionButton>().Single(b=>b.Text=="Αντιγραφή").AccessibleName=="Αντιγραφή του ID μου",
        "copy icon has an accessible name");
    Check(connectionForm.Controls.OfType<Label>().Any(l=>l.Text=="ID υπολογιστή")
        &&connectionForm.Controls.OfType<Label>().Any(l=>l.Text=="Κωδικός πρόσβασης"),
        "input labels stay visible independently of the field content");
    Check(controls.OfType<Button>().Single(b=>b.Name=="ProfileButton").AccessibleName=="Ποιότητα εικόνας",
        "profile menu retains an accessible name");
    Check(controls.Count(c=>c.Name=="ToolbarSeparator")==4,"four toolbar category separators");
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
}
}}
