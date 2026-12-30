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
        if(symbol==HomeSymbol.Flame){FlameMark.DrawVector(g,ClientRectangle);return;}
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.ScaleTransform(Width/40f,Height/40f);
        DrawComputer(g);
        g.Restore(state);
    }

    void DrawComputer(Graphics g)
    {
        using var badge=Theme.Round(new Rectangle(1,1,37,37),9);
        using var fill=new LinearGradientBrush(new Rectangle(1,1,37,37),
            Color.FromArgb(130,86,220),Color.FromArgb(97,58,178),65);
        using var edge=new Pen(Color.FromArgb(144,104,236));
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
            Color.FromArgb(12,104,46,170),Color.FromArgb(70,140,110,211),90f);
        g.FillPath(violet,ribbon);g.Restore(saved);
        using var divider=new Pen(Theme.Line);
        g.DrawPath(divider,panel);
    }
}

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
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        int bar=Math.Max(2,LogicalToDeviceUnits(4));
        int y=Math.Max(0,(Height-bar)/2);
        var trackRect=new Rectangle(0,y,Math.Max(1,Width),bar);
        using var trackShape=Theme.Round(trackRect,bar/2);
        bool light=Appearance.Light&&!SystemInformation.HighContrast;
        Color track=SystemInformation.HighContrast?SystemColors.ControlDark:light?Color.FromArgb(31,0,0,0):Color.FromArgb(41,255,255,255);
        using(var trackBrush=new SolidBrush(track))g.FillPath(trackBrush,trackShape);
        int segment=Math.Max(4,(int)Math.Round(Width*.34));
        double cycle=clock.Elapsed.TotalMilliseconds%2800d/2800d;
        double trip=cycle<.5?cycle*2:1-(cycle-.5)*2;
        double eased=trip<.5?4*trip*trip*trip:1-Math.Pow(-2*trip+2,3)/2;
        int x=SystemInformation.HighContrast?0:(int)Math.Round((Width-segment)*eased);
        var saved=g.Save();
        g.SetClip(trackShape);
        var pill=new Rectangle(x,y,segment,bar);
        using var pillShape=Theme.Round(pill,bar/2);
        using var fill=new SolidBrush(SystemInformation.HighContrast?SystemColors.Highlight:Color.FromArgb(10,132,255));
        g.FillPath(fill,pillShape);
        if(!SystemInformation.HighContrast){
            int lead=Math.Max(1,LogicalToDeviceUnits(2));
            var cap=new Rectangle(cycle<.5?Math.Max(x,pill.Right-lead):x,y,lead,bar);
            using var capBrush=new SolidBrush(Color.FromArgb(100,181,255));
            g.FillRectangle(capBrush,cap);
        }
        g.Restore(saved);
    }
    protected override void Dispose(bool disposing){
        if(disposing)animation.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class HomeHeroPanel : HomeBackgroundLayout
{
    internal HomeHeroPanel(){
        DoubleBuffered=true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
    }
}

internal sealed class UpdateProgressMotion : IDisposable
{
    readonly Control owner;
    readonly System.Windows.Forms.Timer timer=new(){Interval=25};
    readonly System.Diagnostics.Stopwatch clock=new();
    double from,display;
    long changedAt;
    internal bool Active{get;private set;}
    internal int? Percent{get;private set;}
    bool animate;
    bool ShowSweep=>owner.Name=="RemoteAppUpdate"&&Active&&animate;
    internal float Fraction=>(float)(animate?display:(Percent??0))/100f;
    internal UpdateProgressMotion(Control owner){
        this.owner=owner;
        timer.Tick+=(_,_)=>{
            Advance();
            owner.Invalidate();
            if(!ShowSweep&&Percent.HasValue&&Math.Abs(display-Percent.Value)<.01)timer.Stop();
        };
    }
    internal void Set(bool active,int? percent){
        if(!active)percent=null;
        if(percent.HasValue)percent=Math.Clamp(percent.Value,0,100);
        if(Active==active&&Percent==percent)return;
        Advance();
        // Switching from download to installation starts a fresh track.
        if(!Active||!Percent.HasValue||percent<Percent)display=0;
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
        animate=Active&&owner.Visible&&!owner.IsDisposed&&!SystemInformation.HighContrast&&RemotePointer.ClientAnimationsEnabled()!=false;
        timer.Enabled=animate&&(ShowSweep||Percent==null||Math.Abs(display-Percent.Value)>.01);
    }
    internal void Draw(Graphics g,Rectangle bounds){
        if(bounds.Width<2||bounds.Height<2)return;
        using var shape=Theme.Round(bounds,bounds.Height/2);
        using var track=new SolidBrush(Color.FromArgb(65,78,94));
        g.FillPath(track,shape);
        var saved=g.Save();g.SetClip(shape);
        int width=Percent.HasValue?(int)Math.Round(bounds.Width*Fraction):Math.Max(2,bounds.Width/3);
        int x=Percent.HasValue?bounds.Left:!animate?bounds.Left+(bounds.Width-width)/2:bounds.Left+(int)((bounds.Width-width)*(1-Math.Cos(clock.ElapsedMilliseconds%1800/1800d*2*Math.PI))/2);
        if(width>0){
            var fillBounds=new Rectangle(x,bounds.Y,width,bounds.Height);
            using var fill=new SolidBrush(Color.FromArgb(10,132,255));
            g.FillRectangle(fill,fillBounds);
            if(ShowSweep&&Percent.HasValue&&width>2){
                // The moving highlight stays inside the last reported progress.
                g.SetClip(fillBounds,CombineMode.Intersect);
                int span=Math.Max(12,bounds.Width/3);
                int offset=(int)((width+span)*(clock.ElapsedMilliseconds%1250)/1250d);
                var strip=new Rectangle(x-span+offset,bounds.Y,span,bounds.Height);
                using var shine=new LinearGradientBrush(strip,Color.Transparent,Color.Transparent,0f);
                shine.InterpolationColors=new ColorBlend{
                    Colors=[Color.FromArgb(0,170,231,255),Color.FromArgb(210,170,231,255),Color.FromArgb(0,170,231,255)],
                    Positions=[0f,.5f,1f]};
                g.FillRectangle(shine,strip);
            }
        }
        g.Restore(saved);
    }
    public void Dispose()=>timer.Dispose();
}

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
            Color.FromArgb(38,36,55),Color.FromArgb(24,24,37),30f);
        fill.InterpolationColors=new ColorBlend{
            Colors=[Color.FromArgb(36,35,54),Theme.Night,Color.FromArgb(31,30,48)],
            Positions=[0f,.52f,1f]};
        g.FillRectangle(fill,owner.ClientRectangle);
        var state=g.Save();
        try{
            g.TranslateTransform(-x,-y);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float w=root.Width,h=root.Height;
            void Ribbon(PointF start,PointF a,PointF b,PointF end,PointF c,PointF d){
                using var contour=new GraphicsPath();
                contour.AddBezier(start,a,b,end);
                contour.AddBezier(end,c,d,start);
                contour.CloseFigure();
                using var tint=new LinearGradientBrush(new RectangleF(0,0,w,h),
                    Color.FromArgb(28,10,132,255),Color.FromArgb(0,10,132,255),55f);
                g.FillPath(tint,contour);
                using var edge=new GraphicsPath();
                edge.AddBezier(start,a,b,end);
                using var halo=new Pen(Color.FromArgb(10,10,132,255),Math.Max(5f,h*.025f));
                using var rim=new Pen(Color.FromArgb(28,255,255,255),Math.Max(1f,h*.0018f));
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
    internal bool UpdateBackdrop;
    readonly System.Windows.Forms.Timer spin=new(){Interval=30};
    Rectangle spinnerArea;
    bool disposed;
    internal bool Spinning=>spin.Enabled;
    void SyncSpinner(){
        if(disposed)return;
        spin.Enabled=IsHandleCreated&&Visible&&State==DesktopWaitState.Reconnecting&&
            !SystemInformation.HighContrast&&RemotePointer.ClientAnimationsEnabled()!=false;
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SyncSpinner();}
    protected override void OnHandleDestroyed(EventArgs e){if(!disposed)spin.Stop();base.OnHandleDestroyed(e);}
    protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);SyncSpinner();}
    protected override void Dispose(bool disposing){
        if(disposing&&!disposed){
            disposed=true;
            spin.Dispose();
            backdrop?.Dispose();backdrop=null;
        }
        base.Dispose(disposing);
    }
    Image? backdrop;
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
        // Default remains Protected for unit tests only. Live sessions no longer
        // publish Protected from DesktopAvailabilityCheck.Read(), so this overlay
        // is not shown for UAC during remote control.
        spin.Tick+=(_,_)=>{if(!spinnerArea.IsEmpty)Invalidate(spinnerArea);};
        SetState(DesktopWaitState.Protected);
    }

    internal void ShowDesktopState(DesktopControlState desktop){
        // SystemPrompt/Protected is no longer published by the host for UAC.
        // Keep mapping defensive: never tell the viewer to answer UAC locally.
        SetState(desktop.Available?DesktopWaitState.Restoring:desktop.Reason switch{
            DesktopPauseReason.Locked=>DesktopWaitState.Locked,
            DesktopPauseReason.Unavailable=>DesktopWaitState.Unavailable,
            _=>DesktopWaitState.Restoring
        });
    }

    internal void SetState(DesktopWaitState state,string? detail=null){
        State=state;
        Detail=detail??state switch{
            DesktopWaitState.Locked=>"Μόλις γίνει είσοδος στο άλλο PC, η σύνδεση συνεχίζεται αυτόματα.",
            DesktopWaitState.Protected=>"Η σύνδεση συνεχίζεται. Η εικόνα επανέρχεται αυτόματα.",
            DesktopWaitState.Unavailable=>"Το FlameDesk ελέγχει ξανά αν είναι διαθέσιμη η επιφάνεια εργασίας.",
            _=>"Η εικόνα θα επανέλθει αυτόματα."
        };
        Text=Title+"\r\n"+Detail;
        AccessibleName=Title;
        AccessibleDescription=Detail;
        SyncSpinner();
        Invalidate();
    }
    internal void SetBackdrop(Image? source){
        backdrop?.Dispose();
        backdrop=null;
        if(source!=null){
            try{backdrop=new Bitmap(source);}
            catch(Exception ex)when(ex is ArgumentException or System.Runtime.InteropServices.ExternalException){}
        }
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        bool hc=SystemInformation.HighContrast;
        // Animation ticks repaint only the ring, without resampling the last desktop frame.
        bool ringOnly=Spinning&&!spinnerArea.IsEmpty&&spinnerArea.Contains(e.ClipRectangle);
        if(!ringOnly){
            if(!hc&&backdrop!=null){
                g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                g.DrawImage(backdrop,ClientRectangle);
                using var dim=new SolidBrush(Color.FromArgb(150,8,8,10));
                g.FillRectangle(dim,ClientRectangle);
            }else g.Clear(hc?SystemColors.Window:Color.FromArgb(12,12,14));
        }
        if(Width<4||Height<4)return;
        int D(int value)=>LogicalToDeviceUnits(value);
        int width=Math.Min(D(420),Math.Max(1,Width-D(32)));
        using var titleFont=new Font("Segoe UI Semibold",15);
        using var bodyFont=new Font("Segoe UI",10);
        var textColor=hc?SystemColors.WindowText:Color.FromArgb(245,245,247);
        var muted=hc?SystemColors.WindowText:Color.FromArgb(152,152,157);
        var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|
            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
        if(width<D(260)||Height<D(150)){
            spinnerArea=Rectangle.Empty;
            TextRenderer.DrawText(g,Text,bodyFont,ClientRectangle,textColor,flags);
            return;
        }
        int height=Math.Min(Height-D(24),D(188));
        int top=(Height-height)/2,left=(Width-width)/2;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var card=new Rectangle(left,top,width,height);
        if(ringOnly){
            using var background=new SolidBrush(Color.FromArgb(44,44,46));
            g.FillRectangle(background,spinnerArea);
        }else if(!hc){
            using var shadow=new SolidBrush(Color.FromArgb(70,0,0,0));
            using var shadowShape=Theme.Round(new Rectangle(card.X,card.Y+D(8),card.Width,card.Height),D(16));
            g.FillPath(shadow,shadowShape);
            using var sheet=new SolidBrush(Color.FromArgb(44,44,46));
            using var shape=Theme.Round(card,D(16));
            g.FillPath(sheet,shape);
            using var edge=new Pen(Color.FromArgb(32,255,255,255));
            g.DrawPath(edge,shape);
        }
        int cx=Width/2,y=top+D(22);
        var icon=new Rectangle(cx-D(16),y,D(32),D(32));
        spinnerArea=Rectangle.Inflate(icon,D(4),D(4));
        using(var pen=new Pen(hc?SystemColors.WindowText:Color.FromArgb(10,132,255),Math.Max(1.6f,D(2))){
            StartCap=LineCap.Round,EndCap=LineCap.Round}){
            if(State is DesktopWaitState.Locked or DesktopWaitState.Protected){
                g.DrawArc(pen,cx-D(5),y+D(6),D(10),D(12),180,180);
                using var body=Theme.Round(new Rectangle(cx-D(8),y+D(12),D(16),D(12)),D(3));
                g.DrawPath(pen,body);
            }else{
                if(Spinning){
                    using var track=new Pen(Color.FromArgb(62,78,96),pen.Width);
                    g.DrawEllipse(track,icon);
                    float phase=(Environment.TickCount64%1100)/1100f;
                    g.DrawArc(pen,icon,phase*360-90,210+60*MathF.Sin(phase*MathF.Tau));
                }else g.DrawArc(pen,icon,40,280);
            }
        }
        if(ringOnly)return;
        var heading=new Rectangle(left+D(24),icon.Bottom+D(12),width-D(48),D(28));
        TextRenderer.DrawText(g,Title,titleFont,heading,textColor,flags);
        var bodyBounds=new Rectangle(left+D(28),heading.Bottom+D(2),width-D(56),Math.Max(1,top+height-heading.Bottom-D(18)));
        TextRenderer.DrawText(g,Detail,bodyFont,bodyBounds,muted,flags & ~TextFormatFlags.VerticalCenter);
    }
}
