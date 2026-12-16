using System.Drawing.Drawing2D;

// WinForms counterpart of the home window's Glass, HomeIcon and Exit styles.
// Keep one opaque background across nested HWNDs, including button corners.
internal static class SessionToolbarStyle
{
    internal const int Radius=15;
    internal static readonly Color Surface=Color.FromArgb(32,30,41);
    internal static readonly Color Focus=Color.FromArgb(224,192,255);

    internal static void DrawFrame(TableLayoutPanel bar,Graphics g)
    {
        int D(int n)=>bar.LogicalToDeviceUnits(n);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var shape=Theme.Round(new Rectangle(1,1,bar.Width-3,bar.Height-3),D(Radius));
        using var rim=new LinearGradientBrush(bar.ClientRectangle,Color.FromArgb(114,89,134),Color.FromArgb(70,65,84),0f);
        using var edge=new Pen(rim,bar.DeviceDpi/96f);
        g.DrawPath(edge,shape);
        int[] columns=bar.GetColumnWidths();
        if(columns.Length==0||columns[0]==0)return;
        int x=bar.Padding.Left+columns[0];
        using var divider=new Pen(Color.FromArgb(82,74,96));
        g.DrawLine(divider,x,D(12),x,bar.Height-D(12));
    }

    internal static void DrawFace(Graphics g,ActionButton button,GraphicsPath shape,bool selected,float hover,bool focused)
    {
        bool danger=button.SessionDanger;
        bool power=button.Glyph is ButtonGlyph.Restart or ButtonGlyph.Power;
        bool progress=button.ShowsUpdateProgress;
        bool filled=danger||selected||power||progress;
        Color top=selected?Color.FromArgb(132,81,186):danger?Color.FromArgb(93,34,54):
            power?Color.FromArgb(55,50,63):Color.FromArgb(60,49,78);
        Color bottom=selected?Color.FromArgb(78,49,119):danger?Color.FromArgb(69,25,40):
            power?Color.FromArgb(40,37,48):Color.FromArgb(44,37,57);
        if(filled){
            using var brush=new LinearGradientBrush(button.ClientRectangle,top,bottom,90f);
            g.FillPath(brush,shape);
        }
        if(hover>0){
            using var light=new SolidBrush(Color.FromArgb((int)((filled?32:48)*hover),
                danger?Color.FromArgb(255,97,128):Color.FromArgb(199,161,255)));
            g.FillPath(light,shape);
        }
        if(!filled&&!focused)return;
        Color line=focused?Focus:selected?Color.FromArgb(182,135,234):danger?Color.FromArgb(148,71,95):
            progress?Color.FromArgb(107,82,125):Color.FromArgb(80,73,93);
        using var stroke=new Pen(line,(focused?1.6f:1f)*button.DeviceDpi/96f);
        g.DrawPath(stroke,shape);
    }

    internal static void DrawIcon(Graphics g,ActionButton button,Color ink,bool selected)
    {
        int D(int n)=>button.LogicalToDeviceUnits(n);
        bool label=button.SessionIconLabel;
        int size=D(20),left=label?D(10):(button.Width-size)/2;
        if(label){
            int start=left+size+D(7);
            TextRenderer.DrawText(g,button.Text,button.Font,new Rectangle(start,0,Math.Max(1,button.Width-start-D(6)),button.Height),ink,
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|
                TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        // Keep strokes and curves in the same 24-unit coordinate space as the WPF icons.
        var state=g.Save();
        g.TranslateTransform(left,(button.Height-size)/2);
        g.ScaleTransform(size/24f,size/24f);
        using var pen=new Pen(ink,1.9f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        switch(button.Glyph){
            case ButtonGlyph.Audio:
                g.DrawPolygon(pen,new Point[]{new(2,9),new(6,9),new(11,5),new(11,19),new(6,15),new(2,15)});
                if(selected){
                    g.DrawArc(pen,10,7,7,10,-55,110);
                    g.DrawArc(pen,8,3,14,18,-55,110);
                }else{
                    g.DrawLine(pen,16,10,21,15);g.DrawLine(pen,16,15,21,10);
                }
                break;
            case ButtonGlyph.Restart:
                g.DrawArc(pen,4,4,16,16,210,302);
                g.DrawLines(pen,new Point[]{new(4,3),new(4,9),new(10,9)});
                break;
            case ButtonGlyph.Power:
                g.DrawArc(pen,3,3,18,18,-50,280);
                g.DrawLine(pen,12,2,12,11);
                break;
            case ButtonGlyph.Update:
                g.DrawLine(pen,12,3,12,15);
                g.DrawLines(pen,new Point[]{new(7,10),new(12,15),new(17,10)});
                g.DrawLines(pen,new Point[]{new(3,15),new(3,20),new(21,20),new(21,15)});
                break;
            case ButtonGlyph.Sliders:
                for(int row=0;row<3;row++){
                    int y=5+row*7,x=row==1?16:8;
                    g.DrawLine(pen,2,y,x-2,y);g.DrawLine(pen,x+2,y,22,y);
                    g.DrawEllipse(pen,x-2,y-2,4,4);
                }
                break;
            case ButtonGlyph.Fullscreen:
                for(int corner=0;corner<4;corner++){
                    g.DrawLines(pen,new Point[]{new(3,9),new(3,3),new(9,3)});
                    g.TranslateTransform(24,0);g.RotateTransform(90);
                }
                break;
            case ButtonGlyph.More:
                using(var dot=new SolidBrush(ink))
                    for(int i=0;i<3;i++)g.FillEllipse(dot,3+i*7,10,4,4);
                break;
            case ButtonGlyph.Disconnect:
                g.DrawLines(pen,new Point[]{new(10,3),new(4,3),new(4,21),new(10,21)});
                g.DrawLine(pen,10,12,22,12);
                g.DrawLines(pen,new Point[]{new(17,7),new(22,12),new(17,17)});
                break;
        }
        g.Restore(state);
    }
}
