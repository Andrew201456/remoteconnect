using System.Drawing.Drawing2D;

internal static class Theme
{
    public static readonly Color Night=Color.FromArgb(12,19,32), Card=Color.FromArgb(23,34,52),
        Field=Color.FromArgb(14,24,40), Line=Color.FromArgb(47,65,88), Muted=Color.FromArgb(171,190,214),
        Blue=Color.FromArgb(37,102,213), Light=Color.FromArgb(135,208,255);
    public static GraphicsPath Round(Rectangle r,int radius){
        var p=new GraphicsPath();
        int d=Math.Max(1,Math.Min(radius*2,Math.Min(r.Width,r.Height)));
        p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        p.CloseFigure();return p;
    }
    public static Label Caption(string text,float size=10,bool bold=false)=>new(){
        Text=text,AutoSize=true,ForeColor=bold?Color.White:Muted,BackColor=Color.Transparent,
        Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),Margin=new Padding(3,2,3,6)};
    public static Surface Input(TextBox box,string label){
        box.BorderStyle=BorderStyle.None;box.Font=new Font("Segoe UI",12);box.BackColor=Field;
        box.ForeColor=Color.White;box.Dock=DockStyle.Fill;box.AccessibleName=label;box.Margin=Padding.Empty;
        var shell=new Surface(1){BackColor=Field,Padding=new Padding(13,11,13,11),Margin=new Padding(0,4,0,6)};
        shell.Controls.Add(box,0,0);
        shell.Click+=(_,_)=>box.Focus();
        box.Enter+=(_,_)=>shell.Invalidate();box.Leave+=(_,_)=>shell.Invalidate();
        return shell;
    }
}
internal sealed class Surface : TableLayoutPanel
{
    public Surface(int columns){
        DoubleBuffered=true;Dock=DockStyle.Top;AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
        ColumnCount=columns;ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        if(columns==2)ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        BackColor=Theme.Card;Padding=new Padding(20,16,20,16);Margin=new Padding(0,6,0,6);
    }
    protected override void OnPaintBackground(PaintEventArgs e){
        if(Width<2||Height<2)return;
        var g=e.Graphics;g.Clear(Parent?.BackColor??Theme.Night);g.SmoothingMode=SmoothingMode.AntiAlias;
        using var shape=Theme.Round(new Rectangle(0,0,Width-1,Height-1),BackColor==Theme.Field?9:16);
        using var fill=new SolidBrush(BackColor);
        using var border=new Pen(ContainsFocus&&BackColor==Theme.Field?Theme.Light:Theme.Line);
        g.FillPath(fill,shape);g.DrawPath(border,shape);
    }
}
internal sealed class ActionButton : Button
{
    public ActionButton(){
        DoubleBuffered=true;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        BackColor=Theme.Line;ForeColor=Color.White;Cursor=Cursors.Hand;
        Padding=new Padding(10,5,10,5);MinimumSize=new Size(0,36);
    }
    protected override void OnPaint(PaintEventArgs e){
        if(Width<2||Height<2)return;
        var g=e.Graphics;var bg=Parent?.BackColor??Theme.Night;
        g.Clear(bg);g.SmoothingMode=SmoothingMode.AntiAlias;
        var hot=Enabled&&ClientRectangle.Contains(PointToClient(System.Windows.Forms.Cursor.Position));
        using var path=Theme.Round(new Rectangle(1,1,Width-2,Height-2),9);
        using var fill=new SolidBrush(hot?ControlPaint.Light(BackColor,.18f):BackColor);
        g.FillPath(fill,path);
        if(Focused&&ShowFocusCues)g.DrawPath(Pens.White,path);
        TextRenderer.DrawText(g,Text,Font,ClientRectangle,Enabled?ForeColor:Theme.Muted,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
    }
}
internal sealed class MonitorMark : Control
{
    public MonitorMark(){Size=new Size(40,40);Margin=new Padding(0,2,9,0);DoubleBuffered=true;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(Width/40f,Height/40f);
        using var shape=Theme.Round(new Rectangle(1,1,38,38),11);
        using var fill=new LinearGradientBrush(ClientRectangle,Color.FromArgb(46,146,249),Color.FromArgb(72,76,201),45f);
        using var pen=new Pen(Color.White,2){StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.FillPath(fill,shape);
        using var display=Theme.Round(new Rectangle(9,11,22,14),3);
        g.DrawPath(pen,display);g.DrawLine(pen,20,25,20,29);g.DrawLine(pen,15,29,25,29);
    }
}
