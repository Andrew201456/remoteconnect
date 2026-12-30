using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;

internal static class Theme
{
    internal static readonly Color Night=Color.FromArgb(28,28,30), Card=Color.FromArgb(44,44,46),
        Device=Color.FromArgb(58,58,60), Field=Color.FromArgb(28,28,30),
        Line=Color.FromArgb(72,72,74), Muted=Color.FromArgb(152,152,157),
        Text=Color.FromArgb(245,245,247), Accent=Color.FromArgb(10,132,255), OnAccent=Color.White,
        Button=Color.FromArgb(58,58,60), Selected=Color.FromArgb(10,88,168), Danger=Color.FromArgb(78,32,36),
        Hover=Color.FromArgb(72,72,74), Ready=Color.FromArgb(48,209,88), Error=Color.FromArgb(255,69,58),
        Viewer=Color.FromArgb(12,12,14);

    // Session chrome follows the same macOS graphite, not a separate violet set.
    internal static readonly Color SessionRail=Color.FromArgb(28,28,30),
        SessionLine=Line,SessionButtonTop=Color.FromArgb(58,58,60),
        SessionButtonBottom=Color.FromArgb(44,44,46),SessionButtonEdge=Color.FromArgb(72,72,74),
        SessionSelectedTop=Color.FromArgb(10,132,255),SessionSelectedBottom=Color.FromArgb(0,102,204),
        SessionSelectedEdge=Color.FromArgb(120,184,255);

