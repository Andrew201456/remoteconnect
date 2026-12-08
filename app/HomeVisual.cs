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
        ribbon.AddBezier(-8,bottom-34,34,bottom-76,25,bottom-109,84,bottom-158);
        ribbon.AddBezier(84,bottom-158,47,bottom-98,90,bottom-61,18,bottom+1);
        ribbon.AddLine(18,bottom+1,-8,bottom+1);
        ribbon.CloseFigure();
        using var violet=new LinearGradientBrush(ClientRectangle,
            Color.FromArgb(21,23,35),Color.FromArgb(107,38,196),90f);
        g.FillPath(violet,ribbon);
        using var divider=new Pen(Color.FromArgb(41,43,59));
        g.DrawLine(divider,Width-1,0,Width-1,bottom);
    }
}
