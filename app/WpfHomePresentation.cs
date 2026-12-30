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
        connectSource=connect;connectingState=connecting;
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
        var logo=AppBrand.CreateGradientLogo(42);
        Find<C.ContentControl>("BrandIcon").Content=logo;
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
        }
        void ClearError()=>error.Visibility=W.Visibility.Collapsed;
        void FocusField(){if(revealed){plain.Focus();plain.CaretIndex=plain.Text.Length;}else password.Focus();}
        eye.Click+=(_,_)=>{Mask(!revealed);FocusField();};
        maskPassword=()=>{if(revealed)Mask(false);};
        Mask(false);
        password.PasswordChanged+=(_,_)=>{if(!changing)secret.Text=password.Password;};
        plain.TextChanged+=(_,_)=>{if(!changing&&revealed)secret.Text=plain.Text;};
        Observe(secret,()=>{
            if(revealed&&(!secret.Enabled||secret.TextLength==0))Mask(false);
            changing=true;
            try{
                if(password.Password!=secret.Text)password.Password=secret.Text;
                if(revealed&&plain.Text!=secret.Text)plain.Text=secret.Text;
                password.IsEnabled=eye.IsEnabled=plain.IsEnabled=secret.Enabled;
            }finally{changing=false;}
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
        copyState=()=>{
            var copyButton=Find<C.Button>("Copy");
            copyButton.Content=WpfDesign.Label("",copy is ActionButton {Glyph:ButtonGlyph.Check}?"check":"copy");
            if(copyButton.Content is W.DependencyObject copyVisual)WpfDesign.Ink(copyVisual,Appearance.MutedHex);
        };
        BindButton(settings,"Settings","settings");BindButton(update,"Update","refresh","Έλεγχος νέων εκδόσεων");BindButton(exit,"Exit","exit");
        BindButton(stop,"Stop","pause");BindButton(resume,"Resume","resume");BindButton(retry,"Retry","refresh");
        var historyAction=Find<C.Button>("History");historyAction.Content=WpfDesign.Label("Ιστορικό","clock");
        historyAction.Click+=(_,_)=>showHistory(historyAction);
        Observe(history,()=>historyAction.IsEnabled=history.Enabled);
        Find<C.TextBlock>("Version").Text="v"+Updater.Current.ToString(3);
        void SyncStatus(){
            bool online=status.Text.StartsWith("Online",StringComparison.Ordinal);
            bool active=status.Text.StartsWith("Ενεργή",StringComparison.Ordinal);
            var color=WpfDesign.Brush(online||active?"#30D158":"#98989D");
            Find<C.TextBlock>("ConnectionStatus").Text=connecting.Visible?"Σύνδεση":status.Text;
            var presence=Find<C.Grid>("PresenceRow");
            var label=Find<C.TextBlock>("ConnectingLabel");
            var bar=Find<C.ProgressBar>("Connecting");
            presence.Visibility=connecting.Visible?W.Visibility.Collapsed:W.Visibility.Visible;
            label.Visibility=bar.Visibility=connecting.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            if(!connecting.Visible){
                var tone=WpfDesign.Brush(online||active?"#30D158":"#98989D");
                Find<C.TextBlock>("ConnectionStatus").Foreground=tone;
                Find<System.Windows.Shapes.Ellipse>("StatusDot").Fill=tone;
            }
            Find<System.Windows.Shapes.Ellipse>("HeaderStatusDot").Fill=color;
            var headerStatus=Find<C.TextBlock>("HeaderStatus");
            headerStatus.Text=connecting.Visible?"Σύνδεση":active?"Σε σύνδεση":online?"Online":"Σε αναμονή";
            headerStatus.Foreground=WpfDesign.Brush(online||active?"#30D158":"#98989D");
            SetOnlinePulse(online&&!connecting.Visible);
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
            Find<C.Button>("Update").Content=WpfDesign.Label(downloading?(percent.HasValue?$"Ενημέρωση · {percent}%":"Ενημέρωση…"):ReleaseCaption,downloading||availableVersion!=null?"download":"refresh");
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
        PaintMac();
        Find<C.Button>("ThemeSun").Click+=(_,_)=>Appearance.Set(true);
        Find<C.Button>("ThemeMoon").Click+=(_,_)=>Appearance.Set(false);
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
                if(!joining)SyncLinkTravel(false);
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
            SyncLinkTravel(restart);
        }finally{sizingConnect=false;}
    }
    void SyncLinkTravel(bool force){
        var pulse=Find<System.Windows.Shapes.Ellipse>("LinkPulse");
        var group=(M.TransformGroup)pulse.RenderTransform;
        var scale=(M.ScaleTransform)group.Children[0];
        var shift=(M.TranslateTransform)group.Children[1];
        scale.BeginAnimation(M.ScaleTransform.ScaleXProperty,null);
        scale.BeginAnimation(M.ScaleTransform.ScaleYProperty,null);
        scale.ScaleX=scale.ScaleY=1;
        pulse.Effect=null;
        pulse.Width=pulse.Height=6;
        var line=Find<System.Windows.Shapes.Rectangle>("LinkLine");
        var link=Find<C.Grid>("LinkArrow");
        bool joining=connectingState?.Visible==true&&link.Visibility==W.Visibility.Visible;
        if(!joining){
            double held=shift.X;
            shift.BeginAnimation(M.TranslateTransform.XProperty,null);
            shift.X=held;
            if(linkJoining&&MotionAllowed){
                pulse.BeginAnimation(W.UIElement.OpacityProperty,new M.Animation.DoubleAnimation(pulse.Opacity,0,TimeSpan.FromMilliseconds(200)));
            }else{
                pulse.BeginAnimation(W.UIElement.OpacityProperty,null);
                pulse.Opacity=0;
            }
            linkJoining=false;linkSpan=-1;
            return;
        }
        double half=Math.Max(3,(line.Width>1?line.Width:180)/2-3);
        if(!force&&linkJoining&&Math.Abs(half-linkSpan)<1)return;
        linkSpan=half;linkJoining=true;
        pulse.BeginAnimation(W.UIElement.OpacityProperty,null);
        pulse.Opacity=1;
        shift.BeginAnimation(M.TranslateTransform.XProperty,null);
        if(!MotionAllowed){shift.X=0;return;}
        shift.BeginAnimation(M.TranslateTransform.XProperty,Slide(-half,half));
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
        Find<C.Border>("HomeHeaderFrame").Background=WpfDesign.Brush(Appearance.CanvasHex);
        Find<C.Border>("HomeHeaderFrame").BorderThickness=new W.Thickness(0);
        Find<C.Border>("TitleRule").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        Find<C.Border>("HomeFooter").Background=WpfDesign.Brush(Appearance.CanvasHex);
        Find<C.Border>("HomeFooter").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        Find<C.Border>("LocalFields").Background=WpfDesign.Brush(Appearance.CardHex);
        Find<C.Border>("RemoteFields").Background=WpfDesign.Brush(Appearance.CardHex);
        Find<C.Border>("LocalFields").BorderBrush=Find<C.Border>("RemoteFields").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        Find<C.Border>("LocalDivider").Background=Find<C.Border>("RemoteDivider").Background=WpfDesign.Brush(Appearance.LineHex);
        var connect=Find<C.Button>("Connect");
        connect.Background=WpfDesign.Brush("#0A84FF");
        connect.BorderThickness=new W.Thickness(0);
        connect.Foreground=WpfDesign.Brush("#FFFFFF");
        Find<C.Border>("ThemeSwitch").Background=WpfDesign.Brush(light?"#EFEFF2":"#2C2C2E");
        Find<C.Border>("ThemeSwitch").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        Find<C.Button>("ThemeSun").Background=WpfDesign.Brush(light?"#FFFFFF":"#00000000");
        Find<C.Button>("ThemeMoon").Background=WpfDesign.Brush(light?"#00000000":"#3A3A3C");
        var sunIcon=WpfDesign.Icon("sun",15);sunIcon.Margin=new W.Thickness(0);
        var moonIcon=WpfDesign.Icon("moon",15);moonIcon.Margin=new W.Thickness(0);
        Find<C.Button>("ThemeSun").Content=sunIcon;
        Find<C.Button>("ThemeMoon").Content=moonIcon;
        if(sunIcon is W.DependencyObject sun)WpfDesign.Ink(sun,light?Appearance.InkHex:Appearance.MutedHex);
        if(moonIcon is W.DependencyObject moon)WpfDesign.Ink(moon,light?Appearance.MutedHex:Appearance.InkHex);
        Find<C.Border>("FooterBrand").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        foreach(var name in new[]{"History","Settings","Update","Exit"}){
            var action=Find<C.Button>(name);
            action.Background=WpfDesign.Brush(Appearance.CardHex);
            action.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
            action.Foreground=WpfDesign.Brush(Appearance.InkHex);
            if(action.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
        }
        if(Find<C.Button>("Copy").Content is W.DependencyObject copy)WpfDesign.Ink(copy,Appearance.MutedHex);
        if(W.LogicalTreeHelper.GetParent(Find<C.TextBlock>("Version")) is C.Border versionHost){
            versionHost.Background=WpfDesign.Brush(Appearance.CardHex);versionHost.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        }
        Find<C.TextBlock>("Version").Foreground=WpfDesign.Brush(Appearance.MutedHex);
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
            if(block.Name is "PeerPresence" or "PasswordError" or "OverlayPercent" or "HeaderStatus" or "ConnectionStatus" or "ConnectingLabel")continue;
            if(block.Name.StartsWith("UpdateStep",StringComparison.Ordinal))continue;
            if(block.Foreground is not M.SolidColorBrush paint)continue;
            if(paint.Color.R==10&&paint.Color.G==132)continue;
            if(paint.Color==M.Color.FromRgb(48,209,88)||paint.Color==M.Color.FromRgb(255,69,58))continue;
            block.Foreground=WpfDesign.Brush(block.FontWeight==W.FontWeights.SemiBold||block.FontSize>=18?Appearance.InkHex:Appearance.MutedHex);
        }
        var arrow=Find<C.Grid>("LinkArrow");
        if(arrow.Children[0] is System.Windows.Shapes.Rectangle left){
            var fade=new M.LinearGradientBrush{StartPoint=new W.Point(0,0),EndPoint=new W.Point(1,0)};
            var tone=(M.Color)M.ColorConverter.ConvertFromString(light?"#8E8E93":"#AEAEB2");
            fade.GradientStops.Add(new M.GradientStop(M.Color.FromArgb(0,tone.R,tone.G,tone.B),0));
            fade.GradientStops.Add(new M.GradientStop(tone,.5));
            fade.GradientStops.Add(new M.GradientStop(M.Color.FromArgb(0,tone.R,tone.G,tone.B),1));
            left.Fill=fade;
        }
        var state=Find<C.TextBlock>("ConnectionStatus");
        bool live=state.Text.StartsWith("Online",StringComparison.Ordinal)||state.Text.StartsWith("Ενεργή",StringComparison.Ordinal);
        bool joining=connectingState?.Visible==true;
        if(!joining)state.Foreground=WpfDesign.Brush(live?"#30D158":Appearance.MutedHex);
        Find<C.TextBlock>("ConnectingLabel").Foreground=WpfDesign.Brush("#8E8E93");
        PaintConnectTrack();
        PaintCaptionButtons();
        if(Find<C.Button>("PasswordEye").Content is W.DependencyObject eye)WpfDesign.Ink(eye,Appearance.MutedHex);
        foreach(var name in new[]{"History","Settings","Update","Exit","Stop","Resume","Retry"}){
            var action=Find<C.Button>(name);
            if(name is "History" or "Settings" or "Update" or "Exit"){
                action.Background=WpfDesign.Brush(Appearance.CardHex);
                action.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
                action.Foreground=WpfDesign.Brush(Appearance.InkHex);
            }
            if(action.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
        }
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
    void PaintCaptionButtons(){
        string ink=Appearance.Light?"#6E6E73":"#C7C7CC";
        foreach(var name in new[]{"WindowMinimize","WindowMaximize","WindowClose"}){
            var button=Find<C.Button>(name);
            button.Background=M.Brushes.Transparent;
            button.BorderBrush=M.Brushes.Transparent;
            button.BorderThickness=new W.Thickness(0);
            string icon=name=="WindowClose"?"close":name=="WindowMinimize"?"minimize":button.ToolTip as string=="Επαναφορά"?"restore":"maximize";
            var glyph=WpfDesign.Icon(icon,13);glyph.Margin=new W.Thickness(0);
            button.Content=glyph;
            WpfDesign.Ink(glyph,ink);
        }
    }
    internal void InstallWindowActions(F.Form? window){
        var controls=Find<C.StackPanel>("WindowActions");
        // Test harnesses and embedded previews do not own a native main frame.
        if(window is not RemoteForm||F.SystemInformation.HighContrast){controls.Visibility=W.Visibility.Collapsed;return;}
        controls.Visibility=W.Visibility.Visible;
        EventHandler hidePassword=(_,_)=>maskPassword?.Invoke();
        window.Deactivate+=hidePassword;release.Add(()=>window.Deactivate-=hidePassword);
        var minimize=Find<C.Button>("WindowMinimize");var maximize=Find<C.Button>("WindowMaximize");var close=Find<C.Button>("WindowClose");
        void SyncWindow(){
            bool restored=window.WindowState!=F.FormWindowState.Maximized;
            maximize.ToolTip=restored?"Μεγιστοποίηση":"Επαναφορά";
            W.Automation.AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
            PaintCaptionButtons();
        }
        void Toggle(){window.WindowState=window.WindowState==F.FormWindowState.Maximized?F.FormWindowState.Normal:F.FormWindowState.Maximized;}
        void PostWindowCommand(Action command){
            if(!window.IsDisposed&&window.IsHandleCreated)
                window.BeginInvoke((Action)(()=>{if(!window.IsDisposed)command();}));
        }
        minimize.Click+=(_,_)=>PostWindowCommand(()=>window.WindowState=F.FormWindowState.Minimized);
        maximize.Click+=(_,_)=>Toggle();close.Click+=(_,_)=>PostWindowCommand(window.Close);
        EventHandler resize=(_,_)=>SyncWindow();window.Resize+=resize;release.Add(()=>window.Resize-=resize);SyncWindow();
        var header=Find<C.Border>("HomeHeaderFrame");
        header.MouseLeftButtonDown+=(_,e)=>{
            // A button consumes its click before the event reaches the header.
            if(e.ClickCount==2)Toggle();else WindowChrome.BeginMoveOrResize(window,2);
            e.Handled=true;
        };
        int EdgeHit(W.Input.MouseEventArgs e){
            if(window.WindowState!=F.FormWindowState.Normal)return 0;
            var point=e.GetPosition(root);return WindowChrome.ResizeHit(point.X,point.Y,root.ActualWidth,root.ActualHeight,6);
        }
        root.PreviewMouseMove+=(_,e)=>{
            int hit=EdgeHit(e);
            root.Cursor=hit switch{10 or 11=>W.Input.Cursors.SizeWE,12 or 15=>W.Input.Cursors.SizeNS,13 or 17=>W.Input.Cursors.SizeNWSE,14 or 16=>W.Input.Cursors.SizeNESW,_=>null};
        };
        root.PreviewMouseLeftButtonDown+=(_,e)=>{
            int hit=EdgeHit(e);if(hit==0)return;e.Handled=true;WindowChrome.BeginMoveOrResize(window,hit);
        };
    }
    void ArrangeHeaderActions(){
        bool compact=root.ActualWidth<900;
        foreach(var name in new[]{"History","Settings"}){
            var action=Find<C.Button>(name);action.ToolTip=name=="History"?"Ιστορικό":"Ρυθμίσεις";
            action.Padding=new W.Thickness(compact?10:14,8,compact?10:14,8);
            if(action.Content is C.Grid label&&label.Children.Count>1){
                ((W.UIElement)label.Children[1]).Visibility=compact?W.Visibility.Collapsed:W.Visibility.Visible;
            }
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
        bool roomy=!stack&&root.ActualHeight>=720;
        C.Grid.SetColumn(remote,stack?0:1);C.Grid.SetRow(remote,0);C.Grid.SetRow(local,stack?1:0);
        local.Margin=new W.Thickness(0,stack?16:0,stack?0:12,0);
        remote.Margin=new W.Thickness(stack?0:12,0,0,0);
        cards.ColumnDefinitions[0].Width=new W.GridLength(1,W.GridUnitType.Star);
        cards.ColumnDefinitions[1].Width=stack?new W.GridLength(0):new W.GridLength(1,W.GridUnitType.Star);
        Find<C.StackPanel>("Introduction").Visibility=W.Visibility.Collapsed;
        Find<C.Border>("HeaderBadge").Visibility=W.Visibility.Collapsed;
        Find<C.Grid>("HomeHeader").Margin=new W.Thickness(0);
        Find<C.ScrollViewer>("WorkspaceScroll").Padding=new W.Thickness(stack?12:48,stack?6:36,stack?12:48,stack?4:16);
        local.Padding=remote.Padding=new W.Thickness(stack?4:8,0,stack?4:8,0);
        Find<C.StackPanel>("RemoteHeading").Margin=new W.Thickness(0);
        Find<C.Button>("Connect").Margin=new W.Thickness(0,stack?8:14,0,0);
        Find<C.Button>("Connect").Height=stack?44:48;
        Find<C.TextBlock>("BrandSubtitle").Visibility=W.Visibility.Collapsed;
        Find<C.TextBlock>("BrandTitle").FontSize=15;
        var link=Find<C.Grid>("LinkArrow");
        link.Visibility=stack?W.Visibility.Collapsed:W.Visibility.Visible;
        Find<C.StackPanel>("Introduction").Margin=new W.Thickness(0);
        foreach(var name in new[]{"LocalTitle","RemoteTitle"}){
            var title=Find<C.TextBlock>(name);
            title.FontSize=stack?16:22;
            title.Margin=new W.Thickness(0,stack?4:10,0,0);
        }
        foreach(var name in new[]{"DeviceId","PeerId"})Find<C.TextBox>(name).FontSize=stack?20:26;
        foreach(var name in new[]{"LocalFields","RemoteFields"})Find<C.Border>(name).Margin=new W.Thickness(0,stack?10:22,0,0);
        double badgeHeight=0;
        foreach(var name in new[]{"LocalIcon","RemoteIcon"}){
            var badge=(C.Border)Find<C.ContentControl>(name).Parent;
            badge.Width=stack?78:roomy?156:132;badge.Height=stack?48:roomy?104:88;badge.Padding=new W.Thickness(0);badge.BorderThickness=new W.Thickness(0);
            badgeHeight=badge.Height;
            var glyph=(W.FrameworkElement)Find<C.ContentControl>(name).Content;glyph.Margin=new W.Thickness(0);glyph.Width=badge.Width;glyph.Height=badge.Height;
        }
        double heading=badgeHeight+(stack?42:64);
        Find<C.StackPanel>("LocalHeading").MinHeight=heading;
        Find<C.StackPanel>("RemoteHeading").MinHeight=heading;
        if(!stack){
            var line=Find<System.Windows.Shapes.Rectangle>("LinkLine");
            line.Width=Math.Min(260,Math.Max(120,root.ActualWidth*0.2));
            link.Margin=new W.Thickness(0,Math.Max(0,badgeHeight/2-12),0,0);
            SyncConnectMotion();
        }
        bool compactDialog=root.ActualHeight<560;
        Find<C.Border>("UpdateDialog").Padding=new W.Thickness(compactDialog?20:28);
        Find<C.Border>("UpdateDialog").Margin=new W.Thickness(compactDialog?16:24);
        Find<C.Grid>("UpdateEmblem").Width=Find<C.Grid>("UpdateEmblem").Height=compactDialog?56:72;
        Find<C.TextBlock>("OverlayTitle").FontSize=compactDialog?20:23;
        ArrangeHeaderActions();
        Find<C.Border>("FooterBrand").Visibility=stack?W.Visibility.Collapsed:W.Visibility.Visible;
        var footerStatus=Find<C.TextBlock>("UpdateStatus");
        C.Grid.SetRow(footerStatus,stack?1:0);C.Grid.SetColumn(footerStatus,stack?0:1);
        C.Grid.SetColumnSpan(footerStatus,stack?5:1);
        footerStatus.Margin=new W.Thickness(stack?0:18,stack?7:0,12,0);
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
        foreach(var name in new[]{"History","Settings","Update","Exit","Stop","Resume","Retry","OverlayDone"})Find<C.Button>(name).Template=quiet;
        foreach(var name in new[]{"ThemeSun","ThemeMoon","Copy","PasswordEye","WindowMinimize","WindowMaximize","WindowClose"})Find<C.Button>(name).Template=bare;
        Find<C.Button>("Connect").Template=Round(16);
        foreach(var type in new[]{typeof(C.TextBox),typeof(C.PasswordBox)}){
            var field=new W.Style(type,(W.Style)root.FindResource(type));
            field.Setters.Add(new W.Setter(C.Control.BackgroundProperty,WpfDesign.Brush(Appearance.CardHex)));
            field.Setters.Add(new W.Setter(C.Control.ForegroundProperty,WpfDesign.Brush(Appearance.InkHex)));
            field.Setters.Add(new W.Setter(C.Control.BorderBrushProperty,WpfDesign.Brush(Appearance.LineHex)));
            field.Setters.Add(new W.Setter(C.Control.PaddingProperty,new W.Thickness(14,10,14,10)));
            field.Setters.Add(new W.Setter(W.FrameworkElement.HeightProperty,48d));
            root.Resources[type]=field;
        }
    }

    void BindText(F.TextBox source,C.TextBox field){
        field.IsReadOnly=source.ReadOnly;field.MaxLength=source.MaxLength;
        field.TextChanged+=(_,_)=>{if(source.Text!=field.Text)source.Text=field.Text;};
        Observe(source,()=>{if(field.Text!=source.Text)field.Text=source.Text;field.IsEnabled=source.Enabled;});
        EventHandler focus=(_,_)=>field.Focus();source.GotFocus+=focus;release.Add(()=>source.GotFocus-=focus);
    }
    void BindButton(F.Button source,string name,string icon,string? caption=null){
        var button=Find<C.Button>(name);
        button.Click+=(_,_)=>source.PerformClick();
        Observe(source,()=>{
            if(name is "Connect" or "Exit"){
                if(name=="Connect")PaintConnectCaption();
                else button.Content=source.Text;
                button.Foreground=WpfDesign.Brush(name=="Connect"?"#FFFFFF":Appearance.InkHex);
            }else{
                button.Content=WpfDesign.Label(name=="Update"?ReleaseCaption:caption??source.Text,icon);
                if(button.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
            }
            button.IsEnabled=name=="Connect"?connectSource?.Enabled==true&&connectingState?.Visible!=true:source.Enabled;
            button.Visibility=source.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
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
        var pulse=Find<System.Windows.Shapes.Ellipse>("LinkPulse");
        pulse.BeginAnimation(W.UIElement.OpacityProperty,null);
        if(pulse.RenderTransform is M.TransformGroup group){
            group.Children[0].BeginAnimation(M.ScaleTransform.ScaleXProperty,null);
            group.Children[0].BeginAnimation(M.ScaleTransform.ScaleYProperty,null);
            group.Children[1].BeginAnimation(M.TranslateTransform.XProperty,null);
        }
        var bar=Find<C.ProgressBar>("Connecting");
        bar.ApplyTemplate();
        if(bar.Template.FindName("ConnectPill",bar) is C.Border pill)pill.BeginAnimation(C.Canvas.LeftProperty,null);
        Find<W.FrameworkElement>("UpdateSpinner").RenderTransform.BeginAnimation(M.RotateTransform.AngleProperty,null);
        foreach(var action in release)action();release.Clear();updateState=copyState=null;if(!host.IsDisposed){host.Child=null;host.Dispose();}
    }
    static C.Viewbox DeviceArt(bool sunset){
        var art=new C.Grid{Width=220,Height=150,SnapsToDevicePixels=true};
        var wash=new M.LinearGradientBrush{StartPoint=new W.Point(.15,0),EndPoint=new W.Point(.85,1)};
        var screen=new C.Grid{ClipToBounds=true};
        screen.Children.Add(new C.Border{Background=wash});
        if(!sunset){
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#B9E4FF"),0));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#4C8DFF"),.55));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#2F6BFF"),1));
            screen.Children.Add(new System.Windows.Shapes.Path{
                Stretch=M.Stretch.Fill,Fill=WpfDesign.Brush("#55FFFFFF"),
                Data=M.Geometry.Parse("M0,62 C28,40 48,78 86,58 C124,38 150,70 190,46 L190,110 L0,110 Z"),
                VerticalAlignment=W.VerticalAlignment.Bottom,Height=70});
        }else{
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#FFD7A8"),0));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#FF8A5B"),.46));
            wash.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#6C5CE7"),1));
            screen.Children.Add(new System.Windows.Shapes.Ellipse{Width=16,Height=16,Fill=WpfDesign.Brush("#FFFFF2"),HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Center,Margin=new W.Thickness(0,0,0,8)});
            screen.Children.Add(new C.Border{Height=1,Background=WpfDesign.Brush("#B3FFFFFF"),VerticalAlignment=W.VerticalAlignment.Center,Margin=new W.Thickness(0,14,0,0)});
        }
        art.Children.Add(new C.Border{
            Width=176,Height=112,CornerRadius=new W.CornerRadius(8,8,3,3),Background=WpfDesign.Brush("#141416"),
            Padding=new W.Thickness(5,5,5,14),HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,
            Child=new C.Border{CornerRadius=new W.CornerRadius(2),Child=screen,ClipToBounds=true}});
        art.Children.Add(new C.Border{Width=46,Height=4,CornerRadius=new W.CornerRadius(2),Background=WpfDesign.Brush("#2C2C2E"),
            HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,7,0,0)});
        var metal=new M.LinearGradientBrush{StartPoint=new W.Point(0,0),EndPoint=new W.Point(0,1)};
        metal.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#F7F7F8"),0));
        metal.GradientStops.Add(new M.GradientStop((M.Color)M.ColorConverter.ConvertFromString("#D1D1D6"),1));
        art.Children.Add(new C.Border{Width=208,Height=11,CornerRadius=new W.CornerRadius(1,1,7,7),Background=metal,
            VerticalAlignment=W.VerticalAlignment.Bottom,Margin=new W.Thickness(0,0,0,10)});
        art.Children.Add(new C.Border{Width=58,Height=3,CornerRadius=new W.CornerRadius(1),Background=WpfDesign.Brush("#8E8E93"),Opacity=.7,
            VerticalAlignment=W.VerticalAlignment.Bottom,Margin=new W.Thickness(0,0,0,13)});
        return new C.Viewbox{Child=art,Stretch=M.Stretch.Uniform};
    }
    const string HomeResources="""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <LinearGradientBrush x:Key="HomeBackdrop" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#E7F1FF"/><GradientStop Offset=".55" Color="#F7F8FC"/><GradientStop Offset="1" Color="#EEF3FB"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeGlass" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FFFFFF"/><GradientStop Offset="1" Color="#F7F8FC"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeAccent" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#409CFF"/><GradientStop Offset="1" Color="#0A84FF"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeButton" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FFFFFF"/><GradientStop Offset="1" Color="#F4F5F8"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="HomeIcon" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#00FFFFFF"/><GradientStop Offset="1" Color="#00FFFFFF"/></LinearGradientBrush>
 <Style x:Key="HomeCard" TargetType="Border"><Setter Property="CornerRadius" Value="0"/><Setter Property="Padding" Value="8"/><Setter Property="BorderThickness" Value="0"/><Setter Property="BorderBrush" Value="#E6E8EE"/><Setter Property="Background" Value="Transparent"/></Style>
 <Style x:Key="IconBadge" TargetType="Border"><Setter Property="Width" Value="108"/><Setter Property="Height" Value="76"/><Setter Property="CornerRadius" Value="0"/><Setter Property="Background" Value="Transparent"/><Setter Property="BorderThickness" Value="0"/><Setter Property="Padding" Value="0"/></Style>
</ResourceDictionary>
""";
    const string Layout="""
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Name="HomeWorkspace" KeyboardNavigation.TabNavigation="Cycle">
 <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
 <Grid Grid.RowSpan="3" ClipToBounds="True" IsHitTestVisible="False">
  <Ellipse Width="900" Height="520" HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,-180,-220,0"><Ellipse.Fill><RadialGradientBrush><GradientStop Color="#00000000"/><GradientStop Offset=".4" Color="#00000000"/><GradientStop Offset="1" Color="#00000000"/></RadialGradientBrush></Ellipse.Fill></Ellipse>
 </Grid>
 <Border Name="HomeHeaderFrame" BorderThickness="0" Background="Transparent">
  <Grid Name="HomeHeader">
   <Grid.RowDefinitions><RowDefinition Height="40"/><RowDefinition Height="52"/></Grid.RowDefinitions>
   <Border Name="TitleRule" BorderBrush="#3A3A3C" BorderThickness="0,0,0,1">
    <Grid>
     <StackPanel Orientation="Horizontal" HorizontalAlignment="Center" VerticalAlignment="Center"><ContentControl Name="BrandIcon" Width="22" Height="22" Margin="0,0,8,0" VerticalAlignment="Center"/><TextBlock Name="BrandTitle" Text="FlameDesk" FontSize="15" FontWeight="SemiBold" VerticalAlignment="Center"/><TextBlock Name="BrandSubtitle" Visibility="Collapsed" FontSize="12"/></StackPanel>
     <StackPanel Name="WindowActions" Visibility="Collapsed" Orientation="Horizontal" VerticalAlignment="Center" HorizontalAlignment="Right" Margin="0,0,4,0">
      <Button Name="WindowMinimize" Width="40" Height="28" MinHeight="0" MinWidth="0" Padding="0" Margin="0" BorderThickness="0" Background="Transparent" ToolTip="Ελαχιστοποίηση" AutomationProperties.Name="Ελαχιστοποίηση"/>
      <Button Name="WindowMaximize" Width="40" Height="28" MinHeight="0" MinWidth="0" Padding="0" Margin="0" BorderThickness="0" Background="Transparent" ToolTip="Μεγιστοποίηση" AutomationProperties.Name="Μεγιστοποίηση"/>
      <Button Name="WindowClose" Width="40" Height="28" MinHeight="0" MinWidth="0" Padding="0" Margin="0,0,4,0" BorderThickness="0" Background="Transparent" ToolTip="Κλείσιμο" AutomationProperties.Name="Κλείσιμο"/>
     </StackPanel>
    </Grid>
   </Border>
   <StackPanel Grid.Row="1" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,16,0">
    <Border Name="HeaderBadge" Visibility="Collapsed" Width="0" Height="0"><Grid><TextBlock Name="HeaderStatus"/><Ellipse Name="HeaderStatusHalo" Width="1" Height="1"><Ellipse.RenderTransform><ScaleTransform/></Ellipse.RenderTransform></Ellipse><Ellipse Name="HeaderStatusDot" Width="1" Height="1"/></Grid></Border>
    <Button Name="History" Height="36" MinHeight="36" Margin="0,0,8,0" Padding="12,0"/>
    <Button Name="Settings" Height="36" MinHeight="36" Margin="0,0,8,0" Padding="12,0"/>
    <Border Name="ThemeSwitch" CornerRadius="10" BorderThickness="1" Height="36" Padding="3">
     <StackPanel Orientation="Horizontal">
      <Button Name="ThemeSun" Width="36" Height="30" MinHeight="30" MinWidth="36" Padding="0" BorderThickness="0" ToolTip="Ανοιχτό θέμα" AutomationProperties.Name="Ανοιχτό θέμα"/>
      <Button Name="ThemeMoon" Width="36" Height="30" MinHeight="30" MinWidth="36" Padding="0" Margin="2,0,0,0" BorderThickness="0" ToolTip="Σκούρο θέμα" AutomationProperties.Name="Σκούρο θέμα"/>
     </StackPanel>
    </Border>
   </StackPanel>
  </Grid>
 </Border>
 <ScrollViewer Name="WorkspaceScroll" Grid.Row="1" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" Padding="30,16,30,24">
  <Grid MaxWidth="1440" VerticalAlignment="Center"><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
   <StackPanel Name="Introduction" Margin="0,4,0,18"><TextBlock Text="ΣΥΝΔΕΣΗ" FontSize="11" FontWeight="SemiBold" Foreground="#0A84FF" Margin="0,0,0,6"/><TextBlock Name="IntroTitle" Text="Έτοιμος για σύνδεση." FontSize="28" FontWeight="SemiBold"/><TextBlock Text="Μοιράσου το ID σου ή συνδέσου σε έναν άλλο υπολογιστή." Foreground="#98989D" FontSize="14" Margin="0,6,0,0" TextWrapping="Wrap"/></StackPanel>
   <Grid Name="Cards" Grid.Row="1"><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
    <Border Grid.Row="{Binding Path=(Grid.Row),ElementName=LocalCard}" Grid.Column="{Binding Path=(Grid.Column),ElementName=LocalCard}" Margin="{Binding Margin,ElementName=LocalCard}" Opacity="{Binding Opacity,ElementName=LocalCard}" Background="#00000000" CornerRadius="16" IsHitTestVisible="False"/>
    <Border Name="LocalCard" Background="Transparent" BorderThickness="0"><StackPanel>
     <StackPanel Name="LocalHeading" HorizontalAlignment="Center"><Border Style="{DynamicResource IconBadge}" HorizontalAlignment="Center"><ContentControl Name="LocalIcon"/></Border><TextBlock Name="LocalTitle" FontSize="22" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,10,0,0"/><TextBlock Name="DeviceName" Text="Αυτός ο υπολογιστής" FontSize="13" HorizontalAlignment="Center" Margin="0,2,0,0"/></StackPanel>
     <Border Name="LocalFields" CornerRadius="16" Margin="0,22,0,0" Padding="16,6" BorderThickness="1">
      <StackPanel>
       <Grid MinHeight="56">
        <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
        <TextBlock Text="Το ID μου" FontSize="12" Margin="0,6,0,0"/>
        <Grid Grid.Row="1" MinHeight="44">
         <TextBox Name="DeviceId" Height="44" MinHeight="44" FontSize="26" FontWeight="Medium" Background="Transparent" BorderThickness="0" Padding="0,0,40,0" VerticalContentAlignment="Center" AutomationProperties.Name="Το ID μου"/>
         <Button Name="Copy" Width="36" Height="36" MinHeight="0" HorizontalAlignment="Right" VerticalAlignment="Center" HorizontalContentAlignment="Center" Padding="0" Background="Transparent" BorderThickness="0" ToolTip="Αντιγραφή του ID"/>
        </Grid>
       </Grid>
       <Border Name="LocalDivider" Height="1" Margin="0,2,0,0"/>
       <Grid Name="PresenceRow" Height="52"><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
        <Grid Width="16" Height="16" VerticalAlignment="Center" Margin="0,0,8,0"><Ellipse Name="StatusHalo" Width="14" Height="14" HorizontalAlignment="Center" VerticalAlignment="Center" Stroke="#30D158" StrokeThickness="1" Opacity="0" RenderTransformOrigin=".5,.5"><Ellipse.RenderTransform><ScaleTransform/></Ellipse.RenderTransform></Ellipse><Ellipse Name="StatusDot" Width="7" Height="7" HorizontalAlignment="Center" VerticalAlignment="Center"/></Grid>
        <TextBlock Name="ConnectionStatus" Grid.Column="1" FontSize="13" VerticalAlignment="Center" TextWrapping="Wrap" AutomationProperties.LiveSetting="Polite"/>
       </Grid>
       <TextBlock Name="ConnectingLabel" Text="Σύνδεση…" FontSize="13" Foreground="#8E8E93" HorizontalAlignment="Left" Margin="0,8,0,0" Visibility="Collapsed"/>
       <ProgressBar Name="Connecting" Height="4" MinHeight="4" MaxHeight="4" Margin="0,8,0,8" Minimum="0" Maximum="100" Value="0" IsIndeterminate="False" Visibility="Collapsed" BorderThickness="0" BorderBrush="Transparent" Background="Transparent" Foreground="#0A84FF" HorizontalAlignment="Stretch">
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
       <WrapPanel><Button Name="Stop" Margin="0,0,8,8"/><Button Name="Resume" Margin="0,0,8,8"/><Button Name="Retry" Margin="0,0,0,8"/></WrapPanel>
      </StackPanel>
     </Border>
    </StackPanel></Border>
    <Grid Name="LinkArrow" Grid.ColumnSpan="2" Height="24" VerticalAlignment="Top" Margin="0,46,0,0" IsHitTestVisible="False">
     <Rectangle Name="LinkLine" Height="1" Width="180" HorizontalAlignment="Center" VerticalAlignment="Center"/>
     <Ellipse Name="LinkPulse" Width="6" Height="6" Fill="#0A84FF" HorizontalAlignment="Center" VerticalAlignment="Center" Opacity="0" IsHitTestVisible="False" RenderTransformOrigin="0.5,0.5"><Ellipse.RenderTransform><TransformGroup><ScaleTransform/><TranslateTransform/></TransformGroup></Ellipse.RenderTransform></Ellipse>
    </Grid>
    <Border Name="RemoteCard" Grid.Column="1" Background="Transparent" BorderThickness="0"><StackPanel>
     <StackPanel Name="RemoteHeading" HorizontalAlignment="Center"><Border Style="{DynamicResource IconBadge}" HorizontalAlignment="Center"><ContentControl Name="RemoteIcon"/></Border><TextBlock Name="RemoteTitle" Text="Συνεργάτης" FontSize="22" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,10,0,0"/><Border Name="PeerPresenceBadge" HorizontalAlignment="Center" Margin="0,4,0,0" Padding="0" BorderThickness="0" Visibility="Collapsed" Background="Transparent"><StackPanel Orientation="Horizontal"><Ellipse Name="PeerPresenceDot" Width="7" Height="7" Fill="#30D158" Margin="0,0,6,0" VerticalAlignment="Center"/><TextBlock Name="PeerPresence" FontSize="13" FontWeight="SemiBold" Foreground="#30D158" VerticalAlignment="Center"/></StackPanel></Border></StackPanel>
     <Border Name="RemoteFields" CornerRadius="16" Margin="0,22,0,0" Padding="16,6" BorderThickness="1">
      <StackPanel>
       <StackPanel MinHeight="56"><Label Target="{Binding ElementName=PeerId}" Content="ID συνεργάτη" FontSize="12" Padding="0" Margin="0,6,0,0"/><TextBox Name="PeerId" Height="44" MinHeight="44" FontSize="26" FontWeight="Medium" Background="Transparent" BorderThickness="0" Padding="0" VerticalContentAlignment="Center" AutomationProperties.Name="ID υπολογιστή"/></StackPanel>
       <Border Name="RemoteDivider" Height="1" Margin="0,2,0,0"/>
       <Grid Height="56">
        <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
        <Label Target="{Binding ElementName=PeerPassword}" Content="Κωδικός" FontSize="13" Padding="0" VerticalAlignment="Center"/>
        <PasswordBox Name="PeerPassword" Grid.Column="1" Height="44" MinHeight="44" MaxLength="256" Padding="12,0,8,0" Background="Transparent" BorderThickness="0" VerticalContentAlignment="Center" AutomationProperties.Name="Κωδικός πρόσβασης"/>
        <TextBox Name="PeerPasswordVisible" Grid.Column="1" Height="44" MinHeight="44" Visibility="Collapsed" MaxLength="256" Padding="12,0,8,0" Background="Transparent" BorderThickness="0" IsUndoEnabled="False" VerticalContentAlignment="Center" AutomationProperties.Name="Ορατός κωδικός"/>
        <Button Name="PasswordEye" Grid.Column="2" Width="36" Height="36" MinHeight="0" Padding="0" VerticalAlignment="Center" HorizontalContentAlignment="Center" Background="Transparent" BorderThickness="0">
         <Grid Width="22" Height="22"><Path Stroke="#AEAEB2" StrokeThickness="1.6" Data="M1,11 Q11,-3 21,11 Q11,25 1,11 Z"/><Ellipse Stroke="#AEAEB2" StrokeThickness="1.6" Width="6" Height="6"/><Path Name="EyeSlash" Stroke="#AEAEB2" StrokeThickness="2" Data="M3,3 L19,19"/></Grid>
        </Button>
       </Grid>
       <TextBlock Name="PasswordError" Foreground="#FF453A" Visibility="Collapsed" FontSize="13" FontWeight="SemiBold" TextWrapping="Wrap" Margin="0,0,0,8" AutomationProperties.LiveSetting="Assertive"/>
      </StackPanel>
     </Border>
     <Button Name="Connect" Height="48" FontSize="15" Foreground="#FFFFFF" HorizontalContentAlignment="Center" BorderThickness="0" FontWeight="SemiBold" Margin="0,14,0,0"/>
    </StackPanel></Border>
   </Grid>
  </Grid>
 </ScrollViewer>
 <Border Name="HomeFooter" Grid.Row="2" BorderThickness="0,1,0,0" Padding="24,0" MinHeight="52"><Grid VerticalAlignment="Center"><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
  <Border Name="FooterBrand" BorderThickness="0" Padding="0"><StackPanel Orientation="Horizontal" VerticalAlignment="Center"><ContentControl Name="FooterLogo" Width="0" Height="0" Visibility="Collapsed"/><TextBlock Text="Κρυπτογραφημένη σύνδεση" FontSize="13" VerticalAlignment="Center"/></StackPanel></Border>
  <TextBlock Name="UpdateStatus" Grid.Column="1" TextWrapping="Wrap" FontSize="12" Margin="18,0,12,0" VerticalAlignment="Center" AutomationProperties.LiveSetting="Polite"/>
  <Border Name="ReleaseGlow" Grid.Column="2" Visibility="Collapsed" CornerRadius="10" BorderThickness="1" BorderBrush="#0A84FF" Margin="-1" IsHitTestVisible="False"/>
  <Button Name="Update" Grid.Column="2" Height="36" MinHeight="36" FontSize="13" Padding="12,0" Margin="0,0,8,0"/>
  <Border Name="ReleaseBadge" Grid.Column="2" Visibility="Collapsed" HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,-4,4,0" IsHitTestVisible="False" Background="#0A84FF" BorderBrush="#1C1C1E" BorderThickness="2" Height="10" Width="10" CornerRadius="5"/>
  <TextBlock Name="Version" Grid.Column="3" VerticalAlignment="Center" FontSize="13" Margin="0,0,12,0"/>
  <Button Name="Exit" Height="36" MinHeight="36" Grid.Column="4" FontSize="13" Padding="14,0"/>
  <ProgressBar Name="Download" Grid.Row="1" Grid.ColumnSpan="5" Height="3" Foreground="#0A84FF" Margin="0,6,0,0"/>
 </Grid></Border>
 <Grid Name="UpdateOverlay" Grid.RowSpan="3" Panel.ZIndex="100" Background="#99F4F7FB" Visibility="Collapsed" Focusable="True" KeyboardNavigation.TabNavigation="Cycle" AutomationProperties.Name="Ενημέρωση FlameDesk">
  <Border Name="UpdateShadow" Background="#FFFFFF" CornerRadius="18" MaxWidth="460" VerticalAlignment="Center" Height="{Binding ActualHeight,ElementName=UpdateDialog}" Margin="24" IsHitTestVisible="False"><Border.Effect><DropShadowEffect Color="#1D1D1F" BlurRadius="28" ShadowDepth="8" Opacity=".12"/></Border.Effect></Border>
  <Border Name="UpdateDialog" MaxWidth="460" Margin="24" Padding="28" HorizontalAlignment="Stretch" VerticalAlignment="Center" CornerRadius="18" BorderThickness="1" BorderBrush="#E6E8EE" Background="#FFFFFF"><Border.RenderTransform><TranslateTransform/></Border.RenderTransform>

   <StackPanel>
    <Grid Name="UpdateEmblem" Width="72" Height="72" HorizontalAlignment="Center"><Viewbox><Grid Width="72" Height="72">
     <Ellipse Name="OverlayRing" Stroke="#E5E5EA" StrokeThickness="2" Margin="4"/>
     <Path Name="UpdateSpinner" Data="M 36,4 A 32,32 0 0 1 68,36" Stroke="#0A84FF" StrokeThickness="3" StrokeStartLineCap="Round" StrokeEndLineCap="Round" RenderTransformOrigin=".5,.5"><Path.RenderTransform><RotateTransform/></Path.RenderTransform></Path>
     <ContentControl Name="OverlayGlyph" HorizontalAlignment="Center" VerticalAlignment="Center"/>
    </Grid></Viewbox></Grid>
    <StackPanel Name="UpdateDetails"><TextBlock Name="OverlayTitle" Text="Ενημέρωση FlameDesk" TextAlignment="Center" TextWrapping="Wrap" FontSize="23" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,18,0,8"/>
    <TextBlock Name="OverlayMessage" TextAlignment="Center" TextWrapping="Wrap" FontSize="14" Foreground="#6E6E73" MinHeight="40" AutomationProperties.LiveSetting="Polite"/>
    <TextBlock Name="OverlayPercent" TextAlignment="Center" FontSize="24" FontWeight="SemiBold" Margin="0,8,0,14"/>
    <ProgressBar Name="OverlayProgress" Height="5" Background="#E5E5EA" Foreground="#0A84FF" AutomationProperties.Name="Πρόοδος ενημέρωσης"/>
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
