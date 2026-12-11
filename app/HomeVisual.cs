using System.Drawing.Drawing2D;

internal enum HomeSymbol { Flame, Laptop, Connect }

internal sealed class HomeEmblem : Control
{
    readonly HomeSymbol symbol;

    internal HomeEmblem(HomeSymbol symbol)
    {
        this.symbol=symbol;
        SetStyle(ControlStyles.SupportsTransparentBackColor,true);
        DoubleBuffered=true;
        BackColor=Color.Transparent;
        TabStop=false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.ScaleTransform(Width/40f,Height/40f);
        if(symbol==HomeSymbol.Flame)DrawFlame(g);
        else DrawComputer(g);
        g.Restore(state);
    }

    internal static void DrawFlame(Graphics g)
    {
        using var shape=new GraphicsPath();
        shape.AddBezier(16,37,5,34,4,23,11,15);
        shape.AddBezier(11,15,12,22,18,14,21,2);
        shape.AddBezier(21,2,27,11,28,15,27,21);
        shape.AddBezier(27,21,31,20,32,17,32,15);
        shape.AddBezier(32,15,39,26,34,36,25,38);
        shape.AddBezier(25,38,28,32,24,28,23,25);
        shape.AddBezier(23,25,17,30,16,34,16,37);
        shape.CloseFigure();
        using var fill=new LinearGradientBrush(new Point(18,3),new Point(7,38),
            Color.FromArgb(120,72,244),Color.FromArgb(238,71,178));
        g.FillPath(fill,shape);
    }

    void DrawComputer(Graphics g)
    {
        using var badge=Theme.Round(new Rectangle(1,1,37,37),9);
        using var fill=new LinearGradientBrush(new Rectangle(1,1,37,37),
            Color.FromArgb(66,37,105),Color.FromArgb(36,28,57),45);
        using var edge=new Pen(Color.FromArgb(112,66,163));
        using var ink=new Pen(Color.FromArgb(191,122,255),2){StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.FillPath(fill,badge);
        g.DrawPath(edge,badge);
        using var screen=Theme.Round(new Rectangle(9,10,21,15),2);
        g.DrawPath(ink,screen);
        if(symbol==HomeSymbol.Laptop){
            g.DrawLine(ink,7,28,32,28);
            g.DrawLine(ink,17,20,21,16);
        }else{
            g.DrawLine(ink,20,25,20,30);
            g.DrawLine(ink,16,30,24,30);
            g.DrawLine(ink,15,18,24,18);
            g.DrawLines(ink,[new Point(21,15),new Point(24,18),new Point(21,21)]);
        }
    }
}

internal sealed class HomeNavigation : Panel
{
    internal HomeNavigation()=>DoubleBuffered=true;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        if(SystemInformation.HighContrast||Width<2||Height<2)return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var ribbon=new GraphicsPath();
        int bottom=ClientSize.Height;
        ribbon.AddBezier(-8,bottom-29,46,bottom-47,19,bottom-89,95,bottom-138);
        ribbon.AddBezier(95,bottom-138,65,bottom-96,86,bottom-50,29,bottom+1);
        ribbon.AddLine(29,bottom+1,-8,bottom+1);
        ribbon.CloseFigure();
        using var violet=new LinearGradientBrush(ClientRectangle,
            Color.FromArgb(22,24,37),Color.FromArgb(70,36,128),90f);
        g.FillPath(violet,ribbon);
        using var divider=new Pen(Color.FromArgb(41,43,59));
        g.DrawLine(divider,Width-1,0,Width-1,bottom);
    }
}


