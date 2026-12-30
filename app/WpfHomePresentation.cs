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
    bool disposed,updateSession,updateResult,connectHooked,barHooked,sizingConnect;
    int overlayRevision,lastOverlayStage=-1;
    double connectTravel=-1;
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
        var badge=Find<C.StackPanel>("PeerPresenceBadge");
        badge.Visibility=online.HasValue?W.Visibility.Visible:W.Visibility.Collapsed;
        Find<C.TextBlock>("PeerPresence").Text=online==true?"Διαθέσιμος":online==false?"Μη διαθέσιμος":"";
        Find<System.Windows.Shapes.Ellipse>("PeerPresenceDot").Fill=WpfDesign.Brush(online==true?"#29EFC0":"#FF655B");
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
        var id=Find<C.TextBox>("PeerId");
        id.TextChanged+=(_,_)=>{
            Find<C.TextBlock>("PeerHint").Visibility=id.Text.Length==0?W.Visibility.Visible:W.Visibility.Collapsed;
            SetPeerPresence(null);
        };
        BindText(own,Find<C.TextBox>("DeviceId"));
        BindText(peer,id);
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
        var historyAction=Find<C.Button>("History");
        historyAction.Content=Mark("history",26);
        historyAction.Click+=(_,_)=>showHistory(historyAction);
        Observe(history,()=>historyAction.IsEnabled=history.Enabled);
        void SyncStatus(){
            bool online=status.Text.StartsWith("Online",StringComparison.Ordinal);
            bool active=status.Text.StartsWith("Ενεργή",StringComparison.Ordinal);
            var stateText=Find<C.TextBlock>("ConnectionStatus");
            stateText.Text=connecting.Visible?"Σύνδεση":status.Text;
            Find<C.StackPanel>("LocalIdentity").ToolTip=Environment.MachineName+" · "+status.Text;
            Find<C.ProgressBar>("Connecting").Visibility=connecting.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            // Authentication can publish the same error to the native status and the field.
            // Keep the last inline text suppressed here even after the user starts editing.
            bool quiet=online||status.Text.Length==0||status.Text==error.Text
                ||status.Text.StartsWith("Πρόσβαση",StringComparison.Ordinal)
                ||status.Text.StartsWith("Εισερχόμενη",StringComparison.Ordinal)
                ||status.Text.StartsWith("Σύνδεση",StringComparison.Ordinal)
                ||status.Text.StartsWith("Ενεργοποίηση",StringComparison.Ordinal)
                ||status.Text.StartsWith("Αναμονή",StringComparison.Ordinal)
                ||status.Text.StartsWith("Έλεγχος",StringComparison.Ordinal);
            stateText.Visibility=connecting.Visible||quiet?W.Visibility.Collapsed:W.Visibility.Visible;
            stateText.Foreground=WpfDesign.Brush(active?Appearance.InkHex:"#F45454");
            PaintConnectCaption();
            SyncConnectMotion();
        }
        Observe(status,SyncStatus);Observe(connecting,SyncStatus);
        updateState=()=>{
            var text=Find<C.TextBlock>("UpdateStatus");text.Text=updateProgress.Text;
            bool completed=updateProgress.Text.StartsWith("Έχεις την τελευταία έκδοση",StringComparison.Ordinal);
            text.Visibility=updateProgress.Visible&&!completed?W.Visibility.Visible:W.Visibility.Collapsed;
            var progress=Find<C.ProgressBar>("Download");
            progress.Visibility=updateProgress.Visible&&update is ActionButton {ShowsUpdateProgress:true}?W.Visibility.Visible:W.Visibility.Collapsed;
            int? percent=(update as ActionButton)?.UpdatePercent;
            progress.IsIndeterminate=!percent.HasValue;progress.Value=percent??0;
            bool downloading=progress.Visibility==W.Visibility.Visible;
            SyncUpdateOverlay(downloading,updateProgress.Text,percent);
        };
        Find<C.Button>("Update").IsVisibleChanged+=(_,_)=>{if(!disposed)SyncGlow();};
        Observe(updateProgress,updateState);
        Find<C.Button>("OverlayDone").Click+=(_,_)=>DismissUpdateOverlay();
        Find<C.Grid>("UpdateOverlay").PreviewKeyDown+=(_,e)=>{
            if(e.Key==W.Input.Key.Escape&&updateResult){e.Handled=true;DismissUpdateOverlay();}
        };
        host=new ElementHost{Name="WpfHomeHost",Dock=F.DockStyle.Fill,Child=root,TabIndex=0,BackColor=Appearance.Canvas};
        // Native command state is covered by the WPF host. Tab traversal
        // belongs exclusively to WPF while that presentation is active.
        void DisableTabs(F.Control control){control.TabStop=false;foreach(F.Control child in control.Controls)DisableTabs(child);}
        DisableTabs(native);container.Controls.Add(host);host.BringToFront();
        root.SizeChanged+=(_,_)=>SizeWorkspace();
        SizeWorkspace();
        void SyncHint(){
            bool empty=revealed?plain.Text.Length==0:password.Password.Length==0;
            Find<C.TextBlock>("PasswordHint").Visibility=empty?W.Visibility.Visible:W.Visibility.Collapsed;
        }
        var editPeer=Find<C.Button>("EditPeer");
        editPeer.Content=Mark("pencil",21);
        editPeer.Click+=(_,_)=>{id.Focus();id.SelectAll();};
        var shell=Find<C.Border>("PasswordShell");
        shell.IsKeyboardFocusWithinChanged+=(_,_)=>PaintField();
        shell.MouseLeftButtonDown+=(_,e)=>{if(!e.Handled){FocusField();e.Handled=true;}};
        SyncHint();
        PaintHome();
        SyncConnectMotion(true);
        Appearance.Changed+=OnAppearance;
        release.Add(()=>Appearance.Changed-=OnAppearance);
    }
    void OnAppearance(){if(!disposed)root.Dispatcher.Invoke(PaintHome);}
    void SizeWorkspace(){
        // Scale the form and the pinned footer together in device-independent units.
        double scale=Math.Clamp(Math.Min(root.ActualWidth/820,root.ActualHeight/545),.9,1.2);
        if(root.ActualWidth>0)scale=Math.Min(scale,root.ActualWidth/670);
        var transform=new M.ScaleTransform(scale,scale);
        transform.Freeze();
        foreach(string name in new[]{"HomeBoard","FooterBody"})
            Find<C.StackPanel>(name).LayoutTransform=transform;
    }
    void PaintConnectCaption(){
        if(disposed||connectSource==null)return;
        var button=Find<C.Button>("Connect");
        bool joining=connectingState?.Visible==true;
        Find<C.TextBlock>("ConnectCaption").Text=joining?"Σύνδεση…":connectSource.Text;
        Find<System.Windows.Shapes.Path>("ConnectArrow").Visibility=joining?W.Visibility.Collapsed:W.Visibility.Visible;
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
    void PaintField(){
        var shell=Find<C.Border>("PasswordShell");
        shell.Background=WpfDesign.Brush(Appearance.Light?"#F4F7FA":"#1B2937");
        shell.BorderBrush=WpfDesign.Brush(shell.IsKeyboardFocusWithin?"#1688FF":Appearance.Light?"#B9C4CF":"#677584");
    }
    void PaintHome(){
        bool light=Appearance.Light;
        var ink=WpfDesign.Brush(light?"#162333":"#F7FAFD");
        var muted=WpfDesign.Brush(light?"#526476":"#ABB8C6");
        var line=WpfDesign.Brush(light?"#D6DEE5":"#495B69");
        var glyph=WpfDesign.Brush(light?"#425466":"#C5CFDB");
        root.Background=WpfDesign.Brush(light?"#FFFFFF":"#121E2B");
        host.BackColor=Appearance.Canvas;
        root.SetValue(C.TextBlock.ForegroundProperty,ink);
        Find<C.Border>("HomeFooter").BorderBrush=line;
        Find<C.Border>("CaptionRule").Background=line;
        Find<C.Border>("PeerDivider").Background=WpfDesign.Brush(light?"#B0BAC3":"#62717F");
        foreach(var name in new[]{"PeerId","DeviceId","PeerPassword","PeerPasswordVisible"})
            Find<C.Control>(name).Foreground=ink;
        foreach(var name in new[]{"PeerHint","PasswordHint","LocalIdCaption","PeerPresence","UpdateStatus"})
            Find<C.TextBlock>(name).Foreground=muted;
        foreach(var name in new[]{"Laptop","EyeOutline","EyeSlash","KeyIcon"})
            Find<System.Windows.Shapes.Path>(name).Stroke=glyph;
        PaintField();
        PaintThemeToggle();
        PaintCopyMark();
        foreach(var name in new[]{"History","Settings","EditPeer","Update","ThemeToggle"})
            if(Find<C.Button>(name).Content is W.DependencyObject visual)
                WpfDesign.Ink(visual,name=="EditPeer"?(light?"#425466":"#C5CFDB"):Appearance.InkHex);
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
        foreach(var name in new[]{"Stop","Resume","Retry"}){
            var action=Find<C.Button>(name);
            action.Background=WpfDesign.Brush(Appearance.CardHex);
            action.BorderBrush=WpfDesign.Brush(Appearance.LineHex);
            action.Foreground=WpfDesign.Brush(Appearance.InkHex);
            if(action.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
        }
        SyncConnectMotion();
    }
    void PaintThemeToggle(){
        if(disposed)return;
        bool light=Appearance.Light;
        var button=Find<C.Button>("ThemeToggle");
        string description=light?"Μετάβαση σε σκούρο θέμα":"Μετάβαση σε φωτεινό θέμα";
        button.ToolTip=description;
        W.Automation.AutomationProperties.SetName(button,description);
        button.Content=Mark(light?"moon":"sun",28);
        if(button.Content is W.DependencyObject visual)WpfDesign.Ink(visual,Appearance.InkHex);
    }
    internal void ShowPasswordError(string message){
        var error=Find<C.TextBlock>("PasswordError");
        var general=Find<C.TextBlock>("ConnectionStatus");
        if(general.Text==message)general.Visibility=W.Visibility.Collapsed;
        error.Text=message;
        error.Visibility=W.Visibility.Visible;
        maskPassword?.Invoke();
        var field=Find<C.PasswordBox>("PeerPassword");
        field.Focus();field.SelectAll();error.BringIntoView();
    }
    static C.Grid Mark(string icon,double size=23){
        var glyph=WpfDesign.Icon(icon,size);glyph.Margin=new W.Thickness(0);
        var row=new C.Grid();row.Children.Add(glyph);return row;
    }
    void PaintCopyMark(){
        if(disposed)return;
        var copyButton=Find<C.Button>("Copy");
        copyButton.Content=Mark(copySource is ActionButton {Glyph:ButtonGlyph.Check}?"check":"copy");
        if(copyButton.Content is W.DependencyObject visual)WpfDesign.Ink(visual,copySource is ActionButton {Glyph:ButtonGlyph.Check}?"#00B686":Appearance.InkHex);
    }
    F.Button? copySource;
    internal void ApplyCaptionInset(F.Form form){
        if(!disposed&&form is RemoteForm&&form.FormBorderStyle!=F.FormBorderStyle.None)
            WindowChrome.ApplyHomeCaption(form);
    }
    internal bool IsDragRegion(int screenX,int screenY)=>false; // The OS owns the entire title bar.
    // A transparent blue flame for the native title bar. The tray and installer keep their own icons.
    static readonly Lazy<System.Drawing.Icon> HomeIcon=new(()=>{
        using var bitmap=new System.Drawing.Bitmap(64,64);
        using(var g=System.Drawing.Graphics.FromImage(bitmap)){
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var flame=new System.Drawing.Drawing2D.GraphicsPath();
            flame.AddBezier(30,2,48,15,56,25,55,39);
            flame.AddBezier(55,39,54,67,10,69,9,38);
            flame.AddBezier(9,38,9,30,13,22,17,18);
            flame.AddBezier(17,18,17,24,20,28,23,29);
            flame.AddBezier(23,29,30,21,34,14,30,2);
            using var blue=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0,122,255));
            g.FillPath(blue,flame);
        }
        var handle=bitmap.GetHicon();
        try{return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone();}
        finally{DestroyIcon(handle);}
    });
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(nint icon);

    internal void InstallWindowActions(F.Form? window){
        if(window==null)return;
        window.Icon=HomeIcon.Value;
        EventHandler hidePassword=(_,_)=>maskPassword?.Invoke();
        window.Deactivate+=hidePassword;
        release.Add(()=>window.Deactivate-=hidePassword);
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
        foreach(var name in new[]{"WorkspaceScroll","HomeFooter"})Find<W.FrameworkElement>(name).IsEnabled=false;
    }
    internal void DismissUpdateOverlay(bool animate=true){
        updateSession=updateResult=false;lastOverlayStage=-1;
        var overlay=Find<C.Grid>("UpdateOverlay");int revision=++overlayRevision;
        void Finish(){
            if(disposed||revision!=overlayRevision)return;
            overlay.BeginAnimation(W.UIElement.OpacityProperty,null);overlay.Opacity=1;overlay.Visibility=W.Visibility.Collapsed;
            foreach(var name in new[]{"WorkspaceScroll","HomeFooter"})Find<W.FrameworkElement>(name).IsEnabled=true;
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
    internal T Find<T>(string name) where T:W.FrameworkElement=>(T)root.FindName(name);
    void BindText(F.TextBox source,C.TextBox field){
        field.IsReadOnly=source.ReadOnly;field.MaxLength=source.MaxLength;
        field.TextChanged+=(_,_)=>{if(!field.IsReadOnly&&source.Text!=field.Text)source.Text=field.Text;};
        Observe(source,()=>{
            if(field.Text!=source.Text)field.Text=source.Text;
            field.IsEnabled=source.Enabled;
            if(field.Name=="PeerId")Find<C.Button>("EditPeer").IsEnabled=source.Enabled;
        });
        EventHandler focus=(_,_)=>field.Focus();source.GotFocus+=focus;release.Add(()=>source.GotFocus-=focus);
    }
    void BindButton(F.Button source,string name,string icon,string? caption=null){
        var button=Find<C.Button>(name);
        button.Click+=(_,_)=>source.PerformClick();
        Observe(source,()=>{
            if(name=="Connect")PaintConnectCaption();
            else if(name=="Copy")PaintCopyMark();
            else if(name is "Settings" or "Update")button.Content=Mark(icon,name=="Settings"?26:24);
            else button.Content=WpfDesign.Label(caption??source.Text,icon);
            if(name!="Copy"&&name!="Connect"&&button.Content is W.DependencyObject visual)
                WpfDesign.Ink(visual,Appearance.InkHex);
            if(name!="Connect")button.IsEnabled=source.Enabled;
            button.Visibility=name=="Exit"?W.Visibility.Collapsed:source.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            W.Automation.AutomationProperties.SetName(button,name=="Update"?ReleaseCaption:source.AccessibleName??source.Text);
        });
    }
    void Observe(F.Control source,Action sync){
        void Update(object? sender,EventArgs e){if(!disposed)sync();}
        source.TextChanged+=Update;source.EnabledChanged+=Update;source.VisibleChanged+=Update;
        release.Add(()=>{source.TextChanged-=Update;source.EnabledChanged-=Update;source.VisibleChanged-=Update;});sync();
    }
    public void Dispose(){
        if(disposed)return;disposed=true;overlayRevision++;
        var bar=Find<C.ProgressBar>("Connecting");
        bar.ApplyTemplate();
        if(bar.Template.FindName("ConnectPill",bar) is C.Border pill)pill.BeginAnimation(C.Canvas.LeftProperty,null);
        Find<W.FrameworkElement>("UpdateSpinner").RenderTransform.BeginAnimation(M.RotateTransform.AngleProperty,null);
        foreach(var action in release)action();release.Clear();updateState=copyState=null;if(!host.IsDisposed){host.Child=null;host.Dispose();}
    }
    const string Layout="""
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Name="HomeWorkspace" KeyboardNavigation.TabNavigation="Cycle">
 <Grid.RowDefinitions><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
 <ScrollViewer Name="WorkspaceScroll" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" Focusable="False">
  <Grid MinHeight="{Binding ViewportHeight,ElementName=WorkspaceScroll}">
   <StackPanel Name="HomeBoard" VerticalAlignment="Center" HorizontalAlignment="Center" Width="464" Margin="0,5">
    <Viewbox Name="RemoteIcon" Width="92" Height="70" HorizontalAlignment="Center" IsHitTestVisible="False">
     <Canvas Width="344" Height="262" SnapsToDevicePixels="False" UseLayoutRounding="False">
      <Ellipse Canvas.Left="34" Canvas.Top="247" Width="276" Height="18">
       <Ellipse.Fill><RadialGradientBrush><GradientStop Color="#76000000"/><GradientStop Offset="1" Color="#00000000"/></RadialGradientBrush></Ellipse.Fill>
      </Ellipse>
      <Path Data="M134,201 L210,201 L211.5,243 Q212,251 217,255 Q221,260 215,260 L129,260 Q123,260 127,255 Q132,251 132.5,243 Z" Stroke="#10161D" StrokeThickness="1">
       <Path.Fill><LinearGradientBrush StartPoint="0,0" EndPoint="0,1">
        <GradientStop Color="#66696D"/><GradientStop Offset=".19" Color="#BCBEC1"/><GradientStop Offset=".65" Color="#F9F9F9"/>
        <GradientStop Offset=".76" Color="#E6E6E7"/><GradientStop Offset=".86" Color="#A7A7A8"/><GradientStop Offset=".95" Color="#FDFDFE"/><GradientStop Offset="1" Color="#BFC2C6"/>
       </LinearGradientBrush></Path.Fill>
      </Path>
      <Rectangle Canvas.Left="1.5" Canvas.Top="1.5" Width="341" Height="203" RadiusX="9" RadiusY="9" Fill="#010103" Stroke="#EBEDF1" StrokeThickness="1.5"/>
      <Ellipse Canvas.Left="170" Canvas.Top="5" Width="4" Height="4" Fill="#21232A"/>
      <Rectangle Canvas.Left="10" Canvas.Top="13" Width="324" Height="181">
       <Rectangle.Fill><RadialGradientBrush Center=".47,.65" GradientOrigin=".47,.65" RadiusX=".88" RadiusY=".72">
        <GradientStop Color="#6C9DFF"/><GradientStop Offset=".29" Color="#2C5AED"/><GradientStop Offset=".58" Color="#0E2C92"/><GradientStop Offset="1" Color="#021039"/>
       </RadialGradientBrush></Rectangle.Fill>
      </Rectangle>
      <Path Data="M10,105 C92,82 109,125 165,119 C226,111 259,74 334,89 L334,194 L10,194 Z">
       <Path.Fill><LinearGradientBrush StartPoint=".55,0" EndPoint=".45,1"><GradientStop Color="#071D6E"/><GradientStop Offset=".5" Color="#102E9B"/><GradientStop Offset="1" Color="#041547"/></LinearGradientBrush></Path.Fill>
      </Path>
      <Path Data="M185,162 C266,157 304,140 334,130 L334,194 L185,194 Z" Fill="#50021654"/>
      <Path Data="M10,150 C105,129 131,132 206,146 C264,157 288,166 334,163 L334,194 L10,194 Z">
       <Path.Fill><LinearGradientBrush StartPoint=".5,0" EndPoint=".5,1"><GradientStop Color="#061F69"/><GradientStop Offset="1" Color="#03113B"/></LinearGradientBrush></Path.Fill>
      </Path>
     </Canvas>
    </Viewbox>
    <TextBlock Name="RemoteTitle" Text="Συνεργάτης" FontWeight="Bold" FontSize="24" TextAlignment="Center" Margin="0,10,0,0"/>
    <StackPanel Name="PartnerRow" Orientation="Horizontal" HorizontalAlignment="Center" Height="44">
     <StackPanel Name="PeerPresenceBadge" Orientation="Horizontal" VerticalAlignment="Center" Visibility="Collapsed">
      <Ellipse Name="PeerPresenceDot" Width="10" Height="10" Margin="0,0,8,0" VerticalAlignment="Center"/>
      <TextBlock Name="PeerPresence" FontSize="16" VerticalAlignment="Center" AutomationProperties.LiveSetting="Polite"/>
      <Border Name="PeerDivider" Width="1" Height="16" Margin="17,0,13,0" VerticalAlignment="Center"/>
     </StackPanel>
     <Grid>
      <TextBlock Name="PeerHint" Text="ID συνεργάτη" IsHitTestVisible="False" FontSize="16" HorizontalAlignment="Center" VerticalAlignment="Center"/>
      <TextBox Name="PeerId" Width="115" Height="44" FontSize="17" FontWeight="Medium" Padding="0" BorderThickness="0" Background="Transparent" VerticalContentAlignment="Center" HorizontalContentAlignment="Center" AutomationProperties.Name="ID συνεργάτη"/>
     </Grid>
     <Button Name="EditPeer" Width="38" Height="38" MinHeight="0" Padding="0" Background="Transparent" BorderThickness="0" ToolTip="Επεξεργασία ID" AutomationProperties.Name="Επεξεργασία ID"/>
    </StackPanel>
    <Border Name="PasswordShell" Margin="0,12,0,0" Height="46" CornerRadius="10" BorderThickness="1">
     <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width="58"/><ColumnDefinition/><ColumnDefinition Width="60"/></Grid.ColumnDefinitions>
      <Viewbox Width="25" Height="25" IsHitTestVisible="False">
       <Canvas Width="26" Height="26">
        <Path Name="KeyIcon" Data="M10.2,13.2 A7,7 0 1 1 13,16 L10,19 H8 V21 H6 V23 H2 V19 Z M18,6.6 A1.5,1.5 0 1 1 17.99,6.6" StrokeThickness="2" StrokeLineJoin="Round"/>
       </Canvas>
      </Viewbox>
      <TextBlock Name="PasswordHint" Grid.Column="1" Text="Κωδικός" FontSize="16" VerticalAlignment="Center" IsHitTestVisible="False"/>
      <PasswordBox Name="PeerPassword" Grid.Column="1" MaxLength="256" FontSize="16" Padding="0" BorderThickness="0" Background="Transparent" VerticalContentAlignment="Center" AutomationProperties.Name="Κωδικός πρόσβασης"/>
      <TextBox Name="PeerPasswordVisible" Grid.Column="1" Visibility="Collapsed" MaxLength="256" IsUndoEnabled="False" FontSize="16" Padding="0" BorderThickness="0" Background="Transparent" VerticalContentAlignment="Center" AutomationProperties.Name="Ορατός κωδικός"/>
      <Button Name="PasswordEye" Grid.Column="2" Width="45" Height="44" Padding="0" Background="Transparent" BorderThickness="0">
       <Grid Width="28" Height="28" IsHitTestVisible="False">
        <Path Name="EyeOutline" StrokeThickness="2" Data="M2,14 C7,3 21,3 26,14 C21,25 7,25 2,14 Z M10.3,14 A3.7,3.7 0 1 1 17.7,14 A3.7,3.7 0 1 1 10.3,14 Z" StrokeLineJoin="Round"/>
        <Path Name="EyeSlash" StrokeThickness="2" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Data="M4,4 L24,24"/>
       </Grid>
      </Button>
     </Grid>
    </Border>
    <TextBlock Name="PasswordError" Foreground="#FF594F" Visibility="Collapsed" FontSize="14" FontWeight="SemiBold" TextWrapping="Wrap" TextAlignment="Center" Margin="0,8,0,0" AutomationProperties.LiveSetting="Assertive"/>
    <Grid Margin="0,14,0,0">
     <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
     <Button Name="Connect" Height="46" Padding="0" Foreground="White" Background="#0075F5" BorderThickness="0">
     <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
      <TextBlock Name="ConnectCaption" FontSize="18" FontWeight="SemiBold" Foreground="White" VerticalAlignment="Center"/>
      <Path Name="ConnectArrow" Stroke="White" StrokeThickness="2.3" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" VerticalAlignment="Center" Margin="13,0,0,0" Data="M1,8 H21 M14,1 L21,8 14,15"/>
     </StackPanel>
     </Button>
     <Button Name="Stop" Grid.Column="1" Height="46" Margin="10,0,0,0" Padding="12,0"/>
    </Grid>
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
    <TextBlock Name="ConnectionStatus" FontSize="14" TextAlignment="Center" TextWrapping="Wrap" Margin="0,8,0,0" Visibility="Collapsed" AutomationProperties.LiveSetting="Polite"/>
    <WrapPanel HorizontalAlignment="Center">
     <Button Name="Resume" Margin="4,8,4,0"/><Button Name="Retry" Margin="4,8,4,0"/>
    </WrapPanel>
   </StackPanel>
  </Grid>
 </ScrollViewer>
 <Border Name="CaptionRule" Height="1" VerticalAlignment="Top" IsHitTestVisible="False"/>
 <Border Name="HomeFooter" Grid.Row="1" BorderThickness="0,1,0,0">
  <StackPanel Name="FooterBody">
   <Grid MinHeight="58" Margin="24,0,18,0">
    <StackPanel Name="LocalIdentity" Orientation="Horizontal" HorizontalAlignment="Left">
     <Path Name="Laptop" StrokeThickness="2" StrokeLineJoin="Round" Margin="0,0,17,0" VerticalAlignment="Center" Data="M4,16 V4 Q4,2 6,2 H23 Q25,2 25,4 V16 Z M4,16 L2,19 Q1,20 3,20 H26 Q28,20 27,19 L25,16"/>
     <TextBlock Name="LocalIdCaption" Text="Το ID μου" FontSize="16" Margin="0,0,8,0" VerticalAlignment="Center"/>
     <TextBox Name="DeviceId" MinWidth="128" FontSize="20" FontWeight="SemiBold" Height="44" Padding="0" BorderThickness="0" Background="Transparent" VerticalContentAlignment="Center" HorizontalContentAlignment="Center" AutomationProperties.Name="Το ID μου"/>
     <Button Name="Copy" Width="42" Height="42" Padding="0" BorderThickness="0" Background="Transparent" ToolTip="Αντιγραφή του ID"/>
    </StackPanel>
    <StackPanel Name="FooterActions" Orientation="Horizontal" HorizontalAlignment="Right">
     <Grid VerticalAlignment="Center">
      <Border Name="ReleaseGlow" Visibility="Collapsed" CornerRadius="10" BorderThickness="1" BorderBrush="#0A84FF" IsHitTestVisible="False"/>
      <Button Name="Update" Width="46" Height="44" Padding="0" BorderThickness="0" Background="Transparent" ToolTip="Έλεγχος ενημερώσεων"/>
      <Border Name="ReleaseBadge" Visibility="Collapsed" HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,3,3,0" IsHitTestVisible="False" Background="#0A84FF" Height="10" Width="10" CornerRadius="5"/>
     </Grid>
     <Button Name="ThemeToggle" Width="46" Height="44" Padding="0" Margin="10,0,0,0" BorderThickness="0" Background="Transparent"/>
     <Button Name="History" Width="46" Height="44" Padding="0" Margin="10,0,0,0" BorderThickness="0" Background="Transparent" ToolTip="Ιστορικό" AutomationProperties.Name="Ιστορικό"/>
     <Button Name="Settings" Width="46" Height="44" Padding="0" Margin="10,0,0,0" BorderThickness="0" Background="Transparent" ToolTip="Ρυθμίσεις"/>
    </StackPanel>
   </Grid>
   <TextBlock Name="UpdateStatus" TextWrapping="Wrap" TextAlignment="Center" FontSize="13" Margin="12,0,12,6" AutomationProperties.LiveSetting="Polite"/>
   <ProgressBar Name="Download" Height="3" Foreground="#0A84FF"/>
   <Button Name="Exit" Visibility="Collapsed"/>
  </StackPanel>
 </Border>
 <Grid Name="UpdateOverlay" Grid.RowSpan="2" Panel.ZIndex="100" Background="#CC121214" Visibility="Collapsed" Focusable="True" KeyboardNavigation.TabNavigation="Cycle" AutomationProperties.Name="Ενημέρωση FlameDesk">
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
