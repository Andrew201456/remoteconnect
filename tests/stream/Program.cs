using System.Drawing.Imaging;

internal static class StreamChecks {
[STAThread] public static void Main(string[] args){
if(args is ["--image-quality"]){
    try{ScreenQualityChecks.Verify();}
    catch(Exception ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=1;}
    return;
}
ApplicationConfiguration.Initialize();
WpfUiChecks.Verify();
static void CaptureSurface(Control control,string name){
    if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")!="1")return;
    using var image=new Bitmap(control.Width,control.Height);
    control.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
    using var data=new MemoryStream();
    image.Save(data,ImageFormat.Png);
    Directory.CreateDirectory("ui-previews");
    File.WriteAllBytes("ui-previews/"+name+".png",data.ToArray());
    string encoded=Convert.ToBase64String(data.ToArray());
    for(int i=0;i<encoded.Length;i+=1000)
        Console.WriteLine("WPF_PREVIEW "+name+" "+encoded.Substring(i,Math.Min(1000,encoded.Length-i)));
}
static void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
const string startupExecutable=@"C:\Users\Example User\AppData\Local\Programs\FlameDesk\FlameDesk.exe";
Check(AppStartup.Command(startupExecutable)=="\""+startupExecutable+"\" --start-in-tray"&&
    AppStartup.IsLogonLaunch(["--start-in-tray"])&&!AppStartup.IsLogonLaunch([])&&
    !AppStartup.IsLogonLaunch(["--updated","123","key","tray"]),
    "Windows startup uses the quoted executable and an explicit tray argument");
using(var startupWindow=new Form()){
    bool startedHidden=false,shown=false,timedOut=false;
    startupWindow.Shown+=(_,_)=>shown=true;
    using var deadline=new System.Windows.Forms.Timer{Interval=3000};
    deadline.Tick+=(_,_)=>{timedOut=true;Application.ExitThread();};
    deadline.Start();
    Program.RunInTray(startupWindow,()=>{
        startedHidden=startupWindow.IsHandleCreated&&!startupWindow.Visible;
        startupWindow.Close();
    });
    deadline.Stop();
    Check(startedHidden&&!shown&&!timedOut,"the tray startup loop runs and closes without showing a window");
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
using(var audioHost=new Session("audio-opt-in",true){LiveTuning=true,AudioOptIn=true})
using(var audioViewer=new Session("audio-opt-in",false){LiveTuning=true,Authenticated=true}){
    Check(!audioHost.GrantSessionAudio(true)&&!audioViewer.GrantSessionAudio(false),"audio requires authentication and negotiated opt-in");
    audioHost.Authenticated=true;
    audioViewer.AudioOptIn=true;
    Check(audioHost.CanEnableAudio&&!audioHost.LiveAudio&&!audioHost.GrantSessionAudio(false),"viewer cannot grant host permission");
    Check(audioHost.GrantSessionAudio(true)&&audioViewer.GrantSessionAudio(false)&&audioViewer.LiveAudio&&
        !audioViewer.GrantSessionAudio(false)&&!LiveStreamOptions.ForAutomatic().Audio,"audio grant is idempotent and playback stays opt-in");
}
Check(RemoteForm.IslandLeft(1920,840,500)==540&&RemoteForm.IslandLeft(650,634,1000)==16&&
    RemoteForm.IslandLeft(300,400,-5)==0,"island sticks to normalized position across resolutions");
Check(RemoteForm.LinkGrade(45,true)=="Excellent"&&RemoteForm.LinkGrade(110,true)=="Moderate"&&
    RemoteForm.LinkGrade(235,true)=="Poor"&&RemoteForm.LinkGrade(-1,true)=="—","connection grades use real latency");
using(var channel=new Session("chat",true){Authenticated=true}){
    int seen=0;channel.IncomingChat=_=>seen++;
    channel.ReadChat(new Packet("chat",ChatText:"unsupported"));
    channel.Conversation=true;
    channel.ReadChat(new Packet("chat",ChatText:new string('x',601)));
    channel.ReadChat(new Packet("chat",ChatText:"hello"));
    Check(seen==1&&!channel.ReadChat(new Packet("frameAck")),"chat is bounded, negotiated and independent of desktop traffic");
}
Check(!DesktopHostStream.ProbeDue(7000,5000,0)&&DesktopHostStream.ProbeDue(11000,5000,0)&&
    !DesktopHostStream.ProbeDue(12000,5000,11000),"probe only idle direct peers and rate-limit repeats");
Check(!DesktopHostStream.PeerExpired(35000,5000,0)&&!DesktopHostStream.PeerExpired(35000,23000,11000)&&
    DesktopHostStream.PeerExpired(35000,5000,11000),"idle peer timeout requires an unanswered probe");
var desktopGate=new DesktopSessionGate();
Check(!desktopGate.AllowsInput(0,false)&&!desktopGate.AllowsInput(0,true),"desktop input starts blocked");
var firstDesktop=desktopGate.Observe(DesktopAvailability.Interactive,1000);
Check(!desktopGate.AllowsInput(1,true)&&!desktopGate.AllowsInput(0,false),"first desktop probe alone does not permit input");
desktopGate.FrameReady(1);
Check(firstDesktop is {Epoch:1,Available:true}&&desktopGate.AllowsInput(1,true)&&
    !desktopGate.AllowsInput(0,true)&&desktopGate.AllowsInput(0,false),"desktop capability requires matching epoch");
var pausedDesktop=desktopGate.Observe(DesktopAvailability.Protected,1100);
Check(pausedDesktop is {Epoch:2,Available:false}&&!desktopGate.AllowsInput(1,true)&&
    !desktopGate.AllowsInput(0,false)&&desktopGate.Observe(DesktopAvailability.Unknown,1200)==null,
    "protected or unknown desktop blocks both new and legacy input");
Check(desktopGate.Observe(DesktopAvailability.Interactive,1300)==null&&
    desktopGate.Observe(DesktopAvailability.Interactive,1420)==null&&
    desktopGate.Observe(DesktopAvailability.Protected,1490)==null&&
    desktopGate.Observe(DesktopAvailability.Interactive,1500)==null&&
    desktopGate.Observe(DesktopAvailability.Interactive,1739)==null&&
    !desktopGate.AllowsInput(2,true),"brief interactive readings during Windows sign-in never reopen remote input");
var restoredDesktop=desktopGate.Observe(DesktopAvailability.Interactive,1500+DesktopSessionGate.ResumeStableMs);
desktopGate.FrameReady(1);
Check(!desktopGate.AllowsInput(3,true)&&!desktopGate.AllowsInput(0,false),"resume waits for fresh video even after a stale frame");
desktopGate.FrameReady(3);
Check(restoredDesktop is {Epoch:3,Available:true}&&!desktopGate.AllowsInput(1,true)&&
    desktopGate.AllowsInput(3,true),"desktop resume rejects previously queued input");
var lockedDesktop=pausedDesktop!.DescribePause(DesktopAvailability.Protected,true);
var windowsPrompt=pausedDesktop.DescribePause(DesktopAvailability.Protected,false);
var missingDesktop=pausedDesktop.DescribePause(DesktopAvailability.Unknown,false);
Check(pausedDesktop.DescribePause(DesktopAvailability.Protected,null).Reason==DesktopPauseReason.Unavailable,
    "missing session information does not identify a UAC prompt");
Check(lockedDesktop.IsPauseCorrectionFor(windowsPrompt)&&windowsPrompt.IsPauseCorrectionFor(lockedDesktop)&&
    !lockedDesktop.IsPauseCorrectionFor(lockedDesktop)&&!lockedDesktop.IsPauseCorrectionFor(restoredDesktop!)&&
    !(lockedDesktop with {Available=true}).IsPauseCorrectionFor(windowsPrompt)&&
    !(lockedDesktop with {Epoch=999}).IsPauseCorrectionFor(windowsPrompt),
    "pause text corrections cannot reopen control, duplicate state or change the desktop epoch");
Check(lockedDesktop is {Available:false,Reason:DesktopPauseReason.Locked}&&
    windowsPrompt.Reason==DesktopPauseReason.SystemPrompt&&missingDesktop.Reason==DesktopPauseReason.Unavailable&&
    restoredDesktop!.DescribePause(DesktopAvailability.Protected,true)==restoredDesktop,
    "pause hints only describe unavailable desktops and never authorize input");
Check(System.Text.Json.JsonSerializer.Deserialize<DesktopControlState>("{\"Epoch\":1,\"Available\":false}")
        is {Available:false,Reason:DesktopPauseReason.Unspecified}&&
    System.Text.Json.JsonSerializer.Deserialize<DesktopControlState>(
        System.Text.Json.JsonSerializer.Serialize(lockedDesktop))==lockedDesktop,
    "Windows lock status roundtrips and older hosts can omit the hint");
var statusPacket=new Packet("desktopState",DesktopStatus:true,DesktopState:restoredDesktop,DesktopEpoch:3);
Check(System.Text.Json.JsonSerializer.Deserialize<Packet>(System.Text.Json.JsonSerializer.Serialize(statusPacket))==statusPacket&&
    System.Text.Json.JsonSerializer.Deserialize<Packet>("{\"Type\":\"auth\"}") is {DesktopStatus:false,DesktopEpoch:0,PauseNoticeUpdates:false},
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
var lockedWindow=new DesktopFrameWindow();
lockedWindow.Add(1000,4000,42);
lockedWindow.SetDesktopAvailable(false,2000);
Check(!lockedWindow.Expired(25000),"waiting on protected Windows desktop suspends the frame watchdog");
lockedWindow.SetDesktopAvailable(true,30000);
Check(!lockedWindow.Expired(39999)&&lockedWindow.Expired(40001),
    "resume gives old frame acknowledgments time to arrive and restores timeout");
lockedWindow.Add(30100,3000,54);
lockedWindow.Ack(30200,out long beforeLockStamp,out int pausedBytes);
Check(pausedBytes==0&&lockedWindow.Delay==0&&lockedWindow.Pending==1,"pre-pause ACK retires in order without distorting network timing");
lockedWindow.Ack(30300,out long afterUnlockStamp);
Check(lockedWindow.Delay==200&&beforeLockStamp==42&&afterUnlockStamp==54,"late acknowledgments still match their original frames after resume");
Task.Run(async ()=>{
    // Keep an idle direct connection open; a failed capture pump must cancel
    // its sibling read instead of waiting for the peer or dormant relay.
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
    using var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
    listener.Start();
    var pending=listener.AcceptTcpClientAsync(deadline.Token);
    using var client=new System.Net.Sockets.TcpClient();
    await client.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint,deadline.Token);
    using var receiver=await pending;
    using var host=new Session("protected-desktop-test",true){Authenticated=true,DesktopStatus=true,RemoteUpdates=true,PauseNoticeUpdates=true};
    using var viewer=new Session("protected-desktop-test",false){Authenticated=true,DesktopStatus=true};
    const System.Reflection.BindingFlags ports=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    typeof(Session).GetField("directClient",ports)!.SetValue(host,client);
    typeof(Session).GetField("directClient",ports)!.SetValue(viewer,receiver);
    var key=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    typeof(Session).GetField("sendKey",ports)!.SetValue(host,key);
    typeof(Session).GetField("receiveKey",ports)!.SetValue(viewer,(byte[])key.Clone());
    var returnKey=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    typeof(Session).GetField("sendKey",ports)!.SetValue(viewer,returnKey);
    typeof(Session).GetField("receiveKey",ports)!.SetValue(host,(byte[])returnKey.Clone());
    var updateAllowed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    int failProbe=0,lockReported=0,released=0;
    var error=new IOException("Simulated desktop capture failure.");
    var run=DesktopHostStream.RunAsync(host,[new Rectangle(0,0,640,480)],0,
        (_,_,_)=>throw new Exception("Protected desktop accepted input."),
        _=>Task.CompletedTask,(_,_)=>Task.FromResult(false),(_,_)=>Task.FromResult(false),_=>Task.CompletedTask,
        ()=>Volatile.Read(ref failProbe)==0?DesktopAvailability.Protected:throw error,
        (packet,current)=>{
            if(packet.Type=="appUpdateRequest"&&packet.UpdateRequestId==1)updateAllowed.TrySetResult(current());
            return Task.CompletedTask;
        },lockHint:()=>Volatile.Read(ref lockReported)!=0,endInput:()=>Interlocked.Increment(ref released));
    var received=await viewer.ReceiveAsync(deadline.Token);
    Check(viewer.Open(received!.Value.Data) is {Type:"desktopState",DesktopState:{Available:false,Epoch:1}}&&
        !run.IsCompleted,"host announces protected desktop and keeps the direct session open");
    Volatile.Write(ref lockReported,1);
    var corrected=await viewer.ReceiveAsync(deadline.Token);
    Check(viewer.Open(corrected!.Value.Data) is {Type:"desktopState",DesktopState:{Available:false,Epoch:1,Reason:DesktopPauseReason.Locked}},
        "a late lock hint refreshes the paused viewer without advancing the epoch");
    await viewer.SendAsync(new Packet("localReviewRequest",DesktopEpoch:1));
    await viewer.SendAsync(new Packet("windowsCheckRequest",DesktopEpoch:1));
    await viewer.SendAsync(new Packet("appUpdateRequest",DesktopEpoch:1,UpdateRequestId:1));
    Check(!await updateAllowed.Task.WaitAsync(deadline.Token),"protected desktop blocks remote application update");
    Volatile.Write(ref failProbe,1);
    try {
        await run.WaitAsync(deadline.Token);
        throw new Exception("Capture failure was lost.");
    } catch (IOException ex) when (ReferenceEquals(ex,error)) {
        Check(run.IsCompleted&&released==1,"capture failure releases host input and cancels outstanding receive");
    }
}).GetAwaiter().GetResult();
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
    var obsolete=worker.Post("obsolete");var latest=worker.Post("latest");
    Check(!obsolete.GetAwaiter().GetResult()&&!latest.IsCompleted,"clipboard apply barrier waits for the newest update");
    resumeClipboard.SetResult();
    Check(latest.Wait(TimeSpan.FromSeconds(5))&&latest.Result&&completed.Wait(TimeSpan.FromSeconds(5))&&clipboardResults.SequenceEqual(new[]{"first","latest"}),
        "viewer clipboard keeps only the newest queued update");
}
Check(KeyboardLayouts.Pick(0x04080408,[0x04090409u,0x04080408u])==0x04080408u&&
    KeyboardLayouts.Pick(0x00010408,[0x04090409u,0x04080408u])==0x04080408u&&
    KeyboardLayouts.Pick(0x00010408,[0x04080408u,0xf0010408u])==0&&
    KeyboardLayouts.Pick(0x04080408,[0x04090409u])==0&&!KeyboardLayouts.Valid(0),
    "keyboard sync selects an installed exact or unambiguous language without installing layouts");
var layoutPacket=System.Text.Json.JsonSerializer.Deserialize<Packet>(System.Text.Json.JsonSerializer.Serialize(
    new Packet("keyboardLayoutState",KeyboardLayout:0x04080408u,DesktopEpoch:2)))!;
Check(layoutPacket.KeyboardLayout==0x04080408u&&layoutPacket.DesktopEpoch==2&&!layoutPacket.KeyboardLayoutSync,
    "keyboard layout control carries a layout identifier and desktop epoch");
Check(RemoteForm.PointerButton(MouseButtons.XButton1)==4&&RemoteForm.PointerButton(MouseButtons.XButton2)==5,"side mouse button mapping");
Check(RemoteForm.MouseButtonEvent(4,false)==(0x0080u,1)&&RemoteForm.MouseButtonEvent(4,true)==(0x0100u,1),"back button press and release");
Check(RemoteForm.MouseButtonEvent(5,false)==(0x0080u,2)&&RemoteForm.MouseButtonEvent(5,true)==(0x0100u,2),"forward button press and release");
Check(RemoteForm.MouseButtonEvent(1,false)==(2u,0)&&RemoteForm.MouseButtonEvent(1,true)==(4u,0),"left button unchanged");
{
    using var requesterHost=new Session("installation-request",true);
    using var requesterViewer=new Session("installation-request",false);
    int receivedRequests=0;
    requesterHost.OnInstallationRequest=requesterViewer.OnInstallationRequest=()=>receivedRequests++;
    using(var preferenceViewer=new Session("preference",false){PeerId="123456789",PeerKey="key-a"}){
        Check(RemoteForm.InstallPreferenceKey(preferenceViewer)==null,"no preference before authentication");
        preferenceViewer.Authenticated=true;
        var savedKey=RemoteForm.InstallPreferenceKey(preferenceViewer);
        Check(savedKey!=null&&!savedKey.Contains("key-a"),"preference uses an opaque per-PC key");
        preferenceViewer.PeerKey="key-b";
        Check(savedKey!=RemoteForm.InstallPreferenceKey(preferenceViewer),"replaced identity does not inherit preference");
        preferenceViewer.PeerKey="key-a";preferenceViewer.PeerId="987654321";
        Check(savedKey!=RemoteForm.InstallPreferenceKey(preferenceViewer),"different ID cannot inherit preference");
        preferenceViewer.PeerId="123456789";
        Check(savedKey==RemoteForm.InstallPreferenceKey(preferenceViewer),"same PC retains preference key");
    }
    var consentPacket=new Packet("askInstallation");
    requesterHost.ConsumeInstallationRequest(consentPacket);
    requesterHost.Authenticated=true;
    requesterHost.ConsumeInstallationRequest(consentPacket);
    requesterViewer.Authenticated=requesterViewer.CanAskForInstallation=true;
    requesterViewer.ConsumeInstallationRequest(consentPacket);
    Check(receivedRequests==0,"installation offers require an authenticated enabled host");
    requesterHost.CanAskForInstallation=true;
    Check(!requesterHost.ConsumeInstallationRequest(new Packet("down"))&&receivedRequests==0,
        "ordinary input cannot request a mode switch");
    Check(requesterHost.ConsumeInstallationRequest(consentPacket)&&receivedRequests==1,
        "installation request routes only to the local approval handler");
    requesterHost.Dispose();
    requesterHost.ConsumeInstallationRequest(consentPacket);
    Check(receivedRequests==1,"disconnected peer cannot request a consent prompt");
    Check(!new Packet("approved").InstallationRequest&&
        System.Text.Json.JsonSerializer.Deserialize<Packet>(System.Text.Json.JsonSerializer.Serialize(
            new Packet("approved",InstallationMode:false,InstallationRequest:true))) is
            {InstallationRequest:true,InstallationMode:false},"installation requests are opt-in and separate from active mode");
    Check(!RemotePointer.SendChecked(new Point(120,1),new Rectangle(0,0,100,100),2,0,out int clickCause)&&clickCause==2,
        "invalid click destination is distinguished before submitting any click");
}
Check(RemoteForm.CanStartInstallationSession(true,false,false,false)&&
    !RemoteForm.CanStartInstallationSession(true,true,false,false)&&
    !RemoteForm.CanStartInstallationSession(true,false,true,false)&&
    !RemoteForm.CanStartInstallationSession(true,false,false,true)&&
    !RemoteForm.CanStartInstallationSession(false,false,false,false),
    "local installation mode requires a configured idle unpaused host");
{
    var stuck=new HashSet<int>{1,4};
    var releases=new List<int>();
    void Balance(int b,bool up){Check(up,"drag recovery never presses");releases.Add(b);}
    RemoteForm.ReleaseOrphanedDrag(stuck,1,Balance);
    Check(releases.Count==0&&stuck.Count==2,"normal drag survives movement");
    RemoteForm.ReleaseOrphanedDrag(stuck,0,Balance);
    RemoteForm.ReleaseOrphanedDrag(stuck,0,Balance);
    Check(stuck.Count==0&&releases.Count==2&&releases.Contains(1)&&releases.Contains(4),
        "first hover after lost button-up releases owned buttons exactly once");
    Check(!new Packet("monitorSelect").RestoreFocus,"display changes do not activate the host notice");
    Check(!new Packet("auth").ClickFeedback&&
        System.Text.Json.JsonSerializer.Deserialize<Packet>(System.Text.Json.JsonSerializer.Serialize(new Packet("auth",ClickFeedback:true)))!.ClickFeedback,
        "click feedback is opt-in and survives handshake serialization");
}
var virtualScreen=new Rectangle(-1920,-240,4480,1680);
Check(RemoteForm.MouseQueued(0x00020000)&&RemoteForm.MouseQueued(0x00040000)&&
    !RemoteForm.MouseQueued(0x00000006)&&!RemoteForm.MouseQueued(0x00080000),
    "queued mouse movement and clicks take precedence over video, stale queue flags do not");
{
    var limitedArea=new Rectangle(-250,30,420,310);
    Check(RemotePointer.DestinationFailure(new Point(-250,30),virtualScreen,limitedArea,true)==0&&
        RemotePointer.DestinationFailure(new Point(169,339),virtualScreen,limitedArea,true)==0,
        "an allowed target is independent of the current pointer position");
    Check(RemotePointer.DestinationFailure(new Point(170,170),virtualScreen,limitedArea,true)==6&&
        RemotePointer.DestinationFailure(new Point(-50,340),virtualScreen,limitedArea,true)==6,
        "the exclusive right and bottom edges of a confined cursor are out of range");
    Check(RemotePointer.DestinationFailure(new Point(10,110),virtualScreen,limitedArea,false)==7&&
        RemotePointer.DestinationFailure(new Point(-1921,60),virtualScreen,limitedArea,true)==2,
        "reject monitor gaps and destinations outside the virtual screen");
}
Check(!RemotePointer.Send(new Point(virtualScreen.Right,0),virtualScreen),"invalid pointer destination is rejected before native dispatch");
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
Check(typeof(ViewerBox).BaseType==typeof(Control),"viewer paints directly without PictureBox frame layout");
if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"){
    using var active=new Session("clipboard-shell-test",false){Authenticated=true,ClipboardFiles=true};
    using var bridge=new ClipboardBridge(active,_=>{});
    var folder=Directory.CreateTempSubdirectory("flamedesk-shell-test-");
    string path=Path.Combine(folder.FullName,"stream.log");
    try{
        File.WriteAllText(path,"Clipboard copy fixture.");
        const string multilingual="Καλημέρα — English — Привет — العربية — 中文 — 日本語 — עברית — 😀 — e\u0301";
        Check(bridge.TryApplyRemoteText(multilingual,ClipboardBridge.GetClipboardSequenceNumber())&&
            Clipboard.GetText(TextDataFormat.UnicodeText)==multilingual,
            "Windows Unicode clipboard preserves multilingual text and emoji exactly");
        Clipboard.SetText("original clipboard");
        uint stale=ClipboardBridge.GetClipboardSequenceNumber();
        Clipboard.SetText("new local copy");
        Check(!bridge.TryApplyRemoteText(multilingual,stale)&&Clipboard.GetText()=="new local copy",
            "incoming text retry never overwrites a newer local clipboard");
        Check(!bridge.TryApplyRemoteFiles([path],stale)&&Clipboard.GetText()=="new local copy",
            "an incoming file does not overwrite a newer local clipboard");
        Check(bridge.TryApplyRemoteFiles([path],ClipboardBridge.GetClipboardSequenceNumber()),
            "received files can be published to the Windows clipboard");
        var clipboard=Clipboard.GetDataObject();
        var effect=clipboard?.GetData(ClipboardBridge.PreferredDropEffect,autoConvert:false) as MemoryStream;
        using(effect){
            Check(Clipboard.GetFileDropList().Cast<string>().SequenceEqual([path])&&
                effect?.ToArray().SequenceEqual(new byte[]{1,0,0,0})==true,
                "Windows clipboard exposes the received stream.log with Explorer copy semantics");
        }
    }finally{
        Clipboard.Clear();
        File.Delete(path);
        Directory.Delete(folder.FullName);
    }
}
var tileSize=new Size(256,256);
var tileBefore=new byte[tileSize.Width*tileSize.Height*4];
var tileAfter=(byte[])tileBefore.Clone();
for(int i=3;i<tileAfter.Length;i+=4)tileAfter[i]=255;
int nextDetailTile=0;
Check(DirtyTileWire.RgbEquals(tileBefore,tileAfter)&&
    DirtyTileWire.TryPack(tileAfter,tileBefore,tileSize,7,0,ref nextDetailTile)==null,
    "switching capture alpha leaves the RGB desktop unchanged");
for(int y=66;y<90;y++)for(int x=70;x<100;x++)tileAfter[(y*tileSize.Width+x)*4+2]=240;
var tiles=DirtyTileWire.TryPack(tileAfter,tileBefore,tileSize,7,0,ref nextDetailTile);
Check(tiles!=null&&DirtyTileWire.Read(tiles)==(tileSize,7)&&tiles.Length<2048,"small desktop changes use a compact lossless patch");
using(var tileBitmap=new Bitmap(tileSize.Width,tileSize.Height,PixelFormat.Format32bppRgb)){
    using(var g=Graphics.FromImage(tileBitmap))g.Clear(Color.Black);
    DirtyTileWire.Apply(tiles!,tileBitmap);
    Check(tileBitmap.GetPixel(75,75).R==240&&tileBitmap.GetPixel(5,5).R==0,"tile patch preserves unchanged pixels and exact RGB values");
    try{DirtyTileWire.Apply(tiles![..8],tileBitmap);throw new Exception("Truncated tile accepted");}
    catch(InvalidDataException){}
}
Check(DirtyTileWire.TryPack(tileBefore,tileBefore,tileSize,7,0,ref nextDetailTile)==null,"no tile payload for unchanged desktop");
int stationaryPixel=(5*tileSize.Width+5)*4+1;
tileBefore[stationaryPixel]=tileAfter[stationaryPixel]=220;
var changedWithDetail=DirtyTileWire.TryPack(tileAfter,tileBefore,tileSize,7,1920,ref nextDetailTile);
using(var tileBitmap=new Bitmap(tileSize.Width,tileSize.Height,PixelFormat.Format32bppRgb)){
    using(var g=Graphics.FromImage(tileBitmap))g.Clear(Color.Black);
    if(changedWithDetail!=null)DirtyTileWire.Apply(changedWithDetail,tileBitmap);
    Check(changedWithDetail is {Length:<=1920}&&nextDetailTile>0&&
        tileBitmap.GetPixel(75,75).R==240&&tileBitmap.GetPixel(5,5).G==220,
        "a paced change repairs stationary RGB pixels while the screen keeps changing");
}
Array.Fill(tileAfter,(byte)255);
Check(DirtyTileWire.TryPack(tileAfter,tileBefore,tileSize,7,0,ref nextDetailTile)==null,"large changes fall back to H264");
Check(RemoteSystemActions.SafeIdentityText("PC\nUSER")=="PCUSER","remote identity label removes control characters");

using(var source=new Bitmap(32,32,PixelFormat.Format32bppRgb))
using(var target=new Bitmap(40,40,PixelFormat.Format32bppRgb)){
    using(var g=Graphics.FromImage(source)){
        g.Clear(Color.Navy);
        g.FillRectangle(Brushes.Gold,0,0,32,16);
    }
    using(var g=Graphics.FromImage(target)){
        g.Clear(Color.Black);
        Check(ViewerBox.TryDrawDib(g,source,new Rectangle(4,4,32,32)),"native DIB path draws the decoder bitmap");
    }
    Check(target.GetPixel(10,10).R>200&&target.GetPixel(10,30).B>100&&target.GetPixel(10,30).R<30,
        "native DIB draw preserves top-down orientation and RGB channels");
    using(var g=Graphics.FromImage(target))
        Check(ViewerBox.TryDrawDib(g,source,new Rectangle(4,4,16,16)),"native DIB supports high-quality scaled presentation");
    Check(target.GetPixel(8,6).R>200&&target.GetPixel(8,16).B>100,"scaled DIB preserves image orientation");
}

var rtcAssembler=new RtcRecordAssembler();
Task.Run(async ()=>{
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var burst=new RtcReceiveQueue();
    var sample=Enumerable.Range(0,48).Select(i=>new byte[]{(byte)i}).ToArray();
    Check(sample.All(burst.TryWrite),"WebRTC buffers a 48-record burst that exceeded the old 32-record limit");
    burst.Complete();
    foreach(var item in sample)
        if(!ReferenceEquals(item,await burst.ReadAsync(timeout.Token)))throw new Exception("WebRTC reordered a burst");
    Check(await burst.ReadAsync(timeout.Token)==null,"buffered WebRTC records drain in order at EOF");
    var large=new RtcReceiveQueue();
    var record=new byte[RtcDesktopTransport.MaxRecord];
    for(int i=0;i<RtcReceiveQueue.ByteLimit/record.Length;i++)
        if(!large.TryWrite(record))throw new Exception("WebRTC rejected a record inside the byte budget");
    Check(!large.TryWrite(record),"WebRTC burst storage has a hard byte limit");
    await large.ReadAsync(timeout.Token);
    Check(large.TryWrite(record),"draining a record returns its capacity");
}).GetAwaiter().GetResult();
var rtcRecord=System.Security.Cryptography.RandomNumberGenerator.GetBytes(34000);
byte[]? rtcReassembled=null;
for(int offset=0;offset<rtcRecord.Length;offset+=RtcDesktopTransport.ChunkSize){
    int length=Math.Min(RtcDesktopTransport.ChunkSize,rtcRecord.Length-offset);
    var chunk=new byte[length+4];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(chunk,offset==0?rtcRecord.Length:0);
    rtcRecord.AsSpan(offset,length).CopyTo(chunk.AsSpan(4));
    rtcReassembled=rtcAssembler.Add(chunk);
}
Check(rtcReassembled!=null&&rtcReassembled.SequenceEqual(rtcRecord),"WebRTC record chunking preserves encrypted record bytes");
var rtcKey=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
Check(!RtcDesktopTransport.VideoPathProof(rtcKey).SequenceEqual(RtcDesktopTransport.PathProof(rtcKey)),
    "video channel has an independently authenticated path proof");
Check(RtcDesktopTransport.PathProof(rtcKey).Length==32&&!RtcDesktopTransport.PathProof(rtcKey).SequenceEqual(RtcDesktopTransport.PathProof(new byte[32])),
    "WebRTC path confirmation is bound to the session key");
Task.Run(async ()=>{
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
    using var first=new RtcDesktopTransport(stun:false,splitVideo:true);
    using var second=new RtcDesktopTransport(stun:false,splitVideo:true);
    string offer=await first.OfferAsync(timeout.Token);
    string answer=await second.AnswerAsync(offer,timeout.Token);
    first.AcceptAnswer(answer);
    var aKey=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var bKey=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var verified=await Task.WhenAll(first.VerifyPathAsync(aKey,bKey,timeout.Token),second.VerifyPathAsync(bKey,aKey,timeout.Token));
    Check(verified.All(x=>x),"WebRTC UDP peers authenticate the negotiated data channel");
    byte[] record=System.Security.Cryptography.RandomNumberGenerator.GetBytes(90000);
    await first.SendAsync(record,timeout.Token);
    Check((await second.ReadAsync(timeout.Token))!.SequenceEqual(record),"WebRTC data channel delivers a multi-part record in order");
    await second.SendAsync(record.AsMemory(0,200),timeout.Token);
    Check((await first.ReadAsync(timeout.Token))!.SequenceEqual(record.Take(200)),"WebRTC data channel delivers return input records");

    // Send enough PNG data to cross a receive window on the real encrypted WebRTC path.
    using var bitmap=new Bitmap(640,480,PixelFormat.Format24bppRgb);
    var bitmapData=bitmap.LockBits(new Rectangle(0,0,bitmap.Width,bitmap.Height),ImageLockMode.WriteOnly,bitmap.PixelFormat);
    try {
        var noise=new byte[bitmapData.Stride*bitmap.Height];
        new Random(23).NextBytes(noise);
        System.Runtime.InteropServices.Marshal.Copy(noise,0,bitmapData.Scan0,noise.Length);
    } finally { bitmap.UnlockBits(bitmapData); }
    byte[] screenshot=ClipboardImageCodec.Encode(bitmap);
    Check(screenshot.Length>ClipboardImagePart.DirectChunk*ClipboardImagePart.Window,"screenshot covers multiple receipt windows");
    const System.Reflection.BindingFlags ports=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    using var source=new Session("clipboard-loopback",false){Authenticated=true};
    using var target=new Session("clipboard-loopback",true){Authenticated=true,ClipboardImages=true};
    foreach(var (side,transport,send,read) in new[]{(source,first,aKey,bKey),(target,second,bKey,aKey)}){
        typeof(Session).GetField("rtcTransport",ports)!.SetValue(side,transport);
        typeof(Session).GetField("sendKey",ports)!.SetValue(side,(byte[])send.Clone());
        typeof(Session).GetField("receiveKey",ports)!.SetValue(side,(byte[])read.Clone());
    }
    // Before the approved message is processed, early video must not be
    // consumed by the authentication reader, even if it arrives first.
    await target.SendAsync(new Packet("videoConfig",VideoConfig:new LiveVideoConfig(1,true,false)));
    await target.SendAsync(new Packet("approved"));
    Check(source.Open((await source.ReceiveAsync(timeout.Token))!.Value.Data).Type=="approved","approval stays on the control lane");
    source.EnableRtcVideoReceive();
    Check(source.Open((await source.ReceiveAsync(timeout.Token))!.Value.Data).Type=="videoConfig","early video remains ordered on its own lane");
    await target.SendAsync(new Packet("videoConfig",VideoConfig:new LiveVideoConfig(2,true,false)));
    await target.SendAsync(new Packet("inputAck",InputStamp:123));
    var laneOne=(await source.ReceiveAsync(timeout.Token))!.Value.Data;
    var laneTwo=(await source.ReceiveAsync(timeout.Token))!.Value.Data;
    var laneTypes=new[]{source.Open(laneOne).Type,source.Open(laneTwo).Type};
    Check(laneTypes.Contains("videoConfig")&&laneTypes.Contains("inputAck")&&
        (System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(laneOne)<0)!=
        (System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(laneTwo)<0),"video and input ACK use independent authenticated sequences");
    try{source.Open(laneOne);throw new Exception("Repeated lane packet accepted.");}catch(System.Security.Cryptography.CryptographicException){}
    Check(!await source.SendClipboardImageAsync(screenshot,1,0,timeout.Token),"legacy peer cannot receive image packets");
    source.ClipboardImages=true;
    var assemble=Task.Run(async ()=>{
        using var receiver=new ClipboardImageReceiver();
        while(true){
            var message=await target.ReceiveAsync(timeout.Token);
            var part=ClipboardImagePart.Read(target.OpenPayload(message!.Value.Data),direct:true);
            var png=receiver.Add(part);
            if(png!=null){
                using var decoded=ClipboardImageCodec.Decode(png);
                Check(png.SequenceEqual(screenshot)&&decoded?.Size==bitmap.Size&&part.DesktopEpoch==1&&part.MonitorEpoch==0,
                    "encrypted screenshot arrives intact, associated with its desktop and monitor");
            }
            if(part.WantsReceipt)
                await target.SendAsync(new Packet("clipboardImageAck",ClipboardImageResult:new ClipboardImageReceipt(part.Id,part.End)));
            if(png!=null)return;
        }
    },timeout.Token);
    var receiveReceipts=Task.Run(async ()=>{
        int count=0;
        while(true){
            var message=await source.ReceiveAsync(timeout.Token);
            var packet=source.Open(message!.Value.Data);
            Check(packet.Type=="clipboardImageAck"&&packet.ClipboardImageResult!=null,"clipboard receipt uses the encrypted return channel");
            var receipt=packet.ClipboardImageResult!;
            count++;
            source.AcknowledgeClipboardImage(receipt);
            if(receipt.ReceivedBytes==screenshot.Length){
                Check(count>1,"each screenshot window gets backpressure over WebRTC");
                return;
            }
        }
    },timeout.Token);
    var uploaded=source.SendClipboardImageAsync(screenshot,1,0,timeout.Token);
    await Task.WhenAll(uploaded,assemble,receiveReceipts);
    Check(await uploaded,"clipboard image sender completes after the final receipt");

    var fileFolder=Directory.CreateTempSubdirectory("flamesupport-file-test-");
    string samplePath=Path.Combine(fileFolder.FullName,"δοκιμή.bin");
    string emptyPath=Path.Combine(fileFolder.FullName,"κενό.txt");
    string logPath=Path.Combine(fileFolder.FullName,"stream.log");
    string largePath=Path.Combine(fileFolder.FullName,"large.bin");
    try {
        File.WriteAllBytes(samplePath,screenshot);
        File.WriteAllBytes(emptyPath,[]);
        using (var large=File.Create(largePath)) large.SetLength(ClipboardFileBundle.MaxBytes+1L);
        try {
            ClipboardFileBundle.Pack([largePath],timeout.Token);
            throw new Exception("Oversized file accepted.");
        } catch (InvalidDataException) {}
        foreach (string name in new[]{@"..\escape","C:evil","NUL.txt","file.txt."}) {
            using var invalid=new MemoryStream();
            using var writer=new BinaryWriter(invalid);
            writer.Write((byte)1);writer.Write(name);writer.Write(0);
            try {
                using var unexpected=ClipboardFileBundle.Stage(invalid.ToArray(),timeout.Token);
                throw new Exception("Unsafe file name accepted.");
            } catch (InvalidDataException) {}
        }
        byte[] snapshot="first log entry\r\n"u8.ToArray();
        using var logWriter=new FileStream(logPath,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        logWriter.Write(snapshot);
        logWriter.Flush();
        byte[] bundle=ClipboardFileBundle.Pack([samplePath,emptyPath,logPath],timeout.Token);
        logWriter.Write("next log entry\r\n"u8);
        logWriter.Flush();
        Check(logWriter.Length>snapshot.Length,"copy allows an open log writer to keep appending");
        Check(!await source.SendClipboardFilesAsync(bundle,timeout.Token),"file sender requires negotiated capability");
        using var fileTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try{
            source.ReceiveClipboardFilePermission();
            throw new Exception("Unnegotiated live clipboard permission accepted.");
        }catch(InvalidDataException){}
        source.ClipboardFileOptIn=target.ClipboardFileOptIn=true;
        await source.PublishClipboardFilePermissionAsync();
        var sourcePermission=await target.ReceiveAsync(fileTimeout.Token);
        Check(sourcePermission.HasValue&&target.Open(sourcePermission.Value.Data).Type==Session.ClipboardFilePermissionType&&
            target.ReceiveClipboardFilePermission()&&!source.ClipboardFiles&&!target.ClipboardFiles&&
            !await source.SendClipboardFilesAsync(bundle,fileTimeout.Token),
            "one authenticated PC cannot activate file sharing alone");
        await target.PublishClipboardFilePermissionAsync();
        var targetPermission=await source.ReceiveAsync(fileTimeout.Token);
        Check(targetPermission.HasValue&&source.Open(targetPermission.Value.Data).Type==Session.ClipboardFilePermissionType&&
            source.ReceiveClipboardFilePermission()&&source.ClipboardFiles&&target.ClipboardFiles,
            "mutual permission enables file copies on the existing authenticated connection");
        Check(!source.ReceiveClipboardFilePermission(),"repeated clipboard permission leaves the active state unchanged");
        foreach(var (sender,recipient) in new[]{(source,target),(target,source)}){
            IReadOnlyList<string>? stagedPaths=null;
            using var inbox=new ClipboardFileInbox(recipient,(paths,_)=>{
                stagedPaths=paths;
                return Task.FromResult(true);
            },fileTimeout.Token);
            try {
                var send=sender.SendClipboardFilesAsync(bundle,fileTimeout.Token);
                int receipts=0;
                while(true){
                    while(true){
                        var message=await recipient.ReceiveAsync(fileTimeout.Token);
                        var payload=recipient.OpenPayload(message!.Value.Data);
                        await inbox.AcceptAsync(payload);
                        if(ClipboardImagePart.Read(payload,true,ClipboardImagePart.FileMarker).WantsReceipt)break;
                    }
                    var reply=await sender.ReceiveAsync(fileTimeout.Token);
                    var packet=sender.Open(reply!.Value.Data);
                    Check(packet.Type=="clipboardFilesAck"&&packet.ClipboardImageResult!=null,"file receipt uses encrypted return channel");
                    var receipt=packet.ClipboardImageResult!;
                    sender.AcknowledgeClipboardFiles(receipt);
                    receipts++;
                    if(receipt.ReceivedBytes==bundle.Length||receipt.ReceivedBytes==-1)break;
                }
                Check(await send&&receipts>1&&stagedPaths is {Count:3}&&
                    Path.GetFileName(stagedPaths[0])=="δοκιμή.bin"&&File.ReadAllBytes(stagedPaths[0]).SequenceEqual(screenshot)&&
                    Path.GetFileName(stagedPaths[1])=="κενό.txt"&&new FileInfo(stagedPaths[1]).Length==0&&
                    Path.GetFileName(stagedPaths[2])=="stream.log"&&File.ReadAllBytes(stagedPaths[2]).SequenceEqual(snapshot),
                    sender.Host?"host can copy clipboard files and an active log to viewer":"viewer can copy clipboard files and an active log to host");
            } finally {
                if(stagedPaths is {Count:>0}){
                    foreach(string path in stagedPaths){
                        File.Delete(path);
                        Directory.Delete(Path.GetDirectoryName(path)!);
                    }
                    Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(stagedPaths[0]))!);
                }
            }
        }
    } finally {
        File.Delete(largePath);
        File.Delete(logPath);
        File.Delete(emptyPath);
        File.Delete(samplePath);
        fileFolder.Delete();
    }

    // A real encrypted WebRTC stream must still deliver control while a keyframe is paced.
    using var paceTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var rate=new ScreenUploadBudget(lan:false);
    byte[] frameData=screenshot.AsSpan(0,64000).ToArray();
    target.VideoH264=true;
    int marked=0;
    long began=System.Diagnostics.Stopwatch.GetTimestamp();
    var videoSend=target.SendVideoAsync(new VideoFrame(frameData,bitmap.Size,1),false,rate,paceTimeout.Token,
        ()=>Interlocked.Increment(ref marked));
    using var imageParts=new ImageParts();
    var firstRecord=await source.ReceiveAsync(paceTimeout.Token);
    var firstPart=source.OpenPayload(firstRecord!.Value.Data);
    Check(firstPart.Length<=ScreenUploadBudget.RecordBytes&&firstPart[0]==0xF4&&imageParts.Add(firstPart)==null,
        "screen frames begin with one small encrypted record");
    await target.SendAsync(new Packet("inputAck",InputStamp:123));
    bool sawControl=false;
    byte[]? rebuilt=null;
    while(!sawControl||rebuilt==null){
        var message=await source.ReceiveAsync(paceTimeout.Token);
        var payload=source.OpenPayload(message!.Value.Data);
        if(payload[0]==(byte)'{'){
            var control=System.Text.Json.JsonSerializer.Deserialize<Packet>(payload);
            Check(control is {Type:"inputAck",InputStamp:123}&&rebuilt==null,"control can pass between paced video records");
            sawControl=true;
        }else{
            if(payload.Length>ScreenUploadBudget.RecordBytes)throw new Exception("Oversized screen record");
            rebuilt=imageParts.Add(payload);
        }
    }
    await videoSend.WaitAsync(paceTimeout.Token);
    Check(rebuilt.SequenceEqual(VideoWire.Pack(frameData,bitmap.Size,1))&&marked==1&&
        System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds>=800,
        "paced WebRTC fragments reassemble and only the final record starts the ACK clock");

    // Exercise FlameStream's actual wire path, rather than only its rate math.
    using var fastTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
    marked=0;
    var fastSend=target.SendVideoAsync(new VideoFrame(frameData,bitmap.Size,2),false,rate,fastTimeout.Token,
        ()=>Interlocked.Increment(ref marked),framePaced:true);
    await target.SendAsync(new Packet("inputAck",InputStamp:456));
    using var fastParts=new ImageParts();
    byte[]? fastRebuilt=null;
    bool gotFastControl=false;
    int fastRecords=0;
    while(fastRebuilt==null||!gotFastControl){
        var message=await source.ReceiveAsync(fastTimeout.Token);
        var payload=source.OpenPayload(message!.Value.Data);
        if(payload[0]==(byte)'{'){
            var control=System.Text.Json.JsonSerializer.Deserialize<Packet>(payload);
            Check(control is {Type:"inputAck",InputStamp:456},"FlameStream preserves independent input control");
            gotFastControl=true;
        }else{
            Check(payload.Length<=RtcDesktopTransport.ChunkSize-36,"FlameStream uses bounded video records");
            fastRecords++;
            fastRebuilt=fastParts.Add(payload);
        }
    }
    await fastSend.WaitAsync(fastTimeout.Token);
    Check(fastRecords>1&&fastRebuilt.SequenceEqual(VideoWire.Pack(frameData,bitmap.Size,2))&&marked==1,
        "FlameStream records reassemble over the authenticated P2P video lane");
}).GetAwaiter().GetResult();


