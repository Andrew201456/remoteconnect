internal sealed class LiveSessionSettingsForm : Form
{
    readonly ComboBox encoder=new(),chroma=new(),resolution=new(),fps=new(),bitrate=new();
    readonly CheckBox adaptive=new(){Text="Αυτόματη μείωση bitrate και FPS σε φόρτο",AutoSize=true};
    readonly CheckBox audio=new(){Text="Ήχος συστήματος",AutoSize=true};
    readonly TrackBar volume=new(){Minimum=0,Maximum=100,Value=100,TickStyle=TickStyle.None,Height=32,AutoSize=false,Dock=DockStyle.Fill};
    readonly TextBox metrics=new(){ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BackColor=Theme.Field,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};
    readonly Action<LiveStreamOptions> apply;
    readonly bool can444,canAudio;
    bool ffmpeg=true,loading;
    LiveStreamOptions initial;
    sealed record Choice(int Value,string Label) { public override string ToString()=>Label; }

    internal LiveSessionSettingsForm(LiveStreamOptions initial,bool can444,bool canAudio,Action<LiveStreamOptions> apply,Action<int> volumeChanged,int initialVolume=100)
    {
        this.initial=initial;this.can444=can444;this.canAudio=canAudio;this.apply=apply;
        Text="FlameSupport — Ρυθμίσεις ροής";BackColor=Theme.Night;ForeColor=Theme.Text;
        Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(650,570);MinimumSize=new Size(530,525);ShowInTaskbar=false;
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=2,AutoScroll=true};
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        Row("Κωδικοποιητής H.264",encoder);
        Row("Χρώμα",chroma);
        Row("Όριο ανάλυσης",resolution);
        Row("Στόχος καρέ ανά δευτερόλεπτο",fps);
        Row("Bitrate στόχος",bitrate);
        Add(adaptive);
        Row("Ήχος από το άλλο PC",audio);
        Row("Τοπική ένταση",volume);
        audio.Enabled=canAudio;volume.Enabled=canAudio;
        if(!canAudio)Add(Theme.Caption("Ο ήχος χρειάζεται άδεια στις Ρυθμίσεις του άλλου PC.",9));
        volume.Value=Math.Clamp(initialVolume,0,100);
        volume.ValueChanged+=(_,_)=>volumeChanged(volume.Value);
        encoder.SelectedIndexChanged+=(_,_)=>{if(!loading)SetChoices(chroma,Selected(chroma),ColorChoices());};
        SetChoices(resolution,initial.Height,[new(0,"Προφίλ"),new(540,"540p"),new(720,"720p"),new(900,"900p"),new(1080,"1080p")]);
        SetChoices(fps,initial.Fps,[new(0,"Αυτόματα"),new(15,"15"),new(24,"24"),new(30,"30"),new(45,"45"),new(60,"60")]);
        SetChoices(bitrate,initial.BitrateKbps,[new(0,"Αυτόματα"),new(800,"0,8 Mbps"),new(1200,"1,2 Mbps"),new(1600,"1,6 Mbps"),
            new(2000,"2 Mbps"),new(2500,"2,5 Mbps"),new(3200,"3,2 Mbps"),new(4000,"4 Mbps"),new(5200,"5,2 Mbps")]);
        var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,Margin=new Padding(0,8,0,6)};
        var send=new ActionButton{Text="Εφαρμογή",AutoSize=true,BackColor=Theme.Accent};
        send.Click+=(_,_)=>Apply();
        var reset=new ActionButton{Text="Επαναφορά προφίλ",AutoSize=true};
        reset.Click+=(_,_)=>{
            initial=new LiveStreamOptions();
            Select(encoder,0);Select(chroma,0);Select(resolution,0);Select(fps,0);Select(bitrate,0);
            adaptive.Checked=true;audio.Checked=false;volume.Value=100;Apply();
        };
        var copy=new ActionButton{Text="Αντιγραφή μετρήσεων",AutoSize=true};
        copy.Click+=(_,_)=>{if(metrics.TextLength>0)try{Clipboard.SetText(metrics.Text);}catch(System.Runtime.InteropServices.ExternalException){} };
        actions.Controls.AddRange([send,reset,copy]);Add(actions);
        Add(Theme.Caption("Μετρήσεις συνεδρίας",11,true));
        int metricsRow=body.RowCount++;
        body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        metrics.MinimumSize=new Size(0,135);
        body.Controls.Add(metrics,0,metricsRow);body.SetColumnSpan(metrics,2);
        Controls.Add(body);
        HandleCreated+=(_,_)=>WindowChrome.Apply(this);
        SetEncoderAvailability(true,true);
        adaptive.Checked=initial.Adaptive;audio.Checked=canAudio&&initial.Audio;

        void Row(string caption,Control control){
            int row=body.RowCount++;
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var label=Theme.Caption(caption,9,true);label.Anchor=AnchorStyles.Left;
            body.Controls.Add(label,0,row);body.Controls.Add(control,1,row);
            if(control is ComboBox menu){
                menu.Dock=DockStyle.Top;menu.DropDownStyle=ComboBoxStyle.DropDownList;
                menu.AccessibleName=caption;menu.BackColor=Theme.Field;menu.ForeColor=Theme.Text;
            }
        }
        void Add(Control control){
            int row=body.RowCount++;
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.Controls.Add(control,0,row);body.SetColumnSpan(control,2);
        }
    }

    internal void SetEncoderAvailability(bool windows,bool ffmpeg)
    {
        this.ffmpeg=ffmpeg;
        loading=true;
        var choices=new List<Choice>{new(0,"Αυτόματα")};
        if(windows)choices.Add(new(1,"Windows Media Foundation"));
        if(ffmpeg)choices.Add(new(2,"FFmpeg / x264"));
        SetChoices(encoder,initial.Encoder,choices);
        SetChoices(chroma,initial.Chroma,ColorChoices());
        loading=false;
    }

    List<Choice> ColorChoices(){
        var choices=new List<Choice>{new(0,"Αυτόματα"),new(420,"4:2:0")};
        if(can444&&ffmpeg&&Selected(encoder)!=1)choices.Add(new(444,"4:4:4"));
        return choices;
    }
    void Apply()=>apply(new LiveStreamOptions(Selected(encoder),Selected(chroma),Selected(resolution),Selected(fps),
        Selected(bitrate),adaptive.Checked,canAudio&&audio.Checked));
    static int Selected(ComboBox menu)=>menu.SelectedItem is Choice choice?choice.Value:0;
    static void SetChoices(ComboBox menu,int value,IEnumerable<Choice> choices){
        menu.Items.Clear();menu.Items.AddRange(choices.Cast<object>().ToArray());
        Select(menu,value);
    }
    static void Select(ComboBox menu,int value){
        for(int i=0;i<menu.Items.Count;i++)
            if(menu.Items[i] is Choice choice&&choice.Value==value){menu.SelectedIndex=i;return;}
        menu.SelectedIndex=0;
    }
    internal void SetDiagnostics(string text){if(metrics.Text!=text)metrics.Text=text;}
}
