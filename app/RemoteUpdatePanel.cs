using System.Drawing.Drawing2D;
using System.Drawing.Text;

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
    readonly Bitmap mark=FlameMark.AppIcon.ToBitmap();
    readonly Button fold=new(){Name="RemoteUpdateFold",FlatStyle=FlatStyle.Flat,TabStop=true,
        Font=new Font("Segoe UI",13),BackColor=Color.FromArgb(49,45,68),ForeColor=Theme.Text,Padding=Padding.Empty};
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
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        bool hc=SystemInformation.HighContrast;
        var ink=hc?SystemColors.WindowText:Theme.Text;
        var muted=hc?ink:Color.FromArgb(194,192,218);
        var accent=hc?ink:Problem?Theme.Error:Done?Color.FromArgb(95,235,185):Color.FromArgb(193,163,255);
        var dim=hc?ink:Color.FromArgb(80,73,109);
        var state=g.Save();
        g.ScaleTransform((float)Width/LogicalWidth,(float)Height/LogicalHeight);
        var box=new Rectangle(0,0,LogicalWidth,LogicalHeight);
        using var fill=new LinearGradientBrush(box,Color.FromArgb(48,34,84),Color.FromArgb(15,19,35),24f);
        fill.InterpolationColors=new ColorBlend{Colors=[Color.FromArgb(51,35,86),Color.FromArgb(27,25,48),Color.FromArgb(16,21,36)],Positions=[0,.47f,1]};
        if(hc)g.Clear(SystemColors.Window);else g.FillRectangle(fill,box);
        void Label(string value,float size,float x,float y,float width,float height,Color color,bool bold=false,bool center=false,bool wrap=false){
            using var font=new Font(bold?"Segoe UI Semibold":"Segoe UI",size,FontStyle.Regular,GraphicsUnit.Pixel);
            using var brush=new SolidBrush(color);
            using var format=new StringFormat{Alignment=center?StringAlignment.Center:StringAlignment.Near,
                LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,
                FormatFlags=wrap?StringFormatFlags.LineLimit:StringFormatFlags.NoWrap};
            g.DrawString(value,font,brush,new RectangleF(x,y,width,height),format);
        }
        if(compact){
            g.DrawImage(mark,new Rectangle(16,16,24,24));
            Label(Title+(percent.HasValue?"  ·  "+percent+"%":""),15,48,6,224,40,ink,true);
            motion.Draw(g,new Rectangle(17,48,288,3));
        }else{
            g.DrawImage(mark,new Rectangle(20,15,23,23));
            Label("FlameDesk",14,49,12,80,30,ink,true);
            Label(peer,13,137,12,156,30,muted);
            if(version.Length>0)Label(version,13,298,12,118,30,accent,true,true);
            using var divider=new Pen(hc?dim:Color.FromArgb(44,211,200,255));
            g.DrawLine(divider,125,20,125,34);
            g.DrawLine(divider,20,154,452,154);
            var ring=new RectangleF(29,57,82,82);
            using var track=new Pen(hc?SystemColors.GrayText:Color.FromArgb(64,55,94),7);
            g.DrawEllipse(track,ring);
            float sweep=Finished?360:percent.HasValue?360*motion.Fraction:96;
            float start=percent.HasValue||Finished||hc?-90:(Environment.TickCount64%1450)*360f/1450-90;
            if(sweep>0){
                using var gradient=new LinearGradientBrush(ring,Done||Problem||hc?accent:Color.FromArgb(142,101,255),
                    Done||Problem||hc?accent:Color.FromArgb(110,225,255),45f);
                using var progress=new Pen(gradient,7){StartCap=LineCap.Round,EndCap=LineCap.Round};
                if(!hc){
                    using var halo=new Pen(Color.FromArgb(29,accent),15){StartCap=LineCap.Round,EndCap=LineCap.Round};
                    g.DrawArc(halo,ring,start,sweep);
                }
                g.DrawArc(progress,ring,start,sweep);
            }
            if(percent.HasValue)Label(percent+"%",percent==100?21:24,30,67,80,60,ink,true,true);
            else if(Done||Problem)Label(Problem?"!":"✓",30,30,67,80,60,accent,true,true);
            else g.DrawImage(mark,new Rectangle(52,80,36,36));
            Label(Title,20,133,59,327,35,ink,true);
            Label(Detail,14,134,92,313,45,muted,wrap:true);
            if(Finished){
                Label(Problem?"Έλεγξε την κατάσταση στο άλλο PC.":"Η συνεδρία παραμένει ενεργή.",14,20,159,426,36,accent,true);
            }else if(Rejoining){
                Label("Περιμένω να ανοίξει το άλλο PC…",14,20,164,426,28,accent,true,true);
                motion.Draw(g,new Rectangle(24,195,424,3));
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
        using var border=new Pen(hc?ink:Color.FromArgb(135,144,122,198),1.2f);
        using var path=Theme.Round(new Rectangle(1,1,LogicalWidth-2,LogicalHeight-2),19);
        g.DrawPath(border,path);
        g.Restore(state);
    }

    protected override void Dispose(bool disposing){
        if(disposing){dismiss.Dispose();motion.Dispose();mark.Dispose();}
        base.Dispose(disposing);
    }
}
