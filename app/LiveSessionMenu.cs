// A single hosted panel, not a hierarchy of native Windows menu items.
internal sealed class LiveSessionMenu : ContextMenuStrip
{
    internal const string DetailLabel="Ποιότητα",BalancedLabel="Ισορροπημένο",FastLabel="Ταχύτητα",AutoLabel="Αυτόματα";
    internal static readonly LiveStreamOptions FastProfile=LiveStreamOptions.ForProfile(1);
    internal static readonly LiveStreamOptions BalancedProfile=LiveStreamOptions.ForProfile(0);
    internal static readonly LiveStreamOptions DetailProfile=LiveStreamOptions.ForProfile(3);
    readonly Action<LiveStreamOptions> optionChanged;
    readonly Action<int> volumeChanged;
    readonly Dictionary<int,ActionButton> profileButtons=[];
    // Static row heights plus the outer padding; monitor and volume rows are dynamic.
    const int BaseHeight=406;
    static readonly Color PanelBackground=Color.FromArgb(17,20,31);
    readonly RowStyle volumeRow=new(SizeType.Absolute,0);
    readonly TableLayoutPanel volumeControls;
    readonly MonitorPicker monitorPicker=new(inline:false){Name="SettingsMonitors",Dock=DockStyle.Fill};
    readonly RowStyle monitorRow=new(SizeType.Absolute,0);
    readonly ActionButton viewButton=Button("Προσαρμογή"),fullscreenButton=Button("Πλήρης οθόνη"),
        audioButton=Button("Ήχος · Κλειστός"),copyMetrics=Button("Αντιγραφή μετρήσεων"),volumeDown=Button("−"),volumeUp=Button("+");
    readonly Label volumeLabel=Theme.Caption("100%",9,true);
    readonly Label profileHint=Theme.Caption("Αυτόματη επιλογή ανάλογα με τη σύνδεση",9);
    readonly ActionButton filePermission=Button("Ενεργοποίηση αρχείων σε αυτό το PC");
    readonly Label fileHint=Theme.Caption(ClipboardBridge.FileSharingHint,9);
    readonly TableLayoutPanel panel;
    readonly ToolStripControlHost host;
    LiveStreamOptions options=new();
    int selectedProfile=-1,volume=100,viewIndex;
    bool canAudio,liveTuning=true;
    string? diagnostics;
    Rectangle menuArea;
    Action<int>? monitorChanged,viewChanged;
    Action? fullscreenChanged;
    Func<bool>? enableFiles;
    bool liveFileSetup;
    static readonly string[] ViewNames=["Προσαρμογή","Πραγματικό μέγεθος","Κάλυψη"];

