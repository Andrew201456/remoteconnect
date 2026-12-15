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
            Color.FromArgb(130,61,195),Color.FromArgb(53,34,99),65);
        using var edge=new Pen(Color.FromArgb(169,107,225));
        using var ink=new Pen(Color.FromArgb(245,231,255),2){StartCap=LineCap.Round,EndCap=LineCap.Round};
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
        using var panel=Theme.Round(new Rectangle(1,1,Math.Max(1,Width-3),Math.Max(1,Height-3)),14);
        using var glass=new LinearGradientBrush(ClientRectangle,ActionButton.SettingsNavBackground,ActionButton.SettingsNavBackground,90f);
        g.FillPath(glass,panel);
        var saved=g.Save();g.SetClip(panel);
        using var ribbon=new GraphicsPath();
        int bottom=ClientSize.Height;
        ribbon.AddBezier(-8,bottom-29,46,bottom-47,19,bottom-89,95,bottom-138);
        ribbon.AddBezier(95,bottom-138,65,bottom-96,86,bottom-50,29,bottom+1);
        ribbon.AddLine(29,bottom+1,-8,bottom+1);
        ribbon.CloseFigure();
        using var violet=new LinearGradientBrush(ClientRectangle,
            Color.FromArgb(12,104,46,170),Color.FromArgb(138,156,59,219),90f);
        g.FillPath(violet,ribbon);g.Restore(saved);
        using var divider=new Pen(Color.FromArgb(99,66,140));
        g.DrawPath(divider,panel);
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
        using(var background=new SolidBrush(Parent?.BackColor??Theme.Night))g.FillRectangle(background,ClientRectangle);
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
internal sealed class HomeHeroPanel : HomeBackgroundLayout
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

 // Static, window-relative gradient. It is rendered in each normal layout's
 // own paint pass, never in an overlay HWND or a cached full-window bitmap.
internal class HomeBackgroundLayout : TableLayoutPanel
{
    internal HomeBackgroundLayout(){
        DoubleBuffered=true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
    }
    internal static bool PaintBackdrop(Graphics g,Control owner){
        int x=0,y=0;
        Control? root=null;
        for(Control? p=owner;p!=null;p=p.Parent){
            if(p is HomeBackgroundLayout)root=p;
            if(p.Parent is Form)break;
        }
        if(root==null||root.Width<2||root.Height<2||SystemInformation.HighContrast)return false;
        for(Control? p=owner;p!=null&&p!=root;p=p.Parent){x+=p.Left;y+=p.Top;}
        using var fill=new LinearGradientBrush(new Rectangle(-x,-y,root.Width,root.Height),
            Color.FromArgb(33,21,65),Color.FromArgb(15,26,52),30f);
        fill.InterpolationColors=new ColorBlend{
            Colors=[Color.FromArgb(48,22,82),Color.FromArgb(19,15,39),Color.FromArgb(35,21,65)],
            Positions=[0f,.52f,1f]};
        g.FillRectangle(fill,owner.ClientRectangle);
        // Static, window-aligned light ribbons; no animation or extra timers.
        var state=g.Save();
        try{
            g.TranslateTransform(-x,-y);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float w=root.Width,h=root.Height;
            // Two tapered luminous ribbons, framing the dashboard rather than crossing its cards.
            void Ribbon(PointF start,PointF a,PointF b,PointF end,PointF c,PointF d){
                using var contour=new GraphicsPath();
                contour.AddBezier(start,a,b,end);
                contour.AddBezier(end,c,d,start);
                contour.CloseFigure();
                using var tint=new LinearGradientBrush(new RectangleF(0,0,w,h),
                    Color.FromArgb(150,193,52,244),Color.FromArgb(0,98,45,190),55f);
                g.FillPath(tint,contour);
                using var edge=new GraphicsPath();
                edge.AddBezier(start,a,b,end);
                using var halo=new Pen(Color.FromArgb(24,184,55,255),Math.Max(5f,h*.025f));
                using var rim=new Pen(Color.FromArgb(115,219,92,255),Math.Max(1f,h*.0018f));
                g.DrawPath(halo,edge);g.DrawPath(rim,edge);
            }
            Ribbon(new PointF(w*.82f,-h*.08f),new PointF(w*.73f,h*.13f),
                new PointF(w*.68f,h*.28f),new PointF(w*.48f,h*.32f),
                new PointF(w*.67f,h*.17f),new PointF(w*.73f,-h*.07f));
            Ribbon(new PointF(-w*.03f,h*.92f),new PointF(w*.09f,h*.72f),
                new PointF(w*.21f,h*.79f),new PointF(w*.36f,h*.91f),
                new PointF(w*.18f,h*.83f),new PointF(w*.05f,h*.98f));
        }finally{g.Restore(state);}
        return true;
    }
    protected override void OnPaintBackground(PaintEventArgs e){
        if(!PaintBackdrop(e.Graphics,this))base.OnPaintBackground(e);
    }
}