    // Session settings reuse the FlameDesk violet theme instead of a separate gray palette.
    internal static readonly Color GraphitePanel=Card,
        GraphiteButton=Button,GraphiteHover=Hover,GraphiteLine=Line,
        GraphiteText=Text,GraphiteMuted=Muted,GraphiteSelected=Selected,
        GraphiteAccent=Accent,GraphiteReady=Ready;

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
        Color foreground=graphite?GraphiteText:Text;
        menu.ForeColor=foreground;
        menu.BackColor=graphite?GraphitePanel:Card;
        menu.Font=MenuFont;
        menu.Padding=new Padding(6,7,6,7);
        if(menu is ToolStripDropDownMenu dropDownMenu){
            dropDownMenu.ShowImageMargin=false;
            dropDownMenu.ShowCheckMargin=false;
        }
        menu.DropShadowEnabled=true;
        menu.Renderer=new PremiumMenuRenderer(graphite);
        void Round(){RoundMenu(menu);}
        menu.SizeChanged+=(_,_)=>Round();
        menu.Opened+=(_,_)=>Round();
        void StyleItem(object? sender,ToolStripItemEventArgs e){
            e.Item.ForeColor=foreground;
            if(e.Item is ToolStripMenuItem action){
                action.Padding=new Padding(13,9,18,9);
                action.Margin=new Padding(3,2,3,2);
                action.AutoSize=true;
            }else if(e.Item is ToolStripSeparator separator){
                separator.Margin=new Padding(10,5,10,5);
                separator.Padding=Padding.Empty;
            }
        }
        menu.ItemAdded+=StyleItem;
        foreach(ToolStripItem item in menu.Items)StyleItem(menu,new ToolStripItemEventArgs(item));
        menu.Disposed+=(_,_)=>{menu.Region?.Dispose();};
    }

    internal static void StyleIslandMenu(ContextMenuStrip menu){
        if(SystemInformation.HighContrast)return;
        StyleMenu(menu);
        menu.BackColor=Color.FromArgb(28,28,30);
        menu.ForeColor=Color.White;
        menu.Font=new Font("Segoe UI",10f,FontStyle.Regular,GraphicsUnit.Point);
        menu.Padding=new Padding(0,4,0,4);
        menu.ShowImageMargin=false;
        menu.ShowCheckMargin=false;
        menu.Renderer=new IslandMenuRenderer();
        void SizeItems(){
            int widest=LogicalToDeviceUnits(menu,220);
            foreach(ToolStripItem item in menu.Items){
                if(item is ToolStripSeparator)continue;
                int text=TextRenderer.MeasureText(item.Text,menu.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix).Width;
                widest=Math.Max(widest,text+LogicalToDeviceUnits(menu,24));
                item.AutoSize=false;
                item.Height=LogicalToDeviceUnits(menu,36);
                item.Margin=Padding.Empty;
                item.Padding=new Padding(LogicalToDeviceUnits(menu,12),0,LogicalToDeviceUnits(menu,12),0);
                item.ForeColor=Color.White;
            }
            foreach(ToolStripItem item in menu.Items)
                if(item is not ToolStripSeparator)item.Width=widest;
        }
        menu.Opening+=(_,_)=>SizeItems();
        SizeItems();
    }

    static int LogicalToDeviceUnits(Control control,int value)=>control.LogicalToDeviceUnits(value);

    sealed class IslandMenuRenderer : ToolStripProfessionalRenderer{
        internal IslandMenuRenderer():base(new MenuPalette(true)){RoundedEdges=false;}
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
            e.Graphics.Clear(Color.FromArgb(28,28,30));
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
            var r=e.ToolStrip.ClientRectangle;
            if(r.Width<4||r.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var shape=Round(new Rectangle(0,0,r.Width-1,r.Height-1),12);
            using var pen=new Pen(Color.FromArgb(20,255,255,255));
            e.Graphics.DrawPath(pen,shape);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            if(!e.Item.Enabled||!e.Item.Selected)return;
            var r=new Rectangle(4,0,Math.Max(1,e.Item.Width-8),e.Item.Height);
            using var brush=new SolidBrush(Color.FromArgb(20,255,255,255));
            e.Graphics.FillRectangle(brush,r);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
            int y=e.Item.ContentRectangle.Top+e.Item.ContentRectangle.Height/2;
            using var pen=new Pen(Color.FromArgb(31,255,255,255));
            e.Graphics.DrawLine(pen,12,y,Math.Max(12,e.Item.Width-12),y);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            e.TextColor=e.Item.Enabled?Color.White:Color.FromArgb(142,142,147);
            e.TextRectangle=new Rectangle(12,0,Math.Max(1,e.Item.Width-24),e.Item.Height);
            e.TextFormat|=TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
            base.OnRenderItemText(e);
        }
    }

    static readonly Font MenuFont=new("Segoe UI",10f,FontStyle.Regular,GraphicsUnit.Point);
    static void RoundMenu(ToolStripDropDown menu)
    {
        if(menu.Width<12||menu.Height<12)return;
        using var shape=Round(new Rectangle(0,0,menu.Width,menu.Height),13);
        var previous=menu.Region;
        menu.Region=new Region(shape);
        previous?.Dispose();
    }

    sealed class PremiumMenuRenderer : ToolStripProfessionalRenderer
    {
        readonly Color background,edge;
        internal PremiumMenuRenderer(bool graphite):base(new MenuPalette(graphite))
        {
            RoundedEdges=false;
            background=graphite?GraphitePanel:Card;
            edge=graphite?GraphiteLine:Line;
        }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            var r=e.ToolStrip.ClientRectangle;
            if(r.Width<2||r.Height<2)return;
            using var brush=new LinearGradientBrush(r,ControlPaint.Light(background,.045f),background,70f);
            e.Graphics.FillRectangle(brush,r);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r=e.ToolStrip.ClientRectangle;
            if(r.Width<4||r.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var shape=Round(new Rectangle(1,1,r.Width-3,r.Height-3),13);
            using var pen=new Pen(edge);
            e.Graphics.DrawPath(pen,shape);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if(!e.Item.Enabled||!e.Item.Selected)return;
            var r=new Rectangle(5,2,e.Item.Width-10,e.Item.Height-4);
            if(r.Width<4||r.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var shape=Round(r,8);
            using var brush=new LinearGradientBrush(r,Color.FromArgb(75,61,113),Color.FromArgb(61,49,94),35f);
            e.Graphics.FillPath(brush,shape);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y=e.Item.ContentRectangle.Top+e.Item.ContentRectangle.Height/2;
            using var pen=new Pen(Theme.Line);
            e.Graphics.DrawLine(pen,12,y,Math.Max(12,e.Item.Width-12),y);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor=e.Item.Enabled?Text:Color.FromArgb(166,163,187);
            base.OnRenderItemText(e);
        }
    }

    // Keep the native ToolStrip interaction model (keyboard, checked state and dismissal).
    internal static void StyleTray(ContextMenuStrip menu){
        if(SystemInformation.HighContrast)return;
        menu.BackColor=Theme.Card;
        menu.ForeColor=Text;
        menu.Font=new Font("Segoe UI",10);
        menu.Padding=new Padding(8,7,8,7);
        menu.ShowImageMargin=true;
        menu.ImageScalingSize=new Size(24,24);
        menu.SizeChanged+=(_,_)=>RoundTray(menu);
        menu.Opened+=(_,_)=>RoundTray(menu);
        menu.Renderer=new TrayGlassRenderer();
        foreach(ToolStripItem item in menu.Items)
            if(item is ToolStripMenuItem action){
                action.Padding=new Padding(8,8,14,8);
                action.Image=TrayIcon(action.Text,action.Name=="TrayClipboardFiles");
            }
        menu.Disposed+=(_,_)=>{foreach(ToolStripItem item in menu.Items)item.Image?.Dispose();};
    }

    static void RoundTray(ContextMenuStrip menu){
        if(menu.Width<8||menu.Height<8)return;
        using var shape=Round(new Rectangle(0,0,menu.Width,menu.Height),12);
        var previous=menu.Region;menu.Region=new Region(shape);previous?.Dispose();
    }
    static Bitmap TrayIcon(string text,bool files){
        var image=new Bitmap(24,24);
        using var g=Graphics.FromImage(image);g.SmoothingMode=SmoothingMode.AntiAlias;
        
        using var ink=new Pen(Color.FromArgb(235,220,255),1.6f){StartCap=LineCap.Round,EndCap=LineCap.Round};
        if(files){g.DrawRectangle(ink,6,9,12,9);g.DrawLines(ink,[new Point(6,9),new Point(6,6),new Point(11,6),new Point(13,9)]);}
        else if(text.StartsWith("Έξοδος")){g.DrawArc(ink,6,6,12,12,-55,290);g.DrawLine(ink,12,4,12,11);}
        else if(text.StartsWith("Παύση")){g.DrawLine(ink,9,6,9,18);g.DrawLine(ink,15,6,15,18);}
        else if(text.StartsWith("Ενεργοποίηση")){g.DrawPolygon(ink,[new Point(9,6),new Point(17,12),new Point(9,18)]);}
        else if(text.StartsWith("Αποσύνδεση")){g.DrawLine(ink,7,7,17,17);g.DrawLine(ink,17,7,7,17);}
        else {g.DrawRectangle(ink,5,6,14,10);g.DrawLine(ink,9,19,15,19);g.DrawLine(ink,12,16,12,19);}
        return image;
    }
    sealed class TrayGlassRenderer : ToolStripProfessionalRenderer{
        internal TrayGlassRenderer():base(new MenuPalette(false)){RoundedEdges=false;}
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
            var bounds=e.ToolStrip.ClientRectangle;
            if(bounds.Width<2||bounds.Height<2)return;
            using var brush=new LinearGradientBrush(bounds,Color.FromArgb(38,37,56),Color.FromArgb(27,27,41),65f);
            e.Graphics.FillRectangle(brush,bounds);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
            var r=e.ToolStrip.ClientRectangle;
            if(r.Width<3||r.Height<3)return;
            using var pen=new Pen(Color.FromArgb(78,75,99));
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var outline=Round(new Rectangle(1,1,r.Width-3,r.Height-3),12);
            e.Graphics.DrawPath(pen,outline);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            if(!e.Item.Enabled||!e.Item.Selected)return;
            var r=new Rectangle(5,2,e.Item.Width-10,e.Item.Height-4);
            if(r.Width<2||r.Height<2)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var p=Round(r,8);
            using var b=new LinearGradientBrush(r,Color.FromArgb(74,54,121),Color.FromArgb(59,46,89),0f);
            e.Graphics.FillPath(b,p);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            e.TextColor=e.Item.Enabled?Text:Color.FromArgb(192,180,215);
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e){
            var r=e.ImageRectangle;
            if(r.Width<4||r.Height<4){base.OnRenderItemCheck(e);return;}
            using var p=Round(r,7);
            using var b=new SolidBrush(Color.FromArgb(61,57,79));
            using var pen=new Pen(Color.White,2){StartCap=LineCap.Round,EndCap=LineCap.Round};
            e.Graphics.FillPath(b,p);
            e.Graphics.DrawLines(pen,[new Point(r.Left+r.Width/5,r.Top+r.Height/2),
                new Point(r.Left+r.Width*2/5,r.Top+r.Height*3/4),new Point(r.Left+r.Width*4/5,r.Top+r.Height/4)]);
        }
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

    // A restrained glass-style tint, shared with child controls for seamless painting.
    bool GlassStyle=>!GradientEnd.IsEmpty&&(NeonEdge||Name=="SettingsCard");
    Brush InteriorBrush(Rectangle bounds){
        if(GradientEnd.IsEmpty||SystemInformation.HighContrast)return new SolidBrush(BackColor);
        var brush=new LinearGradientBrush(bounds,BackColor,GradientEnd,55f);
        if(GlassStyle){
            Color highlight=Color.FromArgb(
                Math.Min(255,BackColor.R+8),Math.Min(255,BackColor.G+6),Math.Min(255,BackColor.B+14));
            brush.InterpolationColors=new ColorBlend{
                Colors=[highlight,BackColor,GradientEnd],Positions=[0f,.28f,1f]};
        }
        return brush;
    }

    // Draw the same gradient in nested controls, not a rectangular solid
    // approximation of the parent card's background.
    internal static bool PaintParentInterior(Graphics g,Control owner){
        int x=owner.Left,y=owner.Top;
        for(Control? p=owner.Parent;p!=null;p=p.Parent){
            if(p is BufferedLayoutPanel {SessionGlass:true} rail&&rail.CanPaintGlass){
                g.DrawImage(rail.SessionBackdrop(),owner.ClientRectangle,
                    new Rectangle(x,y,owner.Width,owner.Height),GraphicsUnit.Pixel);
                return true;
            }
            if(p is Surface surface){
                if(surface.Width<2||surface.Height<2)return false;
                using Brush brush=surface.InteriorBrush(new Rectangle(-x,-y,surface.Width,surface.Height));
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
        {
            using var background=new SolidBrush(Parent is {BackColor.A:255} parent?parent.BackColor:Theme.Night);
            g.FillRectangle(background,ClientRectangle);
        }
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        using var shape=Theme.Round(new Rectangle(1,1,Math.Max(1,Width-2),Math.Max(1,Height-2)),BackColor==Theme.Field?LogicalToDeviceUnits(10):CornerRadius);
        bool themed=!SystemInformation.HighContrast;
        using Brush fill=InteriorBrush(ClientRectangle);
        using var border=new Pen(ContainsFocus&&BackColor==Theme.Field?Theme.Accent:
            themed&&!BorderTint.IsEmpty?BorderTint:Theme.Line);
        g.FillPath(fill,shape);
        if(GlassStyle&&themed){
            using var edgeBrush=new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(48,255,255,255),Color.FromArgb(16,255,255,255),65f);
            using var edge=new Pen(edgeBrush,1.15f);
            g.DrawPath(edge,shape);
        }else g.DrawPath(border,shape);
    }
}

internal enum ButtonGlyph { None, Copy, Check, Fullscreen, Monitor, Update, Home, History, Info, Sliders, More, Disconnect, Pointer, Folder, Audio, Display, Keyboard, Power, Minimize, Restart, Download, AudioMuted, PowerMenu, Pin, Eye, EyeOff }

internal sealed class BufferedLayoutPanel : TableLayoutPanel
{
    internal bool SessionGlass,HomeFooter;
    internal Bitmap? Glass {get;private set;}
    Bitmap? backdrop;
    internal bool CanPaintGlass=>SessionGlass&&!SystemInformation.HighContrast&&Width>4&&Height>4;
    internal void ClearGlass()=>SetGlass(null);
    internal void SetGlass(Bitmap? sample){
        Glass?.Dispose();Glass=sample;
        ClearBackdrop();
        if(!Disposing&&!IsDisposed)Invalidate(true);
    }
    void ClearBackdrop(){backdrop?.Dispose();backdrop=null;}
    protected override void OnLayout(LayoutEventArgs e){
        if(SessionGlass && backdrop!=null && backdrop.Size!=ClientSize)ClearBackdrop();
        base.OnLayout(e);
    }
    protected override void Dispose(bool disposing){if(disposing)ClearGlass();base.Dispose(disposing);}
    internal BufferedLayoutPanel(){
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        DoubleBuffered=true;
    }
    protected override void OnPaintBackground(PaintEventArgs e){
        if(HomeFooter&&Width>4&&Height>4&&!SystemInformation.HighContrast){
            var surface=e.Graphics;
            if(!HomeBackgroundLayout.PaintBackdrop(surface,this)){
                using var background=new SolidBrush(BackColor);surface.FillRectangle(background,ClientRectangle);
            }
            surface.SmoothingMode=SmoothingMode.AntiAlias;
            surface.PixelOffsetMode=PixelOffsetMode.HighQuality;
            using var outline=Theme.Round(new Rectangle(1,1,Width-2,Height-2),LogicalToDeviceUnits(14));
            using var footerFill=new SolidBrush(BackColor);surface.FillPath(footerFill,outline);
            using var edge=new Pen(Theme.Line);surface.DrawPath(edge,outline);
            return;
        }
        if(!CanPaintGlass){base.OnPaintBackground(e);return;}
        e.Graphics.DrawImageUnscaled(SessionBackdrop(),0,0);
    }

    // Child windows sample the same pixels as the rail, including through
    // transparent containers such as the multi-monitor picker.
    internal Bitmap SessionBackdrop(){
        if(backdrop!=null&&backdrop.Size==ClientSize)return backdrop;
        ClearBackdrop();
        backdrop=new Bitmap(ClientSize.Width,ClientSize.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g=Graphics.FromImage(backdrop);
        g.Clear(BackColor);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        using var shape=Theme.Round(new Rectangle(1,1,Width-3,Height-4),LogicalToDeviceUnits(16));
        if(Glass!=null)g.DrawImage(Glass,ClientRectangle);
        if(Appearance.Light){
            using var veil=new LinearGradientBrush(ClientRectangle,Color.FromArgb(186,255,255,255),Color.FromArgb(214,248,248,252),90f);
            g.FillPath(veil,shape);
            using var glassEdge=new Pen(Color.FromArgb(150,255,255,255));
            g.DrawPath(glassEdge,shape);
            using var highlight=new Pen(Color.FromArgb(90,255,255,255));
            g.DrawLine(highlight,LogicalToDeviceUnits(28),2,Width-LogicalToDeviceUnits(28),2);
            using var shadow=new Pen(Color.FromArgb(28,0,0,0));
            g.DrawLine(shadow,LogicalToDeviceUnits(22),Height-2,Width-LogicalToDeviceUnits(22),Height-2);
        }else{
            using var veil=new SolidBrush(Color.FromArgb(28,28,30));
            g.FillPath(veil,shape);
            using var glassEdge=new Pen(Color.FromArgb(20,255,255,255));
            g.DrawPath(glassEdge,shape);
        }
        PaintSessionHairlines(g);
        return backdrop;
    }

    void PaintSessionHairlines(Graphics g){
        int hair=LogicalToDeviceUnits(24);
        int y=(Height-hair)/2;
        using var pen=new Pen(Appearance.Light?Color.FromArgb(36,0,0,0):Color.FromArgb(31,255,255,255));
        foreach(Control child in Controls){
            if(!child.Visible||child.Width<1)continue;
            if(child.Name=="SessionDetails")
                g.DrawLine(pen,child.Right,y,child.Right,y+hair);
            else if(child.Name=="SessionDisconnect")
                g.DrawLine(pen,child.Left-LogicalToDeviceUnits(8),y,child.Left-LogicalToDeviceUnits(8),y+hair);
        }
    }
}

internal sealed class ActionButton : Button
{
    internal bool Quiet;
    internal bool VioletAccent;
    internal bool HomePrimary;
    internal bool SessionGlass,SessionDanger,SessionIconLabel,SessionBareIcon;
    internal bool UpdateGlow {get;private set;}
    internal void SetUpdateGlow(bool value){
        if(UpdateGlow==value)return;
        UpdateGlow=value;Invalidate();
    }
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
    internal static readonly Color SettingsNavBackground=Color.FromArgb(26,25,39),
        SettingsNavHover=Theme.Hover,SettingsNavBorder=Color.FromArgb(89,77,125);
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
        {
            using var backgroundBrush=new SolidBrush(background);
            g.FillRectangle(backgroundBrush,ClientRectangle);
        }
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
            var highlight=primary?Color.FromArgb(64,156,255):selected?Theme.Accent:
                (SettingsNavStyle?SettingsNavHover:GraphiteStyle?Theme.GraphiteHover:Theme.Hover);
            fillColor=Blend(fillColor,highlight,hover);
            if(pressed&&hover>0)fillColor=ControlPaint.Dark(fillColor,.10f);
        }

        bool textDanger=SessionDanger&&SessionGlass;
        bool bare=SessionGlass&&SessionBareIcon&&!ShowsUpdateProgress;
        bool glow=UpdateGlow&&!ShowsUpdateProgress;
        int inset=(bare||textDanger?LogicalToDeviceUnits(2):1)+(int)Math.Round(pressAmount);
        int corner=StatusPill||(SessionDanger&&!SessionGlass)?Height/2:LogicalToDeviceUnits(HomePrimary?12:8);
        using var shape=Theme.Round(new Rectangle(inset,inset,Math.Max(1,Width-2*inset),Math.Max(1,Height-2*inset)),corner);
        if((!Quiet&&!bare&&!textDanger)||hover>0){
            using Brush fill=bare||textDanger
                ? new SolidBrush(Color.FromArgb((int)Math.Round(20*hover),255,255,255))
                : SessionGlass
                ? SessionDanger
                    ? new SolidBrush(Blend(Color.FromArgb(255,69,58),Color.FromArgb(255,105,97),hover))
                    : new SolidBrush(Blend(selected||ShowsUpdateProgress?Color.FromArgb(226,234,246):Color.FromArgb(255,255,255),
                        Color.FromArgb(214,224,238),hover))
                : HomePrimary&&Enabled
                ? new LinearGradientBrush(ClientRectangle,
                    Blend(Color.FromArgb(64,156,255),Color.FromArgb(90,170,255),hover),
                    Blend(Color.FromArgb(10,132,255),Color.FromArgb(0,112,230),hover),0f)
                : VioletAccent&&Enabled
                ? new LinearGradientBrush(ClientRectangle,
                    Blend(Color.FromArgb(64,156,255),Color.FromArgb(90,170,255),hover),
                    Color.FromArgb(0,102,204),18f)
                : new SolidBrush(fillColor);
            g.FillPath(fill,shape);
            if((HomePrimary||VioletAccent)&&Enabled){
                if(HomeLight>0){
                    var saved=g.Save();g.SetClip(shape);
                    using var sheen=new LinearGradientBrush(ClientRectangle,Color.Transparent,Color.Transparent,0f);
                    float center=(float)(.12+HomeLight*.76);
                    sheen.InterpolationColors=new ColorBlend{
                        Colors=[Color.Transparent,Color.Transparent,Color.FromArgb(38,255,255,255),Color.Transparent,Color.Transparent],
                        Positions=[0f,Math.Max(.001f,center-.12f),center,Math.Min(.999f,center+.12f),1f]};
                    g.FillRectangle(sheen,ClientRectangle);g.Restore(saved);
                }
                using var edgeBrush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(140,196,255),Color.FromArgb(10,132,255),0f);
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
                    CenterColor=Color.FromArgb((int)(40*clickGlow),10,132,255),
                    SurroundColors=[Color.FromArgb(0,10,132,255)]};
                g.FillPath(light,ripple);
            }
            g.Restore(saved);
        }
        if(!textDanger&&(Focused&&ShowFocusCues||!Quiet&&!primary&&!bare||bare&&hover>0||SettingsNavStyle&&Enabled&&hover>0)){
            Color line=Focused&&ShowFocusCues||selected?accent:
                SettingsNavStyle&&Quiet?Blend(background,SettingsNavBorder,hover):Blend(edge,accent,hover*.35f);
            if(SessionGlass&&!(Focused&&ShowFocusCues))line=SessionDanger?Color.FromArgb(70,255,255,255):
                selected||ShowsUpdateProgress?Color.FromArgb(90,10,132,255):Color.FromArgb((int)Math.Round(36*hover),0,0,0);
            if(bare)line=Focused&&ShowFocusCues?accent:Color.FromArgb((int)Math.Round(40*hover),0,0,0);
            if(SettingsNavStyle&&Enabled&&selected){
                using var halo=new Pen(Color.FromArgb(48,10,132,255),3f);
                g.DrawPath(halo,shape);
            }
            using var border=new Pen(line);
            g.DrawPath(border,shape);
        }
        Color ink=Enabled&&SessionDanger?Theme.Text:Enabled?(primary&&!VioletAccent?Theme.OnAccent:ForeColor):StatusPill?ForeColor:muted;
        if(glow){
            double pulse=SystemInformation.IsMenuAnimationEnabled ? .5-.5*Math.Cos(Environment.TickCount64*Math.PI/950):.65;
            using var wash=new SolidBrush(Color.FromArgb(22+(int)(24*pulse),10,132,255));
            using var halo=new Pen(Color.FromArgb(28+(int)(40*pulse),10,132,255),LogicalToDeviceUnits(3));
            using var rim=new Pen(Color.FromArgb(90+(int)(80*pulse),64,156,255));
            g.FillPath(wash,shape);g.DrawPath(halo,shape);g.DrawPath(rim,shape);
            ink=Color.FromArgb(232,244,255);
            int dot=LogicalToDeviceUnits(5),offset=LogicalToDeviceUnits(5);
            using var dotBrush=new SolidBrush(Color.FromArgb(10,132,255));
            g.FillEllipse(dotBrush,Width-offset-dot,offset,dot,dot);
        }
        if(ShowsUpdateProgress){
            int pad=LogicalToDeviceUnits(8);
            int? percent=UpdatePercent;
            string pct=percent is int value?value+"%":"…";
            bool labeled=Name=="RemoteAppUpdate"&&Width>=LogicalToDeviceUnits(150);
            if(labeled){
                int titleH=LogicalToDeviceUnits(16);
                TextRenderer.DrawText(g,"Ενημέρωση",Font,new Rectangle(pad,LogicalToDeviceUnits(4),Math.Max(1,Width-pad*2),titleH),
                    Color.FromArgb(235,235,245),TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
                int pctW=Math.Max(LogicalToDeviceUnits(36),TextRenderer.MeasureText(pct,Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix).Width);
                int barH=Math.Max(4,LogicalToDeviceUnits(6));
                int barTop=Math.Max(titleH+LogicalToDeviceUnits(6),Height-LogicalToDeviceUnits(14));
                var track=new Rectangle(pad,barTop,Math.Max(1,Width-pad*2-pctW-LogicalToDeviceUnits(8)),barH);
                ProgressMotion.Draw(g,track);
                TextRenderer.DrawText(g,pct,Font,new Rectangle(track.Right+LogicalToDeviceUnits(8),barTop-LogicalToDeviceUnits(6),pctW,barH+LogicalToDeviceUnits(12)),
                    Color.FromArgb(235,235,245),TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
                return;
            }
            int edgePad=LogicalToDeviceUnits(5),height=LogicalToDeviceUnits(5);
            var compact=new Rectangle(edgePad,Height-height-LogicalToDeviceUnits(6),Math.Max(1,Width-edgePad*2),height);
            string progressText=Name=="RemoteAppUpdate"?(percent is int shown?
                (Width>=LogicalToDeviceUnits(90)?Text:$"{shown}%"):Width>=LogicalToDeviceUnits(90)?"Έλεγχος…":"…"):Text;
            TextRenderer.DrawText(g,progressText,Font,new Rectangle(edgePad,1,Math.Max(1,Width-edgePad*2),Math.Max(1,compact.Top-2)),
                Theme.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            ProgressMotion.Draw(g,compact);
            return;
        }
        if(textDanger){
            Color danger=Color.FromArgb(255,69,58);
            int arrow=LogicalToDeviceUnits(14);
            int left=LogicalToDeviceUnits(8);
            var textRect=new Rectangle(left,0,Math.Max(1,Width-left-arrow-LogicalToDeviceUnits(12)),Height);
            if(Width>=LogicalToDeviceUnits(100))
                TextRenderer.DrawText(g,Text,Font,textRect,danger,
                    TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
            var savedArrow=g.Save();
            float side=arrow;
            g.TranslateTransform(Width>=LogicalToDeviceUnits(100)?Width-LogicalToDeviceUnits(8)-side:(Width-side)/2f,(Height-side)/2f);
            g.ScaleTransform(side/16f,side/16f);
            using var dangerStroke=new Pen(danger,1.6f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
            g.DrawLines(dangerStroke,[new Point(9,1),new Point(2,1),new Point(2,15),new Point(9,15)]);
            g.DrawLine(dangerStroke,6,8,15,8);
            g.DrawLines(dangerStroke,[new Point(11,4),new Point(15,8),new Point(11,12)]);
            g.Restore(savedArrow);
            return;
        }
        if(glyph==ButtonGlyph.None&&SecondaryText is {Length:>0} subtitle){
            int left=LogicalToDeviceUnits(LeadingSymbol==MenuSymbol.None?10:32),icon=LogicalToDeviceUnits(16);
            if(LeadingSymbol!=MenuSymbol.None)MenuSymbols.Draw(g,LeadingSymbol,new Rectangle(LogicalToDeviceUnits(9),(Height-icon)/2,icon,icon),selected?accent:muted);
            var titleRect=new Rectangle(left,2,Math.Max(1,Width-left-7),Math.Max(1,Height/2));
            TextRenderer.DrawText(g,Text,Font,titleRect,ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            using var small=new Font(Font.FontFamily,8f);
            TextRenderer.DrawText(g,subtitle,small,new Rectangle(left,Height/2,Math.Max(1,Width-left-7),Math.Max(1,Height/2-2)),
                muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }else if(glyph==ButtonGlyph.None&&LeadingSymbol!=MenuSymbol.None){
            int icon=LogicalToDeviceUnits(18),left=LogicalToDeviceUnits(12);
            MenuSymbols.Draw(g,LeadingSymbol,new Rectangle(left,(Height-icon)/2,icon,icon),selected&&SettingsNavStyle?Theme.Text:selected?accent:ink);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(left+icon+LogicalToDeviceUnits(8),0,
                Math.Max(1,Width-left-icon-LogicalToDeviceUnits(12)),Height),ink,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }else if(glyph==ButtonGlyph.None)
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,ink,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        else if(glyph is ButtonGlyph.Home or ButtonGlyph.History or ButtonGlyph.Info)DrawNavigation(g,ink);
        else DrawGlyph(g,SessionGlass&&selected?Theme.Accent:ink);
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
            if(SessionBareIcon){
                int iconSide=LogicalToDeviceUnits(16);
                var icon=new Rectangle((Width-iconSide)/2,(Height-iconSide)/2,iconSide,iconSide);
                var savedMonitor=graphics.Save();
                graphics.TranslateTransform(icon.Left,icon.Top);
                graphics.ScaleTransform(iconSide/16f,iconSide/16f);
                using(var monitorStroke=new Pen(ink,1.6f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                    graphics.DrawRectangle(monitorStroke,1,2,14,9);
                    graphics.DrawLine(monitorStroke,8,11,8,14);
                    graphics.DrawLine(monitorStroke,5,14,11,14);
                }
                graphics.Restore(savedMonitor);
                var screen=new Rectangle(icon.Left+iconSide/16,icon.Top+iconSide*2/16,Math.Max(1,iconSide*14/16),Math.Max(1,iconSide*9/16));
                TextRenderer.DrawText(graphics,Text,Font,screen,ink,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
                return;
            }
            int width=LogicalToDeviceUnits(23),height=LogicalToDeviceUnits(17);
            var display=new Rectangle((Width-width)/2,(Height-height-LogicalToDeviceUnits(4))/2,width,height);
            using var outline=Theme.Round(display,LogicalToDeviceUnits(2));
            using var strokeMonitor=new Pen(BackColor==(GraphiteStyle?Theme.GraphiteSelected:Theme.Selected)?
                (GraphiteStyle?Theme.GraphiteAccent:Theme.Accent):ink,1.5f*DeviceDpi/96f){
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
        // Keep labels outside the icon transform so GDI sees physical coordinates.
        bool withText=glyph==ButtonGlyph.Disconnect&&Width>=LogicalToDeviceUnits(100);
        int side=LogicalToDeviceUnits(16);
        int leftEdge=withText?LogicalToDeviceUnits(9):SessionIconLabel?LogicalToDeviceUnits(10):(Width-side)/2;
        if(withText)TextRenderer.DrawText(graphics,Text,Font,
            new Rectangle(leftEdge+LogicalToDeviceUnits(18),0,Math.Max(1,Width-leftEdge-LogicalToDeviceUnits(22)),Height),ink,
            TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        if(SessionIconLabel){
            int left=leftEdge+LogicalToDeviceUnits(23);
            TextRenderer.DrawText(graphics,Text,Font,new Rectangle(left,0,Math.Max(1,Width-left-LogicalToDeviceUnits(5)),Height),ink,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        var saved=graphics.Save();
        graphics.TranslateTransform(leftEdge,(Height-side)/2);
        graphics.ScaleTransform(side/16f,side/16f);
        int x=0,y=0;
        using var stroke=new Pen(ink,1.6f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        if(glyph is ButtonGlyph.Eye or ButtonGlyph.EyeOff){
            graphics.DrawBezier(stroke,0,8,4,1,12,1,16,8);
            graphics.DrawBezier(stroke,0,8,4,15,12,15,16,8);
            graphics.DrawEllipse(stroke,5.75f,5.75f,4.5f,4.5f);
            if(glyph==ButtonGlyph.EyeOff)graphics.DrawLine(stroke,1,1,15,15);
        }else if(glyph==ButtonGlyph.Pin){
            graphics.DrawLines(stroke,[new Point(x+4,y+1),new Point(x+12,y+1),new Point(x+11,y+7),new Point(x+14,y+10),new Point(x+2,y+10),new Point(x+5,y+7),new Point(x+4,y+1)]);
            graphics.DrawLine(stroke,x+8,y+10,x+8,y+15);
        }else if(glyph==ButtonGlyph.Pointer){
            graphics.DrawLines(stroke,[new(x+3,y+1),new(x+3,y+14),new(x+7,y+10),new(x+11,y+15),new(x+14,y+13),new(x+10,y+8),new(x+15,y+7),new(x+3,y+1)]);
        }else if(glyph==ButtonGlyph.Folder){
            graphics.DrawLines(stroke,[new(x+1,y+4),new(x+1,y+2),new(x+7,y+2),new(x+9,y+5),new(x+15,y+5)]);
            graphics.DrawPolygon(stroke,[new(x+1,y+5),new(x+15,y+5),new(x+13,y+14),new(x+1,y+14)]);
        }else if(glyph is ButtonGlyph.Audio or ButtonGlyph.AudioMuted){
            graphics.DrawPolygon(stroke,[new(x+1,y+5),new(x+4,y+5),new(x+8,y+2),new(x+8,y+14),new(x+4,y+11),new(x+1,y+11)]);
            if(glyph==ButtonGlyph.Audio){
                graphics.DrawArc(stroke,x+7,y+4,6,8,-70,140);
                graphics.DrawArc(stroke,x+6,y+1,10,14,-65,130);
            }else{
                graphics.DrawLine(stroke,x+11,y+5,x+15,y+11);
                graphics.DrawLine(stroke,x+15,y+5,x+11,y+11);
            }
        }else if(glyph==ButtonGlyph.Display){
            graphics.DrawRectangle(stroke,x+1,y+1,14,10);
            graphics.DrawLine(stroke,x+8,y+11,x+8,y+15);
            graphics.DrawLine(stroke,x+4,y+15,x+12,y+15);
        }else if(glyph==ButtonGlyph.Keyboard){
            graphics.DrawRectangle(stroke,x+1,y+3,14,10);
            for(int row=0;row<2;row++)for(int col=0;col<4;col++)
                graphics.DrawLine(stroke,x+3+col*3,y+6+row*3,x+4+col*3,y+6+row*3);
        }else if(glyph is ButtonGlyph.Power or ButtonGlyph.PowerMenu){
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
                graphics.DrawEllipse(stroke,xx-2,yy-2,4,4);
            }
        }else if(glyph==ButtonGlyph.More){
            using var dot=new SolidBrush(ink);
            for(int i=0;i<3;i++)graphics.FillEllipse(dot,x+1+i*6,y+6,3,3);
        }else if(glyph==ButtonGlyph.Disconnect){
            // Door and outward arrow distinguish session disconnect from window close.
            graphics.DrawLines(stroke,[new(x+9,y+1),new(x+2,y+1),new(x+2,y+15),new(x+9,y+15)]);
            graphics.DrawLine(stroke,x+6,y+8,x+15,y+8);
            graphics.DrawLines(stroke,[new(x+11,y+4),new(x+15,y+8),new(x+11,y+12)]);
        }else if(glyph==ButtonGlyph.Download){
            graphics.DrawLine(stroke,x+8,y+1,x+8,y+11);
            graphics.DrawLines(stroke,[new(x+4,y+7),new(x+8,y+11),new(x+12,y+7)]);
            graphics.DrawLines(stroke,[new(x+1,y+10),new(x+1,y+15),new(x+15,y+15),new(x+15,y+10)]);
        }else if(glyph==ButtonGlyph.Restart){
            graphics.DrawArc(stroke,x+2,y+2,12,12,220,305);
            graphics.DrawLines(stroke,[new(x+2,y+1),new(x+2,y+7),new(x+8,y+7)]);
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
        graphics.Restore(saved);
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
        if(Name=="SessionPeer"&&!SystemInformation.HighContrast){
            int dotSize=Math.Max(6,LogicalToDeviceUnits(8));
            int dotY=Math.Max(0,(Height-dotSize)/2);
            e.Graphics.FillEllipse(dot,0,dotY,dotSize,dotSize);
        }else e.Graphics.FillEllipse(dot,1,Math.Max(2,(Font.Height-6)/2),6,6);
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
        using var stream=typeof(FlameMark).Assembly.GetManifestResourceStream(AppBrand.IconResource);
        if(stream==null)return SystemIcons.Application;
        using var original=new Icon(stream,64,64);
        return (Icon)original.Clone();
    }
    // Same cubic curves and transparent core as AppBrand.CreateGradientLogo.
    internal static void DrawVector(Graphics g,Rectangle bounds,float motion=0){
        if(bounds.Width<1||bounds.Height<1)return;
        var state=g.Save();
        try{
            float scale=Math.Min(bounds.Width,bounds.Height)/90f;
            g.TranslateTransform(bounds.Left+bounds.Width/2f,bounds.Top+bounds.Height/2f);
            g.ScaleTransform(scale,scale);
            g.TranslateTransform(-50,-47);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var flame=new GraphicsPath(FillMode.Alternate);
            flame.AddBeziers(new PointF[]{
                new(50+motion,3),new(45,18),new(31,25),new(34,42),new(26,36),new(23,29),new(25,20),
                new(11,34),new(8,47),new(14,62),new(20,79),new(35,91),new(52,91),
                new(72,91),new(87,77),new(89,58),new(91,42),new(80,25),new(68,16),
                new(70,30),new(63,38),new(58,44),new(59,28),new(55,14),new(50+motion,3)});
            flame.CloseFigure();
            flame.AddBeziers(new PointF[]{new(52,53),new(46,60),new(40,66),new(42,74),
                new(44,83),new(57,86),new(64,77),new(70,68),new(62,58),new(52,53)});
            flame.CloseFigure();
            using var fill=new LinearGradientBrush(new Point(28,0),new Point(76,96),
                Color.FromArgb(226,210,255),Color.FromArgb(125,82,232));
            if(SystemInformation.HighContrast)g.FillPath(SystemBrushes.WindowText,flame);
            else g.FillPath(fill,flame);
        }finally{g.Restore(state);}
    }
    public FlameMark(){Size=new Size(34,34);Margin=new Padding(0,1,9,0);DoubleBuffered=true;}
    protected override void OnPaint(PaintEventArgs e){
        DrawVector(e.Graphics,ClientRectangle);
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
