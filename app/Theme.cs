using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;

internal static class Theme
{
    internal static readonly Color Night=Color.FromArgb(16,18,31), Card=Color.FromArgb(25,28,47),
        Device=Color.FromArgb(31,35,59), Field=Color.FromArgb(17,20,37),
        Line=Color.FromArgb(53,61,92), Muted=Color.FromArgb(169,177,209),
        Text=Color.FromArgb(245,245,255), Accent=Color.FromArgb(166,159,255), OnAccent=Color.FromArgb(24,18,55),
        Button=Color.FromArgb(39,44,73), Selected=Color.FromArgb(62,54,112), Danger=Color.FromArgb(102,45,49),
        Hover=Color.FromArgb(54,63,103), Ready=Color.FromArgb(151,221,176), Error=Color.FromArgb(255,163,153),
        Viewer=Color.FromArgb(11,13,13);

    // Neutral graphite palette for the session settings popover only.
    internal static readonly Color GraphitePanel=Color.FromArgb(24,25,28),
        GraphiteButton=Color.FromArgb(37,39,44),GraphiteHover=Color.FromArgb(48,50,56),
        GraphiteLine=Color.FromArgb(62,64,70),GraphiteText=Color.FromArgb(242,243,245),
        GraphiteMuted=Color.FromArgb(178,181,190),GraphiteSelected=Color.FromArgb(45,37,57),
        GraphiteAccent=Color.FromArgb(193,159,255),GraphiteReady=Color.FromArgb(143,222,180);

    internal static GraphicsPath Round(Rectangle r,int radius)
    {
        var path=new GraphicsPath();
        int diameter=Math.Max(1,Math.Min(radius*2,Math.Min(r.Width,r.Height)));
        path.AddArc(r.Left,r.Top,diameter,diameter,180,90);
        path.AddArc(r.Right-diameter,r.Top,diameter,diameter,270,90);
        path.AddArc(r.Right-diameter,r.Bottom-diameter,diameter,diameter,0,90);
        path.AddArc(r.Left,r.Bottom-diameter,diameter,diameter,90,90);
        path.CloseFigure();
        return path;
    }

    internal static Label Caption(string text,float size=10,bool bold=false)=>new(){
        Text=text,AutoSize=true,ForeColor=bold?Text:Muted,BackColor=Color.Transparent,
        Font=new Font(bold?"Segoe UI Semibold":"Segoe UI",size),Margin=new Padding(0,0,0,6)
    };

    internal static void StyleMenu(ToolStripDropDown menu,bool graphite=false)
    {
        if(SystemInformation.HighContrast)return;
        menu.ForeColor=graphite?GraphiteText:Text;
        menu.Renderer=new ToolStripProfessionalRenderer(new MenuPalette(graphite));
    }

    sealed class MenuPalette(bool graphite) : ProfessionalColorTable
    {
        Color Background=>graphite?GraphitePanel:Card;
        Color Edge=>graphite?GraphiteLine:Line;
        public override Color ToolStripDropDownBackground=>Background;
        public override Color ImageMarginGradientBegin=>Background;
        public override Color ImageMarginGradientMiddle=>Background;
        public override Color ImageMarginGradientEnd=>Background;
        public override Color MenuItemSelected=>graphite?GraphiteHover:Hover;
        public override Color MenuItemBorder=>Edge;
        public override Color MenuBorder=>Edge;
        public override Color SeparatorDark=>Edge;
        public override Color SeparatorLight=>Edge;
    }

    internal static Surface Input(TextBox box,string label)
    {
        box.BorderStyle=BorderStyle.None;
        box.Font=new Font("Segoe UI",11);
        box.BackColor=Field;
        box.ForeColor=Text;
        box.Dock=DockStyle.Fill;
        box.AccessibleName=label;
        box.Margin=Padding.Empty;

        var shell=new Surface(1){
            BackColor=Field,Padding=new Padding(13,10,13,10),Margin=new Padding(0,0,0,13)
        };
        shell.Controls.Add(box,0,0);
        shell.Click+=(_,_)=>box.Focus();
        box.Enter+=(_,_)=>shell.Invalidate();
        box.Leave+=(_,_)=>shell.Invalidate();
        return shell;
    }
}

internal sealed class Surface : TableLayoutPanel
{
    internal int CornerRadius=13;
    internal Color GradientEnd;
    internal Color BorderTint;
    internal bool NeonEdge;
    internal double NeonPulse;

    // Draw the same gradient in nested controls, not a rectangular solid
    // approximation of the parent card's background.
    internal static bool PaintParentInterior(Graphics g,Control owner){
        int x=owner.Left,y=owner.Top;
        for(Control? p=owner.Parent;p!=null;p=p.Parent){
            if(p is Surface surface){
                if(surface.Width<2||surface.Height<2)return false;
                using Brush brush=surface.GradientEnd.IsEmpty||SystemInformation.HighContrast?
                    new SolidBrush(surface.BackColor):new LinearGradientBrush(new Rectangle(-x,-y,surface.Width,surface.Height),
                    surface.BackColor,surface.GradientEnd,55f);
                g.FillRectangle(brush,owner.ClientRectangle);
                return true;
            }
            if(p.BackColor.A==255)return false;
            x+=p.Left;y+=p.Top;
        }
        return false;
    }