Check(LiveStreamOptions.ForProfile(1).Fps==60&&LiveStreamOptions.ForProfile(1).Height==1080,"response profile targets smooth 60 fps without resolution loss");
Check(LiveStreamOptions.ForProfile(0).Fps==60&&LiveStreamOptions.ForProfile(3).Fps==45&&
    LiveStreamOptions.ForProfile(3).BitrateKbps==8000,"balanced and quality profiles improve cadence without lowering their bitrate");
Check(ViewerBox.ImageBounds(new Size(1920,1080),new Size(1920,1080),1)==new Rectangle(0,0,1920,1080),"native image geometry");
Check(ViewerBox.ImageBounds(new Size(1000,800),new Size(1920,1080),2)==new Rectangle(0,0,1000,800),"stretch geometry");
Check(ViewerBox.RemotePoint(new Point(500,400),new Rectangle(0,0,1000,800))==new Point(5000,5000),"stretch pointer coordinates");
foreach(var view in new[]{new Rectangle(0,0,960,540),new Rectangle(12,36,1280,720),new Rectangle(0,0,1920,1080)}){
    var hostScreen=new Rectangle(-3840,0,3840,2160);
    Point MapEdge(int x,int y)=>VirtualDesktop.ToDesktopPoint(ViewerBox.RemotePoint(new Point(x,y),view),hostScreen);
    Check(MapEdge(view.Left,view.Top)==hostScreen.Location&&
        MapEdge(view.Right-1,view.Bottom-1)==new Point(hostScreen.Right-1,hostScreen.Bottom-1)&&
        MapEdge(view.Left+view.Width/2,view.Bottom-1).Y==hostScreen.Bottom-1&&
        MapEdge(view.Left+view.Width/2,view.Bottom-2).Y<hostScreen.Bottom-1,
        "auto-hidden taskbar edge reachable on the last visible pixel without leaving the viewer");
}
Check(AccessAudit.Entry("123456789","test").Contains("123 456 789")&&!AccessAudit.Entry("bad\\npeer","test").Contains("bad"),"access history formats only valid device IDs");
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
var pacedWindow=new DesktopFrameWindow();
var pendingPaced=pacedWindow.Add(1000,64000,paced:true);
Check(!pacedWindow.Expired(20000)&&pacedWindow.AckAge(20000)==0,"intentional pacing does not trigger an ACK timeout");
pacedWindow.MarkTail(pendingPaced,20000,12345);
Check(pacedWindow.Expired(30001)&&pacedWindow.Ack(20120,out long tailStamp,out int acknowledged)==120&&
    tailStamp==12345&&acknowledged==64000,"ACK and timeout are measured from the paced frame's final record");
