using System.Drawing.Drawing2D;

// Dedicated settings workspace with one scrollable page and stable navigation.
internal sealed class SettingsWorkspace : TableLayoutPanel
{
    readonly Dictionary<string,(TableLayoutPanel Page,ActionButton Button)> pages=[];
    readonly Panel body=new(){Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.FromArgb(19,15,39),Padding=new Padding(22,18,22,18),Margin=Padding.Empty};
    readonly FlowLayoutPanel navigation=new(){Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
        FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10,16,10,0),Margin=Padding.Empty,BackColor=ActionButton.SettingsNavBackground};
    string? selected;
    internal event Action<string>? PageChanged;
    internal SettingsWorkspace(){
        Name="SettingsWorkspace";Dock=DockStyle.Fill;Margin=Padding.Empty;
        BackColor=Color.FromArgb(19,15,39);ColumnCount=2;RowCount=2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        RowStyles.Add(new RowStyle(SizeType.Absolute,55));RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var header=new BufferedLayoutPanel{Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=new Padding(16,6,16,6),
            BackColor=Color.FromArgb(29,23,53),ColumnCount=2,RowCount=1};
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.Controls.Add(new HomeEmblem(HomeSymbol.Flame){Size=new Size(34,34),Anchor=AnchorStyles.Left,Margin=Padding.Empty},0,0);
        var title=Theme.Caption(Program.AppName+"  —  Ρυθμίσεις",15,true);title.Anchor=AnchorStyles.Left;title.Margin=Padding.Empty;
        header.Controls.Add(title,1,0);Controls.Add(header,0,0);SetColumnSpan(header,2);
        var sidebar=new HomeNavigation{Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Color.FromArgb(24,18,43)};
        sidebar.Controls.Add(navigation);Controls.Add(sidebar,0,1);Controls.Add(body,1,1);
        body.SizeChanged+=(_,_)=>FitPage();
    }
    internal TableLayoutPanel AddPage(string key,string label,string title,string subtitle,MenuSymbol symbol){
        var page=new TableLayoutPanel{Name="SettingsPage_"+key,Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=0,Margin=Padding.Empty,BackColor=body.BackColor};
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        Add(page,Heading(title,subtitle,symbol,large:true));
        var button=new ActionButton{Name="SettingsNav_"+key,Text=label,AccessibleName=label,AutoSize=false,Size=new Size(168,42),
            Font=new Font("Segoe UI Semibold",10),LeadingSymbol=symbol,Margin=new Padding(0,0,0,7),
            BackColor=ActionButton.SettingsNavBackground,Quiet=true,SettingsNavStyle=true};
        button.FlatAppearance.MouseOverBackColor=ActionButton.SettingsNavHover;
        button.FlatAppearance.MouseDownBackColor=ActionButton.SettingsNavBackground;
        button.Click+=(_,_)=>SelectPage(key);navigation.Controls.Add(button);
        pages.Add(key,(page,button));return page;
    }
    internal void SelectPage(string key){
        if(!pages.TryGetValue(key,out var entry))return;
        if(selected!=key){
            body.SuspendLayout();
            try{
                if(selected!=null&&pages.TryGetValue(selected,out var old))body.Controls.Remove(old.Page);
                selected=key;body.Controls.Add(entry.Page);
                foreach(var (id,value) in pages){
                    value.Button.Quiet=id!=key;value.Button.BackColor=id==key?Theme.Selected:ActionButton.SettingsNavBackground;
                    value.Button.VioletAccent=id==key;value.Button.Invalidate();
                }
                PageChanged?.Invoke(key);body.AutoScrollPosition=Point.Empty;FitPage();
            }finally{body.ResumeLayout(true);}
        }
    }
    void FitPage(){
        if(selected!=null&&pages.TryGetValue(selected,out var entry)){
            int width=Math.Max(160,body.ClientSize.Width-body.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth);
            if(entry.Page.Width!=width)entry.Page.Width=width;
        }
    }
    internal static Surface Card(string title,string subtitle,MenuSymbol symbol){
        var card=new Surface(1){Name="SettingsCard",BackColor=Color.FromArgb(48,31,76),
            GradientEnd=Color.FromArgb(25,21,49),BorderTint=Color.FromArgb(119,77,166),
            Padding=new Padding(16,13,16,13),Margin=new Padding(0,0,0,12),CornerRadius=17,RowCount=0};
        Add(card,Heading(title,subtitle,symbol,large:false));return card;
    }
    static Control Heading(string title,string subtitle,MenuSymbol symbol,bool large){
        var row=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=2,RowCount=1,Margin=new Padding(0,0,0,large?18:12)};
        int iconSize=large?52:39;
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,iconSize+12));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.Controls.Add(new SettingsEmblem(symbol){Size=new Size(iconSize,iconSize),Margin=Padding.Empty,Anchor=AnchorStyles.Top|AnchorStyles.Left},0,0);
        var text=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            ColumnCount=1,RowCount=2,Margin=Padding.Empty};
        text.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        text.Controls.Add(Theme.Caption(title,large?18:12,true),0,0);
        var desc=Theme.Caption(subtitle,9);desc.Margin=Padding.Empty;
        text.Controls.Add(desc,0,1);
        text.SizeChanged+=(_,_)=>{var size=new Size(Math.Max(100,text.ClientSize.Width-3),0);if(desc.MaximumSize!=size)desc.MaximumSize=size;};
        row.Controls.Add(text,1,0);return row;
    }
    internal static void Add(TableLayoutPanel target,params Control[] controls){
        foreach(var control in controls){
            int row=target.RowCount;
            target.RowCount=row+1;target.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if(control is CheckBox or Label){control.Anchor=AnchorStyles.Left;control.Dock=DockStyle.None;}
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
        protected override void OnPaint(PaintEventArgs e){
            if(Width<3||Height<3)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Parent?.BackColor??Theme.Night);
            using var path=Theme.Round(new Rectangle(1,1,Width-2,Height-2),11);
            using var brush=new LinearGradientBrush(ClientRectangle,Color.FromArgb(124,54,190),Color.FromArgb(64,31,111),45f);
            using var pen=new Pen(Color.FromArgb(167,103,220));
            g.FillPath(brush,path);g.DrawPath(pen,path);
            int size=(int)(Math.Min(Width,Height)*.53);
            MenuSymbols.Draw(g,symbol,new Rectangle((Width-size)/2,(Height-size)/2,size,size),Color.FromArgb(224,211,255));
        }
    }
}
