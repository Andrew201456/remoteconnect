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
    const int BaseHeight=358,DisplayActionsWidth=160;
    static readonly Color PanelBackground=Theme.GraphitePanel,OptionBackground=Theme.GraphiteButton;
    readonly RowStyle volumeRow=new(SizeType.Absolute,0);
    readonly TableLayoutPanel volumeControls;
    readonly MonitorPicker monitorPicker=new(inline:false,graphite:true){Name="SettingsMonitors",Dock=DockStyle.Fill};
    readonly RowStyle monitorRow=new(SizeType.Absolute,36);
    readonly ActionButton viewButton=Button("Προσαρμογή"),fullscreenButton=Button("Πλήρης οθόνη"),
        audioButton=Button("Ήχος · Κλειστός"),copyMetrics=Button("Αντιγραφή μετρήσεων"),volumeDown=Button("−"),volumeUp=Button("+");
    readonly Label volumeLabel=Theme.Caption("100%",9,true);
    readonly Label profileHint=Theme.Caption("Αυτόματη επιλογή ανάλογα με τη σύνδεση",9);
    readonly Label peerIdLabel=Theme.Caption("",9,true);
    readonly ActionButton copyId=Button("");
    string peerId=string.Empty;
    readonly ActionButton rememberInstall=Button("Ανενεργό");
    internal Action? ChangeInstallPreference;
    internal void SetInstallPreference(bool available,bool enabled){
        rememberInstall.Enabled=available;
        rememberInstall.Text=enabled?"Ενεργό":"Ανενεργό";
        rememberInstall.BackColor=enabled?Theme.GraphiteSelected:OptionBackground;
        rememberInstall.AccessibleName="Αυτόματο αίτημα εγκατάστασης για αυτό το PC · "+rememberInstall.Text;
    }
    readonly ActionButton filePermission=Button("Ενεργοποίηση");
    readonly ToolTip hints=new(){AutoPopDelay=8000};
    readonly TableLayoutPanel panel;
    readonly SettingsHost host;
    bool fittingHost;
    const int MenuInset=2,ContentWidth=432;
    LiveStreamOptions options=new();
    int selectedProfile=-1,volume=100,viewIndex;
    internal Action? AudioHelp;
    bool canAudio,liveTuning=true;
    string? diagnostics;
    Rectangle menuArea;
    Action<int>? monitorChanged,viewChanged;
    Action? fullscreenChanged;
    Func<bool>? enableFiles;
    bool liveFileSetup;
    static readonly string[] ViewNames=["Προσαρμογή","100%","Κάλυψη"];

    internal LiveSessionMenu(Action<LiveStreamOptions> optionChanged,Action<int> volumeChanged)
    {
        this.optionChanged=optionChanged;this.volumeChanged=volumeChanged;
        Theme.StyleMenu(this,graphite:true);
        ShowCheckMargin=false;ShowImageMargin=false;Padding=Padding.Empty;BackColor=PanelBackground;
        // A single, explicitly sized popup; no native shadow or second panel outline.
        DropShadowEnabled=false;
        AutoSize=false;
        if(!SystemInformation.HighContrast)Renderer=new SettingsRenderer();
        panel=new BufferedLayoutPanel{ Name="SessionSettingsPanel",Size=new Size(ContentWidth,BaseHeight+36),BackColor=PanelBackground,
            ColumnCount=1,RowCount=14,Padding=new Padding(16,14,16,14),Margin=Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int h in new[]{34,8,18,88,20,8,20})panel.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        panel.RowStyles.Add(monitorRow);
        foreach(int h in new[]{8,22,34})panel.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        panel.RowStyles.Add(volumeRow);
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
        var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,30));
        var heading=Theme.Caption("Ρυθμίσεις σύνδεσης",14,true);
        heading.Anchor=AnchorStyles.Left;heading.Margin=Padding.Empty;
        heading.ForeColor=Theme.GraphiteText;
        header.Controls.Add(heading,0,0);
        peerIdLabel.Anchor=AnchorStyles.Right;peerIdLabel.Margin=new Padding(3,0,3,0);
        peerIdLabel.ForeColor=Theme.GraphiteMuted;
        header.Controls.Add(peerIdLabel,1,0);
        copyId.Name="SessionCopyPeerId";copyId.Glyph=ButtonGlyph.Copy;copyId.Quiet=true;copyId.GraphiteStyle=true;
        copyId.BackColor=OptionBackground;copyId.ForeColor=Theme.GraphiteMuted;
        copyId.MinimumSize=Size.Empty;copyId.AccessibleName="Αντιγραφή ID υπολογιστή";
        copyId.Enabled=false;
        copyId.Click+=(_,_)=>{if(peerId.Length>0)try{Clipboard.SetText(peerId);copyId.Glyph=ButtonGlyph.Check;}catch(System.Runtime.InteropServices.ExternalException){}};
        hints.SetToolTip(copyId,"Αντιγραφή ID υπολογιστή");
        header.Controls.Add(copyId,2,0);
        copyMetrics.Name="SessionCopyMetrics";copyMetrics.Glyph=ButtonGlyph.Copy;copyMetrics.GraphiteStyle=true;
        copyMetrics.AccessibleName="Αντιγραφή μετρήσεων";
        copyMetrics.Text=string.Empty;copyMetrics.Margin=Padding.Empty;
        copyMetrics.MinimumSize=Size.Empty;
        hints.SetToolTip(copyMetrics,"Αντιγραφή διαγνωστικών");
        panel.Controls.Add(header,0,0);
        panel.Controls.Add(Divider(),0,1);
        panel.Controls.Add(Section("ΠΡΟΦΙΛ ΡΟΗΣ"),0,2);
        var profiles=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
        for(int i=0;i<2;i++){profiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));profiles.RowStyles.Add(new RowStyle(SizeType.Percent,50));}
        int column=0;
        foreach(var (mode,label) in new[]{(-1,AutoLabel),(1,FastLabel),(0,BalancedLabel),(3,DetailLabel)}){
            var button=Button(label);
            button.Name="StreamProfile"+mode;
            button.Font=new Font("Segoe UI Semibold",10);
            button.Padding=Padding.Empty;
            button.SecondaryText=mode switch{1=>"Άμεση απόκριση",0=>"Ομαλή κίνηση",3=>"Μέγιστη ευκρίνεια",_=>"Προσαρμογή ροής"};
            button.AccessibleDescription=button.SecondaryText;
            button.LeadingSymbol=mode switch{1=>MenuSymbol.Speed,0=>MenuSymbol.Balance,3=>MenuSymbol.Quality,_=>MenuSymbol.Auto};
            int captured=mode;
            button.Click+=(_,_)=>SelectProfile(captured);
            profileButtons.Add(mode,button);
            profiles.Controls.Add(button,column%2,column/2);column++;
        }
        panel.Controls.Add(profiles,0,3);
        profileHint.Name="StreamProfileHint";profileHint.AutoSize=false;profileHint.Dock=DockStyle.Fill;
        profileHint.Margin=new Padding(3,0,3,0);
        profileHint.BackColor=Color.Transparent;
        profileHint.ForeColor=Theme.GraphiteMuted;
        profileHint.TextAlign=ContentAlignment.MiddleLeft;
        panel.Controls.Add(profileHint,0,4);
        panel.Controls.Add(Divider(),0,5);
        panel.Controls.Add(Section("ΟΘΟΝΗ & ΠΡΟΒΟΛΗ"),0,6);
        var display=new TableLayoutPanel{Name="SessionDisplayRow",Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
        display.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        display.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,DisplayActionsWidth-36));
        display.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,36));
        display.Controls.Add(monitorPicker,0,0);
        viewButton.MinimumSize=fullscreenButton.MinimumSize=Size.Empty;
        viewButton.Anchor=fullscreenButton.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        viewButton.Dock=fullscreenButton.Dock=DockStyle.None;
        viewButton.Height=fullscreenButton.Height=30;
        fullscreenButton.Glyph=ButtonGlyph.Fullscreen;
        hints.SetToolTip(fullscreenButton,"Πλήρης οθόνη (F11)");
        hints.SetToolTip(viewButton,"Εναλλαγή προσαρμογής, πραγματικού μεγέθους και κάλυψης");
        display.Controls.Add(viewButton,1,0);display.Controls.Add(fullscreenButton,2,0);
        panel.Controls.Add(display,0,7);
        panel.Controls.Add(Divider(),0,8);
        var permissionsHeader=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        permissionsHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        permissionsHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,30));
        permissionsHeader.Controls.Add(Section("ΚΑΤΑΣΤΑΣΗ & ΔΙΚΑΙΩΜΑΤΑ"),0,0);
        permissionsHeader.Controls.Add(copyMetrics,1,0);
        panel.Controls.Add(permissionsHeader,0,9);
        panel.Controls.Add(SettingRow("Ήχος",audioButton,MenuSymbol.Audio),0,10);
        var audioRow=volumeControls=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty};
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,54));
        audioRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));
        var volumeTitle=Theme.Caption("Ένταση",10);volumeTitle.Anchor=AnchorStyles.Left;volumeTitle.ForeColor=Theme.GraphiteMuted;
        volumeLabel.Anchor=AnchorStyles.None;volumeLabel.Margin=Padding.Empty;
        audioRow.Controls.Add(volumeTitle,0,0);audioRow.Controls.Add(volumeDown,1,0);audioRow.Controls.Add(volumeLabel,2,0);audioRow.Controls.Add(volumeUp,3,0);
        panel.Controls.Add(audioRow,0,11);
        filePermission.Name="SessionClipboardFiles";
        filePermission.AccessibleName="Ενεργοποίηση αρχείων σε αυτό το PC";
        filePermission.Enabled=false;
        panel.Controls.Add(SettingRow("Μεταφορά αρχείων",filePermission,MenuSymbol.Folder),0,12);
        rememberInstall.Name="SessionRememberInstall";
        SetInstallPreference(false,false);
        hints.SetToolTip(rememberInstall,"Αίτημα λειτουργίας εγκατάστασης σε κάθε νέα σύνδεση με αυτό το PC. Απαιτείται τοπική έγκριση.");
        panel.Controls.Add(SettingRow("Αυτόματο αίτημα εγκατάστασης",rememberInstall,MenuSymbol.Shield),0,13);
        rememberInstall.Click+=(_,_)=>{Close();ChangeInstallPreference?.Invoke();};
        filePermission.Click+=(_,_)=>{
            if(enableFiles is not { } enable)return;
            if(!enable())MessageBox.Show("Η ρύθμιση μεταφοράς αρχείων δεν αποθηκεύτηκε.",Program.AppName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            else if(filePermission.Enabled)ConfigureFileClipboard(true,false,liveFileSetup,enable);
        };
        copyMetrics.Quiet=true;copyMetrics.ForeColor=Theme.GraphiteMuted;
        monitorPicker.Picked+=index=>{Close();monitorChanged?.Invoke(index);};
        viewButton.Click+=(_,_)=>{viewIndex=(viewIndex+1)%ViewNames.Length;viewChanged?.Invoke(viewIndex);RefreshSelections();};
        fullscreenButton.Click+=(_,_)=>{Close();fullscreenChanged?.Invoke();};
        audioButton.Click+=(_,_)=>{if(canAudio)SelectOptions(options with {Audio=!options.Audio});else AudioHelp?.Invoke();};
        volumeDown.Click+=(_,_)=>SetVolume(volume-10);volumeUp.Click+=(_,_)=>SetVolume(volume+10);
        copyMetrics.Click+=(_,_)=>{if(diagnostics!=null)try{Clipboard.SetText(diagnostics);copyMetrics.Glyph=ButtonGlyph.Check;}catch(System.Runtime.InteropServices.ExternalException){}};
        RememberGridMetrics(panel);
        host=new SettingsHost(panel){AutoSize=false,Size=panel.Size,Padding=Padding.Empty,Margin=Padding.Empty};
        Items.Add(host);
        Opening+=(_,_)=>{
            var source=SourceControl;
            ApplyGridMetrics(source?.DeviceDpi??DeviceDpi);
            menuArea=source==null?Screen.FromPoint(Cursor.Position).WorkingArea:Screen.FromControl((Control?)source.FindForm()??source).WorkingArea;
            copyMetrics.Glyph=copyId.Glyph=ButtonGlyph.Copy;
            FitHostedPanel();
        };
        SizeChanged+=(_,_)=>UpdateRoundedRegion();
        Opened+=(_,_)=>{FitHostedPanel();UpdateRoundedRegion();var point=ClampMenuLocation(Bounds,menuArea);if(Location!=point)Location=point;};
        RefreshSelections();
        FitHostedPanel();
    }
    static Label Section(string text)=>new(){Text=text,AutoSize=false,Dock=DockStyle.Fill,UseMnemonic=false,
        Font=new Font("Segoe UI Semibold",9f),ForeColor=Theme.GraphiteMuted,
        TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(1,0,0,0)};
    sealed class SettingsHost(Control control):ToolStripControlHost(control)
    {
        internal void Fit(Rectangle rectangle)
        {
            if(Bounds!=rectangle)SetBounds(rectangle);
            if(Control.Bounds!=rectangle)Control.Bounds=rectangle;
        }
    }

    sealed class SettingsRenderer:ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush=new SolidBrush(PanelBackground);
            e.Graphics.FillRectangle(brush,e.AffectedBounds);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if(e.ToolStrip.Width<4||e.ToolStrip.Height<4)return;
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var outline=Theme.Round(new Rectangle(0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1),e.ToolStrip.LogicalToDeviceUnits(12));
            using var pen=new Pen(Theme.GraphiteLine);
            e.Graphics.DrawPath(pen,outline);
        }
    }

    // ToolStripControlHost uses absolute table metrics. Always scale from the
    // original DIPs, even after moving between monitors several times.
    readonly List<(ColumnStyle Column,int Width)> fixedColumns=[];
    readonly List<(RowStyle Row,int Height)> fixedRows=[];
    int menuDpi=96;
    int Pixels(int value)=>(int)Math.Round(value*menuDpi/96d);
    void RememberGridMetrics(TableLayoutPanel grid){
        foreach(ColumnStyle column in grid.ColumnStyles)
            if(column.SizeType==SizeType.Absolute)fixedColumns.Add((column,(int)column.Width));
        foreach(RowStyle row in grid.RowStyles)
            if(row.SizeType==SizeType.Absolute&&row!=volumeRow&&row!=monitorRow)fixedRows.Add((row,(int)row.Height));
        foreach(var child in grid.Controls.OfType<TableLayoutPanel>())RememberGridMetrics(child);
    }
    void ApplyGridMetrics(int dpi){
        if(dpi<=0)return;
        menuDpi=dpi;
        panel.SuspendLayout();
        try{
            panel.Padding=new Padding(Pixels(16),Pixels(14),Pixels(16),Pixels(14));
            foreach(var (column,width) in fixedColumns)column.Width=Pixels(width);
            foreach(var (row,height) in fixedRows)row.Height=Pixels(height);
            volumeRow.Height=canAudio?Pixels(36):0;
            monitorRow.Height=MonitorHeight();
        }finally{panel.ResumeLayout(true);}
    }
    int MonitorHeight()=>Math.Max(Pixels(36),monitorPicker.GridHeight(Pixels(ContentWidth-DisplayActionsWidth)-panel.Padding.Horizontal));
    internal Size PopupSize=>new(Pixels(ContentWidth)+2*MenuInset,Pixels(BaseHeight)+(int)monitorRow.Height+(int)volumeRow.Height+2*MenuInset);

    void FitHostedPanel()
    {
        if(host==null||fittingHost||IsDisposed)return;
        fittingHost=true;
        try{
            var menuSize=PopupSize;
            if(ClientSize!=menuSize)ClientSize=menuSize;
            host.Fit(new Rectangle(MenuInset,MenuInset,menuSize.Width-2*MenuInset,menuSize.Height-2*MenuInset));
        }finally{fittingHost=false;}
    }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        FitHostedPanel();
    }
    void UpdateRoundedRegion(){
        if(Width<3||Height<3)return;
        if(SystemInformation.HighContrast){Region=null;return;}
        using var shape=Theme.Round(ClientRectangle,LogicalToDeviceUnits(12));
        Region=new Region(shape);
    }
    internal void SetPeerId(string? id){
        peerId=string.IsNullOrEmpty(id)?string.Empty:DeviceDirectory.Format(id);
        peerIdLabel.Text=peerId.Length==0?string.Empty:"PC "+peerId;
        copyId.Enabled=peerId.Length>0;copyId.Visible=copyId.Enabled;
    }
    static Control Divider()=>new Panel{BackColor=Theme.GraphiteLine,Height=1,
        Dock=DockStyle.Top,Margin=new Padding(2,3,2,0)};
    static TableLayoutPanel SettingRow(string title,ActionButton action,MenuSymbol symbol){
        var row=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,24));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,132));
        var icon=new MenuSymbolView(symbol){Dock=DockStyle.Fill,Margin=new Padding(2,0,4,0)};
        row.Controls.Add(icon,0,0);
        action.MinimumSize=Size.Empty;
        action.Margin=new Padding(2,3,2,3);
        action.StatusPill=true;action.Quiet=false;
        row.Controls.Add(Section(title),1,0);
        row.Controls.Add(action,2,0);
        return row;
    }
    static ActionButton Button(string text)=>new(){Text=text,AccessibleName=text,Dock=DockStyle.Fill,AutoSize=false,
        Margin=new Padding(3,3,3,3),Font=new Font("Segoe UI Semibold",9),Padding=new Padding(3),BackColor=OptionBackground,ForeColor=Theme.GraphiteText,GraphiteStyle=true,MinimumSize=new Size(0,28)};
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
        int height=MonitorHeight();
        if(monitorRow.Height==height)return;
        monitorRow.Height=height;
        ResizePanel();
    }
    void ResizePanel(){
        if(ClientSize==PopupSize&&panel.Height==PopupSize.Height-2*MenuInset)return;
        FitHostedPanel();
        PerformLayout();
        if(Visible&&!menuArea.IsEmpty){
            var point=ClampMenuLocation(Bounds,menuArea);
            if(Location!=point)Location=point;
        }
    }
    internal void SetDiagnostics(string? text){diagnostics=text;copyMetrics.Enabled=text!=null;if(text==null)copyMetrics.Glyph=ButtonGlyph.Copy;}
    internal void ConfigureFileClipboard(bool allowed,bool ready,bool liveSetup,Func<bool> enable){
        enableFiles=enable;
        liveFileSetup=liveSetup;
        filePermission.Enabled=!allowed&&!ready;
        filePermission.Text=ready?"Ενεργά":allowed?"Αναμονή άλλου PC":"Ενεργοποίηση";
        filePermission.AccessibleName="Αρχεία · "+filePermission.Text;
        filePermission.ForeColor=ready?Theme.GraphiteReady:Theme.GraphiteText;
        filePermission.BackColor=ready?Color.FromArgb(28,49,40):OptionBackground;
        filePermission.AccessibleDescription=ready?"Η μεταφορά αρχείων είναι ενεργή.":
            liveSetup?"Στο άλλο PC, ενεργοποίησε τα αρχεία στο παράθυρο εισερχόμενης σύνδεσης.":
            "Στο άλλο PC, ενεργοποίησε τα αρχεία από το tray και ξανασυνδέσου.";
        hints.SetToolTip(filePermission,filePermission.AccessibleDescription);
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
    protected override void Dispose(bool disposing){
        if(disposing)hints.Dispose();
        base.Dispose(disposing);
    }
    void RefreshSelections(){
        foreach(var (mode,button) in profileButtons){button.Enabled=liveTuning||mode!=-1;button.BackColor=mode==selectedProfile?Theme.GraphiteSelected:OptionBackground;button.Invalidate();}
        profileHint.Text="  ⓘ  "+(selectedProfile switch {1=>"Προτεραιότητα στην άμεση απόκριση",0=>"Ισορροπία ευκρίνειας και κίνησης",3=>"Προτεραιότητα στην ευκρίνεια",_=>"Προσαρμόζεται αυτόματα στη σύνδεση"});
        viewButton.Text=ViewNames[viewIndex]+"  ›";
        audioButton.Enabled=canAudio||AudioHelp!=null;audioButton.Text=!canAudio?"Άδεια ήχου…":options.Audio?"Ενεργός":"Κλειστός";
        audioButton.AccessibleName="Ήχος · "+audioButton.Text;
        audioButton.BackColor=options.Audio&&canAudio?Color.FromArgb(28,49,40):OptionBackground;
        audioButton.ForeColor=options.Audio&&canAudio?Theme.GraphiteReady:Theme.GraphiteMuted;
        volumeDown.Enabled=canAudio&&volume>0;volumeUp.Enabled=canAudio&&volume<100;volumeLabel.Text=volume+"%";
        volumeControls.Visible=canAudio;
        volumeRow.Height=canAudio?Pixels(36):0;
        ResizePanel();
        copyMetrics.Enabled=diagnostics!=null;
    }
}
