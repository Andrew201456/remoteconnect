using System.Drawing.Drawing2D;

// Dedicated settings workspace with one scrollable page and stable navigation.
internal sealed class SettingsWorkspace : TableLayoutPanel
{
    readonly Dictionary<string,(TableLayoutPanel Page,ActionButton Button)> pages=[];
    readonly SettingsPageHost body=new(){Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.FromArgb(19,15,39),Padding=new Padding(16,16,20,18),Margin=Padding.Empty};
    readonly FlowLayoutPanel navigation=new(){Name="SettingsSidebar",Dock=DockStyle.Fill,AutoScroll=true,
        FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10,12,10,12),Margin=Padding.Empty,BackColor=ActionButton.SettingsNavBackground};
    string? selected;
    internal event Action<string>? PageChanged;
    internal SettingsWorkspace(){
        Name="SettingsWorkspace";Dock=DockStyle.Fill;Margin=Padding.Empty;DoubleBuffered=true;
        BackColor=Color.FromArgb(19,15,39);ColumnCount=2;RowCount=2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,244));ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        RowStyles.Add(new RowStyle(SizeType.Absolute,68));RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var header=new BufferedLayoutPanel{Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=new Padding(20,8,20,8),
            BackColor=Color.FromArgb(19,15,39),ColumnCount=2,RowCount=1};
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,48));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.Controls.Add(new HomeEmblem(HomeSymbol.Flame){Size=new Size(40,40),Anchor=AnchorStyles.Left,Margin=Padding.Empty},0,0);
        var title=Theme.Caption(Program.AppName+"  —  Ρυθμίσεις",19,true);title.Anchor=AnchorStyles.Left;title.Margin=Padding.Empty;
        header.Controls.Add(title,1,0);Controls.Add(header,0,0);SetColumnSpan(header,2);
        Controls.Add(navigation,0,1);Controls.Add(body,1,1);
        body.SizeChanged+=(_,_)=>FitPage();
    }
    internal TableLayoutPanel AddPage(string key,string label,string title,string subtitle,MenuSymbol symbol){
        var page=new SettingsPaintLayout{Name="SettingsPage_"+key,Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=0,Margin=Padding.Empty,BackColor=body.BackColor};
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        Add(page,Heading(title,subtitle,symbol,large:true));
        var button=new ActionButton{Name="SettingsNav_"+key,Text=label,AccessibleName=label,AutoSize=false,Size=new Size(218,44),
            Font=new Font("Segoe UI Semibold",10.5f),LeadingSymbol=symbol,Margin=new Padding(0,0,0,7),
            BackColor=ActionButton.SettingsNavBackground,Quiet=true,SettingsNavStyle=true};
        button.FlatAppearance.MouseOverBackColor=ActionButton.SettingsNavHover;
        button.FlatAppearance.MouseDownBackColor=ActionButton.SettingsNavBackground;
        button.Click+=(_,_)=>SelectPage(key);navigation.Controls.Add(button);
        page.Visible=false;body.Controls.Add(page);
        pages.Add(key,(page,button));return page;
    }
    internal void SelectPage(string key){
        if(!pages.TryGetValue(key,out var entry))return;
        if(selected!=key){
            body.SuspendLayout();
            body.Visible=false;
            try{
                foreach(var value in pages.Values)value.Page.Visible=false;
                body.AutoScrollPosition=Point.Empty;
                selected=key;
                PageChanged?.Invoke(key);
                foreach(var (id,value) in pages){
                    value.Button.Quiet=id!=key;value.Button.BackColor=id==key?Theme.Selected:ActionButton.SettingsNavBackground;
                    value.Button.VioletAccent=id==key;value.Button.Invalidate();
                }
                entry.Page.BringToFront();
                entry.Page.Visible=true;
                FitPage();
            }finally{
                body.ResumeLayout(true);
                body.Visible=true;
                body.PerformLayout();
                body.Invalidate(true);
                body.Update();
            }
        }
    }
    void FitPage(){
        if(selected!=null&&pages.TryGetValue(selected,out var entry)){
            int width=Math.Max(160,body.ClientSize.Width-body.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth);
            if(entry.Page.Width!=width)entry.Page.Width=width;
        }
    }
    internal static Surface Card(string title,string subtitle,MenuSymbol symbol){
        var card=new Surface(1){Name="SettingsCard",BackColor=Color.FromArgb(40,29,65),
            GradientEnd=Color.FromArgb(23,21,44),BorderTint=Color.FromArgb(101,73,145),
            Padding=new Padding(18,14,18,14),Margin=new Padding(0,0,0,12),CornerRadius=17,RowCount=0};
        Add(card,Heading(title,subtitle,symbol,large:false));return card;
    }
    static Control Heading(string title,string subtitle,MenuSymbol symbol,bool large){
        var row=new SettingsPaintLayout{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=2,RowCount=1,BackColor=Color.Transparent,Margin=new Padding(0,0,0,large?18:12)};
        int iconSize=large?52:39;
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,iconSize+12));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.Controls.Add(new SettingsEmblem(symbol){Size=new Size(iconSize,iconSize),Margin=Padding.Empty,Anchor=AnchorStyles.Top|AnchorStyles.Left},0,0);
        var text=new SettingsPaintLayout{Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=2,BackColor=Color.Transparent,Margin=Padding.Empty};
        text.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        text.Controls.Add(Theme.Caption(title,large?20:14,true),0,0);
        var desc=Theme.Caption(subtitle,9.5f);desc.Margin=Padding.Empty;
        text.Controls.Add(desc,0,1);
        text.SizeChanged+=(_,_)=>{var size=new Size(Math.Max(100,text.ClientSize.Width-3),0);if(desc.MaximumSize!=size)desc.MaximumSize=size;};
        row.Controls.Add(text,1,0);return row;
    }
    internal static void Add(TableLayoutPanel target,params Control[] controls){
        foreach(var control in controls){
            int row=target.RowCount;
            target.RowCount=row+1;target.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if(control is SettingsToggle){control.AutoSize=false;control.Height=32;control.Dock=DockStyle.Top;control.Anchor=AnchorStyles.Left|AnchorStyles.Right;}
            else if(control is CheckBox or Label){control.Anchor=AnchorStyles.Left;control.Dock=DockStyle.None;}
            else if(control is ActionButton){control.Anchor=AnchorStyles.Left;control.Dock=DockStyle.None;}
            else control.Dock=DockStyle.Top;
            target.Controls.Add(control,0,row);
        }
    }
    internal static void Move(TableLayoutPanel target,params Control[] controls){
        foreach(var control in controls){
            if(control.Parent==target)continue;
            if(control.Parent is TableLayoutPanel previous){
                int removed=previous.GetRow(control);previous.Controls.Remove(control);
                foreach(Control other in previous.Controls){int row=previous.GetRow(other);if(row>removed)previous.SetRow(other,row-1);}
                if(removed>=0&&removed<previous.RowStyles.Count)previous.RowStyles.RemoveAt(removed);
                previous.RowCount=Math.Max(0,previous.RowCount-1);
            }
            Add(target,control);
        }
    }
    protected override void Dispose(bool disposing){
        if(disposing)foreach(var entry in pages.Values)if(entry.Page.Parent==null)entry.Page.Dispose();
        base.Dispose(disposing);
    }
    sealed class SettingsEmblem(MenuSymbol symbol):Control
    {
        protected override void OnPaintBackground(PaintEventArgs e){
            if(!Surface.PaintParentInterior(e.Graphics,this)){
                using var background=new SolidBrush(Parent?.BackColor.A==255?Parent.BackColor:Theme.Night);
                e.Graphics.FillRectangle(background,ClientRectangle);
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            if(Width<6||Height<6)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using var path=Theme.Round(new Rectangle(2,2,Width-4,Height-4),11);
            using var brush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(124,54,190),Color.FromArgb(64,31,111),45f);
            using var pen=new Pen(Color.FromArgb(167,103,220));
            g.FillPath(brush,path);g.DrawPath(pen,path);
            int size=(int)(Math.Min(Width,Height)*.53);
            MenuSymbols.Draw(g,symbol,new Rectangle((Width-size)/2,(Height-size)/2,size,size),Color.FromArgb(224,211,255));
        }
    }
}