// Unknown-duration loading indicator: no invented completion percentage.
internal sealed class ConnectionLoadingBar : Control
{
    readonly System.Windows.Forms.Timer animation=new(){Interval=15};
    readonly System.Diagnostics.Stopwatch clock=new();
    internal ConnectionLoadingBar()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|
            ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        TabStop=false;
        animation.Tick+=(_,_)=>Invalidate();
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if(Visible&&!IsDisposed&&!SystemInformation.HighContrast){
            clock.Restart();animation.Start();
        }else{
            animation.Stop();clock.Reset();
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if(Width<3||Height<3)return;
        var g=e.Graphics;
        g.Clear(Parent?.BackColor??Theme.Night);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var shape=Theme.Round(new Rectangle(0,0,Width-1,Height-1),Height/2);
        using var track=new SolidBrush(SystemInformation.HighContrast?SystemColors.ControlDark:Color.FromArgb(43,47,66));
        g.FillPath(track,shape);
        int segment=Math.Max(4,Width/3);
        double phase=(clock.Elapsed.TotalMilliseconds%2200)/2200d;
        double travel=(1-Math.Cos(phase*2*Math.PI))/2;
        int x=SystemInformation.HighContrast?0:(int)Math.Round((Width-segment-1)*travel);
        var state=g.Save();
        g.SetClip(shape);
        var highlight=new Rectangle(x,0,segment,Height-1);
        using var capsule=Theme.Round(highlight,Height/2);
        if(SystemInformation.HighContrast){
            using var fill=new SolidBrush(SystemColors.Highlight);
            g.FillPath(fill,capsule);
        }else{
            using var fill=new LinearGradientBrush(highlight,Color.FromArgb(112,72,215),Color.FromArgb(112,72,215),0f);
            fill.InterpolationColors=new ColorBlend{
                Colors=[Color.FromArgb(112,72,215),Color.FromArgb(200,158,255),Color.FromArgb(112,72,215)],
                Positions=[0f,.5f,1f]};
            g.FillPath(fill,capsule);
        }
        g.Restore(state);
    }
    protected override void Dispose(bool disposing){
        if(disposing)animation.Dispose();
        base.Dispose(disposing);
    }
}

// The animated artwork has its own opaque, buffered HWND. Never invalidate
// the parent and its transparent labels/buttons on every animation tick.
internal sealed class HomeHeroPanel : TableLayoutPanel
{
    internal HomeHeroPanel(){
        DoubleBuffered=true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
    }
}

// Real download progress, with interpolation between reports and a marquee
// only during stages for which no completion percentage exists.
internal sealed class UpdateProgressMotion : IDisposable
{
    readonly Control owner;
    readonly System.Windows.Forms.Timer timer=new(){Interval=25};
    readonly System.Diagnostics.Stopwatch clock=new();
    double from,display;
    long changedAt;
    internal bool Active{get;private set;}
    internal int? Percent{get;private set;}
    internal UpdateProgressMotion(Control owner){
        this.owner=owner;
        timer.Tick+=(_,_)=>{
            Advance();
            owner.Invalidate();
            if(Percent.HasValue&&Math.Abs(display-Percent.Value)<.01)timer.Stop();
        };
    }
    internal void Set(bool active,int? percent){
        if(!active)percent=null;
        if(percent.HasValue)percent=Math.Clamp(percent.Value,0,100);
        if(Active==active&&Percent==percent)return;
        Advance();
        if(!Active||!Percent.HasValue)display=0;
        Active=active;Percent=percent;from=display;
        if(!active){timer.Stop();clock.Reset();display=0;}
        else{
            if(!clock.IsRunning)clock.Start();
            changedAt=clock.ElapsedMilliseconds;
            RefreshVisibility();
        }
        owner.Invalidate();
    }
    void Advance(){
        if(!Active||Percent is not int target)return;
        double p=Math.Clamp((clock.ElapsedMilliseconds-changedAt)/180d,0,1);
        display=from+(target-from)*p*p*(3-2*p);
    }
    internal void RefreshVisibility(){
        if(!Active||!owner.Visible||owner.IsDisposed||SystemInformation.HighContrast)timer.Stop();
        else if(Percent==null||Math.Abs(display-Percent.Value)>.01)timer.Start();
    }
    internal void Draw(Graphics g,Rectangle bounds){
        if(bounds.Width<2||bounds.Height<2)return;
        using var shape=Theme.Round(bounds,bounds.Height/2);
        using var track=new SolidBrush(Color.FromArgb(48,52,75));
        g.FillPath(track,shape);
        var saved=g.Save();g.SetClip(shape);
        int width=Percent.HasValue?(int)Math.Round(bounds.Width*(SystemInformation.HighContrast?Percent.Value:display)/100):Math.Max(2,bounds.Width/3);
        int x=Percent.HasValue?bounds.Left:bounds.Left+(int)((bounds.Width-width)*(1-Math.Cos(clock.ElapsedMilliseconds%1800/1800d*2*Math.PI))/2);
        if(width>0){
            var fillBounds=new Rectangle(x,bounds.Y,width,bounds.Height);
            using var fill=new LinearGradientBrush(fillBounds,Color.FromArgb(141,77,239),Color.FromArgb(187,157,255),0f);
            g.FillRectangle(fill,fillBounds);
        }
        g.Restore(saved);
    }
    public void Dispose()=>timer.Dispose();
}

