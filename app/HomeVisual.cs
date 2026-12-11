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

    static void DrawFlame(Graphics g)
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
    internal readonly HomeWave Wave=new(){Name="HomeWave",Dock=DockStyle.Fill,Margin=Padding.Empty};
    internal HomeHeroPanel(){
        DoubleBuffered=true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
    }
    internal void SetPhase(double phase)=>Wave.SetPhase(phase);
}
internal sealed class HomeWave : Control
{
    double phase;
    internal HomeWave(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
            ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);
        TabStop=false;BackColor=Color.FromArgb(12,15,30);
    }
    internal void SetPhase(double value){phase=value;Invalidate();}
    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(BackColor);
        if(SystemInformation.HighContrast||Width<2||Height<2)return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var fill=new LinearGradientBrush(ClientRectangle,BackColor,Color.FromArgb(25,19,53),0f);
        fill.InterpolationColors=new ColorBlend{
            Colors=[BackColor,Color.FromArgb(25,19,53),BackColor],Positions=[0f,.65f,1f]};
        g.FillRectangle(fill,ClientRectangle);
        using var wave=new GraphicsPath();
        float w=Width,h=Height;
        float shift=(float)Math.Sin(phase)*h*.19f;
        wave.AddBezier(-8,h+3,w*.40f,h+8+shift,w*.52f,-h*.35f+shift,w+8,h*.12f-shift*.4f);
        for(int i=20;i>=2;i-=3){
            using var glow=new Pen(Color.FromArgb(8+(int)(5*(1+Math.Cos(phase))),151,73,255),i){StartCap=LineCap.Round,EndCap=LineCap.Round};
            g.DrawPath(glow,wave);
        }
        using var color=new LinearGradientBrush(ClientRectangle,Color.FromArgb(106,79,204),Color.FromArgb(97,129,255),0f);
        color.InterpolationColors=new ColorBlend{
            Colors=[Color.FromArgb(26,23,55),Color.FromArgb(205,100,255),Color.FromArgb(83,116,245)],
            Positions=[0f,.72f,1f]};
        using var line=new Pen(color,1.5f);
        g.DrawPath(line,wave);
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

 // Independent ambient art in the free space around the cards, never behind
 // native edit controls. A single shared home timer drives these surfaces.
internal sealed class AmbientGlow : Control
{
    double phase;
    internal AmbientGlow(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
            ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);
        TabStop=false;Margin=Padding.Empty;Dock=DockStyle.Fill;
        BackColor=Color.FromArgb(12,15,30);
    }
    internal void SetPhase(double value){phase=value;if(Visible&&Width>2&&Height>2)Invalidate();}
    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(BackColor);
        if(SystemInformation.HighContrast||Width<3||Height<3)return;
        float w=Width,h=Height;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        void Halo(float x,float y,float rx,float ry,Color color){
            using var path=new GraphicsPath();
            path.AddEllipse(x-rx,y-ry,rx*2,ry*2);
            using var glow=new PathGradientBrush(path){
                CenterColor=color,SurroundColors=[Color.FromArgb(0,BackColor)]};
            g.FillPath(glow,path);
        }
        Halo(w*(.34f+.16f*(float)Math.Sin(phase)),h*.55f,w*.55f,Math.Max(24,h*.9f),Color.FromArgb(42,109,48,217));
        Halo(w*(.72f+.13f*(float)Math.Cos(phase)),h*.45f,w*.46f,Math.Max(24,h*.85f),Color.FromArgb(36,51,95,239));
        using var wave=new GraphicsPath();
        float shift=h*.14f*(float)Math.Sin(phase);
        wave.AddBezier(-4,h*.9f,w*.36f,h+shift,w*.62f,-h*.1f+shift,w+4,h*.18f);
        using var fade=new LinearGradientBrush(ClientRectangle,Color.FromArgb(0,BackColor),Color.FromArgb(0,BackColor),0f);
        fade.InterpolationColors=new ColorBlend{
            Colors=[Color.FromArgb(0,BackColor),Color.FromArgb(80,147,72,242),Color.FromArgb(65,75,111,240),Color.FromArgb(0,BackColor)],
            Positions=[0f,.35f,.7f,1f]};
        using var pen=new Pen(fade,1.3f);g.DrawPath(pen,wave);
    }
}
