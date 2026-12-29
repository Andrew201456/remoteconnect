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
            using var fill=new SolidBrush(hc?SystemColors.Control:pressed?Theme.Selected:over?Theme.Hover:Theme.Button);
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
        fold.FlatAppearance.MouseOverBackColor=Color.FromArgb(80,66,119);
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
        var ink=hc?SystemColors.WindowText:Theme.Text;
        var muted=hc?ink:Theme.Muted;
        var accent=hc?ink:Problem?Theme.Error:Done?Color.FromArgb(95,235,185):Theme.Accent;
        var dim=hc?ink:Theme.Line;
        var state=g.Save();
        float scale=(float)Width/LogicalWidth;
        g.ScaleTransform(scale,scale);
        var box=new Rectangle(0,0,LogicalWidth,LogicalHeight);
        using var fill=new LinearGradientBrush(box,Theme.Device,Theme.Card,32f);
        fill.InterpolationColors=new ColorBlend{Colors=[Color.FromArgb(46,39,71),Color.FromArgb(31,30,46),Color.FromArgb(23,23,35)],Positions=[0,.44f,1]};
        if(hc)g.Clear(SystemColors.Window);else g.FillRectangle(fill,box);
        // Keep vector geometry in DIPs. Rasterize each line once at its final pixel size.
        void Label(string value,float size,int x,int y,int width,int height,Color color,bool bold=false,bool center=false,bool wrap=false){
            var saved=g.Save();
            g.ResetTransform();
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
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
            using var divider=new Pen(hc?dim:Color.FromArgb(34,211,200,255),1f/scale);
            g.DrawLine(divider,130,19,130,33);
            g.DrawLine(divider,20,154,452,154);
            var ring=new RectangleF(28,60,76,76);
            if(!hc){
                using var inset=new SolidBrush(Color.FromArgb(35,12,8,24));
                g.FillEllipse(inset,ring);
            }
            using var track=new Pen(hc?SystemColors.GrayText:Color.FromArgb(62,57,83),4);
            g.DrawEllipse(track,ring);
            float sweep=Finished?360:percent.HasValue?360*motion.Fraction:96;
            float start=percent.HasValue||Finished||hc?-90:(Environment.TickCount64%1450)*360f/1450-90;
            if(sweep>0){
                using var gradient=new LinearGradientBrush(ring,Done||Problem||hc?accent:Color.FromArgb(145,108,253),
                    Done||Problem||hc?accent:Color.FromArgb(204,189,255),45f);
                using var progress=new Pen(gradient,4){StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawArc(progress,ring,start,sweep);
            }
            if(percent.HasValue)Label(percent+"%",percent==100?21:24,26,67,80,60,ink,true,true);
            else if(Done||Problem)Label(Problem?"!":"✓",30,26,67,80,60,accent,true,true);
            else FlameMark.DrawVector(g,new Rectangle(48,80,36,36));
            Label(Title,21,128,55,328,34,ink,true);
            Label(Detail,15,129,91,Rejoining?304:320,61,muted,wrap:true);
            if(Finished){
                Label(Problem?"Έλεγξε την κατάσταση στο άλλο PC.":"Η συνεδρία παραμένει ενεργή.",14,20,159,426,36,accent,true);
            }else if(Rejoining){
                Label("Περιμένω να ανοίξει το άλλο PC…",14,20,157,432,30,accent,true,true);
                motion.Draw(g,new Rectangle(24,189,424,3));
            }else{
                int active=stage==UpdatePanelStage.Checking?-1:stage==UpdatePanelStage.Downloading?0:
                    stage==UpdatePanelStage.Installing?1:2;
                void Step(int n,int x,string title,int w){
                    bool past=n<active,live=n==active;
                    var color=past?Theme.Ready:live?accent:muted;
                    if(hc)color=ink;
                    using var dot=new SolidBrush(past||live?color:dim);
                    g.FillEllipse(dot,x,170,17,17);
                    Label(past?"✓":(n+1).ToString(),11,x,168,17,20,hc?SystemColors.Window:past||live?Theme.Night:ink,true,true);
                    Label(title,13,x+22,164,w,28,color,live);
                }
                Step(0,24,"Λήψη",54);
                Step(1,159,"Εγκατάσταση",100);
                Step(2,348,"Σύνδεση",82);
                g.DrawLine(divider,97,178,142,178);
                g.DrawLine(divider,283,178,331,178);
            }
        }
        using var border=new Pen(hc?ink:Color.FromArgb(90,166,156,204),1f/scale);
        using var path=Theme.Round(new Rectangle(1,1,LogicalWidth-2,LogicalHeight-2),19);
        g.DrawPath(border,path);
        g.Restore(state);
    }

    protected override void Dispose(bool disposing){
        if(disposing){dismiss.Dispose();motion.Dispose();}
        base.Dispose(disposing);
    }
}