// New engine is frame-paced and does not infer a 192 kbps link from a slow ACK.
var newEngine=new DesktopStreamEngine();
newEngine.Configure(4_200_000,0);
var engineSpec=new VideoSpec(1920,1080,60,4_200_000,EncoderTuning.Balanced);
Check(newEngine.FitEncoder(engineSpec).Bitrate==4_200_000&&newEngine.CaptureFps(60,5)==60,
    "new engine starts at the selected Full HD quality and cadence");
Check(newEngine.CanCapture(0,false,false)&&!newEngine.CanCapture(0,true,false)&&
    !newEngine.CanCapture(0,false,true),"no stale pre-encoded frame or transport backlog is admitted");
int initialEngineRate=newEngine.Kbps;
newEngine.FrameSent(100,30000,2,false,71);
Check(!newEngine.CanCapture(101,false,false)&&newEngine.CanCapture(200,false,false),
    "frame bytes are paced without sleeping between every encrypted record");
long prepareAt=100+newEngine.SendWaitMs(100)-10;
Check(newEngine.SendWaitMs(prepareAt)>0&&newEngine.CanPrepare(prepareAt,false,0,false,12),
    "next frame can be prepared just before its transmission deadline");
Check(newEngine.CanPrepare(150,true,5,false,5)&&!newEngine.CanPrepare(150,true,30,false,5)&&
    !newEngine.CanPrepare(150,false,0,true,5),"short sends overlap capture but stalled sends never accumulate frames");
Check(newEngine.SendWaitMs(200)==0,"ready frames may be transmitted immediately at their deadline");
var burstEngine=new DesktopStreamEngine();
burstEngine.Configure(4_200_000,0);
int burstRate=burstEngine.Kbps;
burstEngine.FrameSent(1000,burstRate*2,0,false,0);
Check(burstEngine.SendWaitMs(1000)==0,"one frame interval of idle credit gives immediate interactive response");
burstEngine.FrameSent(1000,burstRate*2,0,false,0);
Check(burstEngine.SendWaitMs(1000)==16,"consecutive frames consume bounded credit instead of bursting");
burstEngine.FrameSent(2000,burstRate*2,0,true,0);
Check(burstEngine.SendWaitMs(2000)==16,"transport pressure disables idle burst credit");
Check(burstEngine.CaptureFps(60,40)==30&&burstEngine.CaptureFps(60,25)==30&&burstEngine.CaptureFps(60,12)==60,
    "capture cadence uses separate slowdown and recovery thresholds");
for(long t=300;t<=4000;t+=100)
    newEngine.FrameSent(t,30000,2,false,387);
Check(newEngine.Kbps==initialEngineRate,"ACK delay alone cannot collapse the new stream quality");
for(long t=4100;t<=10000;t+=100)
    newEngine.FrameSent(t,30000,350,true,387);
Check(newEngine.Kbps<initialEngineRate&&newEngine.Kbps>=1200,"sustained transport pressure reduces bitrate within a usable floor");
for(long t=10100;t<=30000;t+=100)
    newEngine.FrameSent(t,1000,1,false,10);
Check(newEngine.Kbps==initialEngineRate,"healthy sparse updates restore the selected quality");
newEngine.Configure(400_000,31000);
Check(newEngine.FitEncoder(engineSpec).Bitrate<=400_000,"manual lower bitrate remains respected");
var wanUpload=new ScreenUploadBudget(lan:false);
var lanUpload=new ScreenUploadBudget(lan:true);
Check(wanUpload.Kbps==512&&lanUpload.Kbps==1000&&wanUpload.EncoderBitrate(8000000)<=512000,
    "all presets start at a conservative screen upload budget");
var requestedHd=new VideoSpec(1920,1080,60,8_000_000,EncoderTuning.Balanced);
var qualityBudget=new ScreenUploadBudget(lan:false);
qualityBudget.ConfigureProfile(8000,true,true,0);
Check(qualityBudget.Kbps==4500,"quality profile starts with a usable direct-path bandwidth probe");
for(long now=0;now<=60000;now+=200){
    qualityBudget.ConfigureProfile(8000,true,true,now);
    qualityBudget.Acknowledge(now,qualityBudget.Kbps*20,8);
}
Check(qualityBudget.EncoderBitrate(8000000)==8000000,"healthy direct path can reach the requested 8 Mbps");
qualityBudget.ObserveAckWait(61000,2100,10);
int congestedQuality=qualityBudget.Kbps;
Check(congestedQuality<6000,"quality mode still backs off on a genuinely stalled path");
qualityBudget.ObserveAckWait(63000,4100,10);
qualityBudget.ObserveAckWait(65000,6100,10);
Check(qualityBudget.Kbps==congestedQuality,"a single outstanding WebRTC frame cannot repeatedly halve the bitrate");
qualityBudget.Acknowledge(65100,64000,6200);
Check(qualityBudget.Kbps==congestedQuality,"the delayed ACK does not penalize the same stall again");
qualityBudget.ConfigureProfile(8000,true,true,65200);
Check(qualityBudget.Kbps==congestedQuality,"reapplying the selected profile never overrides congestion feedback");
qualityBudget.ConfigureProfile(1200,false,true,66000);
Check(qualityBudget.EncoderBitrate(1200000)==1200000&&qualityBudget.Kbps<1500,
    "selecting a lower manual bitrate lowers the transport ceiling");
var sparseDirect=new ScreenUploadBudget(lan:false);
sparseDirect.ConfigureProfile(4200,false,true,0);
for(int i=0;i<5;i++){
    long t=i*3000;
    sparseDirect.ObserveAckWait(t,2200,1);
    sparseDirect.Acknowledge(t+100,1040,2200);
}
Check(sparseDirect.Kbps==ScreenUploadBudget.DirectMinimumKbps,"repeated independent WebRTC stalls respect the usable direct rate floor");
for(long now=16000;now<=52000;now+=1600)
    sparseDirect.Acknowledge(now,1040,71);
Check(sparseDirect.Kbps>=3200,"sparse desktop ACKs with 71 ms excess delay restore the direct starting rate");
var jitteryDirect=new ScreenUploadBudget(lan:false);
jitteryDirect.ConfigureProfile(4200,false,true,0);
int directStart=jitteryDirect.Kbps;
for(long now=0;now<15000;now+=200)
    jitteryDirect.Acknowledge(now,4000,now%1000==0?230:71);
Check(jitteryDirect.Kbps>=directStart,"moderate direct frame ACK jitter does not force low bitrate");
var lowManualDirect=new ScreenUploadBudget(lan:false);
lowManualDirect.ConfigureProfile(400,false,true,0);
lowManualDirect.ObserveAckWait(3000,2200,1);
Check(lowManualDirect.Kbps<=512,"direct minimum never exceeds a lower configured ceiling");
Check(RtcDesktopTransport.MaxBufferedBytes==48*1024,"WebRTC keeps the queued data bound low for interactive control");
var relayQualityBudget=new ScreenUploadBudget(lan:false);
relayQualityBudget.ConfigureProfile(8000,true,false,0);
Check(relayQualityBudget.Kbps==2200,"relay quality mode also avoids the old 512 kbps starting cap");
for(long now=0;now<=60000;now+=200)
    relayQualityBudget.Acknowledge(now,relayQualityBudget.Kbps*20,8);
Check(relayQualityBudget.EncoderBitrate(8000000)==8000000,"healthy relay can probe beyond the old 2 Mbps ceiling");
var initialHd=wanUpload.FitEncoder(requestedHd,0);
Check(initialHd.Width==1920&&initialHd.Height==1080&&initialHd.Fps==15&&
    initialHd.Bitrate==wanUpload.EncoderBitrate(requestedHd.Bitrate)&&initialHd.Tuning==EncoderTuning.Detail,
    "constrained Full HD keeps its resolution and spends the upload budget on fewer, sharper frames");
Check(new ScreenUploadBudget(lan:false).FitEncoder(requestedHd with {Width=960,Height=540},0).Fps==30,
    "a smaller canvas can run faster at the same upload rate");
long clock=System.Diagnostics.Stopwatch.Frequency;
wanUpload.RecordWritten(ScreenUploadBudget.RecordBytes,0);
long recordSpacing=wanUpload.Remaining(0);
Check(recordSpacing>=clock/8&&wanUpload.Remaining(10*clock)==0,"a data record consumes budget without accumulating idle credit");
wanUpload.RecordWritten(ScreenUploadBudget.RecordBytes,10*clock);
Check(wanUpload.Remaining(10*clock)==recordSpacing,"the first write after idle does not start a burst");
for(long now=0;now<=10000;now+=1000)wanUpload.Acknowledge(now,1024,0);
Check(wanUpload.Kbps==512,"an idle screen cannot raise the upload budget");
for(long now=11000;now<=180000;now+=1000){
    wanUpload.Acknowledge(now,wanUpload.Kbps*125,0);
    wanUpload.FitEncoder(requestedHd,now);
}
Check(wanUpload.Kbps==2000,"useful steady delivery grows the Internet budget slowly up to its ceiling");
Check(wanUpload.FitEncoder(requestedHd,180000).Fps==30,"sustained capacity restores a higher Full HD cadence");
wanUpload.Acknowledge(181000,64000,1200);
Check(wanUpload.Kbps==1000,"a large increase in delivery delay halves the upload budget");
Check(wanUpload.FitEncoder(requestedHd,181000).Fps==30&&wanUpload.FitEncoder(requestedHd,182000).Fps==30,
    "a brief rate change does not restart the encoder");
for(long now=182000;now<=188000;now+=1000)wanUpload.Acknowledge(now,wanUpload.Kbps*125,0);
Check(wanUpload.Kbps==1000,"the reduced rate is held while a congested path settles");
Check(wanUpload.FitEncoder(requestedHd,188000).Fps==24,"a sustained lower budget reduces the encoder cadence");
wanUpload.ObserveAckWait(189000,1600,80);
wanUpload.ObserveAckWait(190000,2600,80);
wanUpload.ObserveAckWait(191000,3600,80);
Check(wanUpload.Kbps==ScreenUploadBudget.MinimumKbps,"stalled acknowledgments trigger backoff even without a new sample");
var recoveringUpload=new ScreenUploadBudget(lan:false);
recoveringUpload.Acknowledge(0,1040,3721);
recoveringUpload.Acknowledge(1000,1040,2846);
Check(recoveringUpload.Kbps==ScreenUploadBudget.MinimumKbps,"multi-second ACK stalls reduce the Internet rate");
for(long now=2000;now<9000;now+=500)recoveringUpload.Acknowledge(now,1040,9);
Check(recoveringUpload.Kbps==ScreenUploadBudget.MinimumKbps,"sparse ACKs respect the congestion cooldown");
for(long now=9000;now<=36000;now+=500)recoveringUpload.Acknowledge(now,1040,9);
Check(recoveringUpload.Kbps==512,"healthy ACKs on a sparse desktop restore the safe initial rate without saturating it");
// Intermittent ACK spikes with prompt ACKs in between must not trap a healthy
// connection at the minimum upload rate. Real prolonged stalls still back off.
var jitterUpload=new ScreenUploadBudget(lan:false);
jitterUpload.Acknowledge(0,1040,3721);
jitterUpload.Acknowledge(1000,1040,2846);
for(long now=1100;now<=31000;now+=100){
    long jitter=now%1000==0?400:12;
    jitterUpload.Acknowledge(now,jitterUpload.Kbps*12,jitter);
}
Check(jitterUpload.Kbps>=512,"isolated decode or network jitter cannot keep a healthy stream at 192 kbps");
var tightUpload=new ScreenUploadBudget(lan:false);
tightUpload.Acknowledge(0,1040,3721);
tightUpload.Acknowledge(1000,1040,2846);
var detailHd=tightUpload.FitEncoder(requestedHd,1000);
var responseUpload=new ScreenUploadBudget(lan:false);
responseUpload.Acknowledge(0,1040,3721);
responseUpload.Acknowledge(1000,1040,2846);
var responseHd=responseUpload.FitEncoder(requestedHd with {Tuning=EncoderTuning.Speed},1000);
Check(detailHd.Fps==10&&detailHd.Bitrate==163200&&detailHd.Height==1080&&responseHd.Fps==15,
    "tight Full HD spends more bits per frame while the speed profile preserves cadence");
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
Check(encoderPolicy.Select(LiveStreamOptions.ForAutomatic(),constrainedPath:true)==(H264Backend.X264,false)&&
    encoderPolicy.Select(LiveStreamOptions.ForProfile(3),constrainedPath:true)==(H264Backend.X264,false)&&
    encoderPolicy.Select(LiveStreamOptions.ForAutomatic())==(H264Backend.Nvenc,false)&&
    encoderPolicy.Select(LiveStreamOptions.ForProfile(1),constrainedPath:true)==(H264Backend.X264,false)&&
    encoderPolicy.Select(LiveStreamOptions.ForAutomatic() with {Chroma=420},constrainedPath:true)==(H264Backend.Nvenc,false),
    "constrained automatic and detail prefer the software detail encoder while manual choices and LAN acceleration remain available");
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
        video.Tuning==(profile==3?EncoderTuning.Default:EncoderTuning.Balanced),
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
    ScreenQualityChecks.Verify();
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
Check(stableWan.CanCaptureFor(true,60,6010),"adaptive flight window sustains cadence over WAN");
stableWan.Add(6010,10000);
Check(!stableWan.CanCaptureFor(true,60,6010),"adaptive flight window remains bounded");
for(int i=0;i<6;i++)stableWan.Ack(6500+i);
Check(stableWan.ExcessDelay>=70&&stableWan.CongestionDelay>=200&&DesktopFrameWindow.FlightLimit(150,60,100,true)<11,
    "rising ACK delay tightens the window and signals real congestion");