    internal LiveSessionMenu(Action<LiveStreamOptions> optionChanged,Action<int> volumeChanged)
    {
        this.optionChanged=optionChanged;this.volumeChanged=volumeChanged;
        Theme.StyleMenu(this);
        ShowCheckMargin=false;ShowImageMargin=false;Padding=Padding.Empty;BackColor=PanelBackground;
        panel=new TableLayoutPanel{ Name="SessionSettingsPanel",Size=new Size(356,BaseHeight),BackColor=PanelBackground,
            ColumnCount=1,RowCount=14,Padding=new Padding(14,12,14,12),Margin=Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int h in new[]{30,18,70,22,20})panel.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        panel.RowStyles.Add(monitorRow);
        foreach(int h in new[]{36,20,34})panel.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        panel.RowStyles.Add(volumeRow);
        foreach(int h in new[]{20,34,48,30})panel.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        var heading=Theme.Caption("Ρυθμίσεις σύνδεσης",13,true);
        heading.Margin=Padding.Empty;
        panel.Controls.Add(heading,0,0);
        panel.Controls.Add(Section("ΠΡΟΦΙΛ ΡΟΗΣ"),0,1);
        var profiles=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
        for(int i=0;i<2;i++){profiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));profiles.RowStyles.Add(new RowStyle(SizeType.Percent,50));}
        int column=0;
        foreach(var (mode,label) in new[]{(-1,AutoLabel),(1,FastLabel),(0,BalancedLabel),(3,DetailLabel)}){
            var button=Button(label);
            button.Name="StreamProfile"+mode;
            button.Font=new Font("Segoe UI Semibold",10);
            button.Padding=Padding.Empty;
            int captured=mode;
            button.Click+=(_,_)=>SelectProfile(captured);
            profileButtons.Add(mode,button);
            profiles.Controls.Add(button,column%2,column/2);column++;
        }
        panel.Controls.Add(profiles,0,2);
        profileHint.AutoSize=false;profileHint.Dock=DockStyle.Fill;profileHint.Margin=new Padding(1,2,0,0);
        panel.Controls.Add(profileHint,0,3);
        panel.Controls.Add(Section("ΟΘΟΝΗ"),0,4);
        panel.Controls.Add(monitorPicker,0,5);
        panel.Controls.Add(Pair(viewButton,fullscreenButton),0,6);
        panel.Controls.Add(Section("ΗΧΟΣ"),0,7);
        panel.Controls.Add(audioButton,0,8);
        var audioRow=volumeControls=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty};
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,54));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));
        var volumeTitle=Theme.Caption("Ένταση",10);volumeTitle.Anchor=AnchorStyles.Left;
        volumeLabel.Anchor=AnchorStyles.None;volumeLabel.Margin=Padding.Empty;
        audioRow.Controls.Add(volumeTitle,0,0);audioRow.Controls.Add(volumeDown,1,0);audioRow.Controls.Add(volumeLabel,2,0);audioRow.Controls.Add(volumeUp,3,0);
        panel.Controls.Add(audioRow,0,9);
        panel.Controls.Add(Section("ΑΡΧΕΙΑ"),0,10);
        filePermission.Name="SessionClipboardFiles";
        filePermission.Enabled=false;
        fileHint.Name="SessionClipboardFilesHint";
        fileHint.AutoSize=false;fileHint.Dock=DockStyle.Fill;fileHint.Margin=new Padding(4,0,4,0);
        panel.Controls.Add(filePermission,0,11);
        panel.Controls.Add(fileHint,0,12);
        filePermission.Click+=(_,_)=>{
            if(enableFiles is not { } enable)return;
            if(!enable())fileHint.Text="Η ρύθμιση μεταφοράς αρχείων δεν αποθηκεύτηκε.";
            else if(filePermission.Enabled)ConfigureFileClipboard(true,false,liveFileSetup,enable);
        };
        copyMetrics.Quiet=true;copyMetrics.ForeColor=Theme.Accent;copyMetrics.MinimumSize=new Size(0,24);
        panel.Controls.Add(copyMetrics,0,13);
        monitorPicker.Picked+=index=>{Close();monitorChanged?.Invoke(index);};
        viewButton.Click+=(_,_)=>{viewIndex=(viewIndex+1)%ViewNames.Length;viewChanged?.Invoke(viewIndex);RefreshSelections();};
        fullscreenButton.Click+=(_,_)=>{Close();fullscreenChanged?.Invoke();};
        audioButton.Click+=(_,_)=>{if(canAudio)SelectOptions(options with {Audio=!options.Audio});};
        volumeDown.Click+=(_,_)=>SetVolume(volume-10);volumeUp.Click+=(_,_)=>SetVolume(volume+10);
        copyMetrics.Click+=(_,_)=>{if(diagnostics!=null)try{Clipboard.SetText(diagnostics);copyMetrics.Text="Αντιγράφηκαν οι μετρήσεις";}catch(System.Runtime.InteropServices.ExternalException){}};
        host=new ToolStripControlHost(panel){AutoSize=false,Size=panel.Size,Padding=Padding.Empty,Margin=Padding.Empty};
        Items.Add(host);
        Opening+=(_,_)=>{
            var source=SourceControl;
            menuArea=source==null?Screen.FromPoint(Cursor.Position).WorkingArea:Screen.FromControl((Control?)source.FindForm()??source).WorkingArea;
            copyMetrics.Text="Αντιγραφή μετρήσεων";
        };
        Opened+=(_,_)=>{var point=ClampMenuLocation(Bounds,menuArea);if(Location!=point)Location=point;};
        RefreshSelections();
    }
    static Label Section(string text)=>new(){Text=text,AutoSize=false,Dock=DockStyle.Fill,
        Font=new Font("Segoe UI Semibold",8.5f),ForeColor=Color.FromArgb(164,179,211),
        TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(1,0,0,0)};
    static ActionButton Button(string text)=>new(){Text=text,AccessibleName=text,Dock=DockStyle.Fill,AutoSize=false,
        Margin=new Padding(2,2,2,4),Font=new Font("Segoe UI Semibold",9),Padding=new Padding(3),MinimumSize=new Size(0,28)};
    static TableLayoutPanel Pair(Control left,Control right){
        var row=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        row.Controls.Add(left,0,0);row.Controls.Add(right,1,0);return row;
    }
    internal void Configure(LiveStreamOptions current,int currentVolume,bool windows,bool ffmpeg,bool chroma444,bool audioAllowed,int hardwareEncoders=0,int qualityMode=0,bool supportsLiveTuning=true){
        options=current;liveTuning=supportsLiveTuning;canAudio=audioAllowed&&supportsLiveTuning;volume=Math.Clamp(currentVolume,0,100);
        selectedProfile=current.Profile>=0?current.Profile:supportsLiveTuning?-1:qualityMode==2?0:qualityMode;
        RefreshSelections();
    }
    internal void ConfigureDisplay(MonitorInfo[] monitors,int selected,int view,bool fullscreen,Action<int> changeMonitor,Action<int> changeView,Action toggleFullscreen){
        viewIndex=Math.Clamp(view,0,ViewNames.Length-1);
        monitorChanged=changeMonitor;viewChanged=changeView;fullscreenChanged=toggleFullscreen;
        SetMonitor(monitors,selected);
        fullscreenButton.Text=fullscreen?"Έξοδος fullscreen":"Πλήρης οθόνη";RefreshSelections();
    }
    internal void SetMonitor(MonitorInfo[] monitors,int index){
        monitorPicker.SetMonitors(monitors,index);
        int height=monitorPicker.GridHeight(panel.ClientSize.Width-panel.Padding.Horizontal);
        if(monitorRow.Height==height)return;
        monitorRow.Height=height;
        ResizePanel();
    }
    void ResizePanel(){
        int height=BaseHeight+(int)monitorRow.Height+(int)volumeRow.Height;
        if(panel.Height==height)return;
        host.Size=panel.Size=new Size(panel.Width,height);
        PerformLayout();
    }
    internal void SetDiagnostics(string? text){diagnostics=text;copyMetrics.Enabled=text!=null;if(text==null)copyMetrics.Text="Αντιγραφή μετρήσεων";}
    internal void ConfigureFileClipboard(bool allowed,bool ready,bool liveSetup,Func<bool> enable){
        enableFiles=enable;
        liveFileSetup=liveSetup;
        filePermission.Enabled=!allowed&&!ready;
        filePermission.Text=ready?"Αρχεία · Ενεργά":allowed?"Αρχεία · Επιτρέπονται σε αυτό το PC":"Ενεργοποίηση αρχείων σε αυτό το PC";
        filePermission.AccessibleName=filePermission.Text;
        fileHint.ForeColor=ready?Theme.Ready:Theme.Muted;
        fileHint.Text=ready?"Ctrl+C στο ένα PC, Ctrl+V στον Explorer του άλλου.":
            liveSetup?"Στο άλλο PC, πάτα «Ενεργοποίηση μεταφοράς αρχείων» στο παράθυρο εισερχόμενης σύνδεσης.":
            "Στο άλλο PC, ενεργοποίησε τα αρχεία από το εικονίδιο του FlameDesk δίπλα στο ρολόι. Μετά ξανασυνδέσου.";
    }
    internal static Point ClampMenuLocation(Rectangle bounds,Rectangle area)=>new(
        Math.Clamp(bounds.X,area.Left,Math.Max(area.Left,area.Right-bounds.Width)),
        Math.Clamp(bounds.Y,area.Top,Math.Max(area.Top,area.Bottom-bounds.Height)));
    internal void SelectProfile(int mode){
        if(!profileButtons.ContainsKey(mode)||(mode==-1&&!liveTuning))return;
        selectedProfile=mode;
        SelectOptions(mode==-1?LiveStreamOptions.ForAutomatic(options.Audio):LiveStreamOptions.ForProfile(mode,options.Audio));
    }
    void SelectOptions(LiveStreamOptions next){bool changed=options!=next;options=next;RefreshSelections();if(changed)optionChanged(next);}
    void SetVolume(int next){if(!canAudio)return;volume=Math.Clamp(next,0,100);RefreshSelections();volumeChanged(volume);}
    void RefreshSelections(){
        foreach(var (mode,button) in profileButtons){button.Enabled=liveTuning||mode!=-1;button.BackColor=mode==selectedProfile?Theme.Selected:Theme.Button;button.Invalidate();}
        profileHint.Text=selectedProfile switch {1=>"Προτεραιότητα στην άμεση απόκριση",0=>"Ισορροπία ευκρίνειας και κίνησης",3=>"Προτεραιότητα στην ευκρίνεια",_=>"Προσαρμόζεται αυτόματα στη σύνδεση"};
        viewButton.Text=ViewNames[viewIndex]+"  ›";
        audioButton.Enabled=canAudio;audioButton.Text=!canAudio?"Ήχος · Μη διαθέσιμος":options.Audio?"Ήχος · Ενεργός":"Ήχος · Κλειστός";
        audioButton.BackColor=options.Audio&&canAudio?Theme.Selected:Theme.Button;
        volumeDown.Enabled=canAudio&&volume>0;volumeUp.Enabled=canAudio&&volume<100;volumeLabel.Text=volume+"%";
        volumeControls.Visible=canAudio;
        volumeRow.Height=canAudio?36:0;
        ResizePanel();
        copyMetrics.Enabled=diagnostics!=null;
    }
}
