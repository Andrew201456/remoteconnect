using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;
using F=System.Windows.Forms;
using System.Windows.Forms.Integration;

// Presentation adapter: native controls retain the existing command and state
// contract. They are never exposed as a second screen in the WPF workspace.
internal sealed class WpfHomePresentation : IDisposable
{
    readonly List<Action> release=[];
    readonly ElementHost host;
    readonly C.Grid root;
    readonly C.Grid cards;
    readonly C.Border local,remote,peerPresenceBadge;
    bool disposed,pulseActive,updateSession,updateResult,linkJoining,connectHooked,barHooked,sizingConnect;
    int overlayRevision,lastOverlayStage=-1;
    double connectTravel=-1,linkSpan=-1;
    static bool MotionAllowed=>W.SystemParameters.ClientAreaAnimation&&!F.SystemInformation.HighContrast;
    Version? availableVersion;
    bool deferred;
    string ReleaseCaption=>deferred?"Μετά τη σύνδεση":availableVersion!=null?"Νέα έκδοση διαθέσιμη":"Έλεγχος ενημερώσεων";
    internal void ShowRelease(Version? version,bool queued){
        availableVersion=version;deferred=queued;
        var button=Find<C.Button>("Update");
        button.ToolTip=version==null?"Έλεγχος νέων εκδόσεων":$"FlameDesk v{version.ToString(3)}"+(queued?" · Εγκατάσταση μετά την αποσύνδεση":"");
        W.Automation.AutomationProperties.SetName(button,ReleaseCaption);
        SyncGlow();updateState?.Invoke();
    }
    void SyncGlow(){
        var button=Find<C.Button>("Update");
        var halo=Find<C.Border>("ReleaseGlow");
        bool active=button.IsVisible&&availableVersion!=null;
        halo.Visibility=Find<C.Border>("ReleaseBadge").Visibility=active?W.Visibility.Visible:W.Visibility.Collapsed;
        halo.BeginAnimation(W.UIElement.OpacityProperty,active&&MotionAllowed?
            new M.Animation.DoubleAnimation(.32,.95,TimeSpan.FromMilliseconds(1150)){
                AutoReverse=true,RepeatBehavior=M.Animation.RepeatBehavior.Forever,
                EasingFunction=new M.Animation.SineEase{EasingMode=M.Animation.EasingMode.EaseInOut}}:null);
    }
    W.IInputElement? focusBeforeUpdate;
    F.Button? connectSource;
    F.Control? connectingState;
    Action? updateState,copyState,maskPassword;
    internal void RefreshUpdateIndicator()=>updateState?.Invoke();
    internal void RefreshCopyIndicator()=>copyState?.Invoke();
    internal void SetPeerPresence(bool? online){
        if(disposed)return;
        peerPresenceBadge.Visibility=online.HasValue?W.Visibility.Visible:W.Visibility.Collapsed;
        var text=Find<C.TextBlock>("PeerPresence");
        text.Text=online==true?"Διαθέσιμος":online==false?"Μη διαθέσιμος":"";
        text.Foreground=WpfDesign.Brush(online==true?"#30D158":"#FF453A");
        Find<System.Windows.Shapes.Ellipse>("PeerPresenceDot").Fill=text.Foreground;
        peerPresenceBadge.Background=WpfDesign.Brush("#00000000");
        peerPresenceBadge.BorderBrush=WpfDesign.Brush("#00000000");
    }
    internal W.FrameworkElement View=>root;
    internal WpfHomePresentation(F.Control container,F.Control native,F.TextBox own,F.TextBox peer,F.TextBox secret,
        F.Button copy,F.Button connect,F.Button settings,F.Button history,F.Button update,F.Button exit,
        F.Button stop,F.Button resume,F.Button retry,F.Label status,F.Label updateProgress,F.Control connecting,Action<C.Button> showHistory)
    {
        root=(C.Grid)W.Markup.XamlReader.Parse(Layout);WpfDesign.Install(root);
        connectSource=connect;connectingState=connecting;copySource=copy;
        root.UseLayoutRounding=true;
        root.SnapsToDevicePixels=true;
        M.TextOptions.SetTextFormattingMode(root,M.TextFormattingMode.Display);
        M.TextOptions.SetTextRenderingMode(root,M.TextRenderingMode.ClearType);
        InstallHomeResources();
        root.SetValue(C.TextBlock.ForegroundProperty,WpfDesign.Brush("#1D1D1F"));
        root.Background=(M.Brush)root.FindResource("HomeBackdrop");
        cards=Find<C.Grid>("Cards");local=Find<C.Border>("LocalCard");remote=Find<C.Border>("RemoteCard");
        peerPresenceBadge=Find<C.Border>("PeerPresenceBadge");
        foreach(var card in new[]{local,remote})card.SetResourceReference(W.FrameworkElement.StyleProperty,"HomeCard");
        var logo=AppBrand.CreateGradientLogo(26);
        Find<C.ContentControl>("BrandIcon").Content=logo;
        Find<C.ContentControl>("BrandIcon").Width=Find<C.ContentControl>("BrandIcon").Height=26;
        AnimateHeaderLogo(logo);
        Find<C.ContentControl>("FooterLogo").Content=AppBrand.CreateGradientLogo(22);
        Find<C.TextBlock>("BrandTitle").Foreground=WpfDesign.Brush("#1D1D1F");
        Find<C.TextBlock>("LocalTitle").Text=Environment.MachineName;
        Find<C.TextBlock>("DeviceName").Text="Αυτός ο υπολογιστής";
        Find<C.ContentControl>("LocalIcon").Content=DeviceArt(false);
        Find<C.ContentControl>("RemoteIcon").Content=DeviceArt(true);
        foreach(var name in new[]{"LocalIcon","RemoteIcon"})((W.FrameworkElement)Find<C.ContentControl>(name).Content).Margin=new W.Thickness(0);
        BindText(own,Find<C.TextBox>("DeviceId"));BindText(peer,Find<C.TextBox>("PeerId"));
        SetPeerPresence(null);
        var password=Find<C.PasswordBox>("PeerPassword");bool changing=false;
        var plain=Find<C.TextBox>("PeerPasswordVisible");
        var eye=Find<C.Button>("PasswordEye");
        var error=Find<C.TextBlock>("PasswordError");
        bool revealed=false;
        void Mask(bool show){
            changing=true;
            try{
                revealed=show;
                plain.Text=show?secret.Text:"";
                plain.Visibility=show?W.Visibility.Visible:W.Visibility.Collapsed;
                password.Visibility=show?W.Visibility.Collapsed:W.Visibility.Visible;
                Find<System.Windows.Shapes.Path>("EyeSlash").Visibility=plain.Visibility;
                string description=show?"Απόκρυψη κωδικού":"Εμφάνιση κωδικού";
                eye.ToolTip=description;
                W.Automation.AutomationProperties.SetName(eye,description);
            }finally{changing=false;}
            SyncHint();
        }
        void ClearError()=>error.Visibility=W.Visibility.Collapsed;
        void FocusField(){if(revealed){plain.Focus();plain.CaretIndex=plain.Text.Length;}else password.Focus();}
        eye.Click+=(_,_)=>{Mask(!revealed);FocusField();};
        maskPassword=()=>{if(revealed)Mask(false);};
        Mask(false);
        password.PasswordChanged+=(_,_)=>{if(!changing){secret.Text=password.Password;SyncHint();}};
        plain.TextChanged+=(_,_)=>{if(!changing&&revealed){secret.Text=plain.Text;SyncHint();}};
        Observe(secret,()=>{
            if(revealed&&(!secret.Enabled||secret.TextLength==0))Mask(false);
            changing=true;
            try{
                if(password.Password!=secret.Text)password.Password=secret.Text;
                if(revealed&&plain.Text!=secret.Text)plain.Text=secret.Text;
                password.IsEnabled=eye.IsEnabled=plain.IsEnabled=secret.Enabled;
            }finally{changing=false;}
            SyncHint();
        });
        EventHandler edited=(_,_)=>ClearError();
        secret.TextChanged+=edited;peer.TextChanged+=edited;
        release.Add(()=>{secret.TextChanged-=edited;peer.TextChanged-=edited;});
        EventHandler focusPassword=(_,_)=>FocusField();secret.GotFocus+=focusPassword;release.Add(()=>secret.GotFocus-=focusPassword);
        root.IsVisibleChanged+=(_,_)=>{if(!root.IsVisible&&revealed)Mask(false);};
        var id=Find<C.TextBox>("PeerId");
        id.PreviewKeyDown+=(_,e)=>{if(e.Key==W.Input.Key.Enter){e.Handled=true;FocusField();}};
        void Submit(object sender,W.Input.KeyEventArgs e){
            if(e.Key==W.Input.Key.Enter){e.Handled=true;connect.PerformClick();}
        }
        password.PreviewKeyDown+=Submit;plain.PreviewKeyDown+=Submit;
        BindButton(copy,"Copy","copy","");BindButton(connect,"Connect","arrow-right");
        copyState=()=>PaintCopyMark();
        BindButton(settings,"Settings","settings","");BindButton(update,"Update","refresh","Έλεγχος ενημερώσεων");BindButton(exit,"Exit","exit");
        BindButton(stop,"Stop","pause");BindButton(resume,"Resume","resume");BindButton(retry,"Retry","refresh");
        var themeToggle=Find<C.Button>("ThemeToggle");
        themeToggle.Click+=(_,_)=>{
            if(!Appearance.SetUserPreference(!Appearance.Light))
                themeToggle.ToolTip="Η προτίμηση θέματος δεν αποθηκεύτηκε";
        };
        PaintThemeToggle();
        var historyAction=Find<C.Button>("History");historyAction.Content=WpfDesign.Label("","clock");
        historyAction.Click+=(_,_)=>showHistory(historyAction);
        Observe(history,()=>historyAction.IsEnabled=history.Enabled);
        Find<C.TextBlock>("Version").Text="v"+Updater.Current.ToString(3);
        void SyncStatus(){
            bool online=status.Text.StartsWith("Online",StringComparison.Ordinal);
            bool active=status.Text.StartsWith("Ενεργή",StringComparison.Ordinal);
            var color=WpfDesign.Brush(online||active?"#30D158":"#98989D");
            var stateText=Find<C.TextBlock>("ConnectionStatus");
            stateText.Text=connecting.Visible?"Σύνδεση":status.Text;
            Find<C.Grid>("PresenceRow").Visibility=W.Visibility.Collapsed;
            Find<C.TextBlock>("ConnectingLabel").Visibility=W.Visibility.Collapsed;
            Find<C.ProgressBar>("Connecting").Visibility=connecting.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            bool quiet=online||active||status.Text.Length==0
                ||status.Text.StartsWith("Πρόσβαση",StringComparison.Ordinal)
                ||status.Text.StartsWith("Εισερχόμενη",StringComparison.Ordinal)
                ||status.Text.StartsWith("Σύνδεση",StringComparison.Ordinal)
                ||status.Text.StartsWith("Ενεργοποίηση",StringComparison.Ordinal)
                ||status.Text.StartsWith("Αναμονή",StringComparison.Ordinal)
                ||status.Text.StartsWith("Έλεγχος",StringComparison.Ordinal);
            stateText.Visibility=connecting.Visible||quiet?W.Visibility.Collapsed:W.Visibility.Visible;
            if(!connecting.Visible){
                var tone=WpfDesign.Brush(online||active?"#30D158":"#FF453A");
                stateText.Foreground=tone;
                Find<System.Windows.Shapes.Ellipse>("StatusDot").Fill=tone;
            }
            Find<System.Windows.Shapes.Ellipse>("HeaderStatusDot").Fill=color;
            var headerStatus=Find<C.TextBlock>("HeaderStatus");
            headerStatus.Text=connecting.Visible?"Σύνδεση":active?"Σε σύνδεση":online?"Online":"Σε αναμονή";
            headerStatus.Foreground=WpfDesign.Brush(online||active?"#30D158":"#98989D");
            PaintAccess(status.Text);
            SetOnlinePulse(false);
            PaintConnectCaption();
            SyncConnectMotion(false);
        }
        Observe(status,SyncStatus);Observe(connecting,SyncStatus);
        updateState=()=>{
            var text=Find<C.TextBlock>("UpdateStatus");text.Text=updateProgress.Text;
            text.Visibility=updateProgress.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            var progress=Find<C.ProgressBar>("Download");
            progress.Visibility=updateProgress.Visible&&update is ActionButton {ShowsUpdateProgress:true}?W.Visibility.Visible:W.Visibility.Collapsed;
            int? percent=(update as ActionButton)?.UpdatePercent;
            progress.IsIndeterminate=!percent.HasValue;progress.Value=percent??0;
            bool downloading=progress.Visibility==W.Visibility.Visible;
            SyncUpdateOverlay(downloading,updateProgress.Text,percent);
            Find<C.Button>("Update").Content=downloading?(percent.HasValue?$"Ενημέρωση · {percent}%":"Ενημέρωση…"):ReleaseCaption;
            PaintMac();
        };
        Find<C.Button>("Update").IsVisibleChanged+=(_,_)=>{if(!disposed)SyncGlow();};
        Observe(updateProgress,updateState);
        Find<C.Button>("OverlayDone").Click+=(_,_)=>DismissUpdateOverlay();
        Find<C.Grid>("UpdateOverlay").PreviewKeyDown+=(_,e)=>{
            if(e.Key==W.Input.Key.Escape&&updateResult){e.Handled=true;DismissUpdateOverlay();}
        };
        host=new ElementHost{Name="WpfHomeHost",Dock=F.DockStyle.Fill,Child=root,TabIndex=0};
        // Native command state is covered by the WPF host. Tab traversal
        // belongs exclusively to WPF while that presentation is active.
        void DisableTabs(F.Control control){control.TabStop=false;foreach(F.Control child in control.Controls)DisableTabs(child);}
        DisableTabs(native);container.Controls.Add(host);host.BringToFront();
        foreach(var card in new[]{local,remote})AttachCardHover(card);
        root.Loaded+=AnimateHomeEntrance;
        release.Add(()=>root.Loaded-=AnimateHomeEntrance);
        root.SizeChanged+=(_,_)=>ArrangeCards();ArrangeCards();
        void SyncHint(){
            bool empty=revealed?plain.Text.Length==0:password.Password.Length==0;
            Find<C.TextBlock>("PasswordHint").Visibility=empty?W.Visibility.Visible:W.Visibility.Collapsed;
        }
        var accessIcon=WpfDesign.Icon("lock",14);accessIcon.Margin=new W.Thickness(0);
        Find<C.ContentControl>("AccessLock").Content=accessIcon;
        var shieldIcon=WpfDesign.Icon("shield",16);shieldIcon.Margin=new W.Thickness(0);
        Find<C.ContentControl>("FooterShield").Content=shieldIcon;
        var editPeer=Find<C.Button>("EditPeer");
        editPeer.Content=Mark("pencil");
        WpfDesign.Ink((W.DependencyObject)editPeer.Content,"#0A84FF");
        editPeer.Click+=(_,_)=>{id.Focus();id.SelectAll();};
        SyncHint();
        PaintMac();
        StartLinkPulse();
        Appearance.Changed+=OnAppearance;
        release.Add(()=>Appearance.Changed-=OnAppearance);
    }
    void OnAppearance(){if(!disposed)root.Dispatcher.Invoke(PaintMac);}
    void StartLinkPulse()=>SyncConnectMotion(true);
    void PaintConnectCaption(){
        if(disposed||connectSource==null)return;
        var button=Find<C.Button>("Connect");
        bool joining=connectingState?.Visible==true;
        button.Content=joining?"Σύνδεση…":connectSource.Text;
        button.IsEnabled=connectSource.Enabled&&!joining;
        button.Foreground=WpfDesign.Brush("#FFFFFF");
    }
    static M.Animation.DoubleAnimationUsingKeyFrames Slide(double from,double to){
        var ease=new M.Animation.CubicEase{EasingMode=M.Animation.EasingMode.EaseInOut};
        var frames=new M.Animation.DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(2.8),RepeatBehavior=M.Animation.RepeatBehavior.Forever};
        frames.KeyFrames.Add(new M.Animation.EasingDoubleKeyFrame(from,M.Animation.KeyTime.FromTimeSpan(TimeSpan.Zero)));
        frames.KeyFrames.Add(new M.Animation.EasingDoubleKeyFrame(to,M.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.4)),ease));
        frames.KeyFrames.Add(new M.Animation.EasingDoubleKeyFrame(from,M.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8)),ease));
        return frames;
    }
    static M.Animation.DoubleAnimationUsingKeyFrames Lead(bool rightEdge){
        var frames=new M.Animation.DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(2.8),RepeatBehavior=M.Animation.RepeatBehavior.Forever};
        frames.KeyFrames.Add(new M.Animation.DiscreteDoubleKeyFrame(rightEdge?1:0,M.Animation.KeyTime.FromTimeSpan(TimeSpan.Zero)));
        frames.KeyFrames.Add(new M.Animation.DiscreteDoubleKeyFrame(rightEdge?0:1,M.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.4))));
        return frames;
    }
    void SyncConnectMotion(bool force=false){
        if(disposed||sizingConnect)return;
        sizingConnect=true;
        try{
            var bar=Find<C.ProgressBar>("Connecting");
            if(!barHooked){
                barHooked=true;
                bar.IsVisibleChanged+=(_,_)=>{
                    if(disposed)return;
                    bar.Dispatcher.BeginInvoke(W.Threading.DispatcherPriority.Loaded,(Action)(()=>{if(!disposed)SyncConnectMotion();}));
                };
                bar.SizeChanged+=(_,_)=>{if(!disposed)SyncConnectMotion();};
            }
            bar.ApplyTemplate();
            var track=bar.Template.FindName("ConnectTrack",bar) as C.Border;
            var pill=bar.Template.FindName("ConnectPill",bar) as C.Border;
            if(track!=null&&!connectHooked){
                connectHooked=true;
                track.SizeChanged+=(_,_)=>{if(!disposed)SyncConnectMotion();};
            }
            if(track!=null)
                track.Background=new M.SolidColorBrush(Appearance.Light?M.Color.FromArgb(31,0,0,0):M.Color.FromArgb(41,255,255,255));
            bool joining=connectingState?.Visible==true&&bar.Visibility==W.Visibility.Visible;
            if(!joining||track==null||pill==null||track.ActualWidth<8){
                if(!joining&&pill!=null){pill.BeginAnimation(C.Canvas.LeftProperty,null);C.Canvas.SetLeft(pill,0);connectTravel=-1;}
                return;
            }
            double pillWidth=Math.Max(8,track.ActualWidth*.34);
            if(Math.Abs(pill.Width-pillWidth)>.5)pill.Width=pillWidth;
            double travel=Math.Max(0,track.ActualWidth-pill.Width);
            bool restart=force||Math.Abs(travel-connectTravel)>1;
            if(restart){
                connectTravel=travel;
                pill.BeginAnimation(C.Canvas.LeftProperty,null);
                if(MotionAllowed){
                    pill.BeginAnimation(C.Canvas.LeftProperty,Slide(0,travel));
                    if(bar.Template.FindName("ConnectLeadRight",bar) is W.UIElement right)right.BeginAnimation(W.UIElement.OpacityProperty,Lead(true));
                    if(bar.Template.FindName("ConnectLeadLeft",bar) is W.UIElement left)left.BeginAnimation(W.UIElement.OpacityProperty,Lead(false));
                }else C.Canvas.SetLeft(pill,0);
            }
        }finally{sizingConnect=false;}
    }
    void PaintAccess(string text){
        int mark=text.IndexOf("Μόνο ",StringComparison.Ordinal);
        string note=mark>=0?"Πρόσβαση μόνο από "+text[(mark+5)..].Trim()
            :text.Contains("επιτρεπόμενα",StringComparison.Ordinal)?text.Replace("Online • ","Πρόσβαση από ")
            :text.StartsWith("Πρόσβαση",StringComparison.Ordinal)||text.StartsWith("Εισερχόμενη",StringComparison.Ordinal)?text
            :"Πρόσβαση με κωδικό";
        Find<C.TextBlock>("AccessNote").Text=note;
    }
    void PaintConnectTrack(){
        if(disposed)return;
        var bar=Find<C.ProgressBar>("Connecting");
        bar.ApplyTemplate();
        if(bar.Template.FindName("ConnectTrack",bar) is C.Border track)
            track.Background=new M.SolidColorBrush(Appearance.Light?M.Color.FromArgb(31,0,0,0):M.Color.FromArgb(41,255,255,255));
    }
    void PaintMac(){
        bool light=Appearance.Light;
        root.Background=WpfDesign.Brush(Appearance.CanvasHex);
        root.SetValue(C.TextBlock.ForegroundProperty,WpfDesign.Brush(Appearance.InkHex));
        Find<C.TextBlock>("BrandTitle").Foreground=WpfDesign.Brush(Appearance.InkHex);
        Find<C.TextBox>("DeviceId").Foreground=WpfDesign.Brush(Appearance.InkHex);
        Find<C.TextBox>("DeviceId").Background=M.Brushes.Transparent;
        foreach(var name in new[]{"PeerId","PeerPasswordVisible"}){
            var field=Find<C.TextBox>(name);
            field.Foreground=WpfDesign.Brush(Appearance.InkHex);
            field.Background=M.Brushes.Transparent;
            field.CaretBrush=WpfDesign.Brush("#0A84FF");
        }
        Find<C.TextBox>("DeviceId").CaretBrush=WpfDesign.Brush("#0A84FF");
        var secret=Find<C.PasswordBox>("PeerPassword");
        secret.Foreground=WpfDesign.Brush(Appearance.InkHex);
        secret.Background=M.Brushes.Transparent;
        secret.CaretBrush=WpfDesign.Brush("#0A84FF");
        Find<C.Border>("HomeHeaderFrame").Background=WpfDesign.Brush(Appearance.ChromeHex);
        Find<C.Border>("HomeHeaderFrame").BorderThickness=new W.Thickness(0);
        Find<C.Border>("HomeFooter").Background=WpfDesign.Brush(Appearance.FooterHex);
        Find<C.Border>("HomeFooter").BorderBrush=WpfDesign.Brush(light?"#D5DAE1":"#31445A");
        string split=light?"#C5CAD3":"#8C97A4";
        Find<C.Border>("ColumnRule").Background=WpfDesign.Brush(split);
        Find<C.Border>("CaptionSplit").Background=WpfDesign.Brush(split);
        Find<C.Border>("FooterSplit").Background=WpfDesign.Brush(split);
        var shell=Find<C.Border>("PasswordShell");
        shell.Background=WpfDesign.Brush(light?"#FFFFFF":"#1C2B3C");
        shell.BorderBrush=WpfDesign.Brush(light?"#D0D5DC":"#3A4C63");
        Find<C.Border>("WindowFrame").BorderBrush=WpfDesign.Brush(light?"#D7DCE3":"#2A3E56");
        var connect=Find<C.Button>("Connect");
        connect.Background=WpfDesign.Brush("#007AFF");
        connect.BorderThickness=new W.Thickness(0);
        connect.Foreground=WpfDesign.Brush("#FFFFFF");
        Find<C.TextBlock>("Version").FontSize=15;
        Find<C.TextBlock>("Version").FontWeight=W.FontWeights.SemiBold;
        Find<C.TextBlock>("Version").Foreground=WpfDesign.Brush(light?"#2C3542":"#E8EEF6");
        var update=Find<C.Button>("Update");
        update.Background=M.Brushes.Transparent;
        update.BorderThickness=new W.Thickness(0);
        update.FontSize=15;
        update.FontWeight=W.FontWeights.SemiBold;
        update.Foreground=WpfDesign.Brush(light?"#0057D6":"#6EBEFF");
        foreach(var name in new[]{"History","Settings"}){
            var action=Find<C.Button>(name);
            action.Background=M.Brushes.Transparent;
            action.BorderThickness=new W.Thickness(0);
            action.Foreground=WpfDesign.Brush(Appearance.InkHex);
            if(action.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
        }
        if(Find<C.Button>("Copy").Content is W.DependencyObject copy)WpfDesign.Ink(copy,"#0A84FF");
        if(Find<C.Button>("EditPeer").Content is W.DependencyObject pencil)WpfDesign.Ink(pencil,"#0A84FF");
        if(Find<C.ContentControl>("AccessLock").Content is W.DependencyObject access)WpfDesign.Ink(access,Appearance.MutedHex);
        if(Find<C.ContentControl>("FooterShield").Content is W.DependencyObject shield)WpfDesign.Ink(shield,Appearance.MutedHex);
        Find<C.Border>("UpdateDialog").Background=WpfDesign.Brush(Appearance.CardHex);
        Find<C.Border>("UpdateDialog").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        Find<C.Border>("UpdateShadow").Background=WpfDesign.Brush(light?"#FFFFFF":"#00000000");
        var done=Find<C.Button>("OverlayDone");
        done.Background=WpfDesign.Brush("#0A84FF");
        done.Foreground=WpfDesign.Brush("#FFFFFF");
        done.BorderThickness=new W.Thickness(0);
        done.FontWeight=W.FontWeights.SemiBold;
        Find<C.TextBlock>("OverlayTitle").Foreground=WpfDesign.Brush(Appearance.InkHex);
        Find<C.TextBlock>("OverlayMessage").Foreground=WpfDesign.Brush(Appearance.MutedHex);
        Find<C.Grid>("UpdateOverlay").Background=WpfDesign.Brush(light?"#99F4F7FB":"#CC121214");
        foreach(var label in Walk(root).OfType<C.Label>())label.Foreground=WpfDesign.Brush(Appearance.MutedHex);
        foreach(var block in Walk(root).OfType<C.TextBlock>()){
            if(InsideButton(block))continue;
            if(block.Name is "PeerPresence" or "PasswordError" or "OverlayPercent" or "HeaderStatus" or "ConnectionStatus" or "ConnectingLabel" or "Version")continue;
            if(block.Name is "DeviceName" or "PasswordHint"){block.Foreground=WpfDesign.Brush(Appearance.MutedHex);continue;}
            if(block.Name.StartsWith("UpdateStep",StringComparison.Ordinal))continue;
            if(block.Foreground is not M.SolidColorBrush paint)continue;
            if(paint.Color.R==10&&paint.Color.G==132)continue;
            if(paint.Color==M.Color.FromRgb(48,209,88)||paint.Color==M.Color.FromRgb(255,69,58))continue;
            block.Foreground=WpfDesign.Brush(block.FontWeight==W.FontWeights.SemiBold||block.FontSize>=18?Appearance.InkHex:Appearance.MutedHex);
        }
        var state=Find<C.TextBlock>("ConnectionStatus");
        bool live=state.Text.StartsWith("Online",StringComparison.Ordinal)||state.Text.StartsWith("Ενεργή",StringComparison.Ordinal);
        bool joining=connectingState?.Visible==true;
        if(!joining&&state.Visibility==W.Visibility.Visible)state.Foreground=WpfDesign.Brush(live?"#30D158":"#FF453A");
        Find<C.TextBlock>("ConnectingLabel").Foreground=WpfDesign.Brush("#8E8E93");
        PaintConnectTrack();
        if(Find<C.Button>("PasswordEye").Content is W.DependencyObject eye)WpfDesign.Ink(eye,Appearance.MutedHex);
        foreach(var name in new[]{"Stop","Resume","Retry"}){
            var action=Find<C.Button>(name);
            action.Background=WpfDesign.Brush(Appearance.CardHex);
            action.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
            action.Foreground=WpfDesign.Brush(Appearance.InkHex);
            if(action.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
        }
        if(Find<C.Button>("Copy").Content is W.DependencyObject copyMark)WpfDesign.Ink(copyMark,"#0A84FF");
        if(Find<C.Button>("EditPeer").Content is W.DependencyObject editMark)WpfDesign.Ink(editMark,"#0A84FF");
        Find<C.Button>("Update").FontSize=15;
        Find<C.Button>("Update").FontWeight=W.FontWeights.SemiBold;
        Find<C.Button>("Update").Foreground=WpfDesign.Brush(Appearance.Light?"#0057D6":"#6EBEFF");
        Find<C.TextBlock>("PasswordHint").Foreground=WpfDesign.Brush(Appearance.MutedHex);
        PaintThemeToggle();
        PaintCaptionButtons();
    }
    void PaintThemeToggle(){
        if(disposed)return;
        bool light=Appearance.Light;
        var button=Find<C.Button>("ThemeToggle");
        string description=light?"Μετάβαση σε σκούρο θέμα":"Μετάβαση σε φωτεινό θέμα";
        button.ToolTip=description;
        W.Automation.AutomationProperties.SetName(button,description);
        button.Content=Mark(light?"moon":"sun");
        if(button.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
    }
    static bool InsideButton(W.DependencyObject node){
        for(var parent=W.LogicalTreeHelper.GetParent(node);parent!=null;parent=W.LogicalTreeHelper.GetParent(parent))
            if(parent is C.Button)return true;
        return false;
    }
    static IEnumerable<W.DependencyObject> Walk(W.DependencyObject node){
        yield return node;
        foreach(var child in W.LogicalTreeHelper.GetChildren(node).OfType<W.DependencyObject>())
            foreach(var nested in Walk(child))yield return nested;
    }
    static M.TranslateTransform EntranceTransform(W.FrameworkElement element)
    {
        if(element.RenderTransform is M.TransformGroup group && group.Children.Count>0 &&
            group.Children[0] is M.TranslateTransform existing)return existing;
        var slide=new M.TranslateTransform();
        var transforms=new M.TransformGroup();transforms.Children.Add(slide);
        if(element.RenderTransform is M.Transform old && old!=M.Transform.Identity)
            transforms.Children.Add(old);
        element.RenderTransform=transforms;
        return slide;
    }
    void AnimateHomeEntrance(object? sender,W.RoutedEventArgs e)
    {
        if(disposed||!MotionAllowed)return;
        // A short staggered reveal makes the home screen feel intentional without
        // running a permanent animation loop or touching the remote video pipeline.
        var sequence=new (string Name,int Delay,int Distance)[]{
            ("HomeHeaderFrame",0,4),
            ("LocalCard",35,6),("RemoteCard",65,6)};
        foreach(var item in sequence){
            var element=Find<W.FrameworkElement>(item.Name);
            if(element.Visibility!=W.Visibility.Visible)continue;
            var slide=EntranceTransform(element);
            var fade=new M.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(190)){
                BeginTime=TimeSpan.FromMilliseconds(item.Delay),
                EasingFunction=new M.Animation.CubicEase{EasingMode=M.Animation.EasingMode.EaseOut},
                FillBehavior=M.Animation.FillBehavior.Stop};
            var rise=new M.Animation.DoubleAnimation(item.Distance,0,TimeSpan.FromMilliseconds(200)){
                BeginTime=TimeSpan.FromMilliseconds(item.Delay),
                EasingFunction=new M.Animation.CubicEase{EasingMode=M.Animation.EasingMode.EaseOut},
                FillBehavior=M.Animation.FillBehavior.Stop};
            element.BeginAnimation(W.UIElement.OpacityProperty,fade);
            slide.BeginAnimation(M.TranslateTransform.YProperty,rise);
        }
    }
    void AttachCardHover(C.Border card)
    {
        var entrance=new M.TranslateTransform();
        var transforms=new M.TransformGroup();
        transforms.Children.Add(entrance);
        card.RenderTransform=transforms;
        card.RenderTransformOrigin=new W.Point(.5,.5);
        var edge=new M.SolidColorBrush(M.Color.FromRgb(230,232,238));
        card.BorderBrush=edge;
        void Move(bool hovered){
            if(!MotionAllowed||disposed)return;
            edge.BeginAnimation(M.SolidColorBrush.ColorProperty,
                new M.Animation.ColorAnimation{To=hovered?M.Color.FromRgb(190,198,210):M.Color.FromRgb(230,232,238),
                    Duration=TimeSpan.FromMilliseconds(145),
                    EasingFunction=new M.Animation.CubicEase{EasingMode=M.Animation.EasingMode.EaseOut},
                    FillBehavior=M.Animation.FillBehavior.HoldEnd});
        }
        System.Windows.Input.MouseEventHandler enter=(_,_)=>Move(true),leave=(_,_)=>Move(false);
        card.MouseEnter+=enter;card.MouseLeave+=leave;
        release.Add(()=>{card.MouseEnter-=enter;card.MouseLeave-=leave;
            entrance.BeginAnimation(M.TranslateTransform.YProperty,null);
            edge.BeginAnimation(M.SolidColorBrush.ColorProperty,null);});
    }
    void AnimateHeaderLogo(W.FrameworkElement logo)
    {
        var sway=new M.SkewTransform();
        var rise=new M.ScaleTransform();
        var transforms=new M.TransformGroup();
        transforms.Children.Add(sway);
        transforms.Children.Add(rise);
        logo.RenderTransformOrigin=new W.Point(.5,.94);
        logo.RenderTransform=transforms;
        var glow=new M.Effects.DropShadowEffect{
            Color=M.Color.FromRgb(10,132,255),ShadowDepth=0,BlurRadius=8,Opacity=0};
        static M.Animation.DoubleAnimation Loop(double from,double to,double seconds)=>new(from,to,TimeSpan.FromSeconds(seconds)){
            AutoReverse=true,RepeatBehavior=M.Animation.RepeatBehavior.Forever,
            EasingFunction=new M.Animation.SineEase{EasingMode=M.Animation.EasingMode.EaseInOut}};
        void Sync(){
            bool play=!disposed&&logo.IsVisible&&MotionAllowed;
            logo.Effect=play?glow:null;
            sway.BeginAnimation(M.SkewTransform.AngleXProperty,play?Loop(-2,2,1.1):null);
            rise.BeginAnimation(M.ScaleTransform.ScaleYProperty,play?Loop(.975,1.015,.72):null);
            glow.BeginAnimation(M.Effects.DropShadowEffect.OpacityProperty,play?Loop(.12,.27,.87):null);
        }
        void PreferencesChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
            if(e.PropertyName is "ClientAreaAnimation" or "HighContrast")Sync();
        }
        logo.IsVisibleChanged+=(_,_)=>Sync();
        W.SystemParameters.StaticPropertyChanged+=PreferencesChanged;
        release.Add(()=>{W.SystemParameters.StaticPropertyChanged-=PreferencesChanged;Sync();});
    }
    internal void ShowPasswordError(string message){
        var error=Find<C.TextBlock>("PasswordError");
        error.Text=message;
        error.Visibility=W.Visibility.Visible;
        maskPassword?.Invoke();
        var field=Find<C.PasswordBox>("PeerPassword");
        field.Focus();field.SelectAll();error.BringIntoView();
    }
    static C.Grid Mark(string icon){
        var glyph=WpfDesign.Icon(icon,24);glyph.Margin=new W.Thickness(0);
        var row=new C.Grid();row.Children.Add(glyph);return row;
    }
    void PaintCopyMark(){
        if(disposed)return;
        var copyButton=Find<C.Button>("Copy");
        copyButton.Content=Mark(copySource is ActionButton {Glyph:ButtonGlyph.Check}?"check":"copy");
        if(copyButton.Content is W.DependencyObject visual)WpfDesign.Ink(visual,"#0A84FF");
    }
    F.Button? copySource;
    internal void ApplyCaptionInset(F.Form form){
        if(disposed)return;
        _=form;
        Find<C.Border>("HomeHeaderFrame").Height=60;
        ArrangeHeaderActions();
    }
    internal bool IsDragRegion(int screenX,int screenY){
        if(disposed||!root.IsVisible)return false;
        try{
            if(W.PresentationSource.FromVisual(root)==null)return false;
            var point=root.PointFromScreen(new W.Point(screenX,screenY));
            var header=Find<C.Border>("HomeHeaderFrame");
            var origin=header.TranslatePoint(new W.Point(0,0),root);
            if(point.Y<origin.Y||point.Y>=origin.Y+header.ActualHeight||point.X<origin.X||point.X>=origin.X+header.ActualWidth)return false;
            for(var node=M.VisualTreeHelper.HitTest(root,point)?.VisualHit as W.DependencyObject;node!=null;node=M.VisualTreeHelper.GetParent(node)){
                if(node is C.Button)return false;
            }
            return true;
        }catch{return false;}
    }
    internal void InstallWindowActions(F.Form? window){
        var controls=Find<C.StackPanel>("WindowActions");
        if(window is not RemoteForm){controls.Visibility=W.Visibility.Collapsed;return;}
        controls.Visibility=W.Visibility.Visible;
        EventHandler hidePassword=(_,_)=>maskPassword?.Invoke();
        window.Deactivate+=hidePassword;release.Add(()=>window.Deactivate-=hidePassword);
        var minimize=Find<C.Button>("WindowMinimize");
        var maximize=Find<C.Button>("WindowMaximize");
        var close=Find<C.Button>("WindowClose");
        void SyncWindow(){
            bool restored=window.WindowState!=F.FormWindowState.Maximized;
            maximize.ToolTip=restored?"Μεγιστοποίηση":"Επαναφορά";
            W.Automation.AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
            PaintCaptionButtons();
        }
        void Toggle(){window.WindowState=window.WindowState==F.FormWindowState.Maximized?F.FormWindowState.Normal:F.FormWindowState.Maximized;}
        void Post(Action command){
            if(!window.IsDisposed&&window.IsHandleCreated)
                window.BeginInvoke((Action)(()=>{if(!window.IsDisposed)command();}));
        }
        minimize.Click+=(_,_)=>Post(()=>window.WindowState=F.FormWindowState.Minimized);
        maximize.Click+=(_,_)=>Toggle();
        close.Click+=(_,_)=>Post(window.Close);
        EventHandler resize=(_,_)=>SyncWindow();
        window.Resize+=resize;release.Add(()=>window.Resize-=resize);
        SyncWindow();
        var header=Find<C.Border>("HomeHeaderFrame");
        header.MouseLeftButtonDown+=(_,e)=>{
            if(e.OriginalSource is W.DependencyObject source&&InsideButton(source))return;
            if(e.ClickCount==2)Toggle();
            else WindowChrome.BeginMoveOrResize(window,2);
            e.Handled=true;
        };
    }
    void PaintCaptionButtons(){
        string ink=Appearance.InkHex;
        string soft=Appearance.Light?"#1A1C1C1E":"#38FFFFFF";
        foreach(var name in new[]{"WindowMinimize","WindowMaximize","WindowClose"}){
            var button=Find<C.Button>(name);
            bool close=name=="WindowClose";
            string icon=close?"close":name=="WindowMinimize"?"minimize":button.ToolTip as string=="Επαναφορά"?"restore":"maximize";
            if(button.Content is not C.Grid grid||grid.Children.Count!=2){
                grid=new C.Grid();
                grid.Children.Add(new C.Border{CornerRadius=new W.CornerRadius(7),Opacity=0,IsHitTestVisible=false});
                grid.Children.Add(CaptionGlyph(icon));
                button.Content=grid;
                button.MouseEnter+=CaptionEnter;
                button.MouseLeave+=CaptionLeave;
                button.PreviewMouseLeftButtonDown+=CaptionDown;
                button.PreviewMouseLeftButtonUp+=CaptionUp;
            }else if(grid.Tag as string!=icon){
                grid.Children.RemoveAt(1);
                grid.Children.Add(CaptionGlyph(icon));
            }
            grid.Tag=icon;
            ((C.Border)grid.Children[0]).Background=WpfDesign.Brush(close?"#E81123":soft);
            if(!(close&&button.IsMouseOver))WpfDesign.Ink((W.DependencyObject)grid.Children[1],ink);
            button.Background=M.Brushes.Transparent;
            button.BorderThickness=new W.Thickness(0);
        }
    }
    static W.FrameworkElement CaptionGlyph(string icon){
        var glyph=WpfDesign.Icon(icon,15);glyph.Margin=new W.Thickness(0);
        glyph.RenderTransformOrigin=new W.Point(.5,.5);
        glyph.RenderTransform=new M.ScaleTransform(1,1);
        return glyph;
    }
    void CaptionEnter(object sender,W.Input.MouseEventArgs e){
        var button=(C.Button)sender;var grid=(C.Grid)button.Content;
        var glyph=(W.FrameworkElement)grid.Children[1];
        if(button.Name=="WindowClose")WpfDesign.Ink(glyph,"#FFFFFF");
        Fade((C.Border)grid.Children[0],1);Zoom(glyph,1.16);
    }
    void CaptionLeave(object sender,W.Input.MouseEventArgs e){
        var button=(C.Button)sender;var grid=(C.Grid)button.Content;
        var glyph=(W.FrameworkElement)grid.Children[1];
        WpfDesign.Ink(glyph,Appearance.InkHex);
        Fade((C.Border)grid.Children[0],0);Zoom(glyph,1);
    }
    void CaptionDown(object sender,W.Input.MouseButtonEventArgs e){
        var grid=(C.Grid)((C.Button)sender).Content;
        Zoom((W.FrameworkElement)grid.Children[1],.88);
    }
    void CaptionUp(object sender,W.Input.MouseButtonEventArgs e){
        var button=(C.Button)sender;var grid=(C.Grid)button.Content;
        Zoom((W.FrameworkElement)grid.Children[1],button.IsMouseOver?1.16:1);
    }
    static void Fade(W.UIElement element,double to)=>element.BeginAnimation(W.UIElement.OpacityProperty,new M.Animation.DoubleAnimation(to,TimeSpan.FromMilliseconds(150)){
        EasingFunction=new M.Animation.CubicEase{EasingMode=M.Animation.EasingMode.EaseOut}});
    static void Zoom(W.FrameworkElement glyph,double to){
        if(glyph.RenderTransform is not M.ScaleTransform scale)return;
        var anim=new M.Animation.DoubleAnimation(to,TimeSpan.FromMilliseconds(150)){EasingFunction=new M.Animation.CubicEase{EasingMode=M.Animation.EasingMode.EaseOut}};
        scale.BeginAnimation(M.ScaleTransform.ScaleXProperty,anim);
        scale.BeginAnimation(M.ScaleTransform.ScaleYProperty,anim);
    }
    void ArrangeHeaderActions(){
        double size=36;
        foreach(var name in new[]{"History","ThemeToggle","Settings"}){
            var action=Find<C.Button>(name);
            action.ToolTip=name=="History"?"Ιστορικό":name=="Settings"?"Ρυθμίσεις":Appearance.Light?"Μετάβαση σε σκούρο θέμα":"Μετάβαση σε φωτεινό θέμα";
            action.Padding=new W.Thickness(0);
            action.MinWidth=action.MinHeight=0;
            action.Width=action.Height=size;
            if(action.Content is C.Grid grid&&grid.Children.OfType<C.Viewbox>().FirstOrDefault() is { } icon)
                icon.Width=icon.Height=24;
        }
    }
    static W.FrameworkElement OverlayIcon(string name){
        var icon=WpfDesign.Icon(name,30);icon.Margin=new W.Thickness(0);return icon;
    }
    void Transition(W.UIElement element,double from=0,double to=1,int milliseconds=220){
        element.BeginAnimation(W.UIElement.OpacityProperty,null);element.Opacity=to;
        if(MotionAllowed)element.BeginAnimation(W.UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(from,to,TimeSpan.FromMilliseconds(milliseconds)){
            EasingFunction=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut},FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
    }
    void OpenUpdateOverlay(){
        var overlay=Find<C.Grid>("UpdateOverlay");
        overlayRevision++; // Invalidate a closing animation from an earlier check.
        if(overlay.Visibility!=W.Visibility.Visible){
            focusBeforeUpdate=W.Input.Keyboard.FocusedElement;overlay.Visibility=W.Visibility.Visible;
            Transition(overlay);overlay.Focus();
            var slide=(M.TranslateTransform)Find<C.Border>("UpdateDialog").RenderTransform;
            if(MotionAllowed)slide.BeginAnimation(M.TranslateTransform.YProperty,new System.Windows.Media.Animation.DoubleAnimation(12,0,TimeSpan.FromMilliseconds(280)){
                EasingFunction=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut},FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
        }else Transition(overlay,overlay.Opacity);
        foreach(var name in new[]{"HomeHeaderFrame","WorkspaceScroll","HomeFooter"})Find<W.FrameworkElement>(name).IsEnabled=false;
    }
    internal void DismissUpdateOverlay(bool animate=true){
        updateSession=updateResult=false;lastOverlayStage=-1;
        var overlay=Find<C.Grid>("UpdateOverlay");int revision=++overlayRevision;
        void Finish(){
            if(disposed||revision!=overlayRevision)return;
            overlay.BeginAnimation(W.UIElement.OpacityProperty,null);overlay.Opacity=1;overlay.Visibility=W.Visibility.Collapsed;
            foreach(var name in new[]{"HomeHeaderFrame","WorkspaceScroll","HomeFooter"})Find<W.FrameworkElement>(name).IsEnabled=true;
            if(focusBeforeUpdate is W.UIElement previous&&previous.IsVisible&&previous.IsEnabled)previous.Focus();
            else Find<C.Button>("Update").Focus();focusBeforeUpdate=null;
        }
        ((M.RotateTransform)Find<W.FrameworkElement>("UpdateSpinner").RenderTransform).BeginAnimation(M.RotateTransform.AngleProperty,null);
        Find<C.ProgressBar>("OverlayProgress").BeginAnimation(W.UIElement.OpacityProperty,null);
        if(!animate||!MotionAllowed||overlay.Visibility!=W.Visibility.Visible){Finish();return;}
        var fade=new System.Windows.Media.Animation.DoubleAnimation(overlay.Opacity,0,TimeSpan.FromMilliseconds(180));
        fade.Completed+=(_,_)=>Finish();overlay.BeginAnimation(W.UIElement.OpacityProperty,fade);
    }
    void SyncUpdateOverlay(bool working,string message,int? percent){
        bool appUpdate=working&&(message.StartsWith("Έλεγχος για νέα έκδοση",StringComparison.Ordinal)||
            message.StartsWith("Λήψη νέας έκδοσης",StringComparison.Ordinal)||
            message.StartsWith("Έλεγχος αρχείου",StringComparison.Ordinal)||message.StartsWith("Εγκατάσταση ·",StringComparison.Ordinal));
        bool latest=message.StartsWith("Έχεις την τελευταία έκδοση",StringComparison.Ordinal);
        bool failed=message.StartsWith("Η ενημέρωση δεν ολοκληρώθηκε",StringComparison.Ordinal);
        if(!appUpdate){
            if(updateSession&&(latest||failed)){
                updateSession=false;updateResult=true;OpenUpdateOverlay();
                ((M.RotateTransform)Find<W.FrameworkElement>("UpdateSpinner").RenderTransform).BeginAnimation(M.RotateTransform.AngleProperty,null);
                Find<W.FrameworkElement>("UpdateSpinner").Visibility=W.Visibility.Collapsed;
                var glyph=Find<C.ContentControl>("OverlayGlyph");glyph.Content=OverlayIcon(latest?"check":"warning");
                Find<System.Windows.Shapes.Ellipse>("OverlayRing").Stroke=WpfDesign.Brush(latest?"#1E3A2F":"#5C2A24");
                Find<C.TextBlock>("OverlayTitle").Text=latest?"Είσαι ενημερωμένος":"Η ενημέρωση δεν ολοκληρώθηκε";
                Find<C.TextBlock>("OverlayMessage").Text=latest?"Το FlameDesk διαθέτει ήδη την πιο πρόσφατη έκδοση.":message;
                Find<C.TextBlock>("OverlayPercent").Text=latest?"v"+Updater.Current.ToString(3):"Δοκίμασε ξανά";
                Find<C.TextBlock>("OverlayPercent").FontSize=latest?20:16;
                Find<C.TextBlock>("OverlayPercent").Foreground=WpfDesign.Brush(latest?"#30D158":"#FF453A");
                Find<C.ProgressBar>("OverlayProgress").Visibility=W.Visibility.Collapsed;
                Find<W.FrameworkElement>("UpdateSteps").Visibility=W.Visibility.Collapsed;
                Find<C.TextBlock>("OverlayNote").Text=latest?"Όλα είναι έτοιμα για την επόμενη σύνδεσή σου.":"Μπορείς να επαναλάβεις τον έλεγχο από την αρχική οθόνη.";
                Find<C.Button>("OverlayDone").Visibility=W.Visibility.Visible;
                Transition(Find<C.StackPanel>("UpdateDetails"),.25);Transition(glyph,.2);
                Find<C.Button>("OverlayDone").Focus();
            }else if(!updateResult&&updateSession){DismissUpdateOverlay();}
            return;
        }
        bool entering=!updateSession;updateSession=true;updateResult=false;
        if(entering){OpenUpdateOverlay();lastOverlayStage=-1;}
        int stage=message.StartsWith("Εγκατάσταση",StringComparison.Ordinal)||message.StartsWith("Έλεγχος αρχείου",StringComparison.Ordinal)?2:message.StartsWith("Λήψη",StringComparison.Ordinal)?1:0;
        Find<C.TextBlock>("OverlayTitle").Text=stage==0?"Έλεγχος ενημερώσεων":stage==1?"Λήψη νέας έκδοσης":"Προετοιμασία εγκατάστασης";
        Find<C.TextBlock>("OverlayMessage").Text=message;
        Find<C.TextBlock>("OverlayPercent").Text=percent.HasValue?$"{percent}%":stage==0?"Αναζήτηση έκδοσης":"Προετοιμασία…";
        Find<C.TextBlock>("OverlayPercent").FontSize=percent.HasValue?30:16;
        Find<C.TextBlock>("OverlayPercent").Foreground=WpfDesign.Brush(Appearance.InkHex);
        Find<C.TextBlock>("OverlayNote").Text=stage==2?"Το FlameDesk θα επανεκκινηθεί για να εφαρμοστεί η ενημέρωση.":"Η διαδικασία συνεχίζεται αυτόματα.";
        Find<C.Button>("OverlayDone").Visibility=W.Visibility.Collapsed;
        Find<W.FrameworkElement>("UpdateSteps").Visibility=W.Visibility.Visible;
        Find<System.Windows.Shapes.Ellipse>("OverlayRing").Stroke=WpfDesign.Brush("#48484A");
        var bar=Find<C.ProgressBar>("OverlayProgress");double previousValue=bar.Value;
        bar.BeginAnimation(C.Primitives.RangeBase.ValueProperty,null);
        bar.Visibility=W.Visibility.Visible;bar.IsIndeterminate=!percent.HasValue;bar.Value=percent??0;
        if(MotionAllowed&&percent.HasValue&&stage==lastOverlayStage&&previousValue!=percent.Value)
            bar.BeginAnimation(C.Primitives.RangeBase.ValueProperty,new System.Windows.Media.Animation.DoubleAnimation(previousValue,percent.Value,TimeSpan.FromMilliseconds(180)){
                FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
        if(percent.HasValue){bar.BeginAnimation(W.UIElement.OpacityProperty,null);bar.Opacity=1;}
        for(int i=0;i<3;i++){
            var label=Find<C.TextBlock>("UpdateStep"+i);
            label.Text=(i<stage?"✓  ":"")+(i==0?"Έλεγχος":i==1?"Λήψη":"Εγκατάσταση");
            label.Foreground=WpfDesign.Brush(i<stage?"#30D158":i==stage?Appearance.InkHex:"#8E8E93");
            label.FontWeight=i==stage?W.FontWeights.SemiBold:W.FontWeights.Normal;
        }
        if(stage!=lastOverlayStage){
            bar.BeginAnimation(W.UIElement.OpacityProperty,null);bar.Opacity=1;
            if(!percent.HasValue&&MotionAllowed)bar.BeginAnimation(W.UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(.35,.9,TimeSpan.FromMilliseconds(800)){
                AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever});
            lastOverlayStage=stage;Transition(Find<C.StackPanel>("UpdateDetails"),.25);
            var glyph=OverlayIcon(stage==0?"refresh":stage==1?"download":"shield");
            WpfDesign.Ink(glyph,"#0A84FF");
            Find<C.ContentControl>("OverlayGlyph").Content=glyph;
        }
        Find<W.FrameworkElement>("UpdateSpinner").Visibility=W.Visibility.Visible;
        if(entering&&MotionAllowed){
            var rotation=(M.RotateTransform)Find<W.FrameworkElement>("UpdateSpinner").RenderTransform;
            rotation.BeginAnimation(M.RotateTransform.AngleProperty,new System.Windows.Media.Animation.DoubleAnimation(0,360,TimeSpan.FromSeconds(1.4)){
                RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever});
        }
    }
    void SetOnlinePulse(bool online){
        bool animate=online&&MotionAllowed;
        if(pulseActive==animate)return;pulseActive=animate;
        foreach(var name in new[]{"StatusHalo","HeaderStatusHalo"}){
            var halo=Find<System.Windows.Shapes.Ellipse>(name);var scale=(M.ScaleTransform)halo.RenderTransform;
            halo.BeginAnimation(W.UIElement.OpacityProperty,null);scale.BeginAnimation(M.ScaleTransform.ScaleXProperty,null);scale.BeginAnimation(M.ScaleTransform.ScaleYProperty,null);
            halo.Opacity=0;
            if(!animate)continue;
            // Fade in from zero and finish invisible before resetting scale.
            // Every loop meets at zero opacity, avoiding the old abrupt flash.
            var duration=TimeSpan.FromSeconds(2.6);
            var opacity=new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames{Duration=duration,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever};
            foreach(var (seconds,value) in new[]{(0d,0d),(.5,.4),(1.3,.2),(2.2,0d),(2.6,0d)})
                opacity.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(value,System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)),
                    new System.Windows.Media.Animation.SineEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut}));
            halo.BeginAnimation(W.UIElement.OpacityProperty,opacity);
            foreach(var property in new[]{M.ScaleTransform.ScaleXProperty,M.ScaleTransform.ScaleYProperty}){
                var expansion=new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames{Duration=duration,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever};
                expansion.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(.5,System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.Zero)));
                expansion.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(1.25,System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.2)),
                    new System.Windows.Media.Animation.SineEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut}));
                expansion.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1.25,System.Windows.Media.Animation.KeyTime.FromTimeSpan(duration)));
                scale.BeginAnimation(property,expansion);
            }
        }
    }
    internal T Find<T>(string name) where T:W.FrameworkElement=>(T)root.FindName(name);
    internal static bool StackCards(double width)=>width<800;
    void ArrangeCards(){
        if(disposed)return;
        bool stack=StackCards(root.ActualWidth);
        bool dense=stack||root.ActualHeight<680;
        C.Grid.SetColumn(local,0);C.Grid.SetColumn(remote,stack?0:2);
        C.Grid.SetRow(remote,0);C.Grid.SetRow(local,stack?1:0);
        local.Margin=new W.Thickness(0,stack?8:0,0,0);
        remote.Margin=new W.Thickness(0);
        cards.ColumnDefinitions[0].Width=new W.GridLength(1,W.GridUnitType.Star);
        cards.ColumnDefinitions[1].Width=stack?new W.GridLength(0):new W.GridLength(24);
        cards.ColumnDefinitions[2].Width=stack?new W.GridLength(0):new W.GridLength(1,W.GridUnitType.Star);
        Find<C.StackPanel>("Introduction").Visibility=W.Visibility.Collapsed;
        Find<C.Border>("HeaderBadge").Visibility=W.Visibility.Collapsed;
        var columnRule=Find<C.Border>("ColumnRule");
        columnRule.Visibility=stack?W.Visibility.Collapsed:W.Visibility.Visible;
        columnRule.Margin=new W.Thickness(0,14,0,14);
        Find<C.Grid>("HomeBoard").VerticalAlignment=stack||root.ActualHeight<560?W.VerticalAlignment.Top:W.VerticalAlignment.Center;
        Find<C.ScrollViewer>("WorkspaceScroll").Padding=new W.Thickness(stack?8:20,stack?4:8,stack?8:20,stack?4:8);
        local.Padding=remote.Padding=new W.Thickness(stack?8:12,stack?2:4,stack?8:12,stack?2:4);
        local.BorderThickness=remote.BorderThickness=new W.Thickness(0);
        local.Background=remote.Background=M.Brushes.Transparent;
        Find<C.Border>("HomeHeaderFrame").CornerRadius=new W.CornerRadius(0);
        Find<C.Border>("HomeFooter").MinHeight=56;
        Find<C.Border>("HomeFooter").CornerRadius=new W.CornerRadius(0);
        Find<C.Border>("HomeFooter").Padding=new W.Thickness(dense?16:36,0,dense?16:36,0);
        var frame=Find<C.Border>("WindowFrame");
        frame.BorderThickness=new W.Thickness(1);
        frame.CornerRadius=new W.CornerRadius(14);
        frame.Visibility=W.Visibility.Visible;
        Find<C.TextBlock>("LocalIdCaption").Margin=new W.Thickness(0,dense?28:44,0,4);
        Find<C.TextBlock>("RemoteIdCaption").Margin=new W.Thickness(0,dense?20:26,0,4);
        foreach(var name in new[]{"LocalIdCaption","RemoteIdCaption"}){
            Find<C.TextBlock>(name).FontSize=dense?12:14;
            Find<C.TextBlock>(name).FontWeight=W.FontWeights.SemiBold;
        }
        Find<C.TextBlock>("DeviceName").FontSize=dense?12:15;
        Find<C.TextBlock>("DeviceName").Margin=new W.Thickness(0,4,0,0);
        Find<C.TextBlock>("PeerPresence").FontSize=dense?12:14;
        Find<C.TextBlock>("AccessNote").FontSize=dense?12:14;
        Find<C.TextBlock>("ConnectionStatus").FontSize=dense?12:13;
        Find<C.TextBlock>("PasswordHint").FontSize=dense?14:15;
        Find<C.TextBlock>("Version").FontSize=14;
        Find<C.TextBlock>("FooterSecurityLabel").FontSize=14;
        Find<C.StackPanel>("AccessRow").Margin=new W.Thickness(0,dense?10:18,0,0);
        var footerSplit=Find<C.Border>("FooterSplit");
        footerSplit.Height=22;
        footerSplit.Margin=new W.Thickness(18,0,18,0);
        var footerShield=Find<C.ContentControl>("FooterShield");
        footerShield.Width=footerShield.Height=20;
        var partner=Find<C.StackPanel>("PartnerStack");
        double formWidth=dense?300:Math.Clamp((root.ActualWidth-88)/2,300,420);
        partner.Width=partner.MinWidth=partner.MaxWidth=formWidth;
        partner.HorizontalAlignment=W.HorizontalAlignment.Center;
        partner.Margin=new W.Thickness(0,dense?12:16,0,0);
        var shell=Find<C.Border>("PasswordShell");
        shell.Width=shell.MinWidth=shell.MaxWidth=formWidth;
        shell.Height=shell.MinHeight=shell.MaxHeight=46;
        shell.CornerRadius=new W.CornerRadius(10);
        shell.HorizontalAlignment=W.HorizontalAlignment.Center;
        Find<C.PasswordBox>("PeerPassword").Height=44;
        Find<C.TextBox>("PeerPasswordVisible").Height=44;
        var connect=Find<C.Button>("Connect");
        connect.Width=connect.MinWidth=connect.MaxWidth=formWidth;
        connect.Height=connect.MinHeight=connect.MaxHeight=46;
        connect.Margin=new W.Thickness(0,12,0,0);
        connect.HorizontalAlignment=W.HorizontalAlignment.Center;
        connect.HorizontalContentAlignment=W.HorizontalAlignment.Center;
        connect.FontSize=dense?15:18;
        Find<C.PasswordBox>("PeerPassword").FontSize=dense?14:16;
        Find<C.TextBox>("PeerPasswordVisible").FontSize=dense?14:16;
        foreach(var name in new[]{"Copy","EditPeer"}){
            var button=Find<C.Button>(name);
            button.MinWidth=button.MinHeight=0;button.Width=button.Height=dense?22:26;
            button.Padding=new W.Thickness(0);
            button.Margin=new W.Thickness(10,0,0,0);
            button.Background=M.Brushes.Transparent;
            button.BorderThickness=new W.Thickness(0);
        }
        Find<C.TextBlock>("BrandTitle").FontSize=dense?16:18;
        foreach(var name in new[]{"LocalTitle","RemoteTitle"}){
            var block=Find<C.TextBlock>(name);
            block.FontSize=dense?20:22;
            block.FontWeight=W.FontWeights.SemiBold;
            block.Margin=new W.Thickness(0,12,0,0);
        }
        foreach(var name in new[]{"DeviceId","PeerId"}){
            var field=Find<C.TextBox>(name);
            field.FontSize=dense?28:32;
            field.FontWeight=W.FontWeights.Bold;
            field.MinHeight=dense?44:50;
            field.Height=dense?44:50;
            field.Padding=new W.Thickness(0);
            field.BorderThickness=new W.Thickness(0);
            field.Background=M.Brushes.Transparent;
            FitPlainId(field);
        }
        var localBadge=(C.Border)Find<C.ContentControl>("LocalIcon").Parent;
        localBadge.Width=dense?240:280;localBadge.Height=dense?150:180;localBadge.Margin=new W.Thickness(0,5,0,5);
        var remoteBadge=(C.Border)Find<C.ContentControl>("RemoteIcon").Parent;
        remoteBadge.Width=dense?220:270;remoteBadge.Height=dense?160:200;remoteBadge.Margin=new W.Thickness(0);
        foreach(var badge in new[]{localBadge,remoteBadge}){
            badge.Padding=new W.Thickness(0);badge.BorderThickness=new W.Thickness(0);
            var holder=(C.ContentControl)badge.Child;
            holder.HorizontalContentAlignment=W.HorizontalAlignment.Center;
            holder.VerticalContentAlignment=W.VerticalAlignment.Center;
            var glyph=(W.FrameworkElement)holder.Content;
            glyph.Margin=new W.Thickness(0);glyph.Width=badge.Width;glyph.Height=badge.Height;
        }
        Find<C.StackPanel>("LocalHeading").MinHeight=0;
        Find<C.StackPanel>("RemoteHeading").MinHeight=0;
        bool compactDialog=root.ActualHeight<560;
        Find<C.Border>("UpdateDialog").Padding=new W.Thickness(compactDialog?20:28);
        Find<C.Border>("UpdateDialog").Margin=new W.Thickness(compactDialog?16:24);
        Find<C.Grid>("UpdateEmblem").Width=Find<C.Grid>("UpdateEmblem").Height=compactDialog?56:72;
        Find<C.TextBlock>("OverlayTitle").FontSize=compactDialog?20:23;
        ArrangeHeaderActions();
        root.Clip=null;
        if(connectingState?.Visible==true)SyncConnectMotion();
    }
    void FitPlainId(C.TextBox field){
        string text=string.IsNullOrWhiteSpace(field.Text)?"000 000 000":field.Text;
        var formatted=new M.FormattedText(text,System.Globalization.CultureInfo.CurrentCulture,W.FlowDirection.LeftToRight,
            new M.Typeface(new M.FontFamily("Segoe UI"),W.FontStyles.Normal,W.FontWeights.Bold,W.FontStretches.Normal),
            field.FontSize,M.Brushes.Black,1);
        field.Width=Math.Max(48,Math.Ceiling(formatted.Width)+8);
    }
    void InstallHomeResources()
    {
        root.Resources.MergedDictionaries.Add((W.ResourceDictionary)W.Markup.XamlReader.Parse(HomeResources));
        var button=new W.Style(typeof(C.Button),(W.Style)root.FindResource(typeof(C.Button)));
        button.Setters.Add(new W.Setter(C.Control.BackgroundProperty,(M.Brush)root.FindResource("HomeButton")));
        button.Setters.Add(new W.Setter(C.Control.ForegroundProperty,WpfDesign.Brush(Appearance.InkHex)));
        button.Setters.Add(new W.Setter(C.Control.BorderBrushProperty,WpfDesign.Brush(Appearance.LineHex)));
        button.Setters.Add(new W.Setter(C.Control.PaddingProperty,new W.Thickness(16,9,16,9)));
        button.Setters.Add(new W.Setter(C.Control.FontSizeProperty,14d));
        button.Setters.Add(new W.Setter(C.Control.FontFamilyProperty,new M.FontFamily("Segoe UI")));
        button.Setters.Add(new W.Setter(W.FrameworkElement.MinHeightProperty,40d));root.Resources[typeof(C.Button)]=button;
        C.ControlTemplate Round(int radius)=>(C.ControlTemplate)W.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"Button\">"+
            "<Border CornerRadius=\""+radius+"\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\">"+
            "<ContentPresenter HorizontalAlignment=\"{TemplateBinding HorizontalContentAlignment}\" VerticalAlignment=\"{TemplateBinding VerticalContentAlignment}\" Margin=\"{TemplateBinding Padding}\" RecognizesAccessKey=\"True\"/>"+
            "</Border><ControlTemplate.Triggers>"+
            "<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter Property=\"Opacity\" Value=\"0.9\"/></Trigger>"+
            "<Trigger Property=\"IsPressed\" Value=\"True\"><Setter Property=\"Opacity\" Value=\"0.76\"/></Trigger>"+
            "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter Property=\"Opacity\" Value=\"0.5\"/></Trigger>"+
            "</ControlTemplate.Triggers></ControlTemplate>");
        var quiet=Round(10);var bare=Round(8);
        foreach(var name in new[]{"History","ThemeToggle","Settings","Stop","Resume","Retry","OverlayDone","Copy","PasswordEye","EditPeer"})Find<C.Button>(name).Template=name is "Stop" or "Resume" or "Retry" or "OverlayDone"?quiet:bare;
        var plain=(C.ControlTemplate)W.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"Button\">"+
            "<Border Background=\"Transparent\"><ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/></Border></ControlTemplate>");
        foreach(var name in new[]{"WindowMinimize","WindowMaximize","WindowClose"})Find<C.Button>(name).Template=plain;
        Find<C.Button>("Update").Template=(C.ControlTemplate)W.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"Button\">"+
            "<Border x:Name=\"Frame\" Background=\"Transparent\" CornerRadius=\"8\" Padding=\"10,3\">"+
            "<Grid><Border x:Name=\"Wash\" CornerRadius=\"8\" Background=\"#144DA3FF\" Opacity=\"0\"/>"+
            "<ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/></Grid></Border>"+
            "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\">"+
            "<Trigger.EnterActions><BeginStoryboard><Storyboard>"+
            "<DoubleAnimation Storyboard.TargetName=\"Wash\" Storyboard.TargetProperty=\"Opacity\" To=\"1\" Duration=\"0:0:0.16\"/>"+
            "</Storyboard></BeginStoryboard></Trigger.EnterActions>"+
            "<Trigger.ExitActions><BeginStoryboard><Storyboard>"+
            "<DoubleAnimation Storyboard.TargetName=\"Wash\" Storyboard.TargetProperty=\"Opacity\" To=\"0\" Duration=\"0:0:0.18\"/>"+
            "</Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        Find<C.Button>("Connect").Template=Round(10);
        foreach(var type in new[]{typeof(C.TextBox),typeof(C.PasswordBox)}){
            var field=new W.Style(type,(W.Style)root.FindResource(type));
            field.Setters.Add(new W.Setter(C.Control.BackgroundProperty,WpfDesign.Brush(Appearance.CardHex)));
            field.Setters.Add(new W.Setter(C.Control.ForegroundProperty,WpfDesign.Brush(Appearance.InkHex)));
            field.Setters.Add(new W.Setter(C.Control.BorderBrushProperty,WpfDesign.Brush(Appearance.LineHex)));
            field.Setters.Add(new W.Setter(C.Control.PaddingProperty,new W.Thickness(14,10,14,10)));
            field.Setters.Add(new W.Setter(W.FrameworkElement.HeightProperty,48d));
            field.Setters.Add(new W.Setter(C.Control.FontFamilyProperty,new M.FontFamily("Segoe UI")));
            root.Resources[type]=field;
        }
    }

    void BindText(F.TextBox source,C.TextBox field){
        field.IsReadOnly=source.ReadOnly;field.MaxLength=source.MaxLength;
        field.TextChanged+=(_,_)=>{if(source.Text!=field.Text)source.Text=field.Text;};
        Observe(source,()=>{if(field.Text!=source.Text)field.Text=source.Text;field.IsEnabled=source.Enabled;if(field.Name is "DeviceId" or "PeerId")FitPlainId(field);});
        EventHandler focus=(_,_)=>field.Focus();source.GotFocus+=focus;release.Add(()=>source.GotFocus-=focus);
    }
    void BindButton(F.Button source,string name,string icon,string? caption=null){
        var button=Find<C.Button>(name);
        button.Click+=(_,_)=>source.PerformClick();
        Observe(source,()=>{
            if(name=="Connect")PaintConnectCaption();
            else if(name=="Update"){button.Content=ReleaseCaption;button.FontSize=15;button.FontWeight=W.FontWeights.SemiBold;button.Foreground=WpfDesign.Brush(Appearance.Light?"#0057D6":"#6EBEFF");button.Background=M.Brushes.Transparent;button.BorderThickness=new W.Thickness(0);}
            else if(name=="Exit")button.Content=source.Text;
            else if(name=="Copy")button.Content=Mark(source is ActionButton{Glyph:ButtonGlyph.Check}?"check":"copy");
            else{
                button.Content=WpfDesign.Label(caption??(name is "History" or "Settings"?"":source.Text),icon);
            }
            if(name!="Connect"&&name!="Update"&&name!="Exit"&&button.Content is W.DependencyObject visual)
                WpfDesign.Ink(visual,name=="Copy"?"#0A84FF":Appearance.InkHex);
            button.IsEnabled=name=="Connect"?connectSource?.Enabled==true&&connectingState?.Visible!=true:source.Enabled;
            button.Visibility=name=="Exit"?W.Visibility.Collapsed:source.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            W.Automation.AutomationProperties.SetName(button,source.AccessibleName??source.Text);
            if(name is "Settings")ArrangeHeaderActions();});
    }
    void Observe(F.Control source,Action sync){
        void Update(object? sender,EventArgs e){if(!disposed)sync();}
        source.TextChanged+=Update;source.EnabledChanged+=Update;source.VisibleChanged+=Update;
        release.Add(()=>{source.TextChanged-=Update;source.EnabledChanged-=Update;source.VisibleChanged-=Update;});sync();
    }
    public void Dispose(){
        if(disposed)return;disposed=true;SetOnlinePulse(false);overlayRevision++;
        var bar=Find<C.ProgressBar>("Connecting");
        bar.ApplyTemplate();
        if(bar.Template.FindName("ConnectPill",bar) is C.Border pill)pill.BeginAnimation(C.Canvas.LeftProperty,null);
        Find<W.FrameworkElement>("UpdateSpinner").RenderTransform.BeginAnimation(M.RotateTransform.AngleProperty,null);
        foreach(var action in release)action();release.Clear();updateState=copyState=null;if(!host.IsDisposed){host.Child=null;host.Dispose();}
    }
    static C.Viewbox DeviceArt(bool desktop){
        double width=desktop?220:240,height=desktop?160:150;
        var art=new C.Grid{Width=width,Height=height,SnapsToDevicePixels=true,UseLayoutRounding=true};
        var shadow=new M.RadialGradientBrush{Center=new W.Point(.5,.5),GradientOrigin=new W.Point(.5,.5),RadiusX=.5,RadiusY=.5};
        shadow.GradientStops.Add(new M.GradientStop(M.Color.FromArgb(110,0,0,0),0));
        shadow.GradientStops.Add(new M.GradientStop(M.Color.FromArgb(0,0,0,0),1));
        art.Children.Add(new System.Windows.Shapes.Ellipse{
            Width=desktop?156:200,Height=desktop?18:20,Fill=shadow,IsHitTestVisible=false,
            HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Bottom,Margin=new W.Thickness(0,0,0,1)});
        var metal=new M.LinearGradientBrush{StartPoint=new W.Point(0,0),EndPoint=new W.Point(0,1)};
        metal.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#FBFCFD"),0));
        metal.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#D5DAE1"),.55));
        metal.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#A8B0BA"),1));
        if(!desktop){
            art.Children.Add(new C.Border{
                Width=206,Height=114,CornerRadius=new W.CornerRadius(10),Background=WpfDesign.Brush("#16181C"),
                Padding=new W.Thickness(7,7,7,12),HorizontalAlignment=W.HorizontalAlignment.Center,
                VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,4,0,0),Child=Wallpaper(false)});
            art.Children.Add(new System.Windows.Shapes.Ellipse{
                Width=5,Height=5,Fill=WpfDesign.Brush("#3A3F46"),
                HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,8,0,0)});
            art.Children.Add(new C.Border{
                Width=230,Height=22,CornerRadius=new W.CornerRadius(3,3,9,9),Background=metal,
                HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,108,0,0),
                Child=new C.Border{Width=56,Height=3,CornerRadius=new W.CornerRadius(1.5),Background=WpfDesign.Brush("#8E949C"),
                    HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Center}});
        }else{
            art.Children.Add(new C.Border{
                Width=204,Height=112,CornerRadius=new W.CornerRadius(8),Background=WpfDesign.Brush("#16181C"),
                Padding=new W.Thickness(7),HorizontalAlignment=W.HorizontalAlignment.Center,
                VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,2,0,0),Child=Wallpaper(true)});
            art.Children.Add(new C.Border{
                Width=26,Height=28,CornerRadius=new W.CornerRadius(1),Background=metal,
                HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,108,0,0)});
            art.Children.Add(new C.Border{
                Width=96,Height=14,CornerRadius=new W.CornerRadius(7),Background=metal,
                HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,130,0,0)});
        }
        return new C.Viewbox{Width=width,Height=height,Stretch=M.Stretch.Uniform,Child=art,SnapsToDevicePixels=true};
    }
    static C.Border Wallpaper(bool purple){
        var wash=new M.LinearGradientBrush{StartPoint=new W.Point(0,0),EndPoint=new W.Point(0,1)};
        if(!purple){
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#A6DBFF"),0));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#3D8AEB"),.46));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#1A4E9A"),1));
        }else{
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#E7E0FC"),0));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#B09AE8"),.48));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#6E5CB8"),1));
        }
        var screen=new C.Grid{ClipToBounds=true};
        screen.Children.Add(new C.Border{Background=wash});
        screen.Children.Add(new System.Windows.Shapes.Path{
            Stretch=M.Stretch.Fill,Fill=WpfDesign.Brush(purple?"#66FFFFFF":"#66FFFFFF"),
            Data=M.Geometry.Parse("M0,36 C40,12 70,48 120,26 C168,6 204,34 240,14 L240,96 L0,96 Z"),
            VerticalAlignment=W.VerticalAlignment.Bottom,Height=62});
        screen.Children.Add(new System.Windows.Shapes.Path{
            Stretch=M.Stretch.Fill,Fill=WpfDesign.Brush(purple?"#4430266E":"#44275CA6"),
            Data=M.Geometry.Parse("M0,50 C48,28 86,64 140,42 C190,22 216,46 240,30 L240,96 L0,96 Z"),
            VerticalAlignment=W.VerticalAlignment.Bottom,Height=48});
        return new C.Border{CornerRadius=new W.CornerRadius(3),ClipToBounds=true,Child=screen};
    }

    const string HomeResources="""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <LinearGradientBrush x:Key="HomeBackdrop" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#E7F1FF"/><GradientStop Offset=".55" Color="#F7F8FC"/><GradientStop Offset="1" Color="#EEF3FB"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeGlass" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FFFFFF"/><GradientStop Offset="1" Color="#F7F8FC"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeAccent" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#409CFF"/><GradientStop Offset="1" Color="#0A84FF"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeButton" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FFFFFF"/><GradientStop Offset="1" Color="#F4F5F8"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeIcon" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#00FFFFFF"/><GradientStop Offset="1" Color="#00FFFFFF"/></LinearGradientBrush>
 <Style x:Key="HomeCard" TargetType="Border"><Setter Property="CornerRadius" Value="0"/><Setter Property="Padding" Value="8"/><Setter Property="BorderThickness" Value="0"/><Setter Property="BorderBrush" Value="#E6E8EE"/><Setter Property="Background" Value="Transparent"/></Style>
 <Style x:Key="IconBadge" TargetType="Border"><Setter Property="CornerRadius" Value="0"/><Setter Property="Background" Value="Transparent"/><Setter Property="BorderThickness" Value="0"/><Setter Property="Padding" Value="0"/></Style>
</ResourceDictionary>
""";
    const string Layout="""
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Name="HomeWorkspace" TextBlock.FontFamily="Segoe UI" KeyboardNavigation.TabNavigation="Cycle">
 <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
 <Border Name="HomeHeaderFrame" Height="60" CornerRadius="0" BorderThickness="0" Background="#1B2B3B">
  <Grid Margin="18,0,10,0">
   <StackPanel Orientation="Horizontal" VerticalAlignment="Center" HorizontalAlignment="Left">
    <ContentControl Name="BrandIcon" Width="26" Height="26" Margin="0,0,8,0" VerticalAlignment="Center"/>
    <TextBlock Name="BrandTitle" Text="FlameDesk" FontSize="16" FontWeight="SemiBold" VerticalAlignment="Center"/>
    <TextBlock Name="BrandSubtitle" Visibility="Collapsed" FontSize="12"/>
   </StackPanel>
   <StackPanel Orientation="Horizontal" VerticalAlignment="Center" HorizontalAlignment="Right">
    <Border Name="HeaderBadge" Visibility="Collapsed" Width="0" Height="0"><Grid><TextBlock Name="HeaderStatus"/><Ellipse Name="HeaderStatusHalo" Width="1" Height="1"><Ellipse.RenderTransform><ScaleTransform/></Ellipse.RenderTransform></Ellipse><Ellipse Name="HeaderStatusDot" Width="1" Height="1"/></Grid></Border>
    <Button Name="History" Width="32" Height="32" MinWidth="0" MinHeight="0" Padding="0" Margin="0,0,2,0" BorderThickness="0" Background="Transparent" ToolTip="Ιστορικό" AutomationProperties.Name="Ιστορικό"/>
    <Button Name="ThemeToggle" Width="32" Height="32" MinWidth="0" MinHeight="0" Padding="0" Margin="0,0,2,0" BorderThickness="0" Background="Transparent" ToolTip="Εναλλαγή θέματος" AutomationProperties.Name="Εναλλαγή θέματος"/>
    <Button Name="Settings" Width="32" Height="32" MinWidth="0" MinHeight="0" Padding="0" Margin="0,0,8,0" BorderThickness="0" Background="Transparent" ToolTip="Ρυθμίσεις" AutomationProperties.Name="Ρυθμίσεις"/>
    <StackPanel Name="WindowActions" Visibility="Collapsed" Orientation="Horizontal" VerticalAlignment="Center">
     <Border Name="CaptionSplit" Width="1" Height="16" Margin="2,0,8,0" VerticalAlignment="Center"/>
     <Button Name="WindowMinimize" Width="42" Height="34" MinWidth="0" MinHeight="0" Padding="0" Margin="0" BorderThickness="0" Background="Transparent" ToolTip="Ελαχιστοποίηση" AutomationProperties.Name="Ελαχιστοποίηση"/>
     <Button Name="WindowMaximize" Width="42" Height="34" MinWidth="0" MinHeight="0" Padding="0" Margin="0" BorderThickness="0" Background="Transparent" ToolTip="Μεγιστοποίηση" AutomationProperties.Name="Μεγιστοποίηση"/>
     <Button Name="WindowClose" Width="42" Height="34" MinWidth="0" MinHeight="0" Padding="0" Margin="0,0,2,0" BorderThickness="0" Background="Transparent" ToolTip="Κλείσιμο" AutomationProperties.Name="Κλείσιμο"/>
    </StackPanel>
   </StackPanel>
  </Grid>
 </Border>
 <Grid Grid.Row="1">
  <Border Name="ColumnRule" Width="1" HorizontalAlignment="Center" VerticalAlignment="Stretch" IsHitTestVisible="False"/>
  <ScrollViewer Name="WorkspaceScroll" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" Padding="28,12,28,12">
   <Grid Name="HomeBoard" MaxWidth="1280" HorizontalAlignment="Stretch" VerticalAlignment="Center">
    <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
    <StackPanel Name="Introduction" Grid.Row="0" Visibility="Collapsed" Height="0"><TextBlock Name="IntroTitle" Text="Έτοιμος για σύνδεση." Visibility="Collapsed"/></StackPanel>
    <Grid Name="Cards" Grid.Row="1">
     <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="24"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
     <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
     <Border Name="LocalCard" Grid.Column="0" Grid.Row="0" Background="Transparent" BorderThickness="0"><StackPanel>
      <StackPanel Name="LocalHeading" HorizontalAlignment="Center">
       <Border Width="240" Height="150" Margin="0,5,0,5" Padding="0" Style="{DynamicResource IconBadge}" HorizontalAlignment="Center" Background="Transparent" BorderThickness="0"><ContentControl Name="LocalIcon" HorizontalContentAlignment="Center" VerticalContentAlignment="Center"/></Border>
       <TextBlock Name="LocalTitle" FontSize="22" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,12,0,0"/>
       <TextBlock Name="DeviceName" Text="Αυτός ο υπολογιστής" FontSize="13" HorizontalAlignment="Center" Margin="0,4,0,0"/>
      </StackPanel>
      <TextBlock Name="LocalIdCaption" Text="Το ID μου" FontSize="13" HorizontalAlignment="Center" Margin="0,28,0,4"/>
      <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
       <TextBox Name="DeviceId" FontSize="34" FontWeight="Bold" MinHeight="48" Height="48" MinWidth="48" Padding="0" BorderThickness="0" Background="Transparent" VerticalContentAlignment="Center" HorizontalContentAlignment="Center" FocusVisualStyle="{x:Null}" CaretBrush="#0A84FF" AutomationProperties.Name="Το ID μου"/>
       <Button Name="Copy" Width="22" Height="22" MinWidth="0" MinHeight="0" Margin="10,0,0,0" Padding="0" BorderThickness="0" Background="Transparent" VerticalAlignment="Center" HorizontalContentAlignment="Center" ToolTip="Αντιγραφή του ID"/>
      </StackPanel>
      <StackPanel Name="AccessRow" Orientation="Horizontal" HorizontalAlignment="Center" Margin="0,12,0,0">
       <ContentControl Name="AccessLock" Width="16" Height="16" Margin="0,0,8,0" VerticalAlignment="Center"/>
       <TextBlock Name="AccessNote" Text="Πρόσβαση με κωδικό" FontSize="13" VerticalAlignment="Center"/>
      </StackPanel>
      <Grid Name="PresenceRow" Height="0" Visibility="Collapsed">
       <Ellipse Name="StatusHalo" Width="14" Height="14" HorizontalAlignment="Center" VerticalAlignment="Center" Stroke="#30D158" StrokeThickness="1" Opacity="0" RenderTransformOrigin=".5,.5"><Ellipse.RenderTransform><ScaleTransform/></Ellipse.RenderTransform></Ellipse>
       <Ellipse Name="StatusDot" Width="8" Height="8" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      </Grid>
      <WrapPanel HorizontalAlignment="Center" Margin="0,8,0,0"><Button Name="Stop" Margin="0,0,8,8"/><Button Name="Resume" Margin="0,0,8,8"/><Button Name="Retry" Margin="0,0,0,8"/></WrapPanel>
     </StackPanel></Border>
     <Border Name="RemoteCard" Grid.Column="2" Grid.Row="0" Background="Transparent" BorderThickness="0"><StackPanel>
      <StackPanel Name="RemoteHeading" HorizontalAlignment="Center">
       <Border Width="220" Height="160" Margin="0" Padding="0" Style="{DynamicResource IconBadge}" HorizontalAlignment="Center" Background="Transparent" BorderThickness="0"><ContentControl Name="RemoteIcon" HorizontalContentAlignment="Center" VerticalContentAlignment="Center"/></Border>
       <TextBlock Name="RemoteTitle" Text="Συνεργάτης" FontSize="22" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,12,0,0"/>
       <Border Name="PeerPresenceBadge" HorizontalAlignment="Center" Margin="0,4,0,0" Padding="0" BorderThickness="0" Visibility="Collapsed" Background="Transparent">
        <StackPanel Orientation="Horizontal">
         <Ellipse Name="PeerPresenceDot" Width="8" Height="8" Fill="#30D158" Margin="0,0,6,0" VerticalAlignment="Center"/>
         <TextBlock Name="PeerPresence" FontSize="13" Foreground="#30D158" VerticalAlignment="Center"/>
        </StackPanel>
       </Border>
      </StackPanel>
      <TextBlock Name="RemoteIdCaption" Text="ID συνεργάτη" FontSize="13" HorizontalAlignment="Center" Margin="0,20,0,4"/>
      <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
       <TextBox Name="PeerId" FontSize="34" FontWeight="Bold" MinHeight="48" Height="48" MinWidth="48" Padding="0" BorderThickness="0" Background="Transparent" VerticalContentAlignment="Center" HorizontalContentAlignment="Center" FocusVisualStyle="{x:Null}" CaretBrush="#0A84FF" AutomationProperties.Name="ID συνεργάτη"/>
       <Button Name="EditPeer" Width="22" Height="22" MinWidth="0" MinHeight="0" Margin="10,0,0,0" Padding="0" BorderThickness="0" Background="Transparent" VerticalAlignment="Center" HorizontalContentAlignment="Center" ToolTip="Επεξεργασία ID" AutomationProperties.Name="Επεξεργασία ID"/>
      </StackPanel>
      <StackPanel Name="PartnerStack" Width="300" MinWidth="300" MaxWidth="300" HorizontalAlignment="Center" Margin="0,16,0,0">
       <Border Name="PasswordShell" Width="300" Height="46" MinWidth="300" MaxWidth="300" MinHeight="46" MaxHeight="46" CornerRadius="10" BorderThickness="1" Background="#1C2B3C" BorderBrush="#3A4C63" HorizontalAlignment="Center">
        <Grid>
         <TextBlock Name="PasswordHint" Text="Κωδικός" FontSize="15" VerticalAlignment="Center" Margin="16,0,44,0" IsHitTestVisible="False"/>
         <PasswordBox Name="PeerPassword" Height="44" MinHeight="44" MaxLength="256" Padding="16,0,44,0" Background="Transparent" BorderThickness="0" VerticalContentAlignment="Center" FocusVisualStyle="{x:Null}" CaretBrush="#0A84FF" AutomationProperties.Name="Κωδικός πρόσβασης"/>
         <TextBox Name="PeerPasswordVisible" Height="44" MinHeight="44" Visibility="Collapsed" MaxLength="256" Padding="16,0,44,0" Background="Transparent" BorderThickness="0" IsUndoEnabled="False" VerticalContentAlignment="Center" FocusVisualStyle="{x:Null}" CaretBrush="#0A84FF" AutomationProperties.Name="Ορατός κωδικός"/>
         <Button Name="PasswordEye" Width="32" Height="32" MinWidth="0" MinHeight="0" Padding="0" Margin="0,0,8,0" HorizontalAlignment="Right" VerticalAlignment="Center" Background="Transparent" BorderThickness="0" HorizontalContentAlignment="Center">
          <Grid Width="22" Height="22">
           <Path Stroke="#AEAEB2" StrokeThickness="1.6" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Data="M1,11 Q11,-3 21,11 Q11,25 1,11 Z"/>
           <Ellipse Stroke="#AEAEB2" StrokeThickness="1.6" Width="6" Height="6" HorizontalAlignment="Center" VerticalAlignment="Center"/>
           <Path Name="EyeSlash" Stroke="#AEAEB2" StrokeThickness="2" StrokeStartLineCap="Round" Data="M3,3 L19,19"/>
          </Grid>
         </Button>
        </Grid>
       </Border>
       <TextBlock Name="PasswordError" Foreground="#FF453A" Visibility="Collapsed" FontSize="13" FontWeight="SemiBold" TextWrapping="Wrap" TextAlignment="Center" Margin="0,8,0,0" AutomationProperties.LiveSetting="Assertive"/>
       <Button Name="Connect" Width="300" Height="46" MinWidth="300" MaxWidth="300" MinHeight="46" MaxHeight="46" FontSize="16" Foreground="#FFFFFF" Background="#007AFF" HorizontalAlignment="Center" HorizontalContentAlignment="Center" BorderThickness="0" FontWeight="SemiBold" Margin="0,12,0,0"/>
       <TextBlock Name="ConnectingLabel" Text="Σύνδεση…" FontSize="13" Foreground="#8E8E93" HorizontalAlignment="Center" Visibility="Collapsed" Height="0"/>
       <ProgressBar Name="Connecting" Height="4" MinHeight="4" MaxHeight="4" Margin="0,10,0,0" Minimum="0" Maximum="100" Value="0" IsIndeterminate="False" Visibility="Collapsed" BorderThickness="0" BorderBrush="Transparent" Background="Transparent" Foreground="#0A84FF">
        <ProgressBar.Template>
         <ControlTemplate TargetType="ProgressBar">
          <Border Name="ConnectTrack" Height="4" CornerRadius="2" BorderThickness="0" Background="#29FFFFFF" ClipToBounds="True" SnapsToDevicePixels="True">
           <Canvas ClipToBounds="True">
            <Border Name="ConnectPill" Height="4" Width="48" Canvas.Left="0" Canvas.Top="0" CornerRadius="2" Background="#0A84FF" SnapsToDevicePixels="True">
             <Grid>
              <Border Name="ConnectLeadLeft" Width="2" HorizontalAlignment="Left" Background="#64B5FF" CornerRadius="2,0,0,2" Opacity="0"/>
              <Border Name="ConnectLeadRight" Width="2" HorizontalAlignment="Right" Background="#64B5FF" CornerRadius="0,2,2,0"/>
             </Grid>
            </Border>
           </Canvas>
          </Border>
         </ControlTemplate>
        </ProgressBar.Template>
       </ProgressBar>
       <TextBlock Name="ConnectionStatus" FontSize="13" TextAlignment="Center" TextWrapping="Wrap" Margin="0,8,0,0" Visibility="Collapsed" AutomationProperties.LiveSetting="Polite"/>
      </StackPanel>
     </StackPanel></Border>
    </Grid>
   </Grid>
  </ScrollViewer>
 </Grid>
 <Border Name="HomeFooter" Grid.Row="2" BorderThickness="0,1,0,0" Padding="36,0" MinHeight="56" CornerRadius="0" Background="#1B2B3B">
  <Grid VerticalAlignment="Center">
   <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
   <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
   <Border Name="FooterBrand" BorderThickness="0" Padding="0" VerticalAlignment="Center">
    <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
     <ContentControl Name="FooterShield" Width="20" Height="20" Margin="0,0,8,0" VerticalAlignment="Center"/>
     <ContentControl Name="FooterLogo" Width="0" Height="0" Visibility="Collapsed"/>
     <TextBlock Name="FooterSecurityLabel" Text="Κρυπτογραφημένη σύνδεση" FontSize="18" VerticalAlignment="Center"/>
    </StackPanel>
   </Border>
   <TextBlock Name="UpdateStatus" Grid.Column="1" TextWrapping="Wrap" FontSize="12" Margin="18,0,12,0" VerticalAlignment="Center" AutomationProperties.LiveSetting="Polite"/>
   <StackPanel Grid.Column="2" Orientation="Horizontal" VerticalAlignment="Center">
    <TextBlock Name="Version" VerticalAlignment="Center" FontSize="14" FontWeight="SemiBold" Margin="0,0,0,0"/>
    <Border Name="FooterSplit" Width="1" Height="16" Margin="14,0" VerticalAlignment="Center"/>
    <Grid VerticalAlignment="Center" Margin="0,0,6,0">
     <Border Name="ReleaseGlow" Visibility="Collapsed" CornerRadius="8" BorderThickness="1" BorderBrush="#0A84FF" Margin="-4" IsHitTestVisible="False"/>
     <Button Name="Update" MinWidth="0" MinHeight="0" Height="36" FontSize="15" FontWeight="SemiBold" Padding="10,3" BorderThickness="0" Background="Transparent" Foreground="#6EBEFF" HorizontalContentAlignment="Center"/>
     <Border Name="ReleaseBadge" Visibility="Collapsed" HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,-2,-2,0" IsHitTestVisible="False" Background="#0A84FF" BorderBrush="#1C1C1E" BorderThickness="2" Height="10" Width="10" CornerRadius="5"/>
    </Grid>
    <Button Name="Exit" Visibility="Collapsed" Width="0" Height="0" MinWidth="0" MinHeight="0" Padding="0"/>
   </StackPanel>
   <ProgressBar Name="Download" Grid.Row="1" Grid.ColumnSpan="3" Height="3" Foreground="#0A84FF" Margin="0,6,0,0"/>
  </Grid>
 </Border>
 <Border Name="WindowFrame" Grid.RowSpan="3" Visibility="Collapsed" BorderThickness="0" Background="Transparent" IsHitTestVisible="False"/>
 <Grid Name="UpdateOverlay" Grid.RowSpan="3" Panel.ZIndex="100" Background="#CC121214" Visibility="Collapsed" Focusable="True" KeyboardNavigation.TabNavigation="Cycle" AutomationProperties.Name="Ενημέρωση FlameDesk">
  <Border Name="UpdateShadow" Background="#00000000" CornerRadius="18" MaxWidth="460" VerticalAlignment="Center" Height="{Binding ActualHeight,ElementName=UpdateDialog}" Margin="24" IsHitTestVisible="False"><Border.Effect><DropShadowEffect Color="#1D1D1F" BlurRadius="28" ShadowDepth="8" Opacity=".12"/></Border.Effect></Border>
  <Border Name="UpdateDialog" MaxWidth="460" Margin="24" Padding="28" HorizontalAlignment="Stretch" VerticalAlignment="Center" CornerRadius="18" BorderThickness="1" BorderBrush="#2C4158" Background="#1B2C3D"><Border.RenderTransform><TranslateTransform/></Border.RenderTransform>
   <StackPanel>
    <Grid Name="UpdateEmblem" Width="72" Height="72" HorizontalAlignment="Center"><Viewbox><Grid Width="72" Height="72">
     <Ellipse Name="OverlayRing" Stroke="#48484A" StrokeThickness="2" Margin="4"/>
     <Path Name="UpdateSpinner" Data="M 36,4 A 32,32 0 0 1 68,36" Stroke="#0A84FF" StrokeThickness="3" StrokeStartLineCap="Round" StrokeEndLineCap="Round" RenderTransformOrigin=".5,.5"><Path.RenderTransform><RotateTransform/></Path.RenderTransform></Path>
     <ContentControl Name="OverlayGlyph" HorizontalAlignment="Center" VerticalAlignment="Center"/>
    </Grid></Viewbox></Grid>
    <StackPanel Name="UpdateDetails"><TextBlock Name="OverlayTitle" Text="Ενημέρωση FlameDesk" TextAlignment="Center" TextWrapping="Wrap" FontSize="23" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,18,0,8"/>
    <TextBlock Name="OverlayMessage" TextAlignment="Center" TextWrapping="Wrap" FontSize="14" Foreground="#9AA3B2" MinHeight="40" AutomationProperties.LiveSetting="Polite"/>
    <TextBlock Name="OverlayPercent" TextAlignment="Center" FontSize="24" FontWeight="SemiBold" Margin="0,8,0,14"/>
    <ProgressBar Name="OverlayProgress" Height="5" Background="#2C4158" Foreground="#0A84FF" AutomationProperties.Name="Πρόοδος ενημέρωσης"/>
    <UniformGrid Name="UpdateSteps" Columns="3" Margin="0,14,0,0"><TextBlock Name="UpdateStep0" Text="Έλεγχος" TextAlignment="Center" FontSize="12"/><TextBlock Name="UpdateStep1" Text="Λήψη" TextAlignment="Center" FontSize="12"/><TextBlock Name="UpdateStep2" Text="Εγκατάσταση" TextAlignment="Center" FontSize="12"/></UniformGrid>
    <TextBlock Name="OverlayNote" Foreground="#8E8E93" FontSize="12" TextWrapping="Wrap" TextAlignment="Center" Margin="0,22,0,0"/>
    <Button Name="OverlayDone" Content="Συνέχεια" Visibility="Collapsed" HorizontalAlignment="Center" MinWidth="148" Margin="0,20,0,0"/>
    </StackPanel>
   </StackPanel>
  </Border>
 </Grid>
</Grid>
""";
}
