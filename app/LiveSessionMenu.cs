internal sealed class LiveSessionMenu : ContextMenuStrip
{
    readonly Action<LiveStreamOptions> optionChanged;
    readonly Action<int> volumeChanged;
    readonly List<(ToolStripMenuItem Item,Func<int> Selected,int Value,Func<bool> Available)> choices=[];
    readonly ToolStripMenuItem adaptive=new("Αυτόματη προσαρμογή");
    readonly ToolStripLabel modeSummary=new("ΡΟΗ · ΧΕΙΡΟΚΙΝΗΤΗ"){Margin=new Padding(8,5,8,2)};
    readonly ToolStripMenuItem audio=new("Ήχος συστήματος");
    readonly ToolStripMenuItem audioPermission=new("Χρειάζεται άδεια στο άλλο PC"){Enabled=false};
    readonly ToolStripMenuItem volumeLabel=new("Τοπική ένταση · 100%"){Enabled=false};
    readonly TrackBar volume=new(){Minimum=0,Maximum=100,Value=100,TickStyle=TickStyle.None,
        AutoSize=false,Size=new Size(205,30),AccessibleName="Τοπική ένταση"};
    readonly TextBox metrics=new(){ReadOnly=true,Multiline=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
        BorderStyle=BorderStyle.None,Size=new Size(505,170),AccessibleName="Μετρήσεις συνεδρίας"};
    readonly ToolStripMenuItem copyMetrics=new("Αντιγραφή μετρήσεων"){Enabled=false};
    LiveStreamOptions options=new();
    bool canWindows,canFfmpeg,can444,canAudio,synchronizingVolume;
    int hardware;
    Rectangle menuArea;
    internal const string DetailLabel="Προτεραιότητα στην ανάλυση",BalancedLabel="Ισορροπημένο",FastLabel="Βελτιστοποίηση απόκρισης";
    internal static readonly LiveStreamOptions FastProfile=LiveStreamOptions.ForProfile(1);
    internal static readonly LiveStreamOptions BalancedProfile=LiveStreamOptions.ForProfile(0);
    internal static readonly LiveStreamOptions DetailProfile=LiveStreamOptions.ForProfile(3);
    readonly List<(ToolStripMenuItem Item,LiveStreamOptions Profile)> profiles=[];
    readonly List<ToolStripMenuItem> manualGroups=[];
    bool liveTuning=true;
    int selectedProfile;

    internal LiveSessionMenu(Action<LiveStreamOptions> optionChanged,Action<int> volumeChanged)
    {
        this.optionChanged=optionChanged;
        this.volumeChanged=volumeChanged;
        Theme.StyleMenu(this);
        ShowCheckMargin=true;ShowImageMargin=false;ShowItemToolTips=true;
        if(!SystemInformation.HighContrast)modeSummary.ForeColor=Theme.Muted;
        Items.Add(modeSummary);
        adaptive.ToolTipText="Επιλέγει αυτόματα GPU/encoder, συμπίεση, bitrate και FPS. Κάθε χειροκίνητη επιλογή την απενεργοποιεί.";
        adaptive.Click+=(_,_)=>SelectOptions(options.Adaptive?LiveStreamOptions.ForProfile(selectedProfile,options.Audio):LiveStreamOptions.ForAutomatic(options.Audio));
        Items.Add(adaptive);
        Items.Add(new ToolStripSeparator());
        Opening+=(_,_)=>{
            var source=SourceControl;
            menuArea=source==null?Screen.FromPoint(Cursor.Position).WorkingArea:
                Screen.FromControl((Control?)source.FindForm()??source).WorkingArea;
        };
        Opened+=(_,_)=>KeepOnSessionScreen(this);
        var profileMenu=AddSubmenu("Προφίλ ροής");
        foreach(var (label,profile,description) in new[]{
            (DetailLabel,DetailProfile,"Πιο καθαρή εικόνα, υψηλότερες απαιτήσεις σύνδεσης"),
            (BalancedLabel,BalancedProfile,"Ισορροπία ποιότητας και ταχύτητας"),
            (FastLabel,FastProfile,"Χαμηλότερη καθυστέρηση και λιγότερη χρήση πόρων")}){
            var item=new ToolStripMenuItem(label){ToolTipText=description};
            item.Click+=(_,_)=>SelectOptions(profile with {Audio=options.Audio});
            profileMenu.DropDownItems.Add(item);
            profiles.Add((item,profile));
        }
        Items.Add(new ToolStripSeparator());
        if(!SystemInformation.HighContrast){
            volume.BackColor=Theme.Card;
            metrics.BackColor=Theme.Field;
            metrics.ForeColor=Theme.Text;
        }
        AddChoices("Κωδικοποιητής H.264",()=>options.Encoder,
            value=>options with {Encoder=value,Chroma=options.Chroma==444&&!Supports444((H264Backend)value)?0:options.Chroma},
            Enum.GetValues<H264Backend>().Select(backend=>((int)backend,H264Backends.Name(backend))).ToArray(),
            value=>(H264Backend)value switch {
                H264Backend.Auto=>true,H264Backend.Windows=>canWindows,H264Backend.X264=>canFfmpeg,
                _=>H264Backends.Has(hardware,(H264Backend)value)
            });
        AddChoices("Χρώμα",()=>options.Chroma,value=>options with {Chroma=value},
            [(0,"Αυτόματα"),(420,"4:2:0"),(444,"4:4:4")],value=>value!=444||Supports444((H264Backend)options.Encoder));
        AddChoices("Ρυθμός καρέ",()=>options.Fps,value=>options with {Fps=value},
            [(0,"Αυτόματα"),(15,"15 FPS"),(24,"24 FPS"),(30,"30 FPS"),(45,"45 FPS"),(60,"60 FPS")]);
        AddChoices("Bitrate",()=>options.BitrateKbps,value=>options with {BitrateKbps=value},
            [(0,"Αυτόματα"),(800,"0,8 Mbps"),(1200,"1,2 Mbps"),(1600,"1,6 Mbps"),(2000,"2 Mbps"),
             (2500,"2,5 Mbps"),(3200,"3,2 Mbps"),(4000,"4 Mbps"),(5200,"5,2 Mbps")]);

        Items.Add(new ToolStripSeparator());

        var audioMenu=AddSubmenu("Ήχος");
        manualGroups.Add(audioMenu);
        audio.Click+=(_,_)=>{if(canAudio)SelectOptions(options with {Audio=!options.Audio});};
        volume.ValueChanged+=(_,_)=>{
            volumeLabel.Text=$"Τοπική ένταση · {volume.Value}%";
            if(!synchronizingVolume&&canAudio)this.volumeChanged(volume.Value);
        };
        audioMenu.DropDownItems.AddRange([audio,audioPermission,volumeLabel,Host(volume)]);

        var measurements=AddSubmenu("Μετρήσεις συνεδρίας");
        copyMetrics.Click+=(_,_)=>{
            if(!copyMetrics.Enabled)return;
            try{Clipboard.SetText(metrics.Text);}catch(System.Runtime.InteropServices.ExternalException){}
        };
        measurements.DropDownItems.AddRange([Host(metrics),copyMetrics]);
        var reset=new ToolStripMenuItem("Επαναφορά προφίλ");
        reset.Click+=(_,_)=>{
            SelectOptions(LiveStreamOptions.ForProfile(selectedProfile,options.Audio));
            volume.Value=100;
        };
        Items.Add(reset);
        manualGroups.Add(reset);
        SetDiagnostics(null);
    }

    internal void Configure(LiveStreamOptions current,int currentVolume,bool windows,bool ffmpeg,bool chroma444,bool audioAllowed,int hardwareEncoders=0,int qualityMode=0,bool supportsLiveTuning=true)
    {
        options=current;
        liveTuning=supportsLiveTuning;
        selectedProfile=current.Profile>=0?current.Profile:qualityMode==2?0:qualityMode;
        hardware=hardwareEncoders;
        canWindows=windows;canFfmpeg=ffmpeg;can444=chroma444;canAudio=audioAllowed;
        synchronizingVolume=true;
        volume.Value=Math.Clamp(currentVolume,0,100);
        synchronizingVolume=false;
        RefreshSelections();
    }

    bool Supports444(H264Backend backend)=>can444&&canFfmpeg&&backend is H264Backend.Auto or H264Backend.X264;

    internal void SetDiagnostics(string? text)
    {
        string display=text??"Αναμονή μετρήσεων…";
        if(metrics.Text!=display)metrics.Text=display;
        copyMetrics.Enabled=text!=null;
    }

    static ToolStripControlHost Host(Control control)=>new(control){
        AutoSize=false,Size=control.Size,Margin=new Padding(8,3,8,3)
    };

    internal static Point ClampMenuLocation(Rectangle bounds,Rectangle area)=>new(
        Math.Clamp(bounds.X,area.Left,Math.Max(area.Left,area.Right-bounds.Width)),
        Math.Clamp(bounds.Y,area.Top,Math.Max(area.Top,area.Bottom-bounds.Height)));

    void KeepOnSessionScreen(ToolStripDropDown menu)
    {
        if(menuArea.IsEmpty)return;
        var point=ClampMenuLocation(menu.Bounds,menuArea);
        if(menu.Location!=point)menu.Location=point;
    }

    internal ToolStripMenuItem AddSubmenu(string label,int position=-1)
    {
        var item=new ToolStripMenuItem(label);
        Theme.StyleMenu(item.DropDown);
        item.DropDownOpening+=(_,_)=>{
            if(menuArea.IsEmpty)return;
            var owner=item.Owner;
            if(owner==null)return;
            var anchor=owner.RectangleToScreen(item.Bounds);
            int width=Math.Max(item.DropDown.Width,item.DropDown.GetPreferredSize(Size.Empty).Width);
            int right=menuArea.Right-anchor.Right,left=anchor.Left-menuArea.Left;
            item.DropDownDirection=right>=width||right>=left?ToolStripDropDownDirection.Right:ToolStripDropDownDirection.Left;
        };
        item.DropDownOpened+=(_,_)=>KeepOnSessionScreen(item.DropDown);
        item.Padding=new Padding(5,3,5,3);
        if(item.DropDown is ToolStripDropDownMenu menu){menu.ShowCheckMargin=true;menu.ShowImageMargin=false;}
        if(position<0)Items.Add(item);else Items.Insert(position,item);
        return item;
    }

    void AddChoices(string label,Func<int> selected,Func<int,LiveStreamOptions> select,
        (int Value,string Text)[] entries,Func<int,bool>? available=null)
    {
        var submenu=AddSubmenu(label);
        manualGroups.Add(submenu);
        foreach(var (value,text) in entries){
            var item=new ToolStripMenuItem(text);
            item.Padding=new Padding(5,3,5,3);
            item.Click+=(_,_)=>{
                if(!item.Enabled)return;
                if(options.Adaptive)options=LiveStreamOptions.ForProfile(selectedProfile,options.Audio);
                SelectOptions(select(value) with {Adaptive=false},force:true);
            };
            submenu.DropDownItems.Add(item);
            choices.Add((item,selected,value,()=>available?.Invoke(value)??true));
        }
    }

    void SelectOptions(LiveStreamOptions next,bool force=false)
    {
        if(!force&&next==options)return;
        options=next;
        if(next.Profile>=0)selectedProfile=next.Profile;
        RefreshSelections();
        optionChanged(next);
    }

    void RefreshSelections()
    {
        foreach(var (item,selected,value,available) in choices){
            item.Enabled=available();
            item.Checked=!options.Adaptive&&value==selected();
        }
        foreach(var (item,profile) in profiles)item.Checked=!options.Adaptive&&profile.Profile==selectedProfile;
        modeSummary.Text=options.Adaptive?"ΡΟΗ · ΑΥΤΟΜΑΤΗ":"ΡΟΗ · ΧΕΙΡΟΚΙΝΗΤΗ";
        adaptive.Checked=options.Adaptive;
        adaptive.Enabled=liveTuning;
        foreach(var item in Items.OfType<ToolStripMenuItem>())item.Padding=new Padding(5,3,5,3);
        foreach(var group in manualGroups)group.Enabled=liveTuning;
        audio.Checked=canAudio&&options.Audio;
        audio.Enabled=volume.Enabled=canAudio;
        audioPermission.Visible=!canAudio;
        volumeLabel.Text=$"Τοπική ένταση · {volume.Value}%";
    }
}