Check(DesktopFrameWindow.FlightLimit(1,60,0,true)==4,"LAN keeps a short in-flight window");
var stalledWan=new DesktopFrameWindow();
stalledWan.Add(0,1100);
stalledWan.Ack(18);
var stalledFrame=stalledWan.Add(1000,1040,paced:true);
Check(stalledWan.CanCaptureFor(true,15,1400),"paced records are exempt before the frame tail");
stalledWan.MarkTail(stalledFrame,1400,0);
Check(stalledWan.CanCaptureFor(true,15,1550)&&!stalledWan.CanCaptureFor(true,15,1581)&&
    stalledWan.CanCaptureFor(false,15,1581),"response capture waits for a stalled frame before filling its window");
Check(stalledWan.Ack(5121)==3721&&stalledWan.CanCaptureFor(true,15,5121),"capture resumes as soon as the stalled ACK arrives");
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
    string sample=string.Concat(Enumerable.Repeat("Καλημέρα | English | Привет | العربية | 中文 | 日本語 | עברית | 😀 | e\u0301\r\n",650));
    string? result=null;
    foreach(var part in ClipboardWire.Split(sample)){
        Check(part.Length+36<=4096,"clipboard relay packet size");
        result=clip.Add(part);
    }
    Check(result==sample,"clipboard Unicode round trip");
    Check(!ClipboardWire.Split(new string('x',ClipboardWire.MaxBytes+1)).Any(),"clipboard size cap");
    Check(ClipboardWire.Split("abc").Single()[1]==3,"single clipboard packet");
}
using(var sampleImage=new Bitmap(48,24)){
    sampleImage.SetPixel(2,7,Color.FromArgb(255,217,54,149));
    var png=ClipboardImageCodec.Encode(sampleImage);
    using var decoded=ClipboardImageCodec.Decode(png);
    Check(decoded?.Size==sampleImage.Size&&decoded.GetPixel(2,7)==sampleImage.GetPixel(2,7),"clipboard PNG preserves screenshot pixels");
    var oversized=(byte[])png.Clone();
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(oversized.AsSpan(16),int.MaxValue);
    Check(ClipboardImageCodec.Decode(oversized)==null,"clipboard image limits dimensions before decoding");
    Check(ClipboardImageCodec.Decode([1,2,3])==null,"clipboard decoder rejects non-PNG payloads");
}
using(var receiver=new ClipboardImageReceiver()){
    int size=ClipboardImagePart.RelayChunk;
    var screenshot=new byte[size*2+10];
    new Random(42).NextBytes(screenshot);
    ClipboardImagePart Chunk(int id,int offset,int count,bool receipt){
        var record=ClipboardImagePart.Pack(screenshot,id,offset,count,3,2,receipt);
        Check(record.Length+36<=4096,"clipboard image passes the existing Cloudflare viewer size cap");
        return ClipboardImagePart.Read(record,direct:false);
    }
    Check(receiver.Add(Chunk(1,0,size,false))==null,"unfinished clipboard images cannot be applied");
    try{receiver.Add(Chunk(1,2*size,10,true));throw new Exception("accepted missing clipboard chunk");}
    catch(InvalidDataException){}
    Check(receiver.Add(Chunk(2,0,size,false))==null&&receiver.Add(Chunk(2,size,size,false))==null,
        "a new paste replaces an interrupted image transfer");
    Check(receiver.Add(Chunk(2,2*size,10,true))!.SequenceEqual(screenshot),"relay-sized clipboard image packets reassemble exactly");
}

var dir=Directory.CreateTempSubdirectory();
try{
    string target=Path.Combine(dir.FullName,"old app.exe"),stage=target+".stage";
    File.WriteAllText(target,"old");File.WriteAllText(stage,"new");
    string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(stage)));
    string Manifest(params string[] names)=>System.Text.Json.JsonSerializer.Serialize(new {
        draft=false,prerelease=false,tag_name="v1.0.25",
        assets=names.Select(name=>new{name,browser_download_url=$"https://github.com/Andrew201456/remoteconnect/releases/download/v1.0.25/{name}",size=3,digest="sha256:"+hash})
    });
    string json=Manifest("RemoteConnect.exe");
    var release=Updater.Parse(json,new Version(1,0,24,0))!;
    Check(release.Version==new Version(1,0,25,0),"new release");
    Check(Updater.DownloadText(release.Version,42)=="Λήψη νέας έκδοσης v1.0.25 · 42%","update shows version and progress");
    var renamed=Updater.Parse(Manifest("RemoteConnect.exe","FlameSupport.exe"),new Version(1,0,24,0))!;
    Check(renamed.Url.AbsolutePath.EndsWith("/FlameSupport.exe"),"renamed update asset");
    var preferred=Updater.Parse(Manifest("RemoteConnect.exe","FlameSupport.exe","FlameDesk.exe"),new Version(1,0,24,0))!;
    Check(preferred.Url.AbsolutePath.EndsWith("/FlameDesk.exe")&&preferred.Hash==hash,
        "the updater prefers FlameDesk and keeps verified legacy package fallbacks");
    Check(Updater.Parse(json,release.Version)==null&&Updater.Parse(json,new Version(1,0,26,0))==null,"no downgrade");
    var serviceManifest=Manifest("FlameDesk.exe","FlameDesk-Service-Setup.exe");
    var service=Updater.ParseService(serviceManifest,release.Version);
    Check(service!=null&&service.Version==release.Version&&service.Hash==hash&&
        service.Url.AbsolutePath.EndsWith("/FlameDesk-Service-Setup.exe")&&
        Updater.Parse(serviceManifest,release.Version)==null,
        "service can install when desktop is already current using its own verified release asset");
    Check(Updater.IsServiceInstallerMetadata("FlameDesk Session Service",release.Version,release.Version)&&
        Updater.IsServiceInstallerMetadata("FlameDesk Session Service                         ",release.Version,release.Version),
        "Inno Setup padded product metadata is accepted with the exact binary version");
    Check(!Updater.IsServiceInstallerMetadata("FlameDesk Session Service",new Version(1,0,24,0),release.Version)&&
        !Updater.IsServiceInstallerMetadata("FlameDesk Session Service other",release.Version,release.Version)&&
        !Updater.IsServiceInstallerMetadata(null,release.Version,release.Version),
        "service installer metadata rejects wrong product, wrong version and missing product");
    Check(Updater.ParseService(json,release.Version)==null&&
        Updater.ParseService(serviceManifest,new Version(1,0,26,0))==null,
        "service does not install from an unrelated or older release");
    Check(WindowsSessionServiceStatus.NeedsUpdate(null,release.Version)&&
        WindowsSessionServiceStatus.NeedsUpdate(new Version(1,0,24,0),release.Version)&&
        !WindowsSessionServiceStatus.NeedsUpdate(release.Version,release.Version)&&
        !WindowsSessionServiceStatus.NeedsUpdate(new Version(1,0,26,0),release.Version),
        "service only installs when missing or outdated, never downgrades");
    try{Updater.ParseService(serviceManifest.Replace("github.com","invalid.example"),release.Version);throw new Exception("foreign service URL accepted");}catch(InvalidDataException){}
    try{Updater.Parse(json.Replace("github.com","invalid.example"),new Version(1,0));throw new Exception("foreign URL accepted");}catch(InvalidDataException){}
    Updater.Verify(stage,release);
    var installSteps=new List<int>();
    Updater.VerifyForInstallAsync(stage,release,p=>{installSteps.Add(p);return Task.CompletedTask;},CancellationToken.None).GetAwaiter().GetResult();
    Check(installSteps.SequenceEqual(new[]{0,80}),"installation progress reports real verified bytes without claiming installation completed");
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

// Preserve native accessibility fallback layout regressions alongside WPF checks.
using var form=new RemoteForm(startServices:false,nativeHome:true);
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
var wordmark=Children(form).OfType<Label>().Single(c=>c.Name=="AppWordmark");
Check(form.Text=="FlameDesk"&&wordmark.AccessibleName=="FlameDesk"&&
    wordmark.Text=="FlameDesk",
    "the window title and wordmark show FlameDesk");
