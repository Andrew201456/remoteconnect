using System.Drawing.Drawing2D;

internal static class Theme
{
    internal static readonly Color Night=Color.FromArgb(22,22,23), Card=Color.FromArgb(30,30,31),
        Field=Color.FromArgb(26,26,27), Line=Color.FromArgb(60,58,56), Muted=Color.FromArgb(171,166,160),
        Text=Color.FromArgb(245,242,238), Accent=Color.FromArgb(255,172,105), OnAccent=Color.FromArgb(37,20,10),
        Button=Color.FromArgb(39,38,38), Selected=Color.FromArgb(65,49,38), Danger=Color.FromArgb(104,48,46),
        Ready=Color.FromArgb(143,216,173), Error=Color.FromArgb(255,163,153), Viewer=Color.FromArgb(12,12,13);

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
            BackColor=Field,Padding=new Padding(12,10,12,10),Margin=new Padding(0,0,0,12)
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
        g.Clear(Parent?.BackColor??Theme.Night);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var shape=Theme.Round(new Rectangle(0,0,Width-1,Height-1),BackColor==Theme.Field?5:7);
        using var fill=new SolidBrush(BackColor);
        using var border=new Pen(ContainsFocus&&BackColor==Theme.Field?Theme.Accent:Theme.Line);
        g.FillPath(fill,shape);
        g.DrawPath(border,shape);
    }
}

internal sealed class ActionButton : Button
{
    internal bool Quiet;
    bool pressed;

    internal ActionButton()
    {
        DoubleBuffered=true;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        BackColor=Theme.Button;
        ForeColor=Theme.Text;
        Cursor=Cursors.Hand;
        Padding=new Padding(10,4,10,4);
        MinimumSize=new Size(0,34);
    }

    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=e.Button==MouseButtons.Left;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){pressed=false;base.OnMouseCaptureChanged(e);Invalidate();}

    protected override void OnPaint(PaintEventArgs e)
    {
        if(Width<3||Height<3)return;
        if(SystemInformation.HighContrast){
            base.OnPaint(e);
            return;
        }
        var g=e.Graphics;
        var background=Parent?.BackColor??Theme.Night;
        g.Clear(background);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        bool hot=Enabled&&ClientRectangle.Contains(PointToClient(System.Windows.Forms.Cursor.Position));
        bool primary=BackColor==Theme.Accent;
        bool selected=BackColor==Theme.Selected;
        var fillColor=Quiet?background:BackColor;
        if(!Enabled&&!Quiet)fillColor=Theme.Card;
        else if(hot)fillColor=pressed?ControlPaint.Dark(fillColor,.10f):ControlPaint.Light(fillColor,.13f);

        using var shape=Theme.Round(new Rectangle(1,1,Width-2,Height-2),5);
        if(!Quiet||hot){
            using var fill=new SolidBrush(fillColor);
            g.FillPath(fill,shape);
        }
        if(Focused&&ShowFocusCues||!Quiet&&!primary){
            Color line=Focused&&ShowFocusCues||selected?Theme.Accent:Theme.Line;
            using var border=new Pen(line);
            g.DrawPath(border,shape);
        }
        TextRenderer.DrawText(g,Text,Font,ClientRectangle,
            Enabled?(primary?Theme.OnAccent:ForeColor):Theme.Muted,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
    }
}

internal sealed class ConnectionStatusLabel : Label
{
    internal ConnectionStatusLabel()=>Padding=new Padding(17,0,0,0);

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var dot=new SolidBrush(ForeColor);
        e.Graphics.FillEllipse(dot,1,Math.Max(2,(Font.Height-6)/2),6,6);
        base.OnPaint(e);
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
