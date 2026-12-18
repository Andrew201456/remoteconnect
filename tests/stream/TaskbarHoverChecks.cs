using System.Runtime.InteropServices;

// Interactive Windows runner only. Use our own uniquely colored icon and client
// area to identify a real Explorer thumbnail without relying on shell class names,
// UI language or a fixed button position. No clicks or saved screenshots.
internal static class TaskbarHoverChecks
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);

    internal static void Verify()
    {
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true")return;
        if(Screen.PrimaryScreen is not { } screen||DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive||
            screen.WorkingArea.Bottom>=screen.Bounds.Bottom-8){
            Console.WriteLine("SKIP Explorer hover: no visible bottom taskbar");
            return;
        }

        var desktop=screen.Bounds;
        var canvas=VirtualDesktop.Size;
        var content=VirtualDesktop.Content(desktop.Size,canvas);
        var image=new Rectangle(Point.Empty,canvas);
        int barTop=content.Top+(screen.WorkingArea.Bottom-desktop.Top)*content.Height/desktop.Height;
        using var buffer=new NativeDesktopBuffer(canvas.Width,canvas.Height);
        // Only look for the test window's green pixels above the bar, far
        // below the original window. The magenta icon is inside the bar.
        (Point? icon,int greens) Sample(){
            if(DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive)
                throw new InvalidOperationException("Interactive desktop lost during taskbar test");
            buffer.CopyDesktop(desktop,content,true);
            var pixels=buffer.Pixels;
            int hits=0,xSum=0,ySum=0,greens=0;
            for(int y=content.Top+content.Height/2;y<content.Bottom;y++)
            for(int x=content.Left;x<content.Right;x++){
                int i=(y*canvas.Width+x)*4;
                if(y>=barTop&&pixels[i]>225&&pixels[i+1]<30&&pixels[i+2]>225){
                    hits++;xSum+=x;ySum+=y;
                }
                if(y<barTop&&pixels[i]<30&&pixels[i+1]>225&&pixels[i+2]<30)greens++;
            }
            return (hits>=12?new Point(xSum/hits,ySum/hits):null,greens);
        }
        static bool Wait(Func<bool> ready,int ms){
            long until=Environment.TickCount64+ms;
            do{
                Application.DoEvents();
                if(ready())return true;
                Thread.Sleep(35);
            }while(Environment.TickCount64<until);
            return false;
        }
        if(Sample().icon!=null){
            Console.WriteLine("SKIP Explorer hover: ambiguous test icon");
            return;
        }
        using var bitmap=new Bitmap(32,32);
        using(var g=Graphics.FromImage(bitmap))g.Clear(Color.Magenta);
        nint icon=bitmap.GetHicon();
        var saved=Cursor.Position;
        var bounds=SystemInformation.VirtualScreen;
        try{
            using var marker=Icon.FromHandle(icon);
            using var target=new Form{Text="FlameDesk hover test",BackColor=Color.Lime,Icon=marker,
                StartPosition=FormStartPosition.Manual,Location=new Point(desktop.Left+20,desktop.Top+20),
                ClientSize=new Size(220,120),ShowInTaskbar=true};
            WindowChrome.SetTaskbarIdentity(target.Handle,"FlameDesk.Tests.Hover");
            target.Show();
            target.Refresh();
            try{
                var away=target.PointToScreen(new Point(30,30));
                RemotePointer.MoveForHover(away,bounds);
                if(!Wait(()=>Sample().icon!=null,3000)){
                    Console.WriteLine("SKIP Explorer hover: no identifiable test button in the shell");
                    return;
                }
                // Wait for Explorer to finish placing/animating the new icon.
                Wait(()=>false,450);
                var baseline=Sample();
                if(baseline.icon is not Point button)throw new Exception("Test icon disappeared from the taskbar");
                Point point=VirtualDesktop.ToDesktopPoint(ViewerBox.RemotePoint(button,image),desktop);
                if(!RemotePointer.MoveForHover(point,bounds)||!Wait(()=>RemotePointer.Near(Cursor.Position,point),1000))
                    throw new Exception("Remote pointer did not reach Explorer's taskbar button");
                Console.WriteLine("PASS remote hover reaches a real Explorer taskbar icon through the scaled viewer");
                if(Wait(()=>Sample().greens>baseline.greens+250,Math.Max(3000,SystemInformation.MouseHoverTime+1500))){
                    Console.WriteLine("PASS Explorer taskbar thumbnail visible in FlameDesk screen capture without clicking");
                    return;
                }
                // Windows Server images may suppress previews. Compare against
                // the standard WinForms cursor before treating this as a regression.
                Cursor.Position=away;
                Wait(()=>false,550);
                Cursor.Position=point;
                if(Wait(()=>Sample().greens>baseline.greens+250,3000))
                    throw new Exception("Explorer showed the native thumbnail only for the control movement");
                Console.WriteLine("SKIP Explorer thumbnail: neither standard nor remote motion produced a preview");
            }finally{WindowChrome.SetTaskbarIdentity(target.Handle,null);}
        }finally{
            DestroyIcon(icon);
            if(DesktopAvailabilityCheck.Read()==DesktopAvailability.Interactive)RemotePointer.MoveForHover(saved,bounds);
            Application.DoEvents();
        }
    }
}
