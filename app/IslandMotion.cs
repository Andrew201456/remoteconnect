using System.Diagnostics;

internal static class IslandMotion
{
    internal static void Attach(ContextMenuStrip menu){
        var timer=new System.Windows.Forms.Timer{Interval=15};
        long stamp=0;
        Point anchor=default;
        bool fading=false;
        void Reset(){
            timer.Stop();
            if(menu.IsDisposed)return;
            menu.Opacity=1;
            fading=false;
        }
        menu.Opened+=(_,_)=>{
            if(SystemInformation.HighContrast||!SystemInformation.IsMenuAnimationEnabled)return;
            anchor=menu.Location;stamp=Stopwatch.GetTimestamp();
            menu.Opacity=.35;timer.Start();
        };
        timer.Tick+=(_,_)=>{
            if(!menu.Visible){Reset();return;}
            double t=Math.Clamp(Stopwatch.GetElapsedTime(stamp).TotalMilliseconds/165,0,1);
            double distance=Math.Pow(1-t,3);
            menu.Opacity=fading?distance:1-.65*distance;
            if(!fading)menu.Location=new Point(anchor.X,anchor.Y-(int)Math.Round(6*distance));
            if(t<1)return;
            if(fading)menu.Close(ToolStripDropDownCloseReason.CloseCalled);
            Reset();
        };
        // Never hold mouse capture after a click outside or a session shutdown.
        menu.Closing+=(_,e)=>{
            if(e.CloseReason!=ToolStripDropDownCloseReason.Keyboard||fading||
                SystemInformation.HighContrast||!SystemInformation.IsMenuAnimationEnabled)return;
            e.Cancel=true;fading=true;stamp=Stopwatch.GetTimestamp();timer.Start();
        };
        menu.Closed+=(_,_)=>Reset();
        menu.Disposed+=(_,_)=>timer.Dispose();
    }
}