var initialContent=Children(form).OfType<TableLayoutPanel>().Single(c=>c.Name=="MainContent");
var initialConnect=Children(form).OfType<Button>().Single(b=>b.Text=="Σύνδεση");
var initialButtonBounds=new Rectangle(initialContent.PointToClient(initialConnect.PointToScreen(Point.Empty)),initialConnect.Size);
Check(initialConnect.Visible&&initialContent.ClientRectangle.Contains(initialButtonBounds)&&!initialContent.AutoScroll&&!initialContent.VerticalScroll.Visible,
    "default window shows the entire connection button without scrolling");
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
    if(DesktopAvailabilityCheck.Read()==DesktopAvailability.Interactive){
        // Observe native Windows delivery to a harmless test target, not just
        // SendInput's return count or manually raised WinForms events.
        using var pointerTarget=new Button{Text="Pointer test",Bounds=new Rectangle(20,20,160,50)};
        form.Controls.Add(pointerTarget);pointerTarget.BringToFront();
        using var previewPanel=new Panel{Bounds=new Rectangle(20,90,120,54),BackColor=Color.Lime,Visible=false};
        form.Controls.Add(previewPanel);
        previewPanel.BringToFront();
        pointerTarget.MouseHover+=(_,_)=>previewPanel.Show();
        using var inputPeer=new Session("native-input-test",true){Authenticated=true};
        const System.Reflection.BindingFlags inputFlags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var activeInput=typeof(RemoteForm).GetField("inputSession",inputFlags)!;
        var dispatch=typeof(RemoteForm).GetMethod("DispatchDesktopInputAsync",inputFlags)!;
        var inputPrior=activeInput.GetValue(form);
        int clicks=0,enters=0;pointerTarget.Click+=(_,_)=>clicks++;pointerTarget.MouseEnter+=(_,_)=>enters++;
        Application.DoEvents();
        Point saved=RemotePointer.TryGetPosition(out var currentPosition)?currentPosition:Cursor.Position;
        Point target=pointerTarget.PointToScreen(new Point(pointerTarget.Width/2,pointerTarget.Height/2));
        // Exercise the same ordered receive worker used by an approved session.
        bool Deliver(string kind,int button=0){
            var record=new Packet(kind,X:5000,Y:5000,Button:button,DesktopEpoch:1);
            var display=new Rectangle(target.X-80,target.Y-45,161,91);
            Func<bool> current=()=>true;
            var submitted=Task.Run(async ()=>await (Task<bool>)dispatch.Invoke(form,[inputPeer,record,display,current])!);
            long until=Environment.TickCount64+2500;
            while(!submitted.IsCompleted&&Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(2);}
            return submitted.IsCompleted&&submitted.GetAwaiter().GetResult();
        }
        try{
            activeInput.SetValue(form,inputPeer);
            Check(RemotePointer.Send(pointerTarget.PointToScreen(new Point(pointerTarget.Width+15,pointerTarget.Height+15)),nativeBounds),"pointer can move away from the test target");
            Application.DoEvents();
            Check(Deliver("move"),"ordinary desktop motion reaches the host UI from the transport thread");
            long deadline=Environment.TickCount64+1000;
            while(enters==0&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(5);}
            Check(RemotePointer.TryGetPosition(out var observed)&&RemotePointer.Near(observed,target)&&enters>0,"pointer positioning produces native hover on the target");
            // WM_MOUSEHOVER fires after the dwell time, unlike MouseEnter.
            deadline=Environment.TickCount64+Math.Max(2500,SystemInformation.MouseHoverTime+1500);
            while(!previewPanel.Visible&&Environment.TickCount64<deadline){
                // Viewer invalidations can report the same position again during dwell.
                Check(Deliver("move"),"redraw at the same hover position");
                Application.DoEvents();Thread.Sleep(30);
            }
            Check(previewPanel.Visible&&clicks==0,"stationary pointer triggers a Windows MouseHover preview before any click");
            previewPanel.Refresh();
            using(var previewCapture=new NativeDesktopBuffer(8,8)){
                var probe=previewPanel.PointToScreen(new Point(12,12));
                bool seen=false;
                deadline=Environment.TickCount64+1200;
                do{
                    Application.DoEvents();
                    previewCapture.CopyDesktop(new Rectangle(probe,new Size(8,8)),new Rectangle(0,0,8,8),false);
                    var pixel=previewCapture.Image.GetPixel(4,4);
                    seen=pixel.G>200&&pixel.R<60&&pixel.B<60;
                    if(!seen)Thread.Sleep(15);
                }while(!seen&&Environment.TickCount64<deadline);
                Check(seen,"desktop capture includes the delayed hover preview");
            }
            Check(Deliver("down",1),"native left-button press submitted");
            // Deliberately do not pump UI messages until the worker has sent mouse-up.
            // A WinForms InvokeAsync here would wait for the UI beyond the deadline.
            var upTask=Task.Run(async ()=>await (Task<bool>)dispatch.Invoke(form,[inputPeer,
                new Packet("up",X:5000,Y:5000,Button:1),new Rectangle(target.X-80,target.Y-45,161,91),(Func<bool>)(()=>true)])!);
            Check(upTask.Wait(1500)&&upTask.Result,"mouse-up reaches Windows while the host UI is busy");
            deadline=Environment.TickCount64+1000;
            while(clicks==0&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(5);}
            Check(clicks==1,"native mouse input delivers exactly one click");

            // A stationary viewer can click immediately after the host has
            // moved the cursor elsewhere. No preparatory viewer move is sent.
            Point away=pointerTarget.PointToScreen(new Point(pointerTarget.Width+15,pointerTarget.Height+15));
            Check(RemotePointer.Send(away,nativeBounds),"move outside before a direct click");
            deadline=Environment.TickCount64+1000;
            while(Cursor.Position!=away&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(5);}
            Check(Cursor.Position==away,"host cursor starts outside the direct click target");
            Check(Deliver("down",1)&&Deliver("up",1),"press and release without a prior viewer move");
            deadline=Environment.TickCount64+1000;
            while(clicks<2&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(5);}
            Application.DoEvents();
            Check(clicks==2&&Cursor.Position==target,"direct click reaches the requested button exactly once");
            // Queue a move away immediately before clicking, without waiting for cursor readback.
            Check(RemotePointer.Send(away,nativeBounds)&&Deliver("down",1)&&Deliver("up",1),
                "queued motion does not prevent the following direct click");
            deadline=Environment.TickCount64+1000;
            while(clicks<3&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(5);}
            Application.DoEvents();
            Check(clicks==3&&Cursor.Position==target,"queued move followed by a click acts once on the intended control");
        }finally{
            activeInput.SetValue(form,inputPrior);
            RemotePointer.Send(target,nativeBounds,4);RemotePointer.Send(saved,nativeBounds);form.Controls.Remove(pointerTarget);Application.DoEvents();
        }
    }else Console.WriteLine("SKIP native hover/click: no interactive input desktop");
    if(!SystemInformation.HighContrast){
        var hoverButton=(ActionButton)profile;
        var enter=typeof(ActionButton).GetMethod("OnMouseEnter",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        var leave=typeof(ActionButton).GetMethod("OnMouseLeave",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        hoverButton.Enabled=false;
        hoverButton.Enabled=true;
        enter.Invoke(hoverButton,[EventArgs.Empty]);
        bool animations=RemotePointer.ClientAnimationsEnabled()!=false;
        Check(hoverButton.HoverAmount==(animations?0f:1f),
            "hover starts at resting color or immediately applies the highlight when system motion is disabled");
        WaitForHover(hoverButton,1);
        leave.Invoke(hoverButton,[EventArgs.Empty]);
        Check(hoverButton.HoverAmount==(animations?1f:0f),
            "hover exit animates from the current color or restores it immediately with reduced motion");
        WaitForHover(hoverButton,0);
    }

}
using(var settingsWorkspace=new SettingsWorkspace()){
    var accessPage=settingsWorkspace.AddPage("access","Πρόσβαση","Πρόσβαση σε αυτό το PC","Ρυθμίσεις πρόσβασης",MenuSymbol.Shield);
    var generalPage=settingsWorkspace.AddPage("general","Γενικά","Γενικά","Εκκίνηση",MenuSymbol.Settings);
    var accessCard=SettingsWorkspace.Card("Προτιμήσεις","",MenuSymbol.Settings);
    var generalCard=SettingsWorkspace.Card("Εκκίνηση","",MenuSymbol.Settings);
    SettingsWorkspace.Add(accessPage,accessCard);SettingsWorkspace.Add(generalPage,generalCard);
    var startupPreference=new CheckBox{Checked=true,Text="Εκκίνηση"};
    SettingsWorkspace.Add(accessCard,startupPreference);
    settingsWorkspace.PageChanged+=key=>SettingsWorkspace.Move(key=="general"?generalCard:accessCard,startupPreference);
    settingsWorkspace.SelectPage("access");settingsWorkspace.SelectPage("general");
    Check(startupPreference.Parent==generalCard&&startupPreference.Checked,"settings navigation moves the same preference control");
    settingsWorkspace.SelectPage("access");
    Check(startupPreference.Parent==accessCard&&startupPreference.Checked,"settings overview preserves preference state");
    Check(accessPage.Parent!=null&&ReferenceEquals(accessPage.Parent,generalPage.Parent),
        "settings pages stay mounted in the same permanent host");
    using(var settingsPreview=new Form{ClientSize=new Size(1000,720)}){
        settingsPreview.Controls.Add(settingsWorkspace);settingsPreview.Show();Application.DoEvents();
        for(int pass=0;pass<8;pass++){
            settingsWorkspace.SelectPage("general");Application.DoEvents();
            Check(generalPage.Visible&&!accessPage.Visible&&startupPreference.Parent==generalCard,
                "general navigation shows exactly its page and preserves the preference");
            settingsWorkspace.SelectPage("access");Application.DoEvents();
            Check(accessPage.Visible&&!generalPage.Visible&&startupPreference.Parent==accessCard,
                "access navigation shows exactly its page and preserves the preference");
        }
        settingsPreview.Controls.Remove(settingsWorkspace);settingsPreview.Close();
    }
    var nav=Children(settingsWorkspace).OfType<ActionButton>().Single(b=>b.Name=="SettingsNav_general");
    Check(nav.SettingsNavStyle&&nav.Parent!.BackColor.A==255&&nav.Quiet,
        "inactive settings navigation has an opaque dark surface");
    if(!SystemInformation.HighContrast){
        var enter=typeof(ActionButton).GetMethod("OnMouseEnter",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        var leave=typeof(ActionButton).GetMethod("OnMouseLeave",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        var paint=typeof(ActionButton).GetMethod("OnPaint",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        using var bitmap=new Bitmap(nav.Width,nav.Height);
        using var graphics=Graphics.FromImage(bitmap);
        using var paintArgs=new PaintEventArgs(graphics,nav.ClientRectangle);
        Color Sample(){
            paint.Invoke(nav,[paintArgs]);
            return bitmap.GetPixel(nav.Width-12,nav.Height/2);
        }
        Check(Sample().ToArgb()==ActionButton.SettingsNavBackground.ToArgb(),"settings tab paints dark when idle");
        enter.Invoke(nav,[EventArgs.Empty]);WaitForHover(nav,1);
        Check(Sample().ToArgb()==ActionButton.SettingsNavHover.ToArgb(),"settings tab hover paints dark rather than white");
        leave.Invoke(nav,[EventArgs.Empty]);WaitForHover(nav,0);
        nav.Enabled=false;
        Check(Sample().ToArgb()==ActionButton.SettingsNavBackground.ToArgb(),"disabled settings tab has no bright highlight");
        nav.Enabled=true;
    }
}
var streamButton=Children(form).OfType<Button>().Single(b=>b.Name=="LiveStreamOptionsButton");
Check(streamButton.AccessibleName=="Ρυθμίσεις συνεδρίας"&&
    streamButton is ActionButton {Glyph:ButtonGlyph.Sliders}&&streamButton.ContextMenuStrip!=null,
    "remote toolbar offers a stream dropdown with a settings icon");
var optionEvents=new List<LiveStreamOptions>();
var volumeEvents=new List<int>();
using(var streamMenu=new LiveSessionMenu(optionEvents.Add,volumeEvents.Add)){
    streamMenu.Configure(LiveSessionMenu.BalancedProfile,84,true,true,true,true);
    var panel=(TableLayoutPanel)streamMenu.Items.OfType<ToolStripControlHost>().Single().Control;
    var buttons=Children(panel).OfType<ActionButton>().ToArray();
    Check(streamMenu.Items.Count==1&&!streamMenu.Items.OfType<ToolStripMenuItem>().Any(),"custom settings panel has no native cascading menus");
    Check(buttons.Count(x=>x.Name.StartsWith("StreamProfile"))==4&&buttons.Single(x=>x.Text==LiveSessionMenu.BalancedLabel).BackColor==Theme.GraphiteSelected,
        "four profile buttons with selected state");
    Check(panel.BackColor==Theme.GraphitePanel&&buttons.Where(x=>x.Name.StartsWith("StreamProfile")).All(b=>b.GraphiteStyle&&
        (b.BackColor==Theme.GraphiteButton||b.BackColor==Theme.GraphiteSelected)),
        "session settings use the shared FlameDesk purple palette");
    Check(Theme.GraphiteButton==Theme.Button&&Theme.GraphiteSelected==Theme.Selected&&
        Theme.GraphiteAccent==Theme.Accent&&Theme.GraphiteReady==Theme.Ready,
        "session settings reuse the main FlameDesk color tokens");
    Check(Children(panel).OfType<Label>().Single(l=>l.Name=="StreamProfileHint").BackColor==Color.Transparent,
        "profile helper text does not add a separate gray slab");
    Check(buttons.Where(x=>x.Name.StartsWith("StreamProfile")).All(b=>!string.IsNullOrEmpty(b.SecondaryText)&&b.LeadingSymbol!=MenuSymbol.None),
        "profile cards show concise descriptions without changing their actions");
    streamMenu.Show(form,new Point(20,35));Application.DoEvents();
    Check(Screen.FromControl(form).WorkingArea.Contains(streamMenu.Bounds),"settings stay inside the session display");
    void CheckPopupGeometry(){
        var origin=streamMenu.PointToClient(panel.PointToScreen(Point.Empty));
        Check(!streamMenu.DropShadowEnabled&&streamMenu.ClientSize==streamMenu.PopupSize&&
            origin==new Point(2,2)&&panel.Width==streamMenu.ClientSize.Width-4&&panel.Height==streamMenu.ClientSize.Height-4,
            "settings popup has a single border and symmetric two-pixel host inset");
        Check(Children(panel).OfType<ActionButton>().Where(b=>b.Visible).All(b=>
            panel.ClientRectangle.Contains(new Rectangle(panel.PointToClient(b.PointToScreen(Point.Empty)),b.Size))),
            "visible settings actions fit entirely inside the popup");
    }
    CheckPopupGeometry();
    CaptureSurface(panel,"session-settings");
    Check(!buttons.Any(x=>x.Name=="SessionPermissionRequest"),"settings do not advertise unsupported privilege elevation");
    Check(new[]{"ΠΡΟΦΙΛ ΡΟΗΣ","ΟΘΟΝΗ & ΠΡΟΒΟΛΗ","Ήχος","Μεταφορά αρχείων"}.All(title=>Children(panel).OfType<Label>().Any(l=>l.Text==title)),
        "settings separate stream, display, sound and files");
    int audioHeight=panel.Height;
    streamMenu.Configure(LiveSessionMenu.BalancedProfile,84,true,true,true,false);
    Check(panel.Height==audioHeight-36&&!buttons.Single(x=>x.Text=="−").Visible,
        "unavailable audio hides the redundant volume controls");
    CheckPopupGeometry();
    streamMenu.Configure(LiveSessionMenu.BalancedProfile,84,true,true,true,true);
    Check(panel.Height==audioHeight,"supported audio restores volume controls");
    CheckPopupGeometry();
    void ClickPanel(ActionButton button){if(!streamMenu.Visible){streamMenu.Show(form,new Point(20,35));Application.DoEvents();}button.PerformClick();Application.DoEvents();}
    int fileEnables=0;
    streamMenu.ConfigureFileClipboard(false,false,true,()=>{fileEnables++;return true;});
    var rememberButton=buttons.Single(x=>x.Name=="SessionRememberInstall");
    Check(!rememberButton.Enabled,"automatic installation request starts off without peer context");
    streamMenu.SetInstallPreference(true,true);
    Check(rememberButton.Enabled&&rememberButton.Text=="Ενεργό","per-PC request preference appears in F9");
    streamMenu.SetInstallPreference(true,false);
    var filesButton=buttons.Single(x=>x.Name=="SessionClipboardFiles");
    Check(!Children(panel).OfType<Label>().Any(l=>l.Name=="SessionClipboardFilesHint"||l.Text.Contains("Ctrl+V")),
        "file instructions are not shown in the compact menu");
    Check(filesButton.Visible&&filesButton.Enabled&&panel.ClientRectangle.Contains(filesButton.Bounds),
        "file sharing can be enabled from the connected toolbar");
    ClickPanel(filesButton);
    Check(fileEnables==1&&!filesButton.Enabled&&filesButton.AccessibleDescription?.Contains("εισερχόμενης σύνδεσης")==true,
        "local file permission guides setup from the incoming session window");
    streamMenu.ConfigureFileClipboard(true,false,false,()=>{fileEnables++;return true;});
    Check(filesButton.AccessibleDescription?.Contains("ξανασυνδέσου")==true,"legacy peers still use the existing clipboard handshake");
    streamMenu.ConfigureFileClipboard(true,true,true,()=>{fileEnables++;return true;});
    Check(!filesButton.Enabled&&filesButton.Text=="Ενεργά"&&filesButton.StatusPill&&filesButton.ForeColor==Theme.GraphiteReady,
        "the connected clipboard status is compact and does not display copy instructions");
    foreach(var (label,expected) in new[]{(LiveSessionMenu.DetailLabel,LiveSessionMenu.DetailProfile),(LiveSessionMenu.FastLabel,LiveSessionMenu.FastProfile),(LiveSessionMenu.BalancedLabel,LiveSessionMenu.BalancedProfile)}){
        ClickPanel(buttons.Single(x=>x.Text==label));
        Check(optionEvents[^1]==expected&&buttons.Single(x=>x.Text==label).BackColor==Theme.GraphiteSelected,"one click applies complete preset "+label);
    }
    ClickPanel(buttons.Single(x=>x.Text==LiveSessionMenu.AutoLabel));
    Check(optionEvents[^1].IsAutomatic,"automatic profile clears explicit video settings");
    ClickPanel(buttons.Single(x=>x.AccessibleName=="Ήχος · Κλειστός"));
    Check(optionEvents[^1].Audio&&optionEvents[^1].IsAutomatic,"audio toggle preserves profile");
    ClickPanel(buttons.Single(x=>x.Text=="−"));
    Check(volumeEvents.SequenceEqual(new[]{74}),"volume stays independent of stream profile");
    int chosenMonitor=-1;
    var manyMonitors=Enumerable.Range(0,16).Select(i=>new MonitorInfo(i,1920,1080)).ToArray();
    streamMenu.ConfigureDisplay(manyMonitors,0,0,false,index=>chosenMonitor=index,_=>{},()=>{});
    streamMenu.Close();
    streamMenu.Show(form,new Point(20,35));Application.DoEvents();
    var monitorPicker=Children(panel).OfType<MonitorPicker>().Single();
    Check(monitorPicker.Parent?.Name=="SessionDisplayRow","display controls share one row");
    CheckPopupGeometry();
    var menuMonitors=monitorPicker.Controls.OfType<ActionButton>().Where(x=>x.Visible).ToArray();
    Check(menuMonitors.Length==16&&menuMonitors[0].Text=="1"&&menuMonitors[^1].Text=="16"&&
        menuMonitors.All(b=>monitorPicker.ClientRectangle.Contains(b.Bounds)),
        "settings show a direct numbered icon for every supported monitor");
    ClickPanel(menuMonitors[^1]);
    Check(chosenMonitor==15,"clicking monitor 16 opens it directly");
    streamMenu.SetDiagnostics("Κωδικοποίηση 5,0 ms");
    Check(buttons.Single(x=>x.Name=="SessionCopyMetrics") is {Enabled:true,Text:"",Glyph:ButtonGlyph.Copy},
        "diagnostics remain available through an icon without a text row");
    streamMenu.Close();
}
Check(!GpuDesktopPresenter.NeedsBackgroundClear(new Size(1920,1080),new Rectangle(0,0,1920,1080))&&
    GpuDesktopPresenter.NeedsBackgroundClear(new Size(1920,1080),new Rectangle(0,120,1920,840)),
    "GPU skips redundant full-screen clears but preserves letterboxing");
var autoMode=LiveStreamOptions.ForAutomatic();
var autoVideo=autoMode.SelectVideo(3,2,0,fullHd,false,false);
var congestedVideo=autoMode.SelectVideo(1,0,450,fullHd,false,false);
Check(autoMode.IsAutomatic&&autoVideo.Width==1920&&autoVideo.Height==1080&&autoVideo.Fps==60&&autoVideo.Tuning==EncoderTuning.Balanced&&congestedVideo.Width==1920&&congestedVideo.Bitrate<autoVideo.Bitrate,"automatic mode owns resolution, bitrate and encoder tuning independently of the previous preset");
Check(!MfDesktopCapture.BitrateRestartNeeded(3200000,3000000)&&MfDesktopCapture.BitrateRestartNeeded(3200000,2000000),"hardware encoder ignores small bitrate fluctuations");
Check(!MfDesktopCapture.ShouldProbeGdi(false,1000,0,0)&&!MfDesktopCapture.ShouldProbeGdi(true,1000,975,0)&&
    !MfDesktopCapture.ShouldProbeGdi(true,1000,800,990)&&MfDesktopCapture.ShouldProbeGdi(true,1000,965,980),
    "normal desktop verification probes are interaction-only and rate limited");
Check(MfDesktopCapture.ShouldProbeGdi(false,2600,1000,2150,MfDesktopCapture.HoverDeadline(1000))&&
    !MfDesktopCapture.ShouldProbeGdi(false,2600,2550,2150,MfDesktopCapture.HoverDeadline(1000))&&
    !MfDesktopCapture.ShouldProbeGdi(false,4000,1000,2150,MfDesktopCapture.HoverDeadline(1000))&&
    MfDesktopCapture.HoverDeadline(0)==0,
    "late hover previews are checked only while DXGI is quiet and expire after three seconds");
Check(MfDesktopCapture.ShouldProbeGdi(false,1000,800,850,1100)&&
    !MfDesktopCapture.ShouldProbeGdi(false,1000,880,800,1100)&&
    !MfDesktopCapture.ShouldProbeGdi(false,1000,800,851,1100)&&
    !MfDesktopCapture.ShouldProbeGdi(false,1100,800,850,1100),
    "bounded post-resume verification catches a stale first frame without constant idle GDI polling");
Check(LiveStreamOptions.ForProfile(1).BitrateKbps==5200&&LiveStreamOptions.ForProfile(0).BitrateKbps==6500&&LiveStreamOptions.ForProfile(3).BitrateKbps==8000,
    "stream presets improve bitrate without reducing resolution");
foreach(int profile in new[]{0,1}){
    var preset=LiveStreamOptions.ForProfile(profile);
    var software=preset.SelectVideo(0,2,0,fullHd,true,false);
    var hardwareVideo=preset.SelectVideo(0,2,0,fullHd,false,false);
    Check(software.Fps==30&&hardwareVideo.Fps==60&&software.Tuning==EncoderTuning.Balanced&&hardwareVideo.Tuning==EncoderTuning.Balanced,
        "manual responsive profiles share automatic encoder tuning and sustainable software cadence");
}
var rateGate=new EncoderRateStabilizer();
Check(!rateGate.ShouldRestart(3200000,2000000,12000,12000)&&!rateGate.ShouldRestart(3200000,3200000,12500,12000)&&
    !rateGate.ShouldRestart(3200000,2000000,13000,12000)&&!rateGate.ShouldRestart(3200000,2000000,15499,12000)&&
    rateGate.ShouldRestart(3200000,2000000,15500,12000),"transient bitrate spikes never reset the hardware encoder");
rateGate.Reset();
Check(!rateGate.ShouldRestart(2000000,3200000,20000,20000)&&!rateGate.ShouldRestart(2000000,3200000,24999,20000)&&
    rateGate.ShouldRestart(2000000,3200000,25000,20000),"quality upgrades require a stable target before encoder restart");
Check(LiveSessionMenu.ClampMenuLocation(new Rectangle(1850,1010,300,200),new Rectangle(0,0,1920,1040))==new Point(1620,840)&&
    LiveSessionMenu.ClampMenuLocation(new Rectangle(-2000,-50,300,200),new Rectangle(-1920,0,1920,1040))==new Point(-1920,0),
    "stream menus clamp to their own display even with negative monitor coordinates");
Check(typeof(FlameMark).Assembly.GetManifestResourceInfo("FlameSupport.Icon")!=null,"preview includes the real application icon");
using(var waitView=new DesktopWaitView()){
    // Default Protected exists for unit tests; live hosts no longer publish Protected for UAC.
    Check(waitView.State==DesktopWaitState.Protected&&!waitView.TabStop&&
        waitView.Text.Contains("Προστατευμένη")&&waitView.Text.Contains("συνεχίζεται")&&
        !waitView.Text.Contains("τοπικά"),"protected desktop UI no longer requires a local UAC answer");
    Check(waitView.Controls.Count==0,"protected desktop has no RDP or credential controls");
    waitView.ShowDesktopState(lockedDesktop);
    Check(waitView.State==DesktopWaitState.Locked&&waitView.Text.Contains("αυτόματα")&&
        !waitView.Text.Contains("RDP"),"locked Windows session waits without a second sign-in window");
    waitView.ShowDesktopState(missingDesktop);
    Check(waitView.State==DesktopWaitState.Unavailable,"failed desktop probes do not claim Windows is locked");
    waitView.ShowDesktopState(windowsPrompt);
    // SystemPrompt (legacy UAC hint) maps to Restoring — never tell the viewer to answer UAC locally.
    Check(waitView.State==DesktopWaitState.Restoring,"system prompts do not force a local-only UAC overlay");
    waitView.ShowDesktopState(restoredDesktop!);
    Check(waitView.Title=="Επαναφορά εικόνας"&&waitView.Text.Contains("αυτόματα"),
        "desktop restore state does not request credentials");
    waitView.SetState(DesktopWaitState.Reconnecting,"Εγκατάσταση · 90%");
    Check(waitView.Title=="Επανασύνδεση"&&waitView.Detail=="Εγκατάσταση · 90%",
        "reconnect view preserves updater status");
    foreach(var size in new[]{new Size(800,280),new Size(320,180),new Size(160,110)}){
        waitView.Size=size;
        using var image=new Bitmap(size.Width,size.Height);
        waitView.DrawToBitmap(image,new Rectangle(Point.Empty,size));
    }
}
Check(RemoteForm.HomeLayoutScale(650,478)==1&&RemoteForm.HomeLayoutScale(1000,510)==1&&
    RemoteForm.HomeLayoutScale(1500,840)==1.5&&RemoteForm.HomeLayoutScale(3840,2160)==1.8&&
    RemoteForm.HomeLayoutScale(1920,478)==1,"home scales by both axes with bounded enlargement");
{
    var original=form.ClientSize;
    var formMethods=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    typeof(RemoteForm).GetMethod("BeginHomeResize",formMethods)!.Invoke(form,null);
    form.ClientSize=new Size(1100,570);form.PerformLayout();
    typeof(RemoteForm).GetMethod("EndHomeResize",formMethods)!.Invoke(form,null);
    Check(Children(form).OfType<HomeBackgroundLayout>().Any(p=>p.Visible&&p.Region==null),
        "resize uses normal visible layout surfaces without clipping overlays");
    var scaledButton=Children(form).OfType<ActionButton>().Single(b=>b.Text=="Σύνδεση");
    var scaledTitle=Children(form).OfType<Label>().Single(b=>b.Name=="AppWordmark");
    form.ClientSize=new Size(916,478);form.PerformLayout();
    int baseHeight=scaledButton.Height;float baseFont=scaledTitle.Font.Size;
    var fixedActions=Children(form).OfType<ActionButton>().Where(b=>b.Name is
        "HomeSettings" or "HomeHistory" or "HomeUpdateCheck" or "ExitApplication").ToArray();
    Check(fixedActions.Length==4,"all four home utility actions are present");
    var fixedSizes=fixedActions.Select(b=>(b.Size,b.Font.Size,b.Padding)).ToArray();
    form.ClientSize=new Size(1500,840);form.PerformLayout();Application.DoEvents();
    double factor=RemoteForm.HomeLayoutScale((int)(form.ClientSize.Width*96d/Math.Max(96,form.DeviceDpi)),
        (int)(form.ClientSize.Height*96d/Math.Max(96,form.DeviceDpi)));
    Check(fixedActions.Select(b=>(b.Size,b.Font.Size,b.Padding)).SequenceEqual(fixedSizes),
        "header and footer actions do not enlarge with the window");
    var scaledWorkspace=Children(form).OfType<TableLayoutPanel>().Single(b=>b.Name=="HomeWorkspace");
    Check(factor==1||(scaledButton.Height>baseHeight&&scaledTitle.Font.Size>baseFont&&
        scaledWorkspace.RowStyles[0].Height==50&&scaledWorkspace.RowStyles[2].Height==50),
        $"larger windows scale text and actions and center the cards (factor={factor}, action={scaledButton.Height}/{baseHeight}, font={scaledTitle.Font.Size}/{baseFont}, rows={scaledWorkspace.RowStyles[0].Height}/{scaledWorkspace.RowStyles[2].Height})");
    form.ClientSize=new Size(916,478);form.PerformLayout();
    Check(scaledButton.Height==baseHeight&&scaledTitle.Font.Size==baseFont,
        "shrinking restores original control sizes without accumulated scaling");
    form.ClientSize=original;
}
Check(RemoteForm.CleanRecentPeers(["123 456 789","123456789","invalid","987654321"]).SequenceEqual(new[]{"123456789","987654321"}),
    "history normalizes and deduplicates valid IDs");
const int compactWidth=650,homeHeight=478,wideWidth=916;
foreach(int width in new[]{wideWidth,compactWidth,780}){
    form.ClientSize=new Size(width,homeHeight);
    // Reproduce layout invalidations from minimize/restore and a large window.
    int originalHeight=Children(form).OfType<Button>().Single(b=>b.Text=="Σύνδεση").Height;
    form.WindowState=FormWindowState.Minimized;
    form.WindowState=FormWindowState.Normal;
    form.ClientSize=new Size(width,900);form.PerformLayout();
    Check(Children(form).OfType<Button>().Single(b=>b.Text=="Σύνδεση").Height==originalHeight,"connect height after restore and resize");
    form.ClientSize=new Size(width,homeHeight);form.PerformLayout();
    using var preview=new Bitmap(form.Width,form.Height);
    form.DrawToBitmap(preview,new Rectangle(Point.Empty,preview.Size));
    var controls=Children(form).ToList();
    Check(controls.OfType<Button>().Count(b=>b.Name=="HomeUpdateCheck")==1,"single home updater");
    var inputs=controls.OfType<TextBox>().ToList();
    Check(inputs.Count==3,"ID and connection inputs");
    Check(inputs.Count(b=>b.ReadOnly)==1&&inputs.Count(b=>b.UseSystemPasswordChar)==1,
        "read-only device ID and masked password");
    var connectionForm=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="ConnectionForm");
    Check(!controls.OfType<CheckBox>().Any(c=>c.Name=="RelayOnly"),"the relay override is hidden from the connection form");
    var devicePanel=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="DevicePanel");
    var workspace=(TableLayoutPanel)connectionForm.Parent!;
    var connectCell=workspace.GetCellPosition(connectionForm);
    var deviceCell=workspace.GetCellPosition(devicePanel);
    Check(deviceCell.Column==0&&connectCell.Column==1&&deviceCell.Row==connectCell.Row&&workspace.ColumnCount==2,
        "home shows the local device to the left of the connection form");
    Check(!controls.Any(c=>c.Name is "HomeNavigationBar" or "HomeAbout" or "HomeNavigation")&&
        controls.OfType<ActionButton>().Single(b=>b.Name=="HomeHistory").Visible,
        "home restores a single history action without redundant navigation");
    var homeSettings=controls.OfType<ActionButton>().Single(b=>b.Name=="HomeSettings");
    Check(homeSettings.Visible&&homeSettings.LeadingSymbol==MenuSymbol.Settings&&
        homeSettings.Parent?.Name=="HomeHero","settings remain accessible in the hero header");
    var rootBackground=controls.OfType<HomeBackgroundLayout>().First(p=>p.Parent==form);
    Check(rootBackground.Region==null&&rootBackground.ClientSize==form.ClientSize,
        "static background fills the entire home window without a clipping region");
    Check(controls.OfType<HomeBackgroundLayout>().All(p=>p.Region==null)&&
        connectionForm.Visible&&devicePanel.Visible&&homeSettings.Visible,
        "foreground controls are visible on normal layout surfaces");
    Check(connectionForm.Left-devicePanel.Right>=18,"cards retain their responsive gutter");
    if(!SystemInformation.HighContrast){
        using var backgroundSample=new Bitmap(rootBackground.Width,rootBackground.Height);
        using var graphics=Graphics.FromImage(backgroundSample);
        Check(HomeBackgroundLayout.PaintBackdrop(graphics,rootBackground)&&
            backgroundSample.GetPixel(1,1).ToArgb()!=backgroundSample.GetPixel(backgroundSample.Width-2,backgroundSample.Height-2).ToArgb(),
            "native static gradient renders over the complete window");
    }
    Check(connectionForm is Surface {NeonEdge:true}&&devicePanel is Surface {NeonEdge:true}&&
        controls.OfType<ActionButton>().Single(b=>b.Text=="Σύνδεση") is ActionButton {HomePrimary:true},"home cards and connection action use the neon theme");
    Check(!controls.OfType<ActionButton>().Any(b=>b.Visible&&b.Glyph is (ButtonGlyph.Home or ButtonGlyph.Info)),
        "obsolete home navigation icons are absent");
    Check(controls.OfType<ActionButton>().Single(b=>b.Text=="Αντιγραφή").AccessibleName=="Αντιγραφή του ID μου",
        "copy icon has an accessible name");
    Check(connectionForm.Controls.OfType<Label>().Any(l=>l.Text=="ID υπολογιστή")
        &&connectionForm.Controls.OfType<Label>().Any(l=>l.Text=="Κωδικός πρόσβασης"),
        "input labels stay visible independently of the field content");
    Check(!controls.OfType<Button>().Any(b=>b.Name=="ProfileButton"),"home has no pre-connection quality selector");
    var sessionToolbar=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="SessionToolbar");
    var sessionRoot=(TableLayoutPanel)sessionToolbar.Parent!;
    var settingsButton=controls.OfType<Button>().Single(b=>b.Name=="LiveStreamOptionsButton");
    Check(!controls.Any(c=>c.Name=="SessionUac"),"viewer toolbar has no external RDP launcher");
    Check(Theme.SessionSelectedTop==Color.FromArgb(91,64,151)&&Theme.SessionSelectedBottom==Color.FromArgb(52,37,89)&&Theme.SessionSelectedEdge==Color.FromArgb(185,160,255),
        "connected toolbar selected states use violet instead of orange");
    Check(controls.OfType<Control>().Single(c=>c.Name=="SessionHandle").Cursor==Cursors.SizeAll,
        "collapsed session toolbar handle uses the Windows move cursor");
    Check(!controls.Any(c=>c.Name=="SessionLocalReview"),"remote review is absent from the toolbar");
    var systemButton=controls.OfType<Button>().Single(b=>b.Name=="SessionSystemActions");
    var remoteUpdate=controls.OfType<ActionButton>().Single(b=>b.Name=="RemoteAppUpdate");
    var disconnectButton=controls.OfType<Button>().Single(b=>b.Name=="SessionDisconnect");
    var fullscreenButton=controls.OfType<Button>().Single(b=>b.Name=="SessionFullscreen");
    var toolbarMonitors=controls.OfType<MonitorPicker>().Single(c=>c.Name=="SessionMonitors");
    var sessionPeer=controls.OfType<Label>().Single(label=>label.Name=="SessionPeer");
    var sessionStatus=controls.OfType<Label>().Single(label=>label.Name=="SessionStatus");
    Check(systemButton.Name=="SessionSystemActions"&&systemButton.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Select(i=>i.Text).SequenceEqual(new[]{"Επανεκκίνηση","Τερματισμός"}),"system actions are on the top toolbar");
    Check(sessionToolbar is BufferedLayoutPanel {SessionGlass:true}&&
        remoteUpdate.SessionGlass&&remoteUpdate.SessionBareIcon&&
        sessionToolbar.BackColor==Theme.SessionRail&&((ActionButton)disconnectButton).SessionDanger,
        "session rail and buttons use the restrained charcoal-violet palette");
    Check(sessionToolbar.RowCount==1&&sessionToolbar.GetControlFromPosition(sessionToolbar.ColumnCount-1,0)==disconnectButton&&
        !controls.Any(control=>control.Name=="SessionAppResources"||control.Name=="SessionControlBadge"),
        "session has one compact toolbar row with no resource monitor strip");
    Check(((ActionButton)settingsButton).Glyph==ButtonGlyph.Sliders&&
        ((ActionButton)systemButton).Glyph==ButtonGlyph.PowerMenu&&
        ((ActionButton)disconnectButton).Glyph==ButtonGlyph.Disconnect,
        "compact toolbar uses explicit vector action icons");
    Check(fullscreenButton.AccessibleName=="Πλήρης οθόνη"&&fullscreenButton.TabStop,
        "direct display controls are accessible to the keyboard");
    var settingsPanel=settingsButton.ContextMenuStrip!.Items.OfType<ToolStripControlHost>().Single().Control;
    Check(settingsButton.Name=="LiveStreamOptionsButton"&&settingsPanel.Name=="SessionSettingsPanel"&&
        Children(settingsPanel).OfType<Button>().Count(i=>i.Name.StartsWith("StreamProfile"))==4,
        "one custom panel replaces native stream setting submenus");
    var connect=controls.OfType<Button>().Single(b=>b.Text=="Σύνδεση");
    var exit=controls.OfType<Button>().Single(b=>b.Name=="ExitApplication");
    Check(exit.Visible&&exit.Text=="Έξοδος"&&form.ClientRectangle.Contains(new Rectangle(form.PointToClient(exit.PointToScreen(Point.Empty)),exit.Size)),
        "full exit is clearly available in the home footer");
    var connectionStatus=controls.OfType<Label>().Single(label=>label.Name=="ConnectionStatus");
    var statusStrip=(TableLayoutPanel)connectionStatus.Parent!;
    connectionStatus.Text="Το άλλο PC δεν ολοκλήρωσε τη σύνδεση. Έλεγξε ότι είναι Online.";
    statusStrip.PerformLayout();
    form.PerformLayout();
    Check(statusStrip.Name=="HomeStatus"&&statusStrip.Parent==devicePanel&&
        statusStrip.ClientRectangle.Contains(connectionStatus.Bounds)&&
        statusStrip.Parent!.ClientRectangle.Contains(statusStrip.Bounds),"connection feedback fits inside the local-device card");
    var connectionLoading=controls.OfType<ConnectionLoadingBar>().Single(c=>c.Name=="ConnectingProgress");
    var connectingTitle=controls.OfType<Label>().Single(c=>c.Name=="ConnectingTitle");
    Check(!connectionLoading.Visible&&!connectingTitle.Visible&&connectionStatus.Visible,
        "connection progress is hidden when idle");
    form.SetConnectionProgress(true);
    connectionStatus.Text="Έλεγχος WebRTC P2P…";
    statusStrip.PerformLayout();form.PerformLayout();Application.DoEvents();
    Check(!connectionStatus.Visible&&connectingTitle.Visible&&connectingTitle.Text=="Σύνδεση"&&
        connectionLoading.Visible&&statusStrip.ClientRectangle.Contains(connectionLoading.Bounds)&&
        connectionLoading.Width>100&&connectionLoading.Top-connectingTitle.Bottom>=8&&
        statusStrip.Margin.Bottom>=8,
        "outgoing connection hides technical handshake stages and shows a spaced loading bar");
    form.SetConnectionProgress(false);
    connectionStatus.Text="Το άλλο PC δεν είναι διαθέσιμο.";
    Check(connectionStatus.Visible&&!connectionLoading.Visible&&!connectingTitle.Visible&&
        statusStrip.Margin.Bottom==0&&statusStrip.Padding.Vertical==16,
        "connection errors restore the compact idle layout after hiding the progress indicator");
    Check(connect.Width>150,"full width connect button");
    Check(connect.Top-connectionForm.Controls.OfType<Surface>().Max(c=>c.Bottom)<30,
        "connection action follows the password field closely");
    Check(connect.Height==connect.MinimumSize.Height&&connect.Height==connect.MaximumSize.Height,"fixed connect button height");
    var updateButton=controls.OfType<Button>().Single(b=>b.Name=="HomeUpdateCheck");
    Check(updateButton.Visible&&updateButton.Bottom<=updateButton.Parent!.ClientSize.Height
        &&form.PointToClient(updateButton.PointToScreen(new Point(0,updateButton.Height))).Y<=form.ClientSize.Height,
        "update action fits in the compact home window");
    Check(!controls.Any(c=>c.Name=="HomeWindowsRdp"),"the home footer does not launch a separate desktop");
    var progress=controls.OfType<Label>().Single(l=>l.Name=="UpdateProgress");
    var footer=(TableLayoutPanel)progress.Parent!;
    Check(footer.RowCount==2&&!footer.Controls.OfType<Panel>().Any(),
        "footer has no decorative separator bar above update and exit");
    var content=controls.OfType<TableLayoutPanel>().Single(c=>c.Name=="MainContent");
    Check(content.Parent==footer.Parent&&content.Bottom<=footer.Top,"footer is outside the scrollable home content");

    const string progressText="Λήψη νέας έκδοσης v1.0.60 · 52%";
    updateButton.Enabled=false;
    connectionStatus.Text="Το άλλο PC δεν ολοκλήρωσε τη σύνδεση. Έλεγξε ότι είναι Online και ότι έδωσες το σωστό ID.";
    form.SetUpdateProgress(progressText);
    footer.PerformLayout();
    form.PerformLayout();
    Application.DoEvents();
    var measured=TextRenderer.MeasureText(progressText,progress.Font,Size.Empty,TextFormatFlags.SingleLine);
    var screenBounds=new Rectangle(form.PointToClient(progress.PointToScreen(Point.Empty)),progress.Size);
    Check(updateButton is ActionButton {ShowsUpdateProgress:true,UpdatePercent:52},
        "local updater displays the real download percentage in a progress bar");
    Check(progress.Visible&&progress.Text==progressText&&progress.Width>=measured.Width&&progress.Height>=measured.Height
        &&footer.ClientRectangle.Contains(progress.Bounds)&&form.ClientRectangle.Contains(screenBounds)
        &&content.Bottom<=footer.Top&&updateButton.Text.Contains("Έλεγχος νέων εκδόσεων"),
        "download progress remains fully visible in the compact updater footer");

    bool captureUi=Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1";
    if(captureUi){
        foreach(var input in inputs.Where(b=>!b.ReadOnly))input.Clear();
        inputs.Single(b=>b.ReadOnly).Text="123 456 789";
    }
    if(width==compactWidth){
        var connectionBounds=new Rectangle(content.PointToClient(connectionForm.PointToScreen(Point.Empty)),connectionForm.Size);
        var connectBounds=new Rectangle(content.PointToClient(connect.PointToScreen(Point.Empty)),connect.Size);
        Check(content.ClientRectangle.Contains(connectionBounds)&&connectionBounds.Contains(connectBounds),
            $"compact connection card and button stay visible during an update ({connectionBounds}, {content.ClientRectangle})");
        Check(devicePanel.ClientRectangle.Contains(statusStrip.Bounds)&&statusStrip.ClientRectangle.Contains(connectionStatus.Bounds),
            "connection feedback stays visible while download progress is shown");
        if(captureUi){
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
    Check(!progress.Visible&&updateButton is ActionButton {ShowsUpdateProgress:false},"updater footer releases its progress row after the download");
    if((width==wideWidth||width==compactWidth)&&captureUi){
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
            preview.GetPixel(sourcePoint.X,sourcePoint.Y).B>120,"WinForms preview paints the violet primary action");
        using var buffer=new MemoryStream();
        preview.Save(buffer,ImageFormat.Png);
        string encoded=Convert.ToBase64String(buffer.ToArray());
        for(int i=0;i<encoded.Length;i+=1_000)
            Console.WriteLine((width==wideWidth?"UI_WIDE_PREVIEW_PNG ":"UI_COMPACT_PREVIEW_PNG ")+
                encoded.Substring(i,Math.Min(1_000,encoded.Length-i)));
    }
    if(width==wideWidth||width==compactWidth){
        var homeRoot=content.Parent!;
        homeRoot.Hide();
        sessionRoot.Show();
        sessionPeer.Text="PC 123 456 789";
        sessionStatus.Text="54 FPS · 1920×1080";
        var setMonitors=typeof(RemoteForm).GetMethod("SetMonitors",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        setMonitors.Invoke(form,[new MonitorInfo[]{new(0,1920,1080)}]);
        Check(toolbarMonitors.Controls.OfType<ActionButton>().Count(b=>b.Visible&&b.Text=="1")==1,
            "a single remote monitor has a selected 1 icon");
        setMonitors.Invoke(form,[new MonitorInfo[]{new(0,1920,1080),new(1,2560,1440)}]);
        sessionRoot.PerformLayout();
        sessionToolbar.PerformLayout();
        Application.DoEvents();
        var viewport=sessionRoot.GetControlFromPosition(0,1)!;
        Check(sessionToolbar.Height<=sessionToolbar.LogicalToDeviceUnits(56)&&viewport.Top>=sessionToolbar.Bottom&&
            sessionToolbar.Width<sessionRoot.ClientSize.Width&&
            Math.Abs(sessionToolbar.Left-(sessionRoot.ClientSize.Width-sessionToolbar.Width)/2)<=2&&
            viewport.Height>form.ClientSize.Height*0.85,
            "connected layout gives the remaining space to the viewport at wide and compact widths");
        var details=(TableLayoutPanel)sessionPeer.Parent!;
        var toolbarControls=new Control[]{details,toolbarMonitors,systemButton,remoteUpdate,settingsButton,fullscreenButton,disconnectButton};
        var visibleMonitors=toolbarMonitors.Controls.OfType<ActionButton>().Where(b=>b.Visible).ToArray();
        Check(visibleMonitors.Select(b=>b.Text).SequenceEqual(["1","2"])&&
            visibleMonitors.All(b=>b.TabStop&&b.Glyph==ButtonGlyph.Monitor&&toolbarMonitors.ClientRectangle.Contains(b.Bounds))&&
            visibleMonitors[0].BackColor==Theme.Selected&&visibleMonitors[1].BackColor==Theme.Button&&
            toolbarControls.All(c=>c.Visible&&c.Width>0&&sessionToolbar.ClientRectangle.Contains(c.Bounds))&&
            toolbarControls.Zip(toolbarControls.Skip(1)).All(pair=>pair.First.Right<=pair.Second.Left),
            "peer, status and all toolbar actions fit in a single row even at minimum width");
        Check(new[]{fullscreenButton,settingsButton,systemButton,remoteUpdate}.All(b=>b.Size==fullscreenButton.Size)&&
            disconnectButton.Height==fullscreenButton.Height&&disconnectButton.Width>=fullscreenButton.Width,
            "session actions use consistent icons and a responsive disconnect action");
        Check(!controls.OfType<TableLayoutPanel>().Any(c=>c.Name=="SessionBrand"),
            "session toolbar has no left app mark");
        var toolTips=(ToolTip)typeof(RemoteForm).GetField("monitorTips",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
        Check(remoteUpdate.Glyph==ButtonGlyph.Download&&remoteUpdate.Size==fullscreenButton.Size&&remoteUpdate.TabStop&&
            remoteUpdate.AccessibleName=="Ενημέρωση απομακρυσμένου υπολογιστή"&&
            toolTips.GetToolTip(remoteUpdate)==remoteUpdate.AccessibleName+"\r\n"+remoteUpdate.AccessibleDescription&&
            remoteUpdate.AccessibleDescription?.Contains("FlameDesk")==true,
            "remote updater fits the toolbar and explains its action on hover");
        Check(sessionStatus.Width>=TextRenderer.MeasureText(sessionStatus.Text,sessionStatus.Font,Size.Empty,TextFormatFlags.SingleLine).Width&&
            sessionPeer.Width-sessionPeer.Padding.Left>=TextRenderer.MeasureText(sessionPeer.Text,sessionPeer.Font,Size.Empty,TextFormatFlags.SingleLine).Width,
            "the full peer ID and frame status are readable beside the actions");
        void PreviewRail(string state){
            if(width!=compactWidth||!captureUi)return;
            using var toolbarPreview=new Bitmap(sessionToolbar.Width,sessionToolbar.Height);
            sessionToolbar.DrawToBitmap(toolbarPreview,new Rectangle(Point.Empty,toolbarPreview.Size));
            using var buffer=new MemoryStream();
            toolbarPreview.Save(buffer,ImageFormat.Png);
            string encoded=Convert.ToBase64String(buffer.ToArray());
            for(int i=0;i<encoded.Length;i+=1_000)
                Console.WriteLine("UI_SESSION_"+state+"_PNG "+encoded.Substring(i,Math.Min(1_000,encoded.Length-i)));
        }
        PreviewRail("PREVIEW");
        if(!SystemInformation.HighContrast){
            var rail=(BufferedLayoutPanel)sessionToolbar;
            var sample=new Bitmap(54,4);
            using(var paint=Graphics.FromImage(sample))paint.Clear(Color.SteelBlue);
            rail.SetGlass(sample);
            int CheckGlass(ActionButton action){
                using var tile=new Bitmap(action.Width,action.Height);
                action.DrawToBitmap(tile,action.ClientRectangle);
                var origin=rail.PointToClient(action.PointToScreen(Point.Empty));
                var glass=rail.SessionBackdrop();
                foreach(int x in new[]{0,tile.Width-1})
                    foreach(int y in new[]{0,tile.Height-1})
                        Check((tile.GetPixel(x,y).ToArgb()&0xffffff)==(glass.GetPixel(origin.X+x,origin.Y+y).ToArgb()&0xffffff),
                            $"toolbar corners match glass on {action.Name} at {x},{y}");
                return tile.GetPixel(rail.LogicalToDeviceUnits(5),tile.Height/2).ToArgb();
            }
            bool savedEnabled=remoteUpdate.Enabled;
            remoteUpdate.Enabled=false;remoteUpdate.Enabled=true;
            int restingPixel=CheckGlass(remoteUpdate);
            CheckGlass(visibleMonitors[0]);CheckGlass(visibleMonitors[1]);
            typeof(ActionButton).GetMethod("OnMouseEnter",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(remoteUpdate,[EventArgs.Empty]);
            WaitForHover(remoteUpdate,1);
            Check(CheckGlass(remoteUpdate)!=restingPixel,"toolbar hover highlights the icon");
            PreviewRail("HOVER");
            typeof(ActionButton).GetMethod("OnMouseLeave",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(remoteUpdate,[EventArgs.Empty]);
            WaitForHover(remoteUpdate,0);
            remoteUpdate.SetUpdateGlow(true);
            Check(CheckGlass(remoteUpdate)!=restingPixel,"update glow stays inside rounded corners");
            PreviewRail("GLOW");
            remoteUpdate.SetUpdateGlow(false);
            Check(CheckGlass(remoteUpdate)==restingPixel,"toolbar restores the original glass after hover and glow");
            remoteUpdate.Enabled=savedEnabled;
            rail.ClearGlass();
        }
        if(width==compactWidth){
            toolbarMonitors.SetMonitors(Enumerable.Range(0,16).Select(i=>new MonitorInfo(i,1920,1080)).ToArray(),15);
            sessionToolbar.PerformLayout();
            Check(toolbarMonitors.Controls.OfType<ActionButton>().Any(b=>b.Visible&&b.Text=="16"&&b.BackColor==Theme.Selected)&&
                toolbarMonitors.Controls.OfType<ActionButton>().Any(b=>b.Visible&&b.Name=="MonitorOverflow")&&
                sessionToolbar.ClientRectangle.Contains(disconnectButton.Bounds),
                "overflow keeps the selected monitor and the remaining screen menu reachable");
        }
        if(width==wideWidth){
            // Exercise the default connected window, not just the compact home window.
            form.ClientSize=new Size(1180,760);
            // Resize runs ApplyViewerLayout, which returns this disconnected
            // test form to Home. Explicitly restore the simulated session view
            // after resizing, just as the compact layout checks above do.
            homeRoot.Hide();
            sessionRoot.Show();
            sessionRoot.PerformLayout();sessionToolbar.PerformLayout();Application.DoEvents();
            var expandedNames=new[]{"SessionAudioShortcut"};
            Check(!controls.Any(c=>c.Name is "SessionFocus" or "SessionFilesShortcut" or "SessionDisplayShortcut" or "SessionSasShortcut" or "SessionMinimize" or "SessionRestartShortcut" or "SessionShutdownShortcut"),
                "visual reference does not introduce redundant or unsupported toolbar actions");
            var expanded=expandedNames.Select(name=>controls.OfType<ActionButton>().Single(b=>b.Name==name)).ToArray();
            Check(expanded.All(b=>b.Visible&&b.Width>0&&sessionToolbar.ClientRectangle.Contains(b.Bounds))&&
                systemButton.Visible&&sessionToolbar.ClientRectangle.Contains(systemButton.Bounds)&&
                sessionToolbar.ClientRectangle.Contains(disconnectButton.Bounds),
                $"default connected window exposes the rebuilt toolbar shortcuts without clipping (rail={sessionToolbar.ClientSize}, system={systemButton.Visible}, shortcuts={string.Join(", ",expanded.Select(b=>$"{b.Name}:{b.Visible}:{b.Bounds}"))})");
            Check(disconnectButton.Width>=sessionToolbar.LogicalToDeviceUnits(110)&&
                systemButton.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Select(i=>i.Text)
                    .SequenceEqual(new[]{"Επανεκκίνηση","Τερματισμός"}),
                "wide toolbar keeps one power dropdown and the full disconnect label");
            var laidOut=sessionToolbar.Controls.Cast<Control>().Where(c=>c.Visible&&c.Width>0).OrderBy(c=>c.Left).ToArray();
            Check(laidOut.Zip(laidOut.Skip(1)).All(pair=>pair.First.Right<=pair.Second.Left),
                "expanded toolbar cells never overlap");
            form.ClientSize=new Size(width,homeHeight);
        }
        setMonitors.Invoke(form,[Array.Empty<MonitorInfo>()]);
        sessionRoot.Hide();
        homeRoot.Show();
    }

}
Check(RemoteForm.FullscreenBarOffset(46,0)==-46&&RemoteForm.FullscreenBarOffset(46,1)==0&&
    RemoteForm.FullscreenBarOffset(46,.5)==-23&&RemoteForm.FullscreenBarOffset(46,.1)<-40,
    "fullscreen toolbar uses a smooth eased slide");
 // Exercise the actual toolbar, fullscreen key handler and monitor records over loopback.
using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12)))
using(var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0))
using(var viewer=new Session("fullscreen-shortcut-test",false){Authenticated=true,MultiMonitor=true})
using(var host=new Session("fullscreen-shortcut-test",true)){
    const System.Reflection.BindingFlags ports=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    listener.Start();
    var pending=listener.AcceptTcpClientAsync(timeout.Token);
    using var client=new System.Net.Sockets.TcpClient();
    client.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint,timeout.Token).GetAwaiter().GetResult();
    using var receiver=pending.GetAwaiter().GetResult();
    typeof(Session).GetField("directClient",ports)!.SetValue(viewer,client);
    typeof(Session).GetField("directClient",ports)!.SetValue(host,receiver);
    var key=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    typeof(Session).GetField("sendKey",ports)!.SetValue(viewer,key);
    typeof(Session).GetField("receiveKey",ports)!.SetValue(host,(byte[])key.Clone());
    var returnKey=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    typeof(Session).GetField("sendKey",ports)!.SetValue(host,returnKey);
    typeof(Session).GetField("receiveKey",ports)!.SetValue(viewer,(byte[])returnKey.Clone());
    var formType=typeof(RemoteForm);
    formType.GetField("session",ports)!.SetValue(form,viewer);
    formType.GetField("accepted",ports)!.SetValue(form,true);
    formType.GetMethod("SetMonitors",ports)!.Invoke(form,[new MonitorInfo[]{new(0,1920,1080),new(1,2560,1440),new(2,1920,1200)}]);
    formType.GetMethod("ApplyViewerLayout",ports)!.Invoke(form,null);
    var picker=Children(form).OfType<MonitorPicker>().Single(c=>c.Name=="SessionMonitors");
    var cmd=formType.GetMethod("ProcessCmdKey",ports)!;
    bool Press(Keys keyCode,int flags=0)=>cmd.Invoke(form,[Message.Create(form.Handle,0x100,(nint)keyCode,flags),keyCode]) is true;
    Packet ReadMonitor(){
        var record=DirectLanTransport.ReadRecordAsync(receiver.GetStream(),timeout.Token).GetAwaiter().GetResult();
        return host.Open(record!);
    }
    T Pump<T>(Task<T> task){
        while(!task.IsCompleted){
            timeout.Token.ThrowIfCancellationRequested();
            Application.DoEvents();
            Thread.Sleep(10);
        }
        return task.GetAwaiter().GetResult();
    }
    try{
        var a=picker.Controls.OfType<ActionButton>().Single(b=>b.Text=="1");
        var c=picker.Controls.OfType<ActionButton>().Single(b=>b.Text=="3");
        c.PerformClick();
        Check(ReadMonitor() is {Type:"monitorSelect",Monitor:2,MonitorEpoch:1}&&c.BackColor==Theme.Selected,
            "clicking C jumps past B and highlights C");
        a.PerformClick();
        Check(ReadMonitor() is {Type:"monitorSelect",Monitor:0,MonitorEpoch:2}&&a.BackColor==Theme.Selected,
            "clicking 1 returns directly to the first display");
        Check(Press(Keys.F11)&&form.FormBorderStyle==FormBorderStyle.None,"F11 enters the full-screen viewer");
        var overlay=Children(form).OfType<TableLayoutPanel>().Single(c=>c.Name=="SessionToolbar");
        var fullscreenRoot=Children(form).OfType<TableLayoutPanel>().Single(c=>c.Name=="DesktopSessionView");
        Check(overlay.Parent==form&&fullscreenRoot.RowStyles[0].Height==0,
            "fullscreen toolbar overlays the desktop instead of resizing the video viewport");
        Check(Press(Keys.F10)&&ReadMonitor() is {Type:"monitorSelect",Monitor:1,MonitorEpoch:3},
            "F10 selects the second monitor through the fullscreen viewer");
        Check(Press(Keys.F10,0x40000000)&&Press(Keys.F10)&&ReadMonitor() is {Type:"monitorSelect",Monitor:2,MonitorEpoch:4},
            "holding F10 does not advance again, and the next press selects 3");
        Check(Press(Keys.F10)&&ReadMonitor() is {Type:"monitorSelect",Monitor:0,MonitorEpoch:5},
            "F10 wraps to 1 after the last monitor");
        Check(form.FormBorderStyle==FormBorderStyle.None,"F10 leaves fullscreen active");

        Check(Press(Keys.F11),"leave fullscreen to use the update toolbar");
        Check(overlay.Parent==form&&fullscreenRoot.RowStyles[0].Height==0&&overlay.Visible&&overlay.Width<form.ClientSize.Width,
            "leaving fullscreen keeps the floating island without reserving desktop space");
        CaptureSurface(overlay,"session-toolbar");
        var updateButton=Children(form).OfType<Button>().Single(b=>b.Name=="RemoteAppUpdate");
        formType.GetMethod("UpdateButtons",ports)!.Invoke(form,null);
        Check(!updateButton.Enabled,"older peers cannot receive update requests");
        var slot=new LatestDesktopFrame();
        formType.GetField("latestDesktop",ports)!.SetValue(form,slot);
        viewer.PeerKey="test-pinned-key";
        viewer.RemoteUpdates=viewer.DesktopStatus=true;
        formType.GetMethod("UpdateButtons",ports)!.Invoke(form,null);
        var waitSurface=Children(form).OfType<DesktopWaitView>().Single();
        var present=formType.GetMethod("PresentLatestDesktop",ports)!;
        slot.SetDesktop(new DesktopControlState(1,false,DesktopPauseReason.Locked));
        present.Invoke(form,null);
        Check(waitSurface.Visible&&waitSurface.State==DesktopWaitState.Locked&&!updateButton.Enabled,
            "a viewer joining an already locked host stays connected with protected actions disabled");
        slot.SetDesktop(new DesktopControlState(1,false,DesktopPauseReason.SystemPrompt));
        present.Invoke(form,null);
        Check(waitSurface.Visible&&waitSurface.State==DesktopWaitState.Restoring&&!updateButton.Enabled,
            "a pause hint change refreshes the view and leaves actions disabled");
        slot.SetDesktop(new DesktopControlState(2,true));
        present.Invoke(form,null);
        Check(waitSurface.Visible&&waitSurface.State==DesktopWaitState.Restoring&&!updateButton.Enabled,
            "unlock waits for a new frame before allowing remote actions");
        slot.Publish(new Bitmap(16,16),42,5);
        present.Invoke(form,null);
        Check(!waitSurface.Visible&&updateButton.Enabled&&ReferenceEquals(formType.GetField("session",ports)!.GetValue(form),viewer),
            "first fresh frame resumes the same viewer without reconnecting or opening another client");
        var originalInputImage=screenImageForReset();
        Bitmap? screenImageForReset()=>((ViewerBox)formType.GetField("screen",ports)!.GetValue(form)!).Image as Bitmap;
        var resetting=(Task)formType.GetMethod("RecoverViewerInputAsync",ports)!.Invoke(form,null)!;
        while(!resetting.IsCompleted){timeout.Token.ThrowIfCancellationRequested();Application.DoEvents();Thread.Sleep(5);}
        resetting.GetAwaiter().GetResult();
        Packet resetRequest;
        do{resetRequest=ReadMonitor();}while(resetRequest.Type=="release");
        Check(resetRequest is {Type:"monitorSelect",Monitor:0,MonitorEpoch:6,RestoreFocus:true}&&originalInputImage!=null&&
            ReferenceEquals(originalInputImage,screenImageForReset()),"input recovery keeps the last image on the same display");
        slot.Publish(new Bitmap(16,16),43,5);
        present.Invoke(form,null);
        Check(ReferenceEquals(screenImageForReset(),originalInputImage),"input recovery ignores late frames from the old monitor epoch");
        slot.Publish(new Bitmap(16,16),44,6);
        present.Invoke(form,null);
        Check(!ReferenceEquals(screenImageForReset(),originalInputImage)&&ReferenceEquals(formType.GetField("session",ports)!.GetValue(form),viewer),
            "input recovery receives a fresh image in the same session");
        var updateAction=(ActionButton)updateButton;
        var refreshAction=formType.GetMethod("RefreshRemoteUpdateButton",ports)!;
        viewer.HostVersion=Version.Parse(Updater.Current.ToString(3));
        refreshAction.Invoke(form,null);
        Check(!updateAction.UpdateGlow,"matching three-part host and assembly versions do not glow");
        viewer.HostVersion=new Version(Updater.Current.Major,Updater.Current.Minor,Updater.Current.Build+1);
        refreshAction.Invoke(form,null);
        Check(updateAction.UpdateGlow&&updateAction.Enabled&&updateAction.AccessibleName=="Ενημέρωση αυτού του PC"&&
            updateAction.AccessibleDescription!.Contains(viewer.HostVersion.ToString()),"newer host highlights the local update action");
        // Keep this synthetic peer away from the real release endpoint and installer.
        var cancelField=formType.GetField("updateCancel",ports)!;
        using var reservedUpdate=new CancellationTokenSource();
        cancelField.SetValue(form,reservedUpdate);
        updateAction.PerformClick();
        cancelField.SetValue(form,null);
        var queuedField=formType.GetField("updateQueued",ports)!;
        Check(queuedField.GetValue(form) is true&&!updateAction.Enabled&&updateAction.UpdateGlow&&
            formType.GetField("remoteUpdatePending",ports)!.GetValue(form) is 0,
            "version mismatch queues only the viewer update without starting a remote install");
        queuedField.SetValue(form,false);
        viewer.HostVersion=null;
        refreshAction.Invoke(form,null);
        Check(!updateAction.UpdateGlow,"unknown host version clears a previous mismatch");
        viewer.HostVersion=new Version(0,0,0);
        refreshAction.Invoke(form,null);
        Check(updateAction.UpdateGlow&&updateAction.Enabled&&updateAction.AccessibleName=="Ενημέρωση απομακρυσμένου υπολογιστή",
            "older host highlights the remote update action");
        // Verify actual viewer events and encrypted transport after unlock and
        // repeated monitor switching. Use the center of the presented frame.
        var viewBox=(ViewerBox)formType.GetField("screen",ports)!.GetValue(form)!;
        // The simulated connection bypasses the real Show step. Give the
        // hidden viewer a viewport without generating incidental OS mouse events.
        viewBox.ClientSize=new Size(640,360);
        var imageBounds=ViewerBox.ImageBounds(viewBox.ClientSize,viewBox.Image!.Size,viewBox.ViewMode);
        Check(imageBounds.Width>0&&imageBounds.Height>0,"restored viewer has a nonempty mouse target");
        foreach(var (eventName,expectedType,mouseButton) in new[]{
            ("OnMouseMove","move",MouseButtons.None),("OnMouseDown","down",MouseButtons.Left),("OnMouseUp","up",MouseButtons.Left)}){
            var argsMouse=new MouseEventArgs(mouseButton,1,imageBounds.Left+imageBounds.Width/2,imageBounds.Top+imageBounds.Height/2,0);
            typeof(Control).GetMethod(eventName,ports)!.Invoke(viewBox,[argsMouse]);
            Packet pointerPacket;
            do{
                var messageIn=Pump(host.ReceiveAsync(timeout.Token));
                pointerPacket=host.Open(messageIn!.Value.Data);
            }while(pointerPacket.Type=="release");
            Check(pointerPacket.Type==expectedType&&pointerPacket.DesktopEpoch==2&&pointerPacket.MonitorEpoch==6&&
                pointerPacket.X==5000&&pointerPacket.Y==5000&&pointerPacket.Button==(mouseButton==MouseButtons.Left?1:0),
                "restored viewer sends ordered "+expectedType+" on the active monitor and desktop");
        }
        var updateCard=Children(form).OfType<RemoteUpdatePanel>().Single();
        var collapse=Children(updateCard).OfType<Button>().Single(b=>b.Name=="RemoteUpdateFold");
        Children(form).Single(c=>c.Name=="SessionPeer").Text="PC 123 456 789";
        updateButton.PerformClick();
        Check(!updateCard.Visible&&!updateCard.IsOpen&&!updateButton.Enabled,
            "checking a remote release uses the toolbar without flashing a card");
        Packet request;
        do{request=ReadMonitor();}while(request.Type=="release");
        Check(request is {Type:"appUpdateRequest",DesktopEpoch:2,UpdateRequestId:>0}&&!updateButton.Enabled,
            "toolbar sends one authenticated update request against the current desktop");
        var receiveProgress=formType.GetMethod("ReceiveRemoteUpdateAsync",ports)!;
        var unrelated=new RemoteUpdateProgress(request.UpdateRequestId+1,RemoteUpdateStage.Restarting,"1.0.125");
        Check(!Pump((Task<bool>)receiveProgress.Invoke(form,[viewer,unrelated])!),"unrelated restart notice cannot trigger reconnection");
        var pump=Task.Run(()=>DesktopViewerStream.RunAsync(viewer,slot,_=>Task.CompletedTask,(_,_)=>Task.FromResult(false),
            _=>Task.CompletedTask,null,progress=>(Task<bool>)receiveProgress.Invoke(form,[viewer,progress])!));
        host.SendAsync(new Packet("appUpdateProgress",UpdateProgress:new RemoteUpdateProgress(
            request.UpdateRequestId,RemoteUpdateStage.Downloading,"1.0.125",42))).GetAwaiter().GetResult();
        long deadline=Environment.TickCount64+2000;
        while(updateButton.Text!="42%"&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(5);}
        var updateStatus=Children(form).OfType<Label>().Single(l=>l.Name=="SessionStatus");
        Check(updateButton.Text=="42%"&&!updateButton.Enabled&&updateStatus.Text.Contains("42%")&&
            updateButton is ActionButton {ShowsUpdateProgress:true,UpdatePercent:42},
            "authenticated download progress appears in the toolbar without enabling another request");
        Check(updateCard.Visible&&form.ClientRectangle.Contains(updateCard.Bounds)&&updateCard.Top>overlay.Bottom&&
            updateCard.Stage==UpdatePanelStage.Downloading&&updateCard.Percent==42&&
            updateCard.AccessibleDescription!.Contains("v1.0.125")&&updateCard.AccessibleDescription.Contains("42%"),
            "remote card shows authenticated download version and percentage");
        if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1"){
            long settleUntil=Environment.TickCount64+250;
            while(Environment.TickCount64<settleUntil){Application.DoEvents();Thread.Sleep(10);}
            using var cardImage=new Bitmap(updateCard.Width,updateCard.Height);
            updateCard.DrawToBitmap(cardImage,new Rectangle(Point.Empty,cardImage.Size));
            using var data=new MemoryStream();
            cardImage.Save(data,ImageFormat.Png);
            Directory.CreateDirectory("ui-previews");
            File.WriteAllBytes("ui-previews/remote-update.png",data.ToArray());
            string imageText=Convert.ToBase64String(data.ToArray());
            for(int i=0;i<imageText.Length;i+=1000)
                Console.WriteLine("UI_REMOTE_PROGRESS_PNG "+imageText.Substring(i,Math.Min(1000,imageText.Length-i)));
        }
        int fullCardHeight=updateCard.Height;
        collapse.PerformClick();
        CaptureSurface(updateCard,"session-progress-compact");
        Check(updateCard.Compact&&updateCard.Height<fullCardHeight/2&&updateCard.Percent==42&&!updateButton.Enabled,
            "collapsing the remote update keeps the existing operation and percentage");
        collapse.PerformClick();
        Check(!updateCard.Compact&&updateCard.Height==fullCardHeight,"remote update expands without another request");
        var delayedProgress=new RemoteUpdateProgress(request.UpdateRequestId,RemoteUpdateStage.Downloading,"1.0.125",21);
        Check(!Pump((Task<bool>)receiveProgress.Invoke(form,[viewer,delayedProgress])!)&&updateButton.Text=="42%",
            "out-of-order updates cannot move the percentage backwards");
        var completedDownload=new RemoteUpdateProgress(request.UpdateRequestId,RemoteUpdateStage.Downloading,"1.0.125",100);
        Check(!Pump((Task<bool>)receiveProgress.Invoke(form,[viewer,completedDownload])!)&&updateButton.Text=="100%"&&
            TextRenderer.MeasureText(updateButton.Text,updateButton.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix)
                .Width<=updateButton.ClientSize.Width,"the full 100 percent fits on the update icon");
        var installing=new RemoteUpdateProgress(request.UpdateRequestId,RemoteUpdateStage.Installing,"1.0.125",35);
        Check(!Pump((Task<bool>)receiveProgress.Invoke(form,[viewer,installing])!)&&updateButton.Text=="Εγκατάσταση 35%"&&
            updateStatus.Text.Contains("Εγκατάσταση")&&updateButton is ActionButton {ShowsUpdateProgress:true,UpdatePercent:35},
            "installation starts a separate determinate bar after download");
        Check(!Pump((Task<bool>)receiveProgress.Invoke(form,[viewer,completedDownload])!)&&updateButton.Text=="Εγκατάσταση 35%",
            "late download progress does not overwrite installation");
        Check(updateCard.Stage==UpdatePanelStage.Installing&&updateCard.Percent==35,
            "remote card follows installation rather than the previous download");
        collapse.PerformClick();
        var prepared=new RemoteUpdateProgress(request.UpdateRequestId,RemoteUpdateStage.Installing,"1.0.125",90);
        Check(!Pump((Task<bool>)receiveProgress.Invoke(form,[viewer,prepared])!)&&updateButton.Text=="Εγκατάσταση 90%",
            "verified preparation waits for restart rather than claiming completion");
        host.SendAsync(new Packet("appUpdateProgress",UpdateProgress:new RemoteUpdateProgress(
            request.UpdateRequestId,RemoteUpdateStage.Restarting,"1.0.125"))).GetAwaiter().GetResult();
        Packet? ready;
        do {
            var reply=Pump(host.ReceiveAsync(timeout.Token));
            ready=reply.HasValue?host.Open(reply.Value.Data):null;
        }while(ready?.Type=="release");
        Check(ready is {Type:"appUpdateReady"}&&ready.UpdateRequestId==request.UpdateRequestId,
            "viewer acknowledges restart only after recording the pending reconnect");
        Check(updateButton is ActionButton {ShowsUpdateProgress:true,UpdatePercent:90}&&
            updateStatus.Text.Contains("Επανεκκίνηση"),
            "restart preserves installation progress until the new version is confirmed");
        Check(Press(Keys.F11)&&form.FormBorderStyle==FormBorderStyle.None,"enter fullscreen before the planned interruption");
        var oldBounds=form.Bounds;
        formType.GetMethod("End",ports)!.Invoke(form,["Offline",true]);
        Check(form.Bounds==oldBounds&&form.FormBorderStyle==FormBorderStyle.None&&
            formType.GetProperty("IsReconnectingAfterUpdate",ports)!.GetValue(form) is true,
            "a planned interruption keeps the same viewer and fullscreen bounds");
        Check(updateCard.Visible&&!updateCard.Compact&&updateCard.Stage==UpdatePanelStage.Reconnecting&&
            !updateCard.Percent.HasValue&&Math.Abs(updateCard.Left*2+updateCard.Width-form.ClientSize.Width)<=1&&
            Math.Abs(updateCard.Top*2+updateCard.Height-form.ClientSize.Height)<=1,
            "automatic reconnect restores and centers the update card without reporting premature completion");
        CaptureSurface(updateCard,"session-reconnect");
        if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1"){
            using var palette=new Panel{Size=new Size(13*56,3*44),BackColor=Theme.Night};
            int symbolSlot=0;
            foreach(var glyph in Enum.GetValues<ButtonGlyph>().Where(value=>value!=ButtonGlyph.None)){
                palette.Controls.Add(new ActionButton{Glyph=glyph,Text=glyph==ButtonGlyph.Monitor?"2":"",
                    Bounds=new Rectangle(symbolSlot%13*56,symbolSlot/13*44,54,42)});
                symbolSlot++;
            }
            symbolSlot=0;
            foreach(var symbol in Enum.GetValues<MenuSymbol>().Where(value=>value!=MenuSymbol.None)){
                palette.Controls.Add(new ActionButton{LeadingSymbol=symbol,Bounds=new Rectangle(symbolSlot++*56,88,54,42)});
            }
            CaptureSurface(palette,"session-icons");
            using var sample=new RemoteUpdatePanel();
            sample.Present(UpdatePanelStage.Reconnecting,"ANDREAS");
            foreach(int zoom in new[]{125,150,200}){
                sample.Size=new Size(472*zoom/100,206*zoom/100);
                CaptureSurface(sample,"session-reconnect-"+zoom);
            }
        }
        updateCard.Present(UpdatePanelStage.Installed,"PC",new Version(1,1,12));
        Check(!updateCard.Visible&&!updateCard.IsOpen&&updateCard.Percent==null,
            "confirmed installation immediately removes the reconnect card without a timer or click");
        updateCard.Present(UpdatePanelStage.Reconnecting,"PC");
        Check(Press(Keys.Escape)&&formType.GetProperty("IsReconnectingAfterUpdate",ports)!.GetValue(form) is false,
            "Escape cancels an automatic reconnect without forwarding input to the host");
        Check(!updateCard.Visible&&!updateCard.IsOpen,"returning home removes the remote progress panel");
        try{pump.WaitAsync(timeout.Token).GetAwaiter().GetResult();}
        catch(OperationCanceledException)when(viewer.Token.IsCancellationRequested){}
    }finally{
        formType.GetMethod("End",ports)!.Invoke(form,["Offline",false]);
    }
}
using(var noticeOwner=new RemoteForm(startServices:false))
using(var incoming=new Session("notice-test",true){Authenticated=true,PeerId="123456789",ClipboardFileOptIn=true}){
    const System.Reflection.BindingFlags ports=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    noticeOwner.Show();
    Application.DoEvents();
    var formType=typeof(RemoteForm);
    formType.GetField("session",ports)!.SetValue(noticeOwner,incoming);
    formType.GetField("accepted",ports)!.SetValue(noticeOwner,true);
    formType.GetMethod("UpdateButtons",ports)!.Invoke(noticeOwner,null);
    var incomingSettings=Children(noticeOwner).OfType<ActionButton>().Single(b=>b.Name=="HomeSettings");
    var incomingStatus=Children(noticeOwner).OfType<Label>().Single(b=>b.Name=="ConnectionStatus");
    incomingStatus.Text="Ενεργή πρόσβαση από 123 456 789";
    Check(incomingSettings.Enabled,"general settings stay enabled during an authenticated incoming session");
    bool dialogOpened=false;
    using(var closeSettings=new System.Windows.Forms.Timer{Interval=100}){
        closeSettings.Tick+=(_,_)=>{
            var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Controls.OfType<SettingsWorkspace>().Any());
            if(dialog==null)return;
            closeSettings.Stop();
            dialogOpened=true;
            WpfUiChecks.PreviewApplicationSettings(dialog);
            dialog.Close();
        };
        closeSettings.Start();
        incomingSettings.PerformClick();
        closeSettings.Stop();
    }
    Check(dialogOpened&&ReferenceEquals(formType.GetField("session",ports)!.GetValue(noticeOwner),incoming)&&
        !incoming.Token.IsCancellationRequested&&incomingSettings.Enabled&&incomingStatus.Text=="Ενεργή πρόσβαση από 123 456 789",
        "opening and closing general settings preserves the incoming session and its status");
    if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"&&DesktopAvailabilityCheck.ProbeRaw()==DesktopAvailability.Interactive){
        // Exercise an actual Windows caption, including the native modal track loop.
        var inputOwner=formType.GetField("inputSession",ports)!;
        inputOwner.SetValue(noticeOwner,incoming);
        var dispatchCaption=formType.GetMethod("DispatchDesktopInputAsync",ports)!;
        Point oldCursor=Cursor.Position;
        try{
            using var closeCaption=new System.Windows.Forms.Timer{Interval=220};
            Task<bool>? delivered=null;
            long deadlineAt=Environment.TickCount64+4500;
            bool fallback=false;
            closeCaption.Tick+=(_,_)=>{
                var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Controls.OfType<SettingsWorkspace>().Any());
                if(dialog==null)return;
                if(Environment.TickCount64>deadlineAt){fallback=true;dialog.Close();return;}
                if(delivered!=null)return;
                var point=new Point(dialog.Right-dialog.LogicalToDeviceUnits(30),dialog.Top+dialog.LogicalToDeviceUnits(18));
                var packed=(nint)((point.Y<<16)|(point.X&0xffff));
                if(SendMessageW(dialog.Handle,0x84,0,packed)!=20)return; // HTCLOSE
                var area=new Rectangle(point.X-80,point.Y-45,161,91);
                var desktop=SystemInformation.VirtualScreen;
                delivered=Task.Run(async ()=>{
                    Task<bool> Send(string type)=>(Task<bool>)dispatchCaption.Invoke(noticeOwner,[incoming,
                        new Packet(type,X:5000,Y:5000,Button:1),area,(Func<bool>)(()=>true)])!;
                    if(!await Send("down"))return false;
                    await Task.Delay(130);
                    try{return await Send("up").WaitAsync(TimeSpan.FromSeconds(1));}
                    catch(TimeoutException){RemotePointer.Send(point,desktop,4);return false;}
                });
            };
            closeCaption.Start();incomingSettings.PerformClick();closeCaption.Stop();
            Check(!fallback&&delivered!=null&&delivered.Wait(1500)&&delivered.Result&&noticeOwner.Enabled&&
                incomingSettings.Enabled&&!incoming.Token.IsCancellationRequested&&inputOwner.GetValue(noticeOwner)==incoming,
                "remote caption X closes real Settings and leaves the incoming session interactive");
        }finally{
            inputOwner.SetValue(noticeOwner,null);
            RemotePointer.Send(oldCursor,SystemInformation.VirtualScreen);
        }
    }
    using(var minimizeSettings=new System.Windows.Forms.Timer{Interval=100}){
        minimizeSettings.Tick+=(_,_)=>{
            var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Controls.OfType<SettingsWorkspace>().Any());
            if(dialog==null)return;
            if(dialog.WindowState==FormWindowState.Minimized){dialog.Close();return;}
            dialog.WindowState=FormWindowState.Minimized;
        };
        minimizeSettings.Start();
        incomingSettings.PerformClick();
        minimizeSettings.Stop();
        Check(noticeOwner.WindowState==FormWindowState.Minimized&&noticeOwner.Enabled&&!incoming.Token.IsCancellationRequested,
            "minimizing settings releases the owner without dropping the host");
        noticeOwner.RestoreFromTray();Application.DoEvents();
        Check(incomingSettings.Enabled&&noticeOwner.Visible&&noticeOwner.WindowState==FormWindowState.Normal,
            "restoring from tray leaves no orphaned modal settings");
    }
    formType.GetMethod("ShowAccessNotice",ports)!.Invoke(noticeOwner,null);
    var notice=(Form)formType.GetField("accessNotice",ports)!.GetValue(noticeOwner)!;
    Application.DoEvents();
    var noticeHandle=notice.Handle;
    Form[] Arrivals()=>Application.OpenForms.Cast<Form>().Where(f=>f.Name=="IncomingArrival").ToArray();
    var firstTip=Arrivals().Single();
    CaptureSurface(firstTip,"session-arrival");
    formType.GetMethod("ShowAccessNotice",ports)!.Invoke(noticeOwner,null);
    Application.DoEvents();
    Check(Arrivals().Single()==firstTip&&!firstTip.ShowInTaskbar&&notice.Handle==noticeHandle,
        "duplicate arrival does not stack hints or recreate the taskbar entry");
    long tipDeadline=Environment.TickCount64+5500;
    while(!firstTip.IsDisposed&&Environment.TickCount64<tipDeadline){Application.DoEvents();Thread.Sleep(10);}
    Check(firstTip.IsDisposed&&Arrivals().Length==0&&!incoming.Token.IsCancellationRequested,
        "arrival hint expires automatically without ending the connection");
    var stopAccess=Children(notice).OfType<Button>().Single(b=>b.Name=="IncomingStop");
    bool NoticeConnected()=>!incoming.Token.IsCancellationRequested&&
        ReferenceEquals(formType.GetField("session",ports)!.GetValue(noticeOwner),incoming)&&
        !notice.IsDisposed&&notice.Visible&&notice.ShowInTaskbar&&!notice.TopMost&&notice.Handle==noticeHandle;
    bool FlashRequested()=>notice.GetType().GetProperty("AttentionRequested",ports)!.GetValue(notice) is true;
    Check(NoticeConnected()&&notice.Text.StartsWith("FlameDesk • Ενεργή σύνδεση")&&
        notice.MinimizeBox&&notice.WindowState==FormWindowState.Minimized&&notice.Owner==null&&
        !Children(notice).Any(c=>c.Name=="IncomingCompact")&&FlashRequested()&&
        notice.GetType().GetField("separateIdentity",ports)!.GetValue(notice) is true,
        "incoming session starts minimized with a distinct flashing taskbar entry and no overlay");
    var audio=(Task)formType.GetMethod("SetAudioNoticeAsync",ports)!.Invoke(noticeOwner,[incoming,true])!;
    long deadline=Environment.TickCount64+2500;
    while(!audio.IsCompleted&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(10);}
    Check(audio.IsCompletedSuccessfully&&NoticeConnected()&&notice.Text.Contains("Ήχος")&&
        notice.WindowState==FormWindowState.Minimized,"audio notifications leave the taskbar window minimized");
    void RestoreNotice(){
        formType.GetMethod("RestoreAccessNotice",ports)!.Invoke(noticeOwner,null);
        Application.DoEvents();
    }
    RestoreNotice();
    Check(NoticeConnected()&&notice.WindowState==FormWindowState.Normal&&!FlashRequested(),
        "opening the taskbar window stops flashing without reconnecting");
    CaptureSurface(notice,"session-access");
    if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1"){
        incoming.Conversation=true;
        formType.GetMethod("OpenConversation",ports)!.Invoke(noticeOwner,null);
        Application.DoEvents();
        var chatSample=(Form)formType.GetField("conversation",ports)!.GetValue(noticeOwner)!;
        CaptureSurface(chatSample,"session-chat");
        chatSample.Close();
        incoming.Conversation=false;
    }
    var noticeSize=notice.ClientSize;
    bool stableNotice=true;
    for(int cycle=0;cycle<20;cycle++){
        // The real caption/taskbar action enters WM_SYSCOMMAND, unlike a
        // direct WindowState assignment. Exercise that path repeatedly.
        SendMessageW(notice.Handle,0x0112,0xf020,0);
        Application.DoEvents();
        stableNotice&=NoticeConnected()&&notice.WindowState==FormWindowState.Minimized;
        if(cycle%2==0){
            SendMessageW(notice.Handle,0x0112,0xf120,0); // SC_RESTORE
            Application.DoEvents();
        }else RestoreNotice();
        stableNotice&=NoticeConnected()&&notice.WindowState==FormWindowState.Normal&&notice.ClientSize==noticeSize
            &&stopAccess.Visible&&stopAccess.Enabled&&notice.ClientRectangle.Contains(stopAccess.Bounds);
    }
    Check(stableNotice,"20 native caption/taskbar minimize and restore cycles preserve the window, session and stop button");
    var filePermission=Children(notice).OfType<Button>().Single(b=>b.Name=="IncomingClipboardFiles");
    Check(filePermission.Enabled&&filePermission.Visible&&notice.ClientRectangle.Contains(filePermission.Bounds),
        "the restored incoming window exposes local file permission");
    Check(Children(notice).OfType<Button>().Any(b=>b.Name=="IncomingStop"&&b.Visible&&b.Enabled&&notice.ClientRectangle.Contains(b.Bounds)),"active session stop is visible");
    var hint=Children(notice).OfType<Label>().Single(b=>b.Name=="IncomingDisconnectHint");
    Check(hint.Visible&&hint.Text.Contains("αποσύνδεση")&&!hint.Text.Contains("UAC")&&NoticeConnected(),
        "the incoming notice offers disconnect without a diagnostics prompt");
    stopAccess.PerformClick();
    Check(notice.IsDisposed&&formType.GetField("session",ports)!.GetValue(noticeOwner)==null&&
        formType.GetField("accepted",ports)!.GetValue(noticeOwner) is false&&incoming.Token.IsCancellationRequested,
        "the taskbar window stop button disconnects and removes the notice");

    using var next=new Session("next-notice-test",true){Authenticated=true,PeerId="987654321"};
    formType.GetField("session",ports)!.SetValue(noticeOwner,next);
    formType.GetField("accepted",ports)!.SetValue(noticeOwner,true);
    formType.GetMethod("ShowAccessNotice",ports)!.Invoke(noticeOwner,null);
    var nextNotice=(Form)formType.GetField("accessNotice",ports)!.GetValue(noticeOwner)!;
    Application.DoEvents();
    Check(Arrivals().Length==1&&nextNotice.WindowState==FormWindowState.Minimized,"another PC gets a fresh arrival hint and taskbar entry");
    var liveTip=Arrivals().Single();
    RestoreNotice();
    Check(liveTip.IsDisposed&&nextNotice.WindowState==FormWindowState.Normal,"restoring while the arrival tip is live dismisses it once");
    SendMessageW(nextNotice.Handle,0x0112,0xf020,0);
    Application.DoEvents();
    Check(nextNotice.WindowState==FormWindowState.Minimized&&!nextNotice.IsDisposed&&!next.Token.IsCancellationRequested,
        "minimizing after a live arrival tip preserves the session");
    formType.GetMethod("End",ports)!.Invoke(noticeOwner,["Offline",false]);
    var retryTimer=(System.Windows.Forms.Timer)formType.GetField("listenerRetry",ports)!.GetValue(noticeOwner)!;
    Check(!retryTimer.Enabled,"preview host teardown does not schedule a listener after UI shutdown");
    Check(Arrivals().Length==0&&nextNotice.IsDisposed&&formType.GetField("accessNotice",ports)!.GetValue(noticeOwner)==null&&
        next.Token.IsCancellationRequested,"an external disconnect removes the taskbar entry");
    using var lastSession=new Session("close-notice-test",true){Authenticated=true,PeerId="987654321"};
    formType.GetField("session",ports)!.SetValue(noticeOwner,lastSession);
    formType.GetField("accepted",ports)!.SetValue(noticeOwner,true);
    formType.GetMethod("ShowAccessNotice",ports)!.Invoke(noticeOwner,null);
    var closeNotice=(Form)formType.GetField("accessNotice",ports)!.GetValue(noticeOwner)!;
    Check(Arrivals().Length==0,"rapid reconnect from the same PC does not repeat the arrival hint");
    closeNotice.Close();
    Check(closeNotice.IsDisposed&&lastSession.Token.IsCancellationRequested&&
        formType.GetField("session",ports)!.GetValue(noticeOwner)==null,
        "closing the notice still ends the incoming session");
}
{
    const System.Reflection.BindingFlags ports=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var message=Children(form).OfType<Label>().Single(l=>l.Name=="UpdateProgress");
    var feedback=(System.Windows.Forms.Timer)typeof(RemoteForm).GetField("updateResultTimer",ports)!.GetValue(form)!;
    string upToDate=$"Έχεις την τελευταία έκδοση (v{Updater.Current.ToString(3)}).";
    form.SetUpdateResult(upToDate);
    Check(message.Visible&&message.Text==upToDate&&message.ForeColor==Theme.Ready&&feedback.Enabled&&feedback.Interval==15000,
        "updater briefly shows the latest-version result");
    feedback.Interval=40;
    long deadline=Environment.TickCount64+2500;
    while(feedback.Enabled&&Environment.TickCount64<deadline){Application.DoEvents();Thread.Sleep(10);}
    Check(!feedback.Enabled&&!message.Visible&&message.Text.Length==0,"updater removes its temporary result");
    form.SetUpdateResult(upToDate);
    form.SetUpdateProgress("Λήψη νέας έκδοσης…");
    Check(!feedback.Enabled&&message.Visible&&message.Text=="Λήψη νέας έκδοσης…",
        "a new download cancels the old result timer");
    form.SetUpdateProgress(null);
}
TaskbarHoverChecks.Verify();
// Close through the new explicit Exit action rather than hiding to the tray.
using(var exitForm=new RemoteForm(startServices:false)){
    exitForm.Show();Application.DoEvents();
    for(int cycle=0;cycle<4;cycle++){
        SendMessageW(exitForm.Handle,0x0112,0xf020,0);Application.DoEvents();
        exitForm.RestoreFromTray();Application.DoEvents();
        Check(exitForm.Visible&&exitForm.Enabled&&exitForm.WindowState!=FormWindowState.Minimized,"main window restores after taskbar minimize");
        exitForm.Close();Application.DoEvents();
        exitForm.RestoreFromTray();Application.DoEvents();
        Check(exitForm.Visible&&exitForm.Enabled&&!exitForm.IsDisposed,"X and restore keep the workspace responsive");
    }
    exitForm.Close();Application.DoEvents();
    Check(!exitForm.IsDisposed&&!exitForm.Visible,"ordinary window close still hides to tray");
    exitForm.Show();Application.DoEvents();
    Children(exitForm).OfType<Button>().Single(b=>b.Name=="ExitApplication").PerformClick();
    Application.DoEvents();
    Check(exitForm.IsDisposed,"explicit exit closes and disposes the interactive form");
}
}
[System.Runtime.InteropServices.DllImport("user32.dll",ExactSpelling=true)]
static extern nint SendMessageW(nint window,uint message,nint wParam,nint lParam);
}