internal enum DesktopWaitState { Protected, Locked, Unavailable, Restoring, Reconnecting }

internal sealed class DesktopWaitView : Control
{
    internal DesktopWaitState State{get;private set;}
    internal string Title=>State switch{
        DesktopWaitState.Locked=>"Κλειδωμένα Windows",
        DesktopWaitState.Protected=>"Προστατευμένη οθόνη Windows",
        DesktopWaitState.Unavailable=>"Αναμονή εικόνας",
        DesktopWaitState.Restoring=>"Επαναφορά εικόνας",
        _=>"Επανασύνδεση"
    };
    internal string Detail{get;private set;}="";
    internal DesktopWaitView(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
            ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Opaque,true);
        SetStyle(ControlStyles.Selectable,false);
        TabStop=false;BackColor=Theme.Viewer;ForeColor=Theme.Text;
        AccessibleRole=AccessibleRole.Pane;
        SetState(DesktopWaitState.Protected);
    }

    internal void ShowDesktopState(DesktopControlState desktop){
        SetState(desktop.Available?DesktopWaitState.Restoring:desktop.Reason switch{
            DesktopPauseReason.Locked=>DesktopWaitState.Locked,
            DesktopPauseReason.Unavailable=>DesktopWaitState.Unavailable,
            _=>DesktopWaitState.Protected
        });
    }

    internal void SetState(DesktopWaitState state,string? detail=null){
        State=state;
        Detail=detail??state switch{
            DesktopWaitState.Locked=>"Μόλις γίνει είσοδος στο άλλο PC, η σύνδεση συνεχίζεται αυτόματα.",
            DesktopWaitState.Protected=>"Ολοκλήρωσε την ενέργεια των Windows τοπικά. Η εικόνα θα επανέλθει αυτόματα.",
            DesktopWaitState.Unavailable=>"Το FlameDesk ελέγχει ξανά αν είναι διαθέσιμη η επιφάνεια εργασίας.",
            _=>"Η εικόνα θα επανέλθει αυτόματα."
        };
        Text=Title+"\r\n"+Detail;
        AccessibleName=Title;
        AccessibleDescription=Detail;
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        bool hc=SystemInformation.HighContrast;
        g.Clear(hc?SystemColors.Window:Theme.Viewer);
        if(Width<4||Height<4)return;
        if(!hc){
            using var background=new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(30,21,53),Color.FromArgb(13,20,34),35f);
            g.FillRectangle(background,ClientRectangle);
        }
        int D(int value)=>LogicalToDeviceUnits(value);
        int width=Math.Min(D(490),Math.Max(1,Width-D(24)));
        using var titleFont=new Font("Segoe UI Semibold",16);
        using var bodyFont=new Font("Segoe UI",10);
        var textColor=hc?SystemColors.WindowText:Theme.Text;
        var muted=hc?SystemColors.WindowText:Theme.Muted;
        var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|
            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
        if(width<D(310)||Height<D(166)){
            TextRenderer.DrawText(g,Text,bodyFont,ClientRectangle,textColor,flags);
            return;
        }
        int height=Math.Min(Height-D(12),D(State==DesktopWaitState.Reconnecting?210:178));
        int top=(Height-height)/2,left=(Width-width)/2;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int cx=Width/2,y=top+D(8);
        var icon=new Rectangle(cx-D(24),y,D(48),D(48));
        using(var fill=new SolidBrush(hc?SystemColors.Window:Color.FromArgb(53,39,85)))
            g.FillEllipse(fill,icon);
        using(var pen=new Pen(hc?SystemColors.WindowText:Color.FromArgb(195,166,255),D(2)){
            StartCap=LineCap.Round,EndCap=LineCap.Round}){
            if(State is DesktopWaitState.Locked or DesktopWaitState.Protected){
                g.DrawArc(pen,cx-D(6),y+D(11),D(12),D(16),180,180);
                using var body=Theme.Round(new Rectangle(cx-D(10),y+D(19),D(20),D(15)),D(3));
                g.DrawPath(pen,body);
                g.DrawLine(pen,cx,y+D(24),cx,y+D(28));
            }else{
                g.DrawArc(pen,cx-D(10),y+D(14),D(20),D(20),35,285);
                g.DrawLines(pen,[new Point(cx+D(10),y+D(15)),new Point(cx+D(10),y+D(21)),new Point(cx+D(4),y+D(21))]);
            }
        }
        var heading=new Rectangle(left,icon.Bottom+D(10),width,D(36));
        TextRenderer.DrawText(g,Title,titleFont,heading,textColor,flags);
        var bodyBounds=new Rectangle(left,heading.Bottom+D(6),width,Math.Max(1,top+height-heading.Bottom-D(6)));
        TextRenderer.DrawText(g,Detail,bodyFont,bodyBounds,muted,flags & ~TextFormatFlags.VerticalCenter);
    }
}