// One continuous canvas in window coordinates. Its native window region
// excludes the foreground controls, so animation never paints their HWNDs.
internal sealed class AmbientGlow : Control
{
    double phase;
    internal readonly record struct Cutout(Rectangle Bounds,int Radius);
    Cutout[] protectedBounds=[];
    Size maskSize;
    Bitmap? frame;
    readonly Dictionary<int,Bitmap> haloTextures=[];
    bool resizing;
    int paintedFrames;
    long fpsStarted;
    internal double PresentedFps{get;private set;}
    internal int FrameAllocations{get;private set;}
    internal int MaskRebuilds{get;private set;}
    internal void ResetFrameRate(){
        paintedFrames=0;PresentedFps=0;fpsStarted=System.Diagnostics.Stopwatch.GetTimestamp();
    }
    internal void SetResizing(bool value){
        if(value==resizing)return;
        if(value)EnsureFrame(); // retain the last complete native-resolution frame
        resizing=value;
        if(!value)paintedPhase=double.NaN;
        Invalidate();
    }
    double paintedPhase=double.NaN;
    bool paintedHighContrast;
    HomeEmblem? brandEmblem;
    Label? brandTitle,brandSubtitle;

    internal void SetBrandArtwork(HomeEmblem emblem,Label title,Label subtitle){
        brandEmblem=emblem;brandTitle=title;brandSubtitle=subtitle;
        Invalidate();
    }

    Rectangle ArtworkBounds(Control control){
        var bounds=control.ClientRectangle;
        for(Control? p=control;p!=null&&p!=Parent;p=p.Parent)bounds.Offset(p.Left,p.Top);
        return bounds;
    }

    void PaintBrand(Graphics g){
        if(brandEmblem is {Visible:true,IsDisposed:false} emblem){
            var bounds=ArtworkBounds(emblem);
            var saved=g.Save();
            g.TranslateTransform(bounds.X,bounds.Y);
            g.ScaleTransform(bounds.Width/40f,bounds.Height/40f);
            HomeEmblem.DrawFlame(g);
            g.Restore(saved);
        }
        foreach(var label in new[]{brandTitle,brandSubtitle}){
            if(label is not {Visible:true,IsDisposed:false})continue;
            var bounds=ArtworkBounds(label);
            TextRenderer.DrawText(g,label.Text,label.Font,bounds,
                SystemInformation.HighContrast?SystemColors.WindowText:label.ForeColor,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
        }
    }
    internal AmbientGlow(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
            ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);
        SetStyle(ControlStyles.Selectable,false);
        TabStop=false;Margin=Padding.Empty;Dock=DockStyle.Fill;
        BackColor=Color.FromArgb(12,15,30);
        AccessibleRole=AccessibleRole.Graphic;
    }
    internal void SetProtectedBounds(IEnumerable<Cutout> bounds){
        var next=bounds.Where(r=>r.Bounds.Width>0&&r.Bounds.Height>0).ToArray();
        if(maskSize==ClientSize&&protectedBounds.SequenceEqual(next)&&Region!=null)return;
        protectedBounds=next;maskSize=ClientSize;MaskRebuilds++;
        using var mask=new Region(ClientRectangle);
        foreach(var cutout in next){
            // Native window regions are binary. Exclude the whole HWND;
            // the foreground paints its own antialiased edge over our frame.
            mask.Exclude(cutout.Bounds);
        }
        var previous=Region;
        Region=mask.Clone();
        previous?.Dispose();
        Invalidate();
    }
    internal const int FrameIntervalMs=16;
    internal const int TargetFps=60;
    internal static long FramePeriodTicks=>Math.Max(1,System.Diagnostics.Stopwatch.Frequency/TargetFps);
    internal void SetPhase(double value){phase=value;if(!resizing&&Visible&&Width>2&&Height>2)Invalidate();}