    internal Surface(int columns)
    {
        DoubleBuffered=true;
        Dock=DockStyle.Top;
        AutoSize=true;
        AutoSizeMode=AutoSizeMode.GrowAndShrink;
        ColumnCount=columns;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        if(columns==2)ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        BackColor=Theme.Card;
        Padding=new Padding(16,12,16,12);
        Margin=new Padding(0,0,0,12);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if(Width<2||Height<2)return;
        var g=e.Graphics;
        if(!PaintParentInterior(g,this)&&!HomeBackgroundLayout.PaintBackdrop(g,this))
            g.Clear(Parent is {BackColor.A:255} parent?parent.BackColor:Theme.Night);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        using var shape=Theme.Round(new Rectangle(1,1,Math.Max(1,Width-2),Math.Max(1,Height-2)),BackColor==Theme.Field?9:CornerRadius);
        bool themed=!SystemInformation.HighContrast;
        using Brush fill=GradientEnd.IsEmpty||!themed?new SolidBrush(BackColor):
            new LinearGradientBrush(ClientRectangle,BackColor,GradientEnd,55f);
        using var border=new Pen(ContainsFocus&&BackColor==Theme.Field?Theme.Accent:
            themed&&!BorderTint.IsEmpty?BorderTint:Theme.Line);
        g.FillPath(fill,shape);
        if(NeonEdge&&themed&&Width>8&&Height>8){
            using var glowPath=Theme.Round(new Rectangle(2,2,Width-5,Height-5),Math.Max(5,CornerRadius-2));
            using var glow=new Pen(Color.FromArgb(32+(int)(NeonPulse*30),139,92,246),3);
            g.DrawPath(glow,glowPath);
            using var edgeBrush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(166,99,238),Color.FromArgb(86,123,214),35f);
            using var edge=new Pen(edgeBrush,1.1f);
            g.DrawPath(edge,shape);
        }else g.DrawPath(border,shape);
    }
}

internal enum ButtonGlyph { None, Copy, Check, Fullscreen, Monitor, Update, Home, History, Info, Sliders, More, Disconnect, Pointer, Folder, Audio, Display, Keyboard, Power, Minimize }

internal sealed class BufferedLayoutPanel : TableLayoutPanel
{
    internal bool SessionGlass,HomeFooter;
    internal BufferedLayoutPanel(){
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        DoubleBuffered=true;
    }
    protected override void OnPaintBackground(PaintEventArgs e){
        if(HomeFooter&&Width>4&&Height>4&&!SystemInformation.HighContrast){
            var surface=e.Graphics;
            if(!HomeBackgroundLayout.PaintBackdrop(surface,this))surface.Clear(BackColor);
            surface.SmoothingMode=SmoothingMode.AntiAlias;
            surface.PixelOffsetMode=PixelOffsetMode.HighQuality;
            using var outline=Theme.Round(new Rectangle(1,1,Width-2,Height-2),LogicalToDeviceUnits(14));
            using var footerFill=new SolidBrush(BackColor);surface.FillPath(footerFill,outline);
            using var edge=new Pen(Color.FromArgb(67,66,108));surface.DrawPath(edge,outline);
            return;
        }
        base.OnPaintBackground(e);
        if(!SessionGlass||SystemInformation.HighContrast||Width<5||Height<5)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int radius=LogicalToDeviceUnits(Width>=LogicalToDeviceUnits(1450)?24:18);
        using var shape=Theme.Round(new Rectangle(1,1,Width-3,Height-3),radius);
        using var fill=new LinearGradientBrush(ClientRectangle,Color.FromArgb(28,12,48),Color.FromArgb(9,14,30),0f);
        fill.InterpolationColors=new ColorBlend{Colors=[Color.FromArgb(31,12,55),Color.FromArgb(11,14,31),
            Color.FromArgb(10,22,44),Color.FromArgb(29,12,41)],Positions=[0f,.28f,.72f,1f]};
        g.FillPath(fill,shape);
        var saved=g.Save();g.SetClip(shape);
        // Subtle violet and electric-blue ribbons along the lower edge.
        using(var ribbon=new GraphicsPath()){
            ribbon.AddBezier(0,Height-7,Width*.12f,Height-43,Width*.16f,Height+14,Width*.30f,Height-3);
            ribbon.AddLine(Width*.30f,Height-3,Width*.30f,Height);
            ribbon.AddLine(Width*.30f,Height,0,Height);ribbon.CloseFigure();
            using var brush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(175,97,20,230),Color.FromArgb(0,80,40,220),0f);
            g.FillPath(brush,ribbon);
        }
        using(var ribbon=new GraphicsPath()){
            ribbon.AddBezier(Width*.40f,Height,Width*.52f,Height-36,Width*.62f,Height+7,Width*.79f,Height-4);
            ribbon.AddLine(Width*.79f,Height-4,Width*.79f,Height);
            ribbon.AddLine(Width*.79f,Height,Width*.40f,Height);ribbon.CloseFigure();
            using var brush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(80,57,30,235),Color.FromArgb(160,0,169,255),0f);
            g.FillPath(brush,ribbon);
        }
        using var glow=new LinearGradientBrush(ClientRectangle,Color.FromArgb(190,51,255),Color.FromArgb(255,45,165),0f);
        glow.InterpolationColors=new ColorBlend{Colors=[Color.FromArgb(205,61,255),Color.FromArgb(115,79,255),
            Color.FromArgb(28,182,255),Color.FromArgb(90,107,255),Color.FromArgb(255,51,178)],Positions=[0f,.25f,.53f,.78f,1f]};
        using(var halo=new Pen(Color.FromArgb(85,119,63,255),LogicalToDeviceUnits(5)))g.DrawPath(halo,shape);
        using(var line=new Pen(glow,LogicalToDeviceUnits(2)))g.DrawPath(line,shape);
        using(var divider=new Pen(Color.FromArgb(88,144,157,220))){
            foreach(int column in new[]{0,1,2,3,4}){
                if(GetControlFromPosition(column,0) is not {Visible:true} child||child.Width<1)continue;
                int x=child.Right+LogicalToDeviceUnits(3);
                if(x>Width-LogicalToDeviceUnits(14))continue;
                g.DrawLine(divider,x,LogicalToDeviceUnits(12),x,Height-LogicalToDeviceUnits(12));
            }
        }
        g.Restore(saved);
    }
}

