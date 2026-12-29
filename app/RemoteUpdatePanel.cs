using System.Drawing.Drawing2D;

internal enum UpdatePanelStage
{
    Checking, Downloading, Installing, Restarting, Reconnecting, Installed, Current, Unconfirmed, Failed, Unavailable
}

// Reconnecting is a session state, not an updater stage; no download/install checklist.
// Viewer-only, modeless surface. It stays outside the scrollable image and
// never forwards a click on the panel to the remote desktop.
internal sealed class RemoteUpdatePanel : Control
{
    const int CardWidth=472,CardHeight=206,StripWidth=322,StripHeight=58;
    readonly UpdateProgressMotion motion;
    readonly System.Windows.Forms.Timer dismiss=new(){Interval=7500};
    sealed class PanelButton : Button
    {
        bool over,pressed;
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=pressed=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            bool hc=SystemInformation.HighContrast;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var shape=Theme.Round(new Rectangle(1,1,Width-2,Height-2),Width/4);
            using var fill=new SolidBrush(hc?SystemColors.Control:pressed?Theme.Selected:over?Appearance.Track:Appearance.Field);
            g.FillPath(fill,shape);
            using var pen=new Pen(hc?SystemColors.ControlText:over||Focused?Theme.Text:Theme.Muted,Math.Max(1.5f,Width/18f)){
                StartCap=LineCap.Round,EndCap=LineCap.Round};
            if(Focused&&ShowFocusCues)g.DrawPath(pen,shape);
            int c=Width/2,d=Width/6;
            if(Text=="×"){
                g.DrawLine(pen,c-d,c-d,c+d,c+d);
                g.DrawLine(pen,c+d,c-d,c-d,c+d);
            }else{
                g.DrawLine(pen,c-d,c,c+d,c);
                if(Text=="+")g.DrawLine(pen,c,c-d,c,c+d);
            }
        }
    }
    readonly Button fold=new PanelButton(){Name="RemoteUpdateFold",FlatStyle=FlatStyle.Flat,TabStop=true,
        Font=new Font("Segoe UI",13),BackColor=Color.Transparent,ForeColor=Theme.Text,Padding=Padding.Empty};
    string peer="",version="";
    bool open,compact;
    UpdatePanelStage stage;
    int? percent;
    internal Action? LayoutRequested;
    internal Action? ReturnFocus;
    internal bool IsOpen=>open;
    internal bool Compact=>compact;
    internal int? Percent=>percent;
    internal UpdatePanelStage Stage=>stage;

    bool Done=>stage is UpdatePanelStage.Current or UpdatePanelStage.Installed;
    bool Problem=>stage is UpdatePanelStage.Failed or UpdatePanelStage.Unavailable or UpdatePanelStage.Unconfirmed;
    bool Finished=>Done||Problem;
    bool Rejoining=>stage==UpdatePanelStage.Reconnecting;
    int LogicalWidth=>compact?StripWidth:CardWidth;
    int LogicalHeight=>compact?StripHeight:CardHeight;
    string Title=>stage switch{
        UpdatePanelStage.Checking=>"Έλεγχος έκδοσης",
        UpdatePanelStage.Downloading=>"Λήψη ενημέρωσης",
        UpdatePanelStage.Installing=>"Εγκατάσταση",
        UpdatePanelStage.Restarting=>"Επανεκκίνηση FlameDesk",
        UpdatePanelStage.Reconnecting=>"Επανασύνδεση",
        UpdatePanelStage.Installed=>"Η ενημέρωση ολοκληρώθηκε",
        UpdatePanelStage.Current=>"Τελευταία έκδοση",
        UpdatePanelStage.Unconfirmed=>"Χρειάζεται επιβεβαίωση",
        UpdatePanelStage.Unavailable=>"Μη διαθέσιμη ενημέρωση",
        _=>"Η ενημέρωση απέτυχε"
    };
    string Detail=>stage switch{
        UpdatePanelStage.Checking=>"Αναζήτηση νέας έκδοσης για το άλλο PC.",
        UpdatePanelStage.Downloading=>"Η λήψη γίνεται στο άλλο PC. Μπορείς να συνεχίσεις την εργασία σου.",
        UpdatePanelStage.Installing=>"Το FlameDesk θα ανοίξει ξανά αυτόματα στο άλλο PC.",
        UpdatePanelStage.Restarting=>"Η σύνδεση θα διακοπεί για λίγο.",
        UpdatePanelStage.Reconnecting=>"Το άλλο PC εκκινεί. Η επανασύνδεση θα συνεχιστεί αυτόματα.",
        UpdatePanelStage.Installed=>"Η νέα έκδοση επιβεβαιώθηκε και η σύνδεση επανήλθε.",
        UpdatePanelStage.Current=>"Το FlameDesk στο άλλο PC είναι ήδη ενημερωμένο.",
        UpdatePanelStage.Unconfirmed=>"Η σύνδεση επανήλθε, αλλά η νέα έκδοση δεν επιβεβαιώθηκε.",
        UpdatePanelStage.Unavailable=>"Η ενημέρωση δεν μπορεί να συνεχιστεί στο άλλο PC αυτή τη στιγμή.",
        _=>"Δοκίμασε ξανά από τη γραμμή εργαλείων."
    };

    internal RemoteUpdatePanel(){
        Name="RemoteUpdatePanel";
        Visible=false;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
            ControlStyles.ResizeRedraw|ControlStyles.Opaque,true);
        SetStyle(ControlStyles.Selectable,false);
        TabStop=false;
        AccessibleRole=AccessibleRole.StatusBar;
        motion=new UpdateProgressMotion(this);
        fold.FlatAppearance.BorderSize=0;
        fold.FlatAppearance.MouseOverBackColor=Color.FromArgb(72,72,74);
        fold.Click+=(_,_)=>{
            if(Finished)Clear();
            else{compact=!compact;RefreshLayout();}
            ReturnFocus?.Invoke();
        };
        Controls.Add(fold);
        dismiss.Tick+=(_,_)=>Clear();
    }

    internal void Present(UpdatePanelStage next,string computer,Version? release=null,int? progress=null){
        // The session toolbar already reports this result. Remove the checking card immediately.
        if(next is UpdatePanelStage.Current or UpdatePanelStage.Installed){Clear();return;}
        dismiss.Stop();
        if(!open||next==UpdatePanelStage.Checking){
            peer=computer;
            version="";
            compact=false;
        }
        if(release!=null)version="v"+release.ToString(3);
        if(next!=stage)motion.Set(false,null);
        open=true;
        stage=next;
        percent=next==UpdatePanelStage.Installed?100:progress;
        if(Finished||Rejoining)compact=false;
        if(Finished)dismiss.Start();
        motion.Set(!Finished,percent);
        AccessibleName=Title;
        AccessibleDescription=string.Join(" · ",new[]{peer,version,percent.HasValue?percent+"%":"",Detail}.Where(s=>s.Length>0));
        RefreshLayout();
    }

    void RefreshLayout(){
        fold.Visible=!Rejoining;
        fold.Text=Finished?"×":compact?"+":"−";
        fold.AccessibleName=Finished?"Κλείσιμο":compact?"Ανάπτυξη ενημέρωσης":"Σύμπτυξη ενημέρωσης";
        LayoutRequested?.Invoke();
        Invalidate();
    }

    internal void Place(Size area,int top,int right){
        if(!open||area.Width<80||area.Height<80){Hide();return;}
        float scale=Math.Min(DeviceDpi/96f,Math.Min((area.Width-16f)/LogicalWidth,(area.Height-16f)/LogicalHeight));
        int D(int n)=>(int)Math.Round(n*scale);
        int width=D(LogicalWidth),height=D(LogicalHeight);
        int x=Rejoining?(area.Width-width)/2:Math.Clamp(right-width,8,area.Width-width-8);
        int y=Rejoining?(area.Height-height)/2:Math.Clamp(top,8,area.Height-height-8);
        var bounds=new Rectangle(x,y,width,height);
        if(Bounds!=bounds)Bounds=bounds;
        fold.Bounds=new Rectangle(width-D(44),D(compact?13:12),D(30),D(30));
        if(!Visible){Show();BringToFront();}
    }

    internal void Clear(){
        dismiss.Stop();
        open=compact=false;
        peer=version="";
        percent=null;
        motion.Set(false,null);
        Hide();
    }

    protected override void OnVisibleChanged(EventArgs e){
        base.OnVisibleChanged(e);
        motion?.RefreshVisibility();
    }
    protected override void OnSizeChanged(EventArgs e){
        base.OnSizeChanged(e);
        if(Width>1&&Height>1){
            using var outline=Theme.Round(ClientRectangle,Math.Max(2,Width*20/LogicalWidth));
            Region=new Region(outline);
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){
        if(Width<2||Height<2)return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        bool hc=SystemInformation.HighContrast;
        var ink=hc?SystemColors.WindowText:Appearance.Ink;
        var muted=hc?ink:Appearance.Muted;
        var accent=hc?ink:Problem?Color.FromArgb(255,69,58):Color.FromArgb(10,132,255);
        var dim=hc?ink:Appearance.Track;
        var state=g.Save();
        float scale=(float)Width/LogicalWidth;
        g.ScaleTransform(scale,scale);
        var box=new Rectangle(0,0,LogicalWidth,LogicalHeight);
        using var fill=new SolidBrush(hc?SystemColors.Window:Appearance.Card);
        g.FillRectangle(fill,box);
        // Keep vector geometry in DIPs. Rasterize each line once at its final pixel size.
        void Label(string value,float size,int x,int y,int width,int height,Color color,bool bold=false,bool center=false,bool wrap=false){
            var saved=g.Save();
            g.ResetTransform();
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            int D(int n)=>(int)Math.Round(n*scale);
            using var font=new Font(bold?"Segoe UI Semibold":"Segoe UI",Math.Max(1,size*scale),FontStyle.Regular,GraphicsUnit.Pixel);
            var boxPx=Rectangle.FromLTRB(D(x),D(y),D(x+width),D(y+height));
            using var brush=new SolidBrush(color);
            using var format=new StringFormat(StringFormat.GenericTypographic){
                Alignment=center?StringAlignment.Center:StringAlignment.Near,
                LineAlignment=wrap?StringAlignment.Near:StringAlignment.Center,
                Trimming=StringTrimming.EllipsisCharacter,
                FormatFlags=wrap?StringFormatFlags.LineLimit:StringFormatFlags.NoWrap};
            g.DrawString(value,font,brush,boxPx,format);
            g.Restore(saved);
        }
        if(compact){
            FlameMark.DrawVector(g,new Rectangle(16,16,24,24));
            Label(Title+(percent.HasValue?"  ·  "+percent+"%":""),15,48,6,224,40,ink,true);
            motion.Draw(g,new Rectangle(17,48,288,3));
        }else{
            FlameMark.DrawVector(g,new Rectangle(20,15,22,22));
            Label("FlameDesk",14,50,11,80,30,ink,true);
            Label(peer,13,143,11,150,30,muted);
            if(version.Length>0)Label(version,13,298,11,118,30,accent,true,true);
            using var divider=new Pen(hc?dim:Appearance.Light?Color.FromArgb(28,0,0,0):Color.FromArgb(28,255,255,255),1f/scale);
            g.DrawLine(divider,20,52,452,52);
            var ring=new RectangleF(34,78,44,44);
            using var track=new Pen(hc?SystemColors.GrayText:Appearance.Track,2.2f);
            g.DrawEllipse(track,ring);
            float sweep=Finished?360:percent.HasValue?360*motion.Fraction:84;
            float start=percent.HasValue||Finished||hc?-90:(Environment.TickCount64%1200)*360f/1200-90;
            if(sweep>0){
                using var progress=new Pen(accent,2.2f){StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawArc(progress,ring,start,sweep);
            }
            if(percent.HasValue)Label(percent+"%",percent==100?13:14,30,82,52,36,ink,true,true);
            else if(Done||Problem)Label(Problem?"!":"✓",16,30,82,52,36,accent,true,true);
            Label(Title,18,96,72,340,28,ink,true);
            Label(Detail,13,96,102,Rejoining?340:348,40,muted,wrap:true);
            if(Finished){
                Label(Problem?"Έλεγξε την κατάσταση στο άλλο PC.":"Η συνεδρία παραμένει ενεργή.",13,24,164,424,28,accent,true);
            }else if(Rejoining){
                Label("Περιμένω να ανοίξει το άλλο PC…",13,24,164,424,26,muted,true,true);
                motion.Draw(g,new Rectangle(24,194,424,3));
            }else{
                int active=stage==UpdatePanelStage.Checking?-1:stage==UpdatePanelStage.Downloading?0:
                    stage==UpdatePanelStage.Installing?1:2;
                void Step(int n,int x,string title,int w){
                    bool past=n<active,live=n==active;
                    var color=past?Color.FromArgb(48,209,88):live?accent:muted;
                    if(hc)color=ink;
                    Label(past?"✓":(n+1).ToString(),12,x,166,16,20,color,true,true);
                    Label(title,12,x+18,164,w,24,color,live);
                }
                Step(0,24,"Λήψη",70);
                Step(1,168,"Εγκατάσταση",110);
                Step(2,340,"Σύνδεση",90);
            }
        }
        using var border=new Pen(hc?ink:Appearance.Light?Color.FromArgb(40,0,0,0):Color.FromArgb(36,255,255,255),1f/scale);
        using var path=Theme.Round(new Rectangle(1,1,LogicalWidth-2,LogicalHeight-2),14);
        g.DrawPath(border,path);
        g.Restore(state);
    }

    protected override void Dispose(bool disposing){
        if(disposing){dismiss.Dispose();motion.Dispose();}
        base.Dispose(disposing);
    }
}