    bool EnsureFrame(){
        if(Width<3||Height<3||IsDisposed)return false;
        if(resizing)return frame!=null;
        if(frame==null||frame.Size!=ClientSize){
            frame?.Dispose();
            frame=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            FrameAllocations++;paintedPhase=double.NaN;
        }
        bool contrast=SystemInformation.HighContrast;
        if(paintedPhase!=phase||paintedHighContrast!=contrast){
            using var g=Graphics.FromImage(frame);
            PaintScene(g);
            paintedPhase=phase;paintedHighContrast=contrast;
        }
        return true;
    }
    internal bool PaintUnderlay(Graphics g,Control owner){
        if(!EnsureFrame())return false;
        var bounds=ArtworkBounds(owner);
        DrawSharedFrame(g,bounds.X,bounds.Y);
        return true;
    }
    void DrawSharedFrame(Graphics g,int x,int y){
        if(frame==null)return;
        if(frame.Size==ClientSize)g.DrawImageUnscaled(frame,-x,-y);
        else{
            // The same scaled snapshot is used by the ambient layer and
            // foreground corners until the final resize allocation.
            var saved=g.Save();
            g.InterpolationMode=InterpolationMode.Bilinear;
            g.DrawImage(frame,new Rectangle(-x,-y,Width,Height),
                new Rectangle(Point.Empty,frame.Size),GraphicsUnit.Pixel);
            g.Restore(saved);
        }
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            frame?.Dispose();frame=null;
            foreach(var texture in haloTextures.Values)texture.Dispose();
            haloTextures.Clear();
        }
        base.Dispose(disposing);
    }
    protected override void WndProc(ref Message m){
        // Decorative canvas never intercepts clicks or focus.
        if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}
        base.WndProc(ref m);
    }
    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){
        if(!EnsureFrame()){e.Graphics.Clear(BackColor);return;}
        DrawSharedFrame(e.Graphics,0,0);
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        e.Graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
        PaintBrand(e.Graphics);
        // Count real paints rather than scheduled timer callbacks.
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        if(fpsStarted==0)fpsStarted=now;
        paintedFrames++;
        double elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(fpsStarted,now).TotalSeconds;
        if(elapsed>=1){PresentedFps=paintedFrames/elapsed;paintedFrames=0;fpsStarted=now;}
    }
    Bitmap HaloTexture(Color color){
        int key=color.ToArgb();
        if(haloTextures.TryGetValue(key,out var existing))return existing;
        var texture=new Bitmap(256,256,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(texture)){
            g.Clear(Color.Transparent);g.SmoothingMode=SmoothingMode.AntiAlias;
            using var path=new GraphicsPath();
            path.AddEllipse(1,1,254,254);
            using var glow=new PathGradientBrush(path){
                CenterColor=color,SurroundColors=[Color.FromArgb(0,color)],
                FocusScales=new PointF(.04f,.04f)
            };
            g.FillPath(glow,path);
        }
        haloTextures.Add(key,texture);
        return texture;
    }
    void PaintScene(Graphics g){
        g.Clear(SystemInformation.HighContrast?SystemColors.Window:BackColor);
        if(SystemInformation.HighContrast)return;
        float w=Width,h=Height;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        using var ground=new LinearGradientBrush(ClientRectangle,Color.FromArgb(12,15,32),Color.FromArgb(19,14,39),35f);
        g.FillRectangle(ground,ClientRectangle);
        // Cache soft light sprites; only their position changes. Vector ribbons,
        // particles, text and borders are still rendered at native resolution.
        g.InterpolationMode=InterpolationMode.Bilinear;
        void Halo(float x,float y,float rx,float ry,Color color){
            g.DrawImage(HaloTexture(color),new RectangleF(x-rx,y-ry,rx*2,ry*2));
        }
        float t=(float)(phase%(2*Math.PI));
        const float tau=2*MathF.PI;
        // Deep moving aurora: independent violet, electric blue and magenta lobes.
        Halo(w*(.18f+.15f*MathF.Sin(t)),h*(.24f+.19f*MathF.Cos(t)),w*.52f,h*.8f,Color.FromArgb(155,118,36,255));
        Halo(w*(.79f+.13f*MathF.Cos(t)),h*(.66f+.18f*MathF.Sin(t)),w*.55f,h*.72f,Color.FromArgb(145,35,92,255));
        Halo(w*(.48f+.24f*MathF.Sin(t+1.6f)),h*(.86f+.12f*MathF.Cos(t)),w*.39f,h*.59f,Color.FromArgb(105,239,41,194));

        void Ribbon(int index,float offset,float intensity,Color left,Color right){
            float angle=t+index*1.35f;
            PointF a=new(-w*.06f,h*(.78f+offset+.12f*MathF.Sin(angle)));
            PointF b=new(w*.30f,h*(1.12f+offset+.24f*MathF.Cos(angle)));
            PointF d=new(w*1.06f,h*(.16f+offset+.13f*MathF.Cos(angle)));
            PointF cc=new(w*.68f,h*(-.45f+offset+.24f*MathF.Sin(angle)));
            using var wave=new GraphicsPath();
            wave.AddBezier(a,b,cc,d);
            using var spectrum=new LinearGradientBrush(ClientRectangle,left,right,0f);
            spectrum.InterpolationColors=new ColorBlend{
                Colors=[Color.FromArgb(0,left),Color.FromArgb((int)(220*intensity),left),
                    Color.FromArgb((int)(220*intensity),right),Color.FromArgb(0,right)],
                Positions=[0f,.20f,.75f,1f]};
            // Broad translucent light ribbons with a narrow luminous core.
            foreach(var width in new[]{76f,44f,24f,10f}){
                using var bloom=new Pen(Color.FromArgb((int)((width>24?7:15)*intensity),left),width);
                g.DrawPath(bloom,wave);
            }
            using var inner=new Pen(spectrum,3.8f);g.DrawPath(inner,wave);
            using var core=new Pen(Color.FromArgb((int)(100*intensity),231,211,255),.85f);
            g.DrawPath(core,wave);

            PointF At(float u){
                float v=1-u;
                return new PointF(v*v*v*a.X+3*v*v*u*b.X+3*v*u*u*cc.X+u*u*u*d.X,
                    v*v*v*a.Y+3*v*v*u*b.Y+3*v*u*u*cc.Y+u*u*u*d.Y);
            }
            // Traveling light pulses, fading at both ends so the loop is seamless.
            for(int j=0;j<3;j++){
                float u=(t/tau*(index%2==0?2:1)+j/3f+index*.17f)%1f;
                float fade=MathF.Sin(MathF.PI*u);
                var p=At(u);var tail=At(Math.Max(0,u-.027f));
                using var trail=new Pen(Color.FromArgb((int)(190*fade*intensity),right),3.2f){StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawLine(trail,tail,p);
                using var pulse=new SolidBrush(Color.FromArgb((int)(210*fade*intensity),246,228,255));
                g.FillEllipse(pulse,p.X-2,p.Y-2,4,4);
            }
        }
        Ribbon(0,-.23f,1f,Color.FromArgb(209,69,255),Color.FromArgb(71,151,255));
        Ribbon(1,.03f,.74f,Color.FromArgb(91,93,255),Color.FromArgb(183,83,255));
        Ribbon(2,.35f,.86f,Color.FromArgb(247,62,199),Color.FromArgb(82,137,255));

        // Deterministic drifting sparkles: no random allocation or per-frame
        // particle simulation, just smooth phase-based motion.
        using var sparkle=new SolidBrush(Color.White);
        using var soft=new SolidBrush(Color.White);
        for(int i=0;i<36;i++){
            float seed=(i*37%101)/101f,second=(i*61%103)/103f;
            float x=w*(seed+.035f*MathF.Sin(t+i*1.71f));
            float y=h*(second+.05f*MathF.Cos(t+i*.81f));
            float twinkle=.22f+.78f*(.5f+.5f*MathF.Sin(t*2+i*2.39f));
            float r=.75f+(i%4)*.36f;
            soft.Color=Color.FromArgb((int)(25*twinkle),164,107,255);
            g.FillEllipse(soft,x-r*3,y-r*3,r*6,r*6);
            sparkle.Color=Color.FromArgb((int)(175*twinkle),i%3==0?Color.FromArgb(241,161,255):Color.FromArgb(185,211,255));
            g.FillEllipse(sparkle,x-r,y-r,r*2,r*2);
        }
    }
}