internal sealed class ActionButton : Button
{
    internal bool Quiet;
    internal bool VioletAccent;
    internal bool HomePrimary;
    internal bool SessionGlass,SessionDanger,SessionIconLabel;
    internal float PressAmount=>pressAmount;
    internal float ClickGlow=>clickGlow;
    float pressAmount,pressFrom,pressTo,clickGlow;
    long pressStarted,clickStarted;
    Point clickOrigin;
    internal double HomeLight;
    internal readonly UpdateProgressMotion ProgressMotion;
    internal bool ShowsUpdateProgress=>ProgressMotion.Active;
    internal int? UpdatePercent=>ProgressMotion.Percent;
    internal void SetUpdateIndicator(bool active,int? percent=null)=>ProgressMotion.Set(active,percent);

    internal string? SecondaryText;
    internal MenuSymbol LeadingSymbol;
    internal bool StatusPill;
    internal bool GraphiteStyle;
    internal bool SettingsNavStyle;
    internal static readonly Color SettingsNavBackground=Color.FromArgb(16,18,34),
        SettingsNavHover=Color.FromArgb(30,34,51),SettingsNavBorder=Color.FromArgb(52,58,82);
    ButtonGlyph glyph;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ButtonGlyph Glyph
    {
        get=>glyph;
        set{glyph=value;Invalidate();}
    }
    const int HoverDurationMs=130;
    bool pressed;
    System.Windows.Forms.Timer? hoverTimer;
    float hoverAmount,hoverFrom,hoverTo;
    long hoverStarted;
    internal float HoverAmount=>hoverAmount;