// A CheckBox with native checked state, keyboard handling and accessibility.
// Only its painting is replaced; existing CheckedChanged handlers stay intact.
internal sealed class SettingsToggle : CheckBox{
    internal SettingsToggle(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|
            ControlStyles.AllPaintingInWmPaint|ControlStyles.SupportsTransparentBackColor,true);
        AutoSize=true;BackColor=Color.Transparent;Cursor=Cursors.Hand;
    }
    public override Size GetPreferredSize(Size proposedSize){
        if(SystemInformation.HighContrast)return base.GetPreferredSize(proposedSize);
        int track=LogicalToDeviceUnits(42),gap=LogicalToDeviceUnits(10);
        var text=TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        return new Size(track+gap+text.Width+LogicalToDeviceUnits(6),Math.Max(LogicalToDeviceUnits(28),text.Height+4));
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);FitText();}
    protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);FitText();}
    protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);FitText();}
    void FitText(){
        if(Width<60||AutoSize)return;
        int available=Math.Max(20,Width-LogicalToDeviceUnits(65));
        int height=Math.Max(LogicalToDeviceUnits(32),TextRenderer.MeasureText(Text,Font,new Size(available,0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+8);
        if(Height!=height)Height=height;
    }
    protected override void OnPaint(PaintEventArgs e){
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        var g=e.Graphics;
        // Background already painted by OnPaintBackground.
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int w=LogicalToDeviceUnits(40),h=LogicalToDeviceUnits(22);
        if(Width<w+2||Height<h)return;
        var r=new Rectangle(Width-w-2,(Height-h)/2,w,h);
        using var shape=Theme.Round(r,h/2);
        using Brush fill=Checked&&Enabled?new LinearGradientBrush(r,Color.FromArgb(119,48,222),Color.FromArgb(190,60,206),0f):
            new SolidBrush(Color.FromArgb(56,49,82));
        using var border=new Pen(Checked&&Enabled?Color.FromArgb(188,119,255):Color.FromArgb(104,93,135));
        g.FillPath(fill,shape);g.DrawPath(border,shape);
        int inset=LogicalToDeviceUnits(3),diameter=h-inset*2;
        using var knob=new SolidBrush(Enabled?Color.FromArgb(249,242,255):Theme.Muted);
        g.FillEllipse(knob,Checked?r.Right-inset-diameter:r.Left+inset,r.Top+inset,diameter,diameter);
        int available=Math.Max(1,Width-w-LogicalToDeviceUnits(15));
        TextRenderer.DrawText(g,Text,Font,new Rectangle(1,0,available,Height),
            Enabled?ForeColor:Theme.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
    protected override void OnPaintBackground(PaintEventArgs e){
        if(!Surface.PaintParentInterior(e.Graphics,this))base.OnPaintBackground(e);
    }
    protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
}

internal sealed class SettingsPageHost : Panel{
    internal SettingsPageHost(){
        DoubleBuffered=true;
        SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);WindowChrome.ApplyDarkControl(this);}
}

// Paint in local coordinates; never clear a parent's shared drawing target.
internal sealed class SettingsPaintLayout : TableLayoutPanel{
    internal SettingsPaintLayout(){
        DoubleBuffered=true;
        SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnPaintBackground(PaintEventArgs e){
        if(Surface.PaintParentInterior(e.Graphics,this))return;
        Color color=BackColor;
        for(Control? p=Parent;color.A!=255&&p!=null;p=p.Parent)color=p.BackColor;
        using var brush=new SolidBrush(color.A==255?color:Theme.Night);
        e.Graphics.FillRectangle(brush,ClientRectangle);
    }
}