// A monotonic, high-resolution frame pump shared with the capture timing
// infrastructure. At most one UI callback is outstanding, even under load.
internal sealed class HomeAnimationPump : IDisposable
{
    readonly Control owner;
    readonly Action tick;
    CancellationTokenSource? active;
    internal bool Enabled=>active!=null;
    internal HomeAnimationPump(Control owner,Action tick){this.owner=owner;this.tick=tick;}
    internal void Start(){
        if(active!=null||owner.IsDisposed||!owner.IsHandleCreated)return;
        var source=new CancellationTokenSource();
        active=source;
        var token=source.Token;
        _=Task.Run(async ()=>{
            int queued=0;
            try{
                using var wait=new CaptureWait(token);
                var pacer=new CapturePacer();
                long period=AmbientGlow.FramePeriodTicks;
                while(!token.IsCancellationRequested){
                    long now=System.Diagnostics.Stopwatch.GetTimestamp();
                    if(pacer.TryStart(now,period)&&Interlocked.CompareExchange(ref queued,1,0)==0){
                        try{
                            owner.BeginInvoke((Action)(()=>{
                                try{
                                    if(ReferenceEquals(active,source)&&!owner.IsDisposed)tick();
                                }finally{Interlocked.Exchange(ref queued,0);}
                            }));
                        }catch(InvalidOperationException){Interlocked.Exchange(ref queued,0);break;}
                    }
                    await wait.WaitAsync(pacer.Remaining(System.Diagnostics.Stopwatch.GetTimestamp())).ConfigureAwait(false);
                }
            }catch(OperationCanceledException)when(token.IsCancellationRequested){}
            finally{
                // Dispose after the worker no longer needs the token wait handle.
                lock(source){source.Dispose();}
            }
        });
    }
    internal void Stop(){
        var source=active;active=null;
        if(source==null)return;
        lock(source){try{source.Cancel();}catch(ObjectDisposedException){}}
    }
    public void Dispose()=>Stop();
}

internal sealed class HomeCanvasPanel : Panel
{
    internal HomeCanvasPanel(){
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        DoubleBuffered=true;
    }
}
