

internal sealed partial class Session
{
    internal bool Conversation;
    internal Action<string>? IncomingChat;
    long lastChat;
    internal bool ReadChat(Packet p){
        if(p.Type!="chat")return false;
        long now=Environment.TickCount64;
        if(Conversation&&Authenticated&&p.ChatText is {Length:>0 and <=600} text&&
            !text.Any(char.IsControl)&&(lastChat==0||now-lastChat>=100)){
            lastChat=now;IncomingChat?.Invoke(text);
        }
        return true;
    }
}

internal sealed partial class RemoteForm
{
    Form? conversation;
    TextBox? transcript;
    readonly Queue<string> messages=new();
    Button? chatNotice;
    // User preference only. A changed public key or different PC never inherits the setting.
    internal static string? InstallPreferenceKey(Session active){
        if(active.Host||!active.Authenticated||active.Token.IsCancellationRequested||
            !DeviceDirectory.ValidId(active.PeerId)||string.IsNullOrEmpty(active.PeerKey))return null;
        return "InstallationRequest_"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(active.PeerId+"|"+active.PeerKey)));
    }

    static bool ReadInstallPreference(Session active){
        try{return InstallPreferenceKey(active) is string name&&
            Microsoft.Win32.Registry.GetValue(RegistryPath,name,null) is int value&&value==1;}
        catch{return false;}
    }

    void ToggleInstallPreference(){
        if(!CanControl||session is not {} active||InstallPreferenceKey(active) is not string name)return;
        bool enable=!ReadInstallPreference(active);
        if(enable&&MessageBox.Show(this,
            $"Στις επόμενες συνδέσεις με το {DeviceDirectory.Format(active.PeerId!)} θα ζητείται αυτόματα λειτουργία εγκατάστασης μετά από 10 δευτερόλεπτα.\n\n"+
            "Η σύνδεση θα διακόπτεται προσωρινά. Χρειάζεται άτομο στο άλλο PC για έγκριση κάθε φορά.\n\n"+
            "Για απλή σύνδεση κράτησε Shift όταν πατάς «Σύνδεση». Απενεργοποίηση από το F9. Να αποθηκευτεί η προτίμηση;",
            "FlameDesk · Αυτόματο αίτημα εγκατάστασης",MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        if(session!=active||!CanControl||closing||InstallPreferenceKey(active)!=name)return;
        try{
            Microsoft.Win32.Registry.SetValue(RegistryPath,name,enable?1:0,Microsoft.Win32.RegistryValueKind.DWord);
            if(ReadInstallPreference(active)!=enable)throw new IOException();
            ShowSessionNotice(enable?"Αυτόματο αίτημα από την επόμενη σύνδεση":"Αυτόματο αίτημα ανενεργό");
        }catch{ShowSessionNotice("Αποτυχία αποθήκευσης προτίμησης");}
    }

    async Task RequestRememberedInstallationAsync(Session active){
        try{
            if(active.SkipInstallPreference||!ReadInstallPreference(active))return;
            ShowSessionNotice("Αίτημα σε 10″ · F9 για ακύρωση");
            await Task.Delay(10000,active.Token);
            if(session!=active||!CanControl||closing||WindowState==FormWindowState.Minimized||
                active.SkipInstallPreference||streamMenu.Visible||islandMenu.Visible||!ReadInstallPreference(active)||!TryDesktopInputEpoch(out _))return;
            await AskForInstallationAsync(true);
        }catch(OperationCanceledException){}
    }

    async Task AskForInstallationAsync(bool remembered=false){
        if(!CanControl||session is not {Host:false,Authenticated:true,CanAskForInstallation:true,AskedForInstallation:false} active||
            remoteUpdatePending!=0||updateQueued||closing)return;
        if(!remembered)active.SkipInstallPreference=true;
        if((!remembered&&MessageBox.Show(this,"Θα διακοπεί προσωρινά η σύνδεση. Κάποιος στο άλλο PC πρέπει να εγκρίνει το αίτημα, τα Windows και το ID σου. Συνέχεια;",
            "Εγκαταστάσεις για μία σύνδεση",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2)!=DialogResult.Yes)||session!=active||!CanControl)return;
        active.AskedForInstallation=true;
        ShowSessionNotice("Αίτημα τοπικής έγκρισης…");
        await SafeSend(new Packet("askInstallation"));
    }
    void ConfigureTools(){
        streamMenu.ChangeInstallPreference=ToggleInstallPreference;
        ToolStripMenuItem Item(string title,Action action){
            var item=new ToolStripMenuItem(title);
            item.Click+=(_,_)=>action();islandMenu.Items.Add(item);return item;
        }
        var chat=Item("Συνομιλία",OpenConversation);

        Item("Πρόχειρο και αρχεία  ·  F9",OpenStreamSettings);
        Item("Ποιότητα και προβολή  ·  F9",OpenStreamSettings);
        var install=Item("Ζήτησε λειτουργία εγκατάστασης",()=>_=AskForInstallationAsync());
        var recover=Item("Επαναφορά χειρισμού",()=>_=RecoverViewerInputAsync());
        var modeInfo=Item("Λειτουργία άλλου PC",()=>{});
        modeInfo.Enabled=false;
        var nextDisplay=Item("Επόμενη οθόνη",()=>_=SelectNextMonitorAsync());
        islandMenu.Items.Add(new ToolStripSeparator());
        void Shortcut(params Keys[] keys){
            if(!TryDesktopInputEpoch(out _)){ShowSessionNotice("Δεν είναι διαθέσιμη η επιφάνεια εργασίας");return;}
            foreach(var key in keys)QueueKeyboard("keyDown",(int)key,false);
            foreach(var key in keys.Reverse())QueueKeyboard("keyUp",(int)key,false);
        }
        Item("Διαχείριση εργασιών   Ctrl+Shift+Esc",()=>Shortcut(Keys.ControlKey,Keys.ShiftKey,Keys.Escape));
        Item("Εναλλαγή εφαρμογής   Alt+Tab",()=>Shortcut(Keys.Menu,Keys.Tab));
        Item("Εμφάνιση επιφάνειας   Win+D",()=>Shortcut(Keys.LWin,Keys.D));
        var sas=Item("Ζήτησε τοπικό Ctrl+Alt+Del",()=>SendChat("Παρακαλώ πάτησε Ctrl+Alt+Del στο πληκτρολόγιο αυτού του PC."));
        islandMenu.Items.Add(new ToolStripSeparator());
        var power=Item("Τροφοδοσία…",()=>systemActionsMenu.Show(islandMore,new Point(0,islandMore.Height)));
        var upgrade=Item("Ενημέρωση άλλου PC",()=>_=RequestRemoteUpdateAsync());
        Item("Επαναφορά στο κέντρο",()=>{islandPosition=500;PositionFullscreenBar();SaveIsland();});
        var localUpdate=Item("Update Available",()=>_=(ViewerBehind?ToolbarUpdateAsync():CheckUpdatesAsync()));
        islandMenu.Opening+=(_,_)=>{
            install.Visible=session?.CanAskForInstallation==true;
            install.Enabled=CanControl&&session?.AskedForInstallation==false&&remoteUpdatePending==0&&!updateQueued;
            recover.Enabled=CanControl&&session?.MultiMonitor==true&&remoteMonitors.Length>0;
            modeInfo.Text=session?.HostInstallationMode switch{
                true=>"Άλλο PC · Λειτουργία εγκατάστασης",
                false=>"Άλλο PC · Κανονική λειτουργία",
                _=>"Άλλο PC · Άγνωστη λειτουργία"
            };
            nextDisplay.Enabled=remoteMonitors.Length>1;
            localUpdate.Visible=ViewerBehind||pendingRelease!=null;
            localUpdate.Enabled=!updateQueued&&remoteUpdatePending==0;
            localUpdate.Text=updateQueued?"Ενημέρωση μετά την αποσύνδεση":
                ViewerBehind?$"●  Ενημέρωση αυτού του PC  ·  v{ViewerVersion}":"Update Available   "+pendingRelease?.Version.ToString(3);
            chat.Enabled=sas.Enabled=session?.Conversation==true;
            power.Visible=!systemActionsButton.Visible;power.Enabled=systemActionsButton.Enabled;
            upgrade.Visible=!remoteUpdateButton.Visible||ViewerBehind;upgrade.Enabled=RemoteUpdateEnabled;
        };
    }

    void BindConversation(Session active){
        if(!active.Conversation)return;
        active.IncomingChat=text=>{
            if(active.Token.IsCancellationRequested||!IsHandleCreated)return;
            try{BeginInvoke((Action)(()=>{
                if(session!=active||!accepted)return;
                AppendChat("Άλλο PC",text);
                if(conversation?.Visible==true)return;
                if(active.Host){
                    if(chatNotice!=null)chatNotice.Text="●  Νέο μήνυμα · Άνοιγμα συνομιλίας";
                    if(accessNotice!=null)accessNotice.Text="FlameDesk • Νέο μήνυμα";
                    try{appTray?.ShowBalloonTip(3000,"FlameDesk","Νέο μήνυμα στην ενεργή σύνδεση",ToolTipIcon.Info);}catch(InvalidOperationException){}
                }else{
                    islandMore.BackColor=Theme.Selected;
                    ShowSessionNotice("Νέο μήνυμα · Εργαλεία");
                }
            }));}catch(InvalidOperationException){}
        };
    }
    void AppendChat(string from,string text){
        messages.Enqueue($"{DateTime.Now:HH:mm}   {from}\r\n{text}\r\n");
        if(messages.Count>80)messages.Dequeue();
        if(transcript!=null){
            transcript.Text=string.Join("\r\n",messages);transcript.SelectionStart=transcript.TextLength;transcript.ScrollToCaret();
        }
    }
    long lastSentChat;
    void SendChat(string text){
        if(!accepted||session is not {Authenticated:true,Conversation:true}||string.IsNullOrWhiteSpace(text))return;
        if(Environment.TickCount64-lastSentChat<300&&lastSentChat!=0)return;
        lastSentChat=Environment.TickCount64;
        AppendChat("Εσύ",text);_=SafeSend(new Packet("chat",ChatText:text));
        if(conversation==null)ShowSessionNotice("Το αίτημα στάλθηκε στη συνομιλία");
    }
    void OpenConversation(){
        if(!accepted||session is not {Authenticated:true,Conversation:true} active)return;
        if(conversation!=null){conversation.WindowState=FormWindowState.Normal;conversation.Activate();return;}
        islandMore.BackColor=Theme.Button;
        if(chatNotice!=null)chatNotice.Text="Συνομιλία";
        var dialog=conversation=new Form{Text="FlameDesk   /   Συνομιλία",Icon=FlameMark.AppIcon,BackColor=Theme.SessionRail,
            ForeColor=Theme.Text,Font=Font,ClientSize=new Size(390,430),MinimumSize=new Size(320,300),Padding=new Padding(16),
            StartPosition=FormStartPosition.CenterScreen,MaximizeBox=false};
        dialog.HandleCreated+=(_,_)=>WindowChrome.Apply(dialog);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3};
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        foreach(int h in new[]{40,48})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,LogicalToDeviceUnits(h)));
        dialog.Controls.Add(layout);
        transcript=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Text=string.Join("\r\n",messages),
            BorderStyle=BorderStyle.None,ForeColor=Theme.Text,BackColor=Theme.SessionRail,Dock=DockStyle.Fill};
        var input=new TextBox{PlaceholderText="Μήνυμα…",MaxLength=600,ForeColor=Theme.Text,BackColor=Theme.Field,Dock=DockStyle.Fill};
        var send=new ActionButton{Text="Αποστολή",BackColor=Theme.Selected,Dock=DockStyle.Fill};
        layout.Controls.Add(transcript,0,0);
        var composer=Theme.Input(input,"Μήνυμα");
        composer.Dock=DockStyle.Fill;
        composer.Margin=new Padding(3,1,3,2);
        composer.Padding=new Padding(10,7,10,5);
        layout.Controls.Add(composer,0,1);layout.Controls.Add(send,0,2);
        dialog.AcceptButton=send;
        send.Click+=(_,_)=>{
            string text=new string(input.Text.Where(c=>!char.IsControl(c)).ToArray()).Trim();
            if(lastSentChat!=0&&Environment.TickCount64-lastSentChat<300)return;
            SendChat(text);input.Clear();input.Focus();
        };
        dialog.FormClosed+=(_,_)=>{
            conversation=null;transcript=null;
            if(CanControl)RestoreViewerFocus();
        };
        if(active.Host)dialog.Show();else dialog.Show(this);
        input.Focus();
    }
    void CloseConversation(){
        conversation?.Close();messages.Clear();lastSentChat=0;chatNotice=null;
        islandMore.BackColor=Theme.Button;
    }
}
