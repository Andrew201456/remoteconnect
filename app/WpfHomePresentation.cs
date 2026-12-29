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
    bool disposed,pulseActive,updateSession,updateResult;
    int overlayRevision,lastOverlayStage=-1;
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
    Action? updateState,copyState,maskPassword;
    internal void RefreshUpdateIndicator()=>updateState?.Invoke();
    internal void RefreshCopyIndicator()=>copyState?.Invoke();
    internal void SetPeerPresence(bool? online){
        if(disposed)return;
        peerPresenceBadge.Visibility=online.HasValue?W.Visibility.Visible:W.Visibility.Collapsed;
        var text=Find<C.TextBlock>("PeerPresence");
        text.Text=online==true?"●  Διαθέσιμος":online==false?"●  Μη διαθέσιμος":"";
        text.Foreground=WpfDesign.Brush(online==true?"#30D158":"#FF453A");
        peerPresenceBadge.Background=WpfDesign.Brush("#00000000");
        peerPresenceBadge.BorderBrush=WpfDesign.Brush("#00000000");
    }
    internal W.FrameworkElement View=>root;
    internal WpfHomePresentation(F.Control container,F.Control native,F.TextBox own,F.TextBox peer,F.TextBox secret,
        F.Button copy,F.Button connect,F.Button settings,F.Button history,F.Button update,F.Button exit,
        F.Button stop,F.Button resume,F.Button retry,F.Label status,F.Label updateProgress,F.Control connecting,Action<C.Button> showHistory)
    {
        root=(C.Grid)W.Markup.XamlReader.Parse(Layout);WpfDesign.Install(root);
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
        Find<C.Button>("Connect").SetResourceReference(C.Control.BackgroundProperty,"HomeAccent");
        copyState=()=>{
            var copyButton=Find<C.Button>("Copy");
            copyButton.Content=WpfDesign.Label("",copy is ActionButton {Glyph:ButtonGlyph.Check}?"check":"copy");
            if(copyButton.Content is W.DependencyObject copyVisual)WpfDesign.Ink(copyVisual,Appearance.InkHex);
        };
        BindButton(settings,"Settings","settings");BindButton(update,"Update","refresh","Έλεγχος νέων εκδόσεων");BindButton(exit,"Exit","exit");
        BindButton(stop,"Stop","pause");BindButton(resume,"Resume","resume");BindButton(retry,"Retry","refresh");
        var historyAction=Find<C.Button>("History");historyAction.Content=WpfDesign.Label("Ιστορικό","history");
        historyAction.Click+=(_,_)=>showHistory(historyAction);
        Observe(history,()=>historyAction.IsEnabled=history.Enabled);
        Find<C.TextBlock>("Version").Text="v"+Updater.Current.ToString(3);
        void SyncStatus(){
            bool online=status.Text.StartsWith("Online",StringComparison.Ordinal);
            bool active=status.Text.StartsWith("Ενεργή",StringComparison.Ordinal);
            var color=WpfDesign.Brush(online||active?"#30D158":"#98989D");
            Find<C.TextBlock>("ConnectionStatus").Text=connecting.Visible?"Σύνδεση":status.Text;
            Find<System.Windows.Shapes.Ellipse>("StatusDot").Fill=color;
            Find<System.Windows.Shapes.Ellipse>("HeaderStatusDot").Fill=color;
            var headerStatus=Find<C.TextBlock>("HeaderStatus");
            headerStatus.Text=connecting.Visible?"Σύνδεση":active?"Σε σύνδεση":online?"Online":"Σε αναμονή";
            headerStatus.Foreground=WpfDesign.Brush(online||active?"#30D158":"#98989D");
            SetOnlinePulse(online&&!connecting.Visible);
            Find<C.ProgressBar>("Connecting").Visibility=connecting.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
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
        Appearance.Changed+=OnAppearance;
        release.Add(()=>Appearance.Changed-=OnAppearance);
    }
    void OnAppearance(){if(!disposed)root.Dispatcher.Invoke(PaintMac);}
    void PaintMac(){
        bool light=Appearance.Light;
        root.Background=light?(M.Brush)root.FindResource("HomeBackdrop"):new M.LinearGradientBrush(
            (M.Color)M.ColorConverter.ConvertFromString("#242428"),(M.Color)M.ColorConverter.ConvertFromString("#1A1A1C"),new W.Point(0,0),new W.Point(1,1));
        root.SetValue(C.TextBlock.ForegroundProperty,WpfDesign.Brush(Appearance.InkHex));
        Find<C.TextBlock>("BrandTitle").Foreground=WpfDesign.Brush(Appearance.InkHex);
        Find<C.TextBox>("DeviceId").Foreground=WpfDesign.Brush(Appearance.InkHex);
        Find<C.TextBox>("DeviceId").Background=M.Brushes.Transparent;
        if(W.LogicalTreeHelper.GetParent(Find<C.TextBox>("DeviceId")) is C.Grid idRow&&W.LogicalTreeHelper.GetParent(idRow) is C.Border idFrame){
            idFrame.Background=WpfDesign.Brush(Appearance.FieldHex);idFrame.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        }
        Find<C.Border>("HomeFooter").Background=WpfDesign.Brush(Appearance.FooterHex);
        Find<C.Border>("HomeFooter").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        Find<C.Border>("FooterBrand").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        foreach(var name in new[]{"History","Settings","Update","Exit"}){
            var action=Find<C.Button>(name);
            action.Background=WpfDesign.Brush(Appearance.CardHex);
            action.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
            action.Foreground=WpfDesign.Brush(Appearance.InkHex);
            if(action.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
        }
        if(Find<C.Button>("Copy").Content is W.DependencyObject copy)WpfDesign.Ink(copy,Appearance.InkHex);
        if(W.LogicalTreeHelper.GetParent(Find<C.TextBlock>("Version")) is C.Border versionHost){
            versionHost.Background=WpfDesign.Brush(Appearance.CardHex);versionHost.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        }
        Find<C.TextBlock>("Version").Foreground=WpfDesign.Brush(Appearance.MutedHex);
        Find<C.Border>("UpdateDialog").Background=WpfDesign.Brush(Appearance.CardHex);
        Find<C.Border>("UpdateDialog").BorderBrush=WpfDesign.Brush(Appearance.LineHex);
        Find<C.TextBlock>("OverlayTitle").Foreground=WpfDesign.Brush(Appearance.InkHex);
        Find<C.TextBlock>("OverlayMessage").Foreground=WpfDesign.Brush(Appearance.MutedHex);
        Find<C.Grid>("UpdateOverlay").Background=WpfDesign.Brush(light?"#99F4F7FB":"#CC121214");
        foreach(var label in Walk(root).OfType<C.Label>())label.Foreground=WpfDesign.Brush(Appearance.InkHex);
        foreach(var block in Walk(root).OfType<C.TextBlock>()){
            if(InsideButton(block))continue;
            if(block.Name is "PeerPresence" or "PasswordError" or "OverlayPercent" or "HeaderStatus" or "ConnectionStatus")continue;
            if(block.Name.StartsWith("UpdateStep",StringComparison.Ordinal))continue;
            if(block.Foreground is not M.SolidColorBrush paint)continue;
            if(paint.Color.R==10&&paint.Color.G==132)continue;
            if(paint.Color==M.Color.FromRgb(48,209,88)||paint.Color==M.Color.FromRgb(255,69,58))continue;
            block.Foreground=WpfDesign.Brush(block.FontWeight==W.FontWeights.SemiBold||block.FontSize>=18?Appearance.InkHex:Appearance.MutedHex);
        }
        var arrow=Find<C.StackPanel>("LinkArrow");
        if(arrow.Children[0] is System.Windows.Shapes.Rectangle left)left.Fill=WpfDesign.Brush(light?"#C7D2E2":"#3A3A3C");
        if(arrow.Children[2] is System.Windows.Shapes.Rectangle right)right.Fill=WpfDesign.Brush(light?"#C7D2E2":"#3A3A3C");
        if(arrow.Children[1] is C.Border hub){hub.Background=WpfDesign.Brush(light?"#E8F2FF":"#1C3A5A");hub.BorderBrush=WpfDesign.Brush("#0A84FF");}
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
    internal void InstallWindowActions(F.Form? window){
        var controls=Find<C.StackPanel>("WindowActions");
        // Test harnesses and embedded previews do not own a native main frame.
        if(window is not RemoteForm){controls.Visibility=W.Visibility.Collapsed;return;}
        EventHandler hidePassword=(_,_)=>maskPassword?.Invoke();
        window.Deactivate+=hidePassword;release.Add(()=>window.Deactivate-=hidePassword);
        controls.Visibility=W.Visibility.Visible;
        var minimize=Find<C.Button>("WindowMinimize");var maximize=Find<C.Button>("WindowMaximize");var close=Find<C.Button>("WindowClose");
        close.Background=WpfDesign.Brush("#FF5F57");minimize.Background=WpfDesign.Brush("#FFBD2E");maximize.Background=WpfDesign.Brush("#28C840");
        close.Content=minimize.Content=maximize.Content=null;
        void SyncWindow(){
            bool restored=window.WindowState!=F.FormWindowState.Maximized;
            maximize.ToolTip=restored?"Μεγιστοποίηση":"Επαναφορά";
            W.Automation.AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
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
        bool stack=StackCards(root.ActualWidth);
        bool roomy=!stack&&root.ActualHeight>=720;
        C.Grid.SetColumn(remote,stack?0:1);C.Grid.SetRow(remote,0);C.Grid.SetRow(local,stack?1:0);
        local.Margin=new W.Thickness(0,stack?16:0,stack?0:12,0);
        remote.Margin=new W.Thickness(stack?0:12,0,0,0);
        cards.ColumnDefinitions[0].Width=new W.GridLength(1,W.GridUnitType.Star);
        cards.ColumnDefinitions[1].Width=stack?new W.GridLength(0):new W.GridLength(1,W.GridUnitType.Star);
        Find<C.StackPanel>("Introduction").Visibility=W.Visibility.Collapsed;
        Find<C.Border>("HeaderBadge").Visibility=W.Visibility.Collapsed;
        Find<C.Grid>("HomeHeader").Margin=new W.Thickness(stack?16:22,12,16,6);
        Find<C.ScrollViewer>("WorkspaceScroll").Padding=new W.Thickness(stack?16:28,roomy?6:2,stack?16:28,8);
        local.Padding=remote.Padding=new W.Thickness(stack?8:4,0,stack?8:4,0);
        Find<C.StackPanel>("RemoteHeading").Margin=new W.Thickness(0,0,0,stack?6:8);
        Find<C.Button>("Connect").Margin=new W.Thickness(0,stack?10:14,0,0);
        Find<C.Button>("Connect").Height=stack?44:48;
        Find<C.TextBlock>("BrandSubtitle").Visibility=W.Visibility.Collapsed;
        Find<C.TextBlock>("BrandTitle").FontSize=20;
        Find<C.StackPanel>("LinkArrow").Visibility=stack?W.Visibility.Collapsed:W.Visibility.Visible;
        Find<C.StackPanel>("Introduction").Margin=new W.Thickness(0);
        foreach(var name in new[]{"LocalTitle","RemoteTitle"})Find<C.TextBlock>(name).FontSize=stack?18:20;
        foreach(var name in new[]{"LocalIcon","RemoteIcon"}){
            var badge=(C.Border)Find<C.ContentControl>(name).Parent;
            badge.Width=stack?72:roomy?128:108;badge.Height=stack?52:roomy?92:76;badge.Padding=new W.Thickness(0);badge.BorderThickness=new W.Thickness(0);
            var glyph=(W.FrameworkElement)Find<C.ContentControl>(name).Content;glyph.Margin=new W.Thickness(0);glyph.Width=badge.Width;glyph.Height=badge.Height;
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
        Observe(source,()=>{button.Content=WpfDesign.Label(name=="Update"?ReleaseCaption:caption??source.Text,icon);button.IsEnabled=source.Enabled;
            if(button.Content is W.DependencyObject visual)WpfDesign.Ink(visual,name=="Connect"?"#FFFFFF":Appearance.InkHex);
            button.Visibility=source.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            W.Automation.AutomationProperties.SetName(button,source.AccessibleName??source.Text);
            if(name is "Settings")ArrangeHeaderActions();});
    }
    void Observe(F.Control source,Action sync){
        void Update(object? sender,EventArgs e){if(!disposed)sync();}
        source.TextChanged+=Update;source.EnabledChanged+=Update;source.VisibleChanged+=Update;
        release.Add(()=>{source.TextChanged-=Update;source.EnabledChanged-=Update;source.VisibleChanged-=Update;});sync();
    }
    public void Dispose(){if(disposed)return;SetOnlinePulse(false);overlayRevision++;Find<W.FrameworkElement>("UpdateSpinner").RenderTransform.BeginAnimation(M.RotateTransform.AngleProperty,null);disposed=true;foreach(var action in release)action();release.Clear();updateState=copyState=null;if(!host.IsDisposed){host.Child=null;host.Dispose();}}
    static C.Viewbox DeviceArt(bool monitor){
        var art=new C.Grid{Width=140,Height=100};
        var wash=new M.LinearGradientBrush{StartPoint=new W.Point(0,0),EndPoint=new W.Point(1,1)};
        wash.GradientStops.Add(new M.GradientStop(monitor?(M.Color)M.ColorConverter.ConvertFromString("#FF9F5A"):(M.Color)M.ColorConverter.ConvertFromString("#5AC8FA"),0));
        wash.GradientStops.Add(new M.GradientStop(monitor?(M.Color)M.ColorConverter.ConvertFromString("#BF5AF2"):(M.Color)M.ColorConverter.ConvertFromString("#0A84FF"),1));
        art.Children.Add(new C.Border{
            Width=monitor?112:108,Height=monitor?66:60,CornerRadius=new W.CornerRadius(8),Background=WpfDesign.Brush("#1D1D1F"),Padding=new W.Thickness(3),
            HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(0,monitor?0:8,0,0),
            Child=new C.Border{CornerRadius=new W.CornerRadius(5),Background=wash}});
        if(monitor){
            art.Children.Add(new C.Border{Width=8,Height=12,Background=WpfDesign.Brush("#C7C7CC"),VerticalAlignment=W.VerticalAlignment.Bottom,Margin=new W.Thickness(0,0,0,8)});
            art.Children.Add(new C.Border{Width=40,Height=5,CornerRadius=new W.CornerRadius(2),Background=WpfDesign.Brush("#D1D1D6"),VerticalAlignment=W.VerticalAlignment.Bottom,Margin=new W.Thickness(0,0,0,3)});
        }else art.Children.Add(new C.Border{Width=122,Height=7,CornerRadius=new W.CornerRadius(1,1,5,5),Background=WpfDesign.Brush("#D8D8DE"),VerticalAlignment=W.VerticalAlignment.Bottom,Margin=new W.Thickness(0,0,0,12)});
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
  <Grid Name="HomeHeader" Margin="22,12,16,4"><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
   <StackPanel Name="WindowActions" Visibility="Collapsed" Orientation="Horizontal" VerticalAlignment="Center" HorizontalAlignment="Left">
    <Button Name="WindowClose" Width="14" Height="14" MinHeight="14" Padding="0" Margin="0,0,8,0" BorderThickness="0" ToolTip="Κλείσιμο" AutomationProperties.Name="Κλείσιμο"/>
    <Button Name="WindowMinimize" Width="14" Height="14" MinHeight="14" Padding="0" Margin="0,0,8,0" BorderThickness="0" ToolTip="Ελαχιστοποίηση" AutomationProperties.Name="Ελαχιστοποίηση"/>
    <Button Name="WindowMaximize" Width="14" Height="14" MinHeight="14" Padding="0" BorderThickness="0"/>
   </StackPanel>
   <StackPanel Grid.Column="1" Orientation="Horizontal" HorizontalAlignment="Center" VerticalAlignment="Center"><ContentControl Name="BrandIcon" Margin="0,0,8,0" VerticalAlignment="Center"/><TextBlock Name="BrandTitle" Text="FlameDesk" FontSize="20" FontWeight="SemiBold" VerticalAlignment="Center"/><TextBlock Name="BrandSubtitle" Foreground="#8E8E93" FontSize="12" Margin="8,0,0,0" VerticalAlignment="Center"/></StackPanel>
   <StackPanel Grid.Column="2" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center">
    <Border Name="HeaderBadge" Visibility="Collapsed" MinHeight="28" BorderBrush="#E5E5EA" BorderThickness="1" Background="#FFFFFF" CornerRadius="14" Padding="10,4" Margin="0,0,8,0" VerticalAlignment="Center"><StackPanel Orientation="Horizontal"><Grid Width="18" Height="18" VerticalAlignment="Center" Margin="0,0,6,0"><Ellipse Name="HeaderStatusHalo" Width="14" Height="14" HorizontalAlignment="Center" VerticalAlignment="Center" Stroke="#0A84FF" StrokeThickness="1.2" Opacity="0" RenderTransformOrigin=".5,.5"><Ellipse.RenderTransform><ScaleTransform/></Ellipse.RenderTransform></Ellipse><Ellipse Name="HeaderStatusDot" Width="7" Height="7" HorizontalAlignment="Center" VerticalAlignment="Center"/></Grid><TextBlock Name="HeaderStatus" FontSize="12" Foreground="#1D1D1F"/></StackPanel></Border>
    <Button Name="History" Margin="0,0,8,0" VerticalAlignment="Center"/>
    <Button Name="Settings" VerticalAlignment="Center" Background="#FFFFFF" BorderBrush="#E5E5EA"/>
   </StackPanel>
  </Grid>
 </Border>
 <ScrollViewer Name="WorkspaceScroll" Grid.Row="1" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" Padding="30,16,30,24">
  <Grid MaxWidth="1440" VerticalAlignment="Center"><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
   <StackPanel Name="Introduction" Margin="0,4,0,18"><TextBlock Text="ΣΥΝΔΕΣΗ" FontSize="11" FontWeight="SemiBold" Foreground="#0A84FF" Margin="0,0,0,6"/><TextBlock Name="IntroTitle" Text="Έτοιμος για σύνδεση." FontSize="28" FontWeight="SemiBold"/><TextBlock Text="Μοιράσου το ID σου ή συνδέσου σε έναν άλλο υπολογιστή." Foreground="#98989D" FontSize="14" Margin="0,6,0,0" TextWrapping="Wrap"/></StackPanel>
   <Grid Name="Cards" Grid.Row="1"><Grid.ColumnDefinitions><ColumnDefinition Width=".95*"/><ColumnDefinition Width="1.05*"/></Grid.ColumnDefinitions><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
    <Border Grid.Row="{Binding Path=(Grid.Row),ElementName=LocalCard}" Grid.Column="{Binding Path=(Grid.Column),ElementName=LocalCard}" Margin="{Binding Margin,ElementName=LocalCard}" Opacity="{Binding Opacity,ElementName=LocalCard}" Background="#00000000" CornerRadius="16" IsHitTestVisible="False"/>
    <Border Name="LocalCard"><Grid><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
     <StackPanel HorizontalAlignment="Center"><Border Style="{DynamicResource IconBadge}" HorizontalAlignment="Center"><ContentControl Name="LocalIcon"/></Border><TextBlock Name="LocalTitle" Text="Αυτός ο υπολογιστής" FontSize="20" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,8,0,0"/><TextBlock Name="DeviceName" Text="Αυτός ο υπολογιστής" Foreground="#8E8E93" FontSize="13" HorizontalAlignment="Center" Margin="0,2,0,0"/></StackPanel>
     <StackPanel Grid.Row="1" Margin="0,16,0,0"><TextBlock Text="Το ID μου" FontSize="13" FontWeight="SemiBold" Margin="0,0,0,7"/>
      <Border CornerRadius="12" BorderBrush="#E5E5EA" BorderThickness="1" Background="#F2F4F8"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions><TextBox Name="DeviceId" Height="52" MinHeight="0" FontSize="22" FontWeight="SemiBold" Foreground="#1D1D1F" Background="Transparent" BorderThickness="0" Padding="14,6" VerticalContentAlignment="Center" AutomationProperties.Name="Το ID μου"/><Button Name="Copy" Grid.Column="1" Width="40" Height="40" MinHeight="0" VerticalAlignment="Center" HorizontalContentAlignment="Center" Margin="0,0,6,0" Padding="0" Background="Transparent" BorderThickness="0" ToolTip="Αντιγραφή του ID"/></Grid></Border>
     </StackPanel>
     <StackPanel Grid.Row="2" Margin="0,12,0,0"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions><Grid Width="16" Height="16" VerticalAlignment="Center" Margin="0,0,8,0"><Ellipse Name="StatusHalo" Width="14" Height="14" HorizontalAlignment="Center" VerticalAlignment="Center" Stroke="#30D158" StrokeThickness="1" Opacity="0" RenderTransformOrigin=".5,.5"><Ellipse.RenderTransform><ScaleTransform/></Ellipse.RenderTransform></Ellipse><Ellipse Name="StatusDot" Width="7" Height="7" HorizontalAlignment="Center" VerticalAlignment="Center"/></Grid><TextBlock Name="ConnectionStatus" Grid.Column="1" FontSize="13" Foreground="#6E6E73" TextWrapping="Wrap" AutomationProperties.LiveSetting="Polite"/></Grid><ProgressBar Name="Connecting" Height="3" Margin="0,8,0,0" IsIndeterminate="True" Background="#E5E5EA" Foreground="#0A84FF"/>
      <WrapPanel><Button Name="Stop" Margin="0,8,8,0"/><Button Name="Resume" Margin="0,8,8,0"/><Button Name="Retry" Margin="0,8,0,0"/></WrapPanel>
     </StackPanel>
    </Grid></Border>
    <Border Grid.Row="{Binding Path=(Grid.Row),ElementName=RemoteCard}" Grid.Column="{Binding Path=(Grid.Column),ElementName=RemoteCard}" Margin="{Binding Margin,ElementName=RemoteCard}" Opacity="{Binding Opacity,ElementName=RemoteCard}" Background="#00000000" CornerRadius="16" IsHitTestVisible="False"/>
    <StackPanel Name="LinkArrow" Grid.ColumnSpan="2" Orientation="Horizontal" HorizontalAlignment="Center" VerticalAlignment="Top" Margin="0,34,0,0" IsHitTestVisible="False">
     <Rectangle Width="28" Height="2" Fill="#C7D2E2" VerticalAlignment="Center" Margin="0,0,6,0"/><Border Width="28" Height="28" CornerRadius="14" Background="#E8F2FF" BorderBrush="#0A84FF" BorderThickness="1"><TextBlock Text="→" Foreground="#0A84FF" FontSize="14" HorizontalAlignment="Center" VerticalAlignment="Center"/></Border><Rectangle Width="28" Height="2" Fill="#C7D2E2" VerticalAlignment="Center" Margin="6,0,0,0"/>
    </StackPanel>
    <Border Name="RemoteCard" Grid.Column="1"><StackPanel>
     <StackPanel Name="RemoteHeading" HorizontalAlignment="Center"><Border Style="{DynamicResource IconBadge}" HorizontalAlignment="Center"><ContentControl Name="RemoteIcon"/></Border><TextBlock Name="RemoteTitle" Text="Συνεργάτης" FontSize="20" FontWeight="SemiBold" HorizontalAlignment="Center" Margin="0,8,0,0"/><Border Name="PeerPresenceBadge" HorizontalAlignment="Center" Margin="0,4,0,0" Padding="0" BorderThickness="0" Visibility="Collapsed" Background="Transparent"><TextBlock Name="PeerPresence" FontSize="13" FontWeight="SemiBold" Foreground="#30D158"/></Border></StackPanel>
     <Label Target="{Binding ElementName=PeerId}" Content="ID συνεργάτη" Foreground="#1D1D1F" FontSize="13" FontWeight="SemiBold" Padding="0,12,0,7"/>
     <TextBox Name="PeerId" AutomationProperties.Name="ID υπολογιστή"/>
     <Label Target="{Binding ElementName=PeerPassword}" Content="Κωδικός" Foreground="#1D1D1F" FontSize="13" FontWeight="SemiBold" Padding="0,12,0,7"/>
     <Grid>
      <PasswordBox Name="PeerPassword" MaxLength="256" Padding="14,10,52,10" AutomationProperties.Name="Κωδικός πρόσβασης"/>
      <TextBox Name="PeerPasswordVisible" Visibility="Collapsed" MaxLength="256" Padding="14,10,52,10" IsUndoEnabled="False" AutomationProperties.Name="Ορατός κωδικός"/>
      <Button Name="PasswordEye" Width="38" Height="36" MinHeight="0" Padding="0" HorizontalAlignment="Right" VerticalAlignment="Center" HorizontalContentAlignment="Center" Margin="0,0,6,0" Background="Transparent" BorderThickness="0">
       <Grid Width="22" Height="22"><Path Stroke="#AEAEB2" StrokeThickness="1.6" Data="M1,11 Q11,-3 21,11 Q11,25 1,11 Z"/><Ellipse Stroke="#AEAEB2" StrokeThickness="1.6" Width="6" Height="6"/><Path Name="EyeSlash" Stroke="#AEAEB2" StrokeThickness="2" Data="M3,3 L19,19"/></Grid>
      </Button>
     </Grid>
     <TextBlock Name="PasswordError" Foreground="#FF453A" Visibility="Collapsed" FontSize="13" FontWeight="SemiBold" TextWrapping="Wrap" Margin="0,7,0,0" AutomationProperties.LiveSetting="Assertive"/>
     <Button Name="Connect" Height="46" FontSize="15" Foreground="#FFFFFF" HorizontalContentAlignment="Center" BorderBrush="#0A84FF" FontWeight="SemiBold" Margin="0,18,0,0"/>
    </StackPanel></Border>
   </Grid>
  </Grid>
 </ScrollViewer>
 <Border Name="HomeFooter" Grid.Row="2" BorderBrush="#E6E8EE" BorderThickness="0,1,0,0" Background="#F7F8FC" Padding="22,10"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
  <Border Name="FooterBrand" BorderBrush="#E6E8EE" BorderThickness="0,0,1,0" Padding="0,0,18,0"><StackPanel Orientation="Horizontal" VerticalAlignment="Center"><ContentControl Name="FooterLogo" Margin="0,0,8,0"/><TextBlock Text="Κρυπτογραφημένη σύνδεση" FontSize="13" Foreground="#6E6E73" VerticalAlignment="Center"/></StackPanel></Border>
  <TextBlock Name="UpdateStatus" Grid.Column="1" TextWrapping="Wrap" FontSize="12" Foreground="#6E6E73" Margin="18,0,12,0" VerticalAlignment="Center" AutomationProperties.LiveSetting="Polite"/>
  <Border Name="ReleaseGlow" Grid.Column="2" Visibility="Collapsed" CornerRadius="13" BorderThickness="2" BorderBrush="#0A84FF" Margin="-2" IsHitTestVisible="False"><Border.Effect><DropShadowEffect Color="#0A84FF" ShadowDepth="0" BlurRadius="12" Opacity=".35"/></Border.Effect></Border>
  <Button Name="Update" Grid.Column="2" Height="36" FontSize="13" Padding="14,6" Background="#FFFFFF" BorderBrush="#E5E5EA"/>
  <Border Name="ReleaseBadge" Grid.Column="2" Visibility="Collapsed" HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,-4,-4,0" IsHitTestVisible="False" Background="#0A84FF" BorderBrush="#F7F8FC" BorderThickness="2" Height="13" Width="13" CornerRadius="7"/>
  <Border Grid.Column="3" Background="#FFFFFF" BorderBrush="#E5E5EA" BorderThickness="1" CornerRadius="10" Height="36" Padding="10,0" VerticalAlignment="Center" Margin="12,0,12,0"><TextBlock Name="Version" VerticalAlignment="Center" Foreground="#6E6E73" FontSize="12"/></Border>
  <Button Name="Exit" Height="36" Grid.Column="4" Background="#FFFFFF" BorderBrush="#E5E5EA" Foreground="#1D1D1F" FontSize="13" Padding="12,6"/>
  <ProgressBar Name="Download" Grid.Row="2" Grid.ColumnSpan="5" Height="3" Foreground="#0A84FF" Background="#E5E5EA" Margin="0,7,0,0"/>
 </Grid></Border>
 <Grid Name="UpdateOverlay" Grid.RowSpan="3" Panel.ZIndex="100" Background="#99F4F7FB" Visibility="Collapsed" Focusable="True" KeyboardNavigation.TabNavigation="Cycle" AutomationProperties.Name="Ενημέρωση FlameDesk">
  <Border Background="#FFFFFF" CornerRadius="18" MaxWidth="460" VerticalAlignment="Center" Height="{Binding ActualHeight,ElementName=UpdateDialog}" Margin="24" IsHitTestVisible="False"><Border.Effect><DropShadowEffect Color="#1D1D1F" BlurRadius="28" ShadowDepth="8" Opacity=".12"/></Border.Effect></Border>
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