    internal ActionButton()
    {
        ProgressMotion=new UpdateProgressMotion(this);
        DoubleBuffered=true;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        BackColor=Theme.Button;
        ForeColor=Theme.Text;
        Cursor=Cursors.Hand;
        Padding=new Padding(10,4,10,4);
        MinimumSize=new Size(0,34);
    }

    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);SetHover(Enabled);}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);SetHover(false);}

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if(!Enabled)ResetHover();
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if(!Visible)ResetHover();
        ProgressMotion?.RefreshVisibility();
    }

    bool MotionEnabled=>!SystemInformation.HighContrast&&RemotePointer.ClientAnimationsEnabled()!=false;
    void StartInteractionTimer(){
        if(hoverTimer==null){
            hoverTimer=new System.Windows.Forms.Timer{Interval=15};
            hoverTimer.Tick+=(_,_)=>AdvanceHover();
        }
        hoverTimer.Start();
    }
    void SetPress(bool down){
        if(!Enabled||!Visible)down=false;
        if(!down&&pressTo==0&&pressAmount==0)return;
        if(hoverTimer?.Enabled==true)AdvanceHover();
        pressFrom=pressAmount;pressTo=down?1:0;pressStarted=Stopwatch.GetTimestamp();
        if(MotionEnabled)StartInteractionTimer();
        else{pressAmount=pressTo;Invalidate();}
    }
    void SetHover(bool isHovered)
    {
        float target=isHovered?1:0;
        if(target==hoverTo)return;
        if(hoverTimer?.Enabled==true)AdvanceHover();
        hoverFrom=hoverAmount;
        hoverTo=target;
        hoverStarted=Stopwatch.GetTimestamp();
        if(!MotionEnabled){
            hoverAmount=target;
            Invalidate();
            return;
        }

        StartInteractionTimer();
    }

    void AdvanceHover()
    {
        float t=Math.Clamp((float)(Stopwatch.GetElapsedTime(hoverStarted).TotalMilliseconds/HoverDurationMs),0,1);
        hoverAmount=hoverFrom+(hoverTo-hoverFrom)*t*t*(3-2*t);
        float p=Math.Clamp((float)(Stopwatch.GetElapsedTime(pressStarted).TotalMilliseconds/95),0,1);
        pressAmount=pressFrom+(pressTo-pressFrom)*p*p*(3-2*p);
        if(clickStarted!=0){
            float q=Math.Clamp((float)(Stopwatch.GetElapsedTime(clickStarted).TotalMilliseconds/300),0,1);
            clickGlow=1-q;
            if(q>=1)clickStarted=0;
        }
        if(t>=1&&p>=1&&clickStarted==0)hoverTimer?.Stop();
        Invalidate();
    }

    void ResetHover()
    {
        hoverTimer?.Stop();
        hoverAmount=hoverFrom=hoverTo=0;
        pressed=false;pressAmount=pressFrom=pressTo=clickGlow=0;clickStarted=0;
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){
            hoverTimer?.Dispose();
            hoverTimer=null;
            ProgressMotion.Dispose();
        }
        base.Dispose(disposing);
    }

    static Color Blend(Color from,Color to,float t)=>Color.FromArgb(
        (int)Math.Round(from.R+(to.R-from.R)*t),
        (int)Math.Round(from.G+(to.G-from.G)*t),
        (int)Math.Round(from.B+(to.B-from.B)*t));
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);pressed=e.Button==MouseButtons.Left&&Enabled;
        if(pressed){clickOrigin=e.Location;SetPress(true);}
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;SetPress(false);base.OnMouseUp(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){pressed=false;SetPress(false);base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnClick(EventArgs e){
        if(Enabled&&Visible&&MotionEnabled){
            if(!ClientRectangle.Contains(clickOrigin)||!ClientRectangle.Contains(PointToClient(Cursor.Position)))
                clickOrigin=new Point(Width/2,Height/2);
            clickStarted=Stopwatch.GetTimestamp();clickGlow=1;StartInteractionTimer();
            Invalidate();
        }
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if(Width<3||Height<3)return;
        if(SystemInformation.HighContrast){
            base.OnPaint(e);
            return;
        }
        var g=e.Graphics;
        // Transparent has RGB 255,255,255. Interpolating it as an opaque
        // color causes a white flash. Resolve a real opaque surface first.
        Color background=Theme.Night;
        for(Control? parent=Parent;parent!=null;parent=parent.Parent){
            if(parent.BackColor.A==255){background=parent.BackColor;break;}
        }
        if(SettingsNavStyle)background=SettingsNavBackground;
        if(SettingsNavStyle||(!Surface.PaintParentInterior(g,this)&&
            !(Parent is HomeBackgroundLayout&&HomeBackgroundLayout.PaintBackdrop(g,this))))
            g.Clear(background);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        float hover=Enabled?hoverAmount:0;
        bool primary=BackColor==Theme.Accent;
        bool selected=BackColor==(GraphiteStyle?Theme.GraphiteSelected:Theme.Selected);
        Color accent=GraphiteStyle?Theme.GraphiteAccent:Theme.Accent;
        Color muted=GraphiteStyle?Theme.GraphiteMuted:Theme.Muted;
        Color edge=GraphiteStyle?Theme.GraphiteLine:Theme.Line;
        var fillColor=Quiet?background:BackColor;
        if(!Enabled&&!Quiet&&!StatusPill)fillColor=HomePrimary?Color.FromArgb(43,37,77):GraphiteStyle?Theme.GraphitePanel:Theme.Card;
        else if(Enabled){
            var highlight=primary?Color.FromArgb(192,187,255):selected?
                (GraphiteStyle?Color.FromArgb(59,47,75):Color.FromArgb(85,77,151)):
                (SettingsNavStyle?SettingsNavHover:GraphiteStyle?Theme.GraphiteHover:Theme.Hover);
            fillColor=Blend(fillColor,highlight,hover);
            if(pressed&&hover>0)fillColor=ControlPaint.Dark(fillColor,.10f);
        }

        int inset=1+(int)Math.Round(pressAmount);
        using var shape=Theme.Round(new Rectangle(inset,inset,Math.Max(1,Width-2*inset),Math.Max(1,Height-2*inset)),
            StatusPill?Height/2:HomePrimary||SessionGlass?13:10);
        if(!Quiet||hover>0){
            using Brush fill=SessionGlass&&Enabled
                ? new LinearGradientBrush(ClientRectangle,
                    SessionDanger?Blend(Color.FromArgb(99,28,63),Color.FromArgb(145,43,79),hover):
                        Blend(selected?Color.FromArgb(83,48,159):Color.FromArgb(40,47,83),Color.FromArgb(89,76,151),hover),
                    SessionDanger?Color.FromArgb(62,23,45):selected?Color.FromArgb(48,35,111):Color.FromArgb(23,28,53),35f)
                : HomePrimary&&Enabled
                ? new LinearGradientBrush(ClientRectangle,
                    Blend(Color.FromArgb(175,56,236),Color.FromArgb(204,91,255),hover),
                    Blend(Color.FromArgb(71,53,218),Color.FromArgb(97,80,245),hover),0f)
                : VioletAccent&&Enabled
                ? new LinearGradientBrush(ClientRectangle,
                    Blend(Color.FromArgb(147,75,231),Color.FromArgb(169,107,247),hover),
                    Color.FromArgb(78,36,173),18f)
                : new SolidBrush(fillColor);
            g.FillPath(fill,shape);
            if(HomePrimary&&Enabled){
                if(HomeLight>0){
                    var saved=g.Save();g.SetClip(shape);
                    using var sheen=new LinearGradientBrush(ClientRectangle,Color.Transparent,Color.Transparent,0f);
                    float center=(float)(.12+HomeLight*.76);
                    sheen.InterpolationColors=new ColorBlend{
                        Colors=[Color.Transparent,Color.Transparent,Color.FromArgb(38,255,255,255),Color.Transparent,Color.Transparent],
                        Positions=[0f,Math.Max(.001f,center-.12f),center,Math.Min(.999f,center+.12f),1f]};
                    g.FillRectangle(sheen,ClientRectangle);g.Restore(saved);
                }
                using var edgeBrush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(233,170,255),Color.FromArgb(142,157,255),0f);
                using var edgePen=new Pen(edgeBrush,1.3f);
                g.DrawPath(edgePen,shape);
            }
        }
        if(Enabled&&(pressAmount>0||clickGlow>0)){
            var saved=g.Save();g.SetClip(shape);
            if(pressAmount>0){
                using var shade=new SolidBrush(Color.FromArgb((int)(32*pressAmount),0,0,0));g.FillPath(shade,shape);
            }
            if(clickGlow>0){
                float radius=Math.Max(8,Math.Max(Width,Height)*(1.15f-.85f*clickGlow));
                using var ripple=new GraphicsPath();
                ripple.AddEllipse(clickOrigin.X-radius,clickOrigin.Y-radius,radius*2,radius*2);
                using var light=new PathGradientBrush(ripple){
                    CenterColor=Color.FromArgb((int)(70*clickGlow),230,208,255),
                    SurroundColors=[Color.FromArgb(0,230,208,255)]};
                g.FillPath(light,ripple);
            }
            g.Restore(saved);
        }
        if(Focused&&ShowFocusCues||!Quiet&&!primary||SettingsNavStyle&&Enabled&&hover>0){
            Color line=Focused&&ShowFocusCues||selected?accent:
                SettingsNavStyle&&Quiet?Blend(background,SettingsNavBorder,hover):Blend(edge,accent,hover*.35f);
            if(SessionGlass&&Enabled)line=SessionDanger?Blend(Color.FromArgb(198,72,124),Color.FromArgb(255,154,190),hover):
                selected?Color.FromArgb(224,144,255):Blend(Color.FromArgb(83,88,146),Color.FromArgb(175,144,255),hover);
            if(SessionGlass&&Enabled&&selected){
                using var halo=new Pen(Color.FromArgb(100,180,69,255),3f);
                g.DrawPath(halo,shape);
            }
            using var border=new Pen(line);
            g.DrawPath(border,shape);
        }
        Color ink=Enabled?(primary&&!VioletAccent?Theme.OnAccent:ForeColor):StatusPill?ForeColor:muted;
        if(ShowsUpdateProgress){
            int pad=LogicalToDeviceUnits(5),height=LogicalToDeviceUnits(5);
            var track=new Rectangle(pad,Height-height-LogicalToDeviceUnits(6),Math.Max(1,Width-pad*2),height);
            string progressText=Name=="RemoteAppUpdate"?(UpdatePercent is int pct?
                (Text.StartsWith("Εγκατάσταση",StringComparison.Ordinal)&&Width>=LogicalToDeviceUnits(125)?Text:$"{pct}%"):"…"):Text;
            TextRenderer.DrawText(g,progressText,Font,new Rectangle(pad,1,Math.Max(1,Width-pad*2),Math.Max(1,track.Top-2)),
                Theme.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            ProgressMotion.Draw(g,track);
            return;
        }
        if(glyph==ButtonGlyph.None&&SecondaryText is {Length:>0} subtitle){
            int left=LeadingSymbol==MenuSymbol.None?10:32;
            if(LeadingSymbol!=MenuSymbol.None)MenuSymbols.Draw(g,LeadingSymbol,new Rectangle(9,(Height-16)/2,16,16),selected?accent:muted);
            var titleRect=new Rectangle(left,2,Math.Max(1,Width-left-7),Math.Max(1,Height/2));
            TextRenderer.DrawText(g,Text,Font,titleRect,ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            using var small=new Font(Font.FontFamily,8f);
            TextRenderer.DrawText(g,subtitle,small,new Rectangle(left,Height/2,Math.Max(1,Width-left-7),Math.Max(1,Height/2-2)),
                muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }else if(glyph==ButtonGlyph.None&&LeadingSymbol!=MenuSymbol.None){
            int icon=LogicalToDeviceUnits(18),left=LogicalToDeviceUnits(12);
            MenuSymbols.Draw(g,LeadingSymbol,new Rectangle(left,(Height-icon)/2,icon,icon),selected?accent:ink);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(left+icon+LogicalToDeviceUnits(8),0,
                Math.Max(1,Width-left-icon-LogicalToDeviceUnits(12)),Height),ink,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }else if(glyph==ButtonGlyph.None)
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,ink,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        else if(glyph is ButtonGlyph.Home or ButtonGlyph.History or ButtonGlyph.Info)DrawNavigation(g,ink);
        else DrawGlyph(g,ink);
    }

    void DrawNavigation(Graphics graphics,Color ink)
    {
        int iconSize=LogicalToDeviceUnits(16),left=LogicalToDeviceUnits(12);
        var state=graphics.Save();
        graphics.TranslateTransform(left,(Height-iconSize)/2);
        graphics.ScaleTransform(iconSize/16f,iconSize/16f);
        using var stroke=new Pen(ink,1.35f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        if(glyph==ButtonGlyph.Home){
            graphics.DrawLines(stroke,[new Point(1,7),new Point(8,1),new Point(15,7)]);
            graphics.DrawLines(stroke,[new Point(3,6),new Point(3,14),new Point(6,14),new Point(6,10),new Point(10,10),
                new Point(10,14),new Point(13,14),new Point(13,6)]);
        }else{
            graphics.DrawEllipse(stroke,1,1,14,14);
            if(glyph==ButtonGlyph.History)graphics.DrawLines(stroke,[new Point(8,4),new Point(8,8),new Point(11,10)]);
            else{
                graphics.DrawLine(stroke,8,7,8,11);
                graphics.DrawLine(stroke,8,4.5f,8,4.8f);
            }
        }
        graphics.Restore(state);
        int textLeft=left+iconSize+LogicalToDeviceUnits(8);
        var bounds=Rectangle.FromLTRB(textLeft,0,Math.Max(textLeft,Width-LogicalToDeviceUnits(4)),Height);
        TextRenderer.DrawText(graphics,Text,Font,bounds,ink,
            TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|
            TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
    }
    void DrawGlyph(Graphics graphics,Color ink)
    {
        if(glyph==ButtonGlyph.Monitor){
            int width=LogicalToDeviceUnits(23),height=LogicalToDeviceUnits(17);
            var display=new Rectangle((Width-width)/2,(Height-height-LogicalToDeviceUnits(4))/2,width,height);
            using var outline=Theme.Round(display,LogicalToDeviceUnits(2));
            using var strokeMonitor=new Pen(BackColor==(GraphiteStyle?Theme.GraphiteSelected:Theme.Selected)?
                (GraphiteStyle?Theme.GraphiteAccent:Theme.Accent):ink,1.3f){
                StartCap=LineCap.Round,EndCap=LineCap.Round
            };
            graphics.DrawPath(strokeMonitor,outline);
            int center=display.Left+width/2,stand=display.Bottom+LogicalToDeviceUnits(4);
            graphics.DrawLine(strokeMonitor,center,display.Bottom,center,stand);
            graphics.DrawLine(strokeMonitor,center-LogicalToDeviceUnits(5),stand,center+LogicalToDeviceUnits(5),stand);
            TextRenderer.DrawText(graphics,Text,Font,display,ink,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
            return;
        }
        int x=(Width-16)/2,y=SessionIconLabel?LogicalToDeviceUnits(7):(Height-16)/2;
        if(SessionIconLabel)
            TextRenderer.DrawText(graphics,Text,Font,new Rectangle(2,y+20,Math.Max(1,Width-4),Math.Max(1,Height-y-22)),ink,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        using var stroke=new Pen(ink,1.5f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        if(glyph==ButtonGlyph.Pointer){
            graphics.DrawLines(stroke,[new(x+3,y+1),new(x+3,y+14),new(x+7,y+10),new(x+11,y+15),new(x+14,y+13),new(x+10,y+8),new(x+15,y+7),new(x+3,y+1)]);
        }else if(glyph==ButtonGlyph.Folder){
            graphics.DrawLines(stroke,[new(x+1,y+4),new(x+1,y+2),new(x+7,y+2),new(x+9,y+5),new(x+15,y+5)]);
            graphics.DrawPolygon(stroke,[new(x+1,y+5),new(x+15,y+5),new(x+13,y+14),new(x+1,y+14)]);
        }else if(glyph==ButtonGlyph.Audio){
            graphics.DrawPolygon(stroke,[new(x+1,y+5),new(x+5,y+5),new(x+9,y+2),new(x+9,y+14),new(x+5,y+11),new(x+1,y+11)]);
            graphics.DrawArc(stroke,x+8,y+4,7,8,-70,140);
        }else if(glyph==ButtonGlyph.Display){
            graphics.DrawRectangle(stroke,x+1,y+1,14,10);
            graphics.DrawLine(stroke,x+8,y+11,x+8,y+15);
            graphics.DrawLine(stroke,x+4,y+15,x+12,y+15);
        }else if(glyph==ButtonGlyph.Keyboard){
            graphics.DrawRectangle(stroke,x+1,y+3,14,10);
            for(int row=0;row<2;row++)for(int col=0;col<4;col++)
                graphics.DrawLine(stroke,x+3+col*3,y+6+row*3,x+4+col*3,y+6+row*3);
        }else if(glyph==ButtonGlyph.Power){
            graphics.DrawArc(stroke,x+1,y+2,14,13,-55,290);
            graphics.DrawLine(stroke,x+8,y,x+8,y+7);
        }else if(glyph==ButtonGlyph.Minimize){
            graphics.DrawLine(stroke,x+2,y+8,x+14,y+8);
        }else if(glyph==ButtonGlyph.Check){
            graphics.DrawLines(stroke,new Point[]{new(x+2,y+8),new(x+6,y+12),new(x+14,y+3)});
        }else if(glyph==ButtonGlyph.Fullscreen){
            graphics.DrawLines(stroke,[new(x+1,y+5),new(x+1,y+1),new(x+5,y+1)]);
            graphics.DrawLines(stroke,[new(x+11,y+1),new(x+15,y+1),new(x+15,y+5)]);
            graphics.DrawLines(stroke,[new(x+1,y+11),new(x+1,y+15),new(x+5,y+15)]);
            graphics.DrawLines(stroke,[new(x+11,y+15),new(x+15,y+15),new(x+15,y+11)]);
        }else if(glyph==ButtonGlyph.Sliders){
            for(int i=0;i<3;i++){
                int yy=y+3+i*5,xx=x+(i==1?10:5);
                graphics.DrawLine(stroke,x+1,yy,x+15,yy);
                using var knob=new SolidBrush(BackColor);
                graphics.FillEllipse(knob,xx-2,yy-2,4,4);
                graphics.DrawEllipse(stroke,xx-2,yy-2,4,4);
            }
        }else if(glyph==ButtonGlyph.More){
            using var dot=new SolidBrush(ink);
            for(int i=0;i<3;i++)graphics.FillEllipse(dot,x+1+i*6,y+6,3,3);
        }else if(glyph==ButtonGlyph.Disconnect){
            bool withText=Width>=LogicalToDeviceUnits(100);
            if(withText)x=LogicalToDeviceUnits(9);
            graphics.DrawLine(stroke,x+3,y+3,x+13,y+13);
            graphics.DrawLine(stroke,x+13,y+3,x+3,y+13);
            if(withText)TextRenderer.DrawText(graphics,Text,Font,
                new Rectangle(x+LogicalToDeviceUnits(18),0,Math.Max(1,Width-x-LogicalToDeviceUnits(22)),Height),ink,
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }else if(glyph==ButtonGlyph.Update){
            graphics.DrawArc(stroke,x+2,y+2,12,12,200,140);
            graphics.DrawLines(stroke,[new(x+14,y+2),new(x+14,y+6),new(x+10,y+6)]);
            graphics.DrawArc(stroke,x+2,y+2,12,12,20,140);
            graphics.DrawLines(stroke,[new(x+2,y+14),new(x+2,y+10),new(x+6,y+10)]);
        }else{
            graphics.DrawLines(stroke,new Point[]{new(x+1,y+11),new(x+1,y+1),new(x+11,y+1)});
            using var front=Theme.Round(new Rectangle(x+5,y+5,10,10),2);
            graphics.DrawPath(stroke,front);
        }
    }
}

internal sealed class ConnectionStatusLabel : Label
{
    internal Color DotColor;
    internal bool WrapText;
    internal ConnectionStatusLabel()=>Padding=new Padding(17,0,0,0);

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var dot=new SolidBrush(DotColor.IsEmpty||SystemInformation.HighContrast?ForeColor:DotColor);
        e.Graphics.FillEllipse(dot,1,Math.Max(2,(Font.Height-6)/2),6,6);
        if(!WrapText){
            base.OnPaint(e);
            return;
        }

        var textBounds=new Rectangle(Padding.Left,Padding.Top,
            Math.Max(0,ClientSize.Width-Padding.Horizontal),Math.Max(0,ClientSize.Height-Padding.Vertical));
        TextRenderer.DrawText(e.Graphics,Text,Font,textBounds,ForeColor,
            TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
    }
}

internal sealed class FlameMark : Control
{
    internal static readonly Icon AppIcon=LoadIcon();
    static Icon LoadIcon(){
        using var stream=typeof(FlameMark).Assembly.GetManifestResourceStream("FlameSupport.Icon");
        if(stream==null)return SystemIcons.Application;
        using var original=new Icon(stream,64,64);
        return (Icon)original.Clone();
    }
    public FlameMark(){Size=new Size(34,34);Margin=new Padding(0,1,9,0);DoubleBuffered=true;}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.DrawIcon(AppIcon,new Rectangle(0,0,Width,Height));
    }
}


internal enum MenuSymbol { None, Auto, Speed, Balance, Quality, Audio, Folder, Shield, Key, Settings, Display, Info }
internal static class MenuSymbols
{
    internal static void Draw(Graphics g,MenuSymbol symbol,Rectangle bounds,Color color){
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(bounds.Left,bounds.Top);
        g.ScaleTransform(bounds.Width/16f,bounds.Height/16f);
        using var pen=new Pen(color,1.35f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        switch(symbol){
            case MenuSymbol.Auto:
                g.DrawArc(pen,2,2,12,12,205,145);g.DrawLines(pen,[new Point(14,2),new Point(14,6),new Point(10,6)]);
                g.DrawArc(pen,2,2,12,12,25,145);g.DrawLines(pen,[new Point(2,14),new Point(2,10),new Point(6,10)]);break;
            case MenuSymbol.Speed:
                g.DrawPolygon(pen,[new Point(9,1),new Point(2,9),new Point(7,9),new Point(6,15),new Point(14,6),new Point(9,6)]);break;
            case MenuSymbol.Balance:
                g.DrawLine(pen,8,2,8,14);g.DrawLine(pen,2,4,14,4);g.DrawLine(pen,5,14,11,14);
                g.DrawLines(pen,[new Point(4,4),new Point(1,10),new Point(7,10),new Point(4,4)]);
                g.DrawLines(pen,[new Point(12,4),new Point(9,10),new Point(15,10),new Point(12,4)]);break;
            case MenuSymbol.Quality:
                g.DrawPolygon(pen,[new Point(8,1),new Point(10,6),new Point(15,8),new Point(10,10),new Point(8,15),new Point(6,10),new Point(1,8),new Point(6,6)]);break;
            case MenuSymbol.Audio:
                g.DrawPolygon(pen,[new Point(1,6),new Point(4,6),new Point(8,2),new Point(8,14),new Point(4,10),new Point(1,10)]);
                g.DrawArc(pen,6,4,7,8,-70,140);g.DrawArc(pen,5,1,11,14,-65,130);break;
            case MenuSymbol.Folder:
                g.DrawPolygon(pen,[new Point(1,3),new Point(6,3),new Point(8,5),new Point(15,5),new Point(15,13),new Point(1,13)]);break;
            case MenuSymbol.Shield:
                g.DrawPolygon(pen,[new Point(8,1),new Point(14,3),new Point(13,10),new Point(8,15),new Point(3,10),new Point(2,3)]);
                g.DrawLines(pen,[new Point(5,8),new Point(7,10),new Point(11,5)]);break;
            case MenuSymbol.Key:
                g.DrawEllipse(pen,7,1,7,7);g.DrawLines(pen,[new Point(8,7),new Point(2,13),new Point(4,15),new Point(6,13),new Point(5,12),new Point(10,8)]);break;
            case MenuSymbol.Settings:
                g.DrawEllipse(pen,5,5,6,6);g.DrawEllipse(pen,2,2,12,12);
                for(int i=0;i<8;i++){double a=i*Math.PI/4;g.DrawLine(pen,8+(float)Math.Cos(a)*6,8+(float)Math.Sin(a)*6,8+(float)Math.Cos(a)*8,8+(float)Math.Sin(a)*8);}break;
            case MenuSymbol.Display:
                g.DrawRectangle(pen,1,2,14,10);g.DrawLine(pen,8,12,8,15);g.DrawLine(pen,5,15,11,15);break;
            case MenuSymbol.Info:
                g.DrawEllipse(pen,1,1,14,14);g.DrawLine(pen,8,7,8,11);g.DrawLine(pen,8,4,8,4.5f);break;
        }
        g.Restore(state);
    }
}
internal sealed class MenuSymbolView(MenuSymbol symbol) : Control
{
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Parent?.BackColor??Theme.Night);
        int size=Math.Min(16,Math.Min(Width,Height));
        if(size>0)MenuSymbols.Draw(e.Graphics,symbol,new Rectangle((Width-size)/2,(Height-size)/2,size,size),Theme.Muted);
    }
}
