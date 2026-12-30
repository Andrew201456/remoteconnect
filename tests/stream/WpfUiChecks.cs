using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;
using F=System.Windows.Forms;
using Microsoft.Win32;

internal static class WpfUiChecks
{
    static void Check(bool value,string name){if(!value)throw new Exception("WPF: "+name);}
    static IEnumerable<T> Descendants<T>(W.DependencyObject root) where T:W.DependencyObject{
        if(root is T match)yield return match;
        foreach(var child in W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>())
            foreach(var value in Descendants<T>(child))yield return value;
    }
    internal static void Verify()
    {
        if(F.SystemInformation.HighContrast)return; // Native accessibility path has its own existing regression checks.
        using var owner=new F.Form{ClientSize=new System.Drawing.Size(1000,600)};
        var native=new F.Panel{Dock=F.DockStyle.Fill};owner.Controls.Add(native);
        var own=new F.TextBox{Text="123 456 789",ReadOnly=true};
        var peer=new F.TextBox();var password=new F.TextBox{UseSystemPasswordChar=true};
        var copy=new F.Button{Text="Αντιγραφή"};var join=new F.Button{Text="Σύνδεση"};
        var settings=new F.Button{Text="Ρυθμίσεις"};var history=new F.Button{Text="Ιστορικό"};
        var update=new ActionButton{Text="Έλεγχος νέων εκδόσεων"};var exit=new F.Button{Text="Έξοδος"};
        var stop=new F.Button{Text="Διακοπή"};var resume=new F.Button{Text="Ενεργοποίηση"};var retry=new F.Button{Text="Επανάληψη"};
        var status=new F.Label{Text="Online"};var progress=new F.Label{Visible=false};var connecting=new F.Panel{Visible=false};
        native.Controls.AddRange([own,peer,password,copy,join,settings,history,update,exit,stop,resume,retry,status,progress,connecting]);
        int clicks=0;join.Click+=(_,_)=>clicks++;
        using(var view=new WpfHomePresentation(owner,native,own,peer,password,copy,join,settings,history,update,exit,stop,resume,retry,status,progress,connecting,_=>{})){
            owner.Show();F.Application.DoEvents();
            Check(view.View.FindName("HomeHeaderFrame")==null,"the OS caption is the only title bar");
            Check(view.Find<C.TextBlock>("PeerHint").Visibility==W.Visibility.Visible,"empty ID has a prompt");
            Check(view.Find<C.TextBox>("DeviceId").IsReadOnly,"local ID is selectable and read-only");
            var partner=view.Find<C.TextBox>("PeerId");
            Check(partner.IsReadOnly&&!partner.Focusable&&!partner.IsHitTestVisible,"partner ID has no caret before pencil");
            view.Find<C.Button>("EditPeer").RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
            Check(!partner.IsReadOnly&&partner.Focusable&&partner.IsHitTestVisible,"only pencil unlocks the partner field");
            partner.Text="987 654 321";
            Check(peer.Text=="987 654 321","peer edit reaches existing connection state");
            peer.Text="111 222 333";Check(view.Find<C.TextBox>("PeerId").Text==peer.Text,"state reaches the visible input");
            view.SetPeerPresence(true);
            Check(view.Find<C.TextBlock>("PeerPresence").Text=="Διαθέσιμος","live peer status appears next to the ID");
            view.Find<C.Button>("EditPeer").RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
            Check(view.Find<C.TextBox>("PeerId").SelectedText==peer.Text,"pencil selects the current ID");
            view.Find<C.PasswordBox>("PeerPassword").Focus();
            Check(partner.IsReadOnly&&!partner.Focusable,"leaving the field locks the partner ID");
            view.SetPeerPresence(true,true);
            Check(view.Find<C.TextBlock>("PeerPresence").Text=="Συνδεδεμένος","paired peer is connected, not unavailable");
            peer.Text="222 333 444";
            Check(view.Find<C.StackPanel>("PeerPresenceBadge").Visibility==W.Visibility.Collapsed,"editing the ID clears stale availability");
            view.SetPeerPresence(false);
            Check(view.Find<C.TextBlock>("PeerPresence").Text=="Μη διαθέσιμος","unavailable state is explicit");
            view.Find<C.PasswordBox>("PeerPassword").Password="secure-test-password";
            Check(password.Text=="secure-test-password","masked password reaches existing authentication handler");
            var eye=view.Find<C.Button>("PasswordEye");
            var shown=view.Find<C.TextBox>("PeerPasswordVisible");
            void ToggleEye()=>eye.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
            ToggleEye();
            Check(shown.Visibility==W.Visibility.Visible&&shown.Text==password.Text,"eye reveals the current connection password");
            shown.Text="new-test-password";
            Check(password.Text==shown.Text,"edits while revealed reach the existing password handler");
            status.Text="Λάθος κωδικός πρόσβασης. Δοκίμασε ξανά.";
            view.ShowPasswordError(status.Text);
            Check(view.Find<C.TextBlock>("PasswordError").IsVisible&&!view.Find<C.TextBlock>("ConnectionStatus").IsVisible,
                "password feedback is shown only once");
            status.Enabled=false;status.Enabled=true;
            Check(!view.Find<C.TextBlock>("ConnectionStatus").IsVisible,"a status refresh cannot duplicate the password warning");
            status.Text="Online";
            var warning=view.Find<C.TextBlock>("PasswordError");
            Check(warning.Visibility==W.Visibility.Visible&&shown.Text.Length==0&&shown.Visibility==W.Visibility.Collapsed,
                "wrong password remasks and remains visible across listener status changes");
            view.Find<C.PasswordBox>("PeerPassword").Password="changed-test-password";
            Check(warning.Visibility==W.Visibility.Collapsed,"editing the password dismisses the inline error");
            ToggleEye();
            password.Clear();Check(shown.Text.Length==0&&shown.Visibility==W.Visibility.Collapsed,"clearing the password also clears the eye view");
            Check(view.Find<C.PasswordBox>("PeerPassword").Password.Length==0,"clearing native state clears visible password");
            view.Find<C.Button>("Connect").RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
            Check(clicks==1,"one click executes one existing command");
            join.Enabled=false;Check(!view.Find<C.Button>("Connect").IsEnabled,"busy state disables connection");join.Enabled=true;
            status.Text="Έλεγχος WebRTC P2P…";connecting.Visible=true;
            Check(view.Find<C.TextBlock>("ConnectionStatus").Text=="Σύνδεση"&&view.Find<C.ProgressBar>("Connecting").Visibility==W.Visibility.Visible,"connection progress hides technical handshake status");
            status.Text="Έλεγχος κωδικού στο άλλο PC…";
            Check(view.Find<C.TextBlock>("ConnectionStatus").Text=="Σύνδεση","technical status changes remain hidden while connecting");
            connecting.Visible=false;status.Text="Λάθος κωδικός πρόσβασης.";
            Check(view.Find<C.ProgressBar>("Connecting").Visibility==W.Visibility.Collapsed&&view.Find<C.TextBlock>("ConnectionStatus").Text==status.Text,"idle removes progress and displays connection errors");
            update.SetUpdateIndicator(true,52);progress.Text="Λήψη νέας έκδοσης · 52%";progress.Visible=true;
            Check(view.Find<C.TextBlock>("UpdateStatus").Text==progress.Text&&view.Find<C.ProgressBar>("Download").Visibility==W.Visibility.Visible,"update progress remains visible outside scrolling content");
            progress.Visible=false;
            view.DismissUpdateOverlay(false);
            stop.Visible=resume.Visible=retry.Visible=false;
            status.Text="Online";
            view.SetPeerPresence(true);
            var priorTheme=Appearance.Light;
            try{
                Appearance.Set(true);F.Application.DoEvents();Capture(view.View,"light-moon");
                Appearance.Set(false);
                foreach(var size in new[]{new System.Drawing.Size(650,478),new System.Drawing.Size(902,600),new System.Drawing.Size(1312,872),new System.Drawing.Size(1500,840)}){
                    owner.ClientSize=size;F.Application.DoEvents();view.View.UpdateLayout();
                    var connect=view.Find<C.Button>("Connect");
                    var shell=view.Find<C.Border>("PasswordShell");
                    var scroll=view.Find<C.ScrollViewer>("WorkspaceScroll");
                    var footer=view.Find<C.Border>("HomeFooter");
                    W.Rect Bounds(W.FrameworkElement node)=>node.TransformToAncestor(view.View)
                        .TransformBounds(new W.Rect(new W.Point(),node.RenderSize));
                    var button=Bounds(connect);
                    var field=Bounds(shell);
                    var display=Bounds(view.Find<C.Viewbox>("RemoteIcon"));
                    Check(Math.Abs(button.Width-field.Width)<2&&Math.Abs(button.Left-field.Left)<2&&
                        Math.Abs(button.Height-field.Height)<2,"password and connect share their edges and height");
                    Check(Math.Abs(button.Left+button.Width/2-view.View.ActualWidth/2)<3&&
                        Math.Abs(display.Left+display.Width/2-view.View.ActualWidth/2)<3,"monitor and controls share the window center");
                    Check(display.Top>=0&&display.Bottom<Bounds(view.Find<C.TextBlock>("RemoteTitle")).Top&&
                        Bounds(view.Find<C.StackPanel>("PartnerRow")).Bottom<field.Top&&field.Bottom<button.Top&&
                        button.Bottom<Bounds(footer).Top&&scroll.ScrollableHeight<2,"idle connection fits above pinned footer");
                    Check(Bounds(view.Find<C.StackPanel>("LocalIdentity")).Right<Bounds(view.Find<C.StackPanel>("FooterActions")).Left,
                        "local ID and utility actions never overlap");
                    foreach(var name in new[]{"Copy","Update","ThemeToggle","History","Settings"}){
                        var action=view.Find<C.Button>(name);
                        Check(action.IsVisible&&action.Content is C.Grid&&Bounds(action).Top>=Bounds(footer).Top&&
                            Bounds(action).Right<=view.View.ActualWidth+1,"footer icon is visible: "+name);
                    }
                    Check(view.Find<C.TextBox>("PeerId").ActualHeight>=44&&view.Find<C.PasswordBox>("PeerPassword").ActualHeight>=44,"fields preserve usable target sizes");
                    Check(view.Find<C.Button>("Exit").Visibility==W.Visibility.Collapsed,"full exit stays on the tray");
                    Check(display.Width<120&&view.Find<C.TextBlock>("RemoteTitle").FontSize<=24,"compact monitor and typography");
                    Capture(view.View,"home-"+size.Width+"x"+size.Height);
                    if(size.Width<=902){
                        stop.Text="Αποσύνδεση";
                        stop.Visible=true;
                        connecting.Visible=true;
                        progress.Text="Έχεις την τελευταία έκδοση (v1.1.38).";
                        progress.Visible=true;
                        F.Application.DoEvents();view.View.UpdateLayout();
                        var cancel=Bounds(view.Find<C.Button>("Stop"));
                        Check(cancel.Width>0&&cancel.Left>=Bounds(connect).Right&&cancel.Bottom<Bounds(footer).Top&&
                            Bounds(view.Find<C.ProgressBar>("Connecting")).Bottom<Bounds(footer).Top&&scroll.ScrollableHeight<2,
                            "cancel and progress fit above the footer during a connection");
                        Capture(view.View,"home-joining-"+size.Width);
                        connecting.Visible=stop.Visible=progress.Visible=false;
                        status.Text="Λάθος κωδικός πρόσβασης. Δοκίμασε ξανά.";
                        view.ShowPasswordError(status.Text);
                        F.Application.DoEvents();view.View.UpdateLayout();
                        Capture(view.View,"home-error-"+size.Width);
                        peer.Text="222 333 445";peer.Text="222 333 444";view.SetPeerPresence(true);
                        status.Text="Online";
                    }
                }
            }finally{Appearance.Set(priorTheme);}
        }
        // Changing the command source after disposal must not call a dead view.
        peer.Text="222 333 444";join.Enabled=false;
        owner.Close();
        VerifyActualHome();
        VerifySettings();
        VerifyTray();
        Console.WriteLine("WPF home, shared templates, settings state and lifecycle checks passed.");
    }
    static void VerifyActualHome()
    {
        using var form=new RemoteForm(startServices:false);form.Show();F.Application.DoEvents();
        Check(form.HomePresentation!=null,"application mounts WPF by default");
        Check(!NativeChildren(form).OfType<HomeBackgroundLayout>().Any(),"default workspace does not construct the legacy screen");
        var view=form.HomePresentation!;
        Check(view.View.FindName("WindowActions")==null&&
            form.FormBorderStyle==F.FormBorderStyle.Sizable,
            "home uses the native Windows title bar and buttons");
        var frame=view.Find<C.Border>("HomeFooter");
        bool light=Appearance.Light;
        try{
            foreach(bool themeIsLight in new[]{true,false}){
                Appearance.Set(themeIsLight);F.Application.DoEvents();
                var edge=(M.SolidColorBrush)frame.BorderBrush;
                Check(edge.Color==(M.Color)M.ColorConverter.ConvertFromString(themeIsLight?"#D6DEE5":"#495B69"),
                    "footer separator follows the light and dark appearance");
            }
        }finally{Appearance.Set(light);F.Application.DoEvents();}
        var themeToggle=view.Find<C.Button>("ThemeToggle");
        Check(themeToggle.ActualWidth>0&&themeToggle.ToolTip?.ToString()?.Contains("θέμα")==true,
            "home exposes an accessible theme toggle");
        object? savedPreference=Registry.GetValue(@"HKEY_CURRENT_USER\Software\RemoteConnect","LightTheme",null);
        try{
            themeToggle.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
            Check(Appearance.Light!=light&&Registry.GetValue(@"HKEY_CURRENT_USER\Software\RemoteConnect","LightTheme",null) is int saved&&saved==(Appearance.Light?1:0),
                "theme toggle applies and persists the selected appearance");
        }finally{
            if(savedPreference==null){
                using var key=Registry.CurrentUser.OpenSubKey(@"Software\RemoteConnect",writable:true);
                key?.DeleteValue("LightTheme",throwOnMissingValue:false);
            }else Registry.SetValue(@"HKEY_CURRENT_USER\Software\RemoteConnect","LightTheme",savedPreference);
            Appearance.Set(light);F.Application.DoEvents();
        }
        form.WindowState=F.FormWindowState.Maximized;
        F.Application.DoEvents();Check(form.WindowState==F.FormWindowState.Maximized,"native maximize grows the window");
        form.WindowState=F.FormWindowState.Normal;
        F.Application.DoEvents();Check(form.WindowState==F.FormWindowState.Normal,"native maximize restores the window");
        Check(form.MinimizeBox&&form.ControlBox,"native minimize and close remain enabled");
        Check(WindowChrome.ResizeHit(1,1,650,478,6)==13&&WindowChrome.ResizeHit(649,477,650,478,6)==17&&WindowChrome.ResizeHit(325,239,650,478,6)==0,"resize corners and interior are classified independently of window position");

        view.ShowRelease(new Version(1,0,999),false);
        Check(view.Find<C.Border>("ReleaseBadge").Visibility==W.Visibility.Visible&&
            view.Find<C.Button>("Update").ToolTip?.ToString()?.Contains("1.0.999")==true&&
            view.Find<C.Grid>("UpdateOverlay").Visibility!=W.Visibility.Visible,"passive check shows a version badge without the modal overlay");
        view.ShowRelease(null,false);
        Check(view.Find<C.Border>("ReleaseGlow").Visibility==W.Visibility.Collapsed,"no pulse without a new release");
        form.SetUpdateProgress("Έλεγχος για νέα έκδοση…");
        Check(view.Find<C.Grid>("UpdateOverlay").Visibility==W.Visibility.Visible&&view.Find<C.ProgressBar>("OverlayProgress").IsIndeterminate,"checking brings the update overlay in front");
        form.SetUpdateProgress("Λήψη νέας έκδοσης v1.0.218 · 52%");
        Check(view.Find<C.ProgressBar>("Download").Value==52&&!view.Find<C.ProgressBar>("Download").IsIndeterminate,"real updater publishes the current percentage without a frame delay");
        Check(view.Find<C.TextBlock>("OverlayPercent").Text=="52%"&&view.Find<C.ProgressBar>("OverlayProgress").Value==52,"overlay uses real download percentage");
        Check(!view.Find<C.ScrollViewer>("WorkspaceScroll").IsEnabled&&!view.Find<C.Border>("HomeFooter").IsEnabled,"overlay blocks background commands during update");
        Capture(view.View,"application-update");
        form.SetUpdateProgress("Εγκατάσταση · 10%");
        Check(view.Find<C.ProgressBar>("OverlayProgress").Value==10&&view.Find<C.TextBlock>("OverlayTitle").Text=="Προετοιμασία εγκατάστασης","installation starts its own real progress stage");
        form.SetUpdateProgress("Έχεις την τελευταία έκδοση.");
        Check(view.Find<C.Grid>("UpdateOverlay").Visibility==W.Visibility.Visible&&view.Find<C.TextBlock>("OverlayTitle").Text=="Είσαι ενημερωμένος","latest version is shown inside the update dialog");
        Check(view.Find<C.Button>("OverlayDone").Visibility==W.Visibility.Visible,"completed check offers a continue action");
        Capture(view.View,"application-up-to-date");
        form.SetUpdateProgress(null);
        Check(view.Find<C.Grid>("UpdateOverlay").Visibility==W.Visibility.Visible,"footer timeout does not erase the result before it is read");
        view.DismissUpdateOverlay(animate:false);
        Check(view.Find<C.Grid>("UpdateOverlay").Visibility==W.Visibility.Collapsed&&view.Find<C.ScrollViewer>("WorkspaceScroll").IsEnabled,"dismissing the result restores the workspace");
        form.SetUpdateProgress("Λήψη νέας έκδοσης v1.0.218 · 20%");
        form.SetUpdateProgress("Η ενημέρωση δεν ολοκληρώθηκε. Δοκίμασε ξανά.");
        Capture(view.View,"application-failed");
        Check(view.Find<C.Button>("OverlayDone").Visibility==W.Visibility.Visible&&view.Find<C.TextBlock>("OverlayTitle").Text.Contains("δεν ολοκληρώθηκε"),"failed update gives a dismissible result");
        view.DismissUpdateOverlay(animate:false);
        Check(view.Find<C.Border>("HomeFooter").IsEnabled,"failed update can return to the workspace");
        form.SetUpdateProgress("Προετοιμασία H.264…");
        Check(view.Find<C.Grid>("UpdateOverlay").Visibility==W.Visibility.Collapsed,"background codec preparation does not take over the workspace");
        form.SetUpdateProgress("Έχεις την τελευταία έκδοση.");
        Check(view.Find<C.ProgressBar>("Download").Visibility==W.Visibility.Collapsed,"completed update result does not animate a download");
        form.SetUpdateProgress(null);
        Capture(view.View,"application-home");form.Close();
    }
    static IEnumerable<F.Control> NativeChildren(F.Control root){
        foreach(F.Control child in root.Controls){yield return child;foreach(var nested in NativeChildren(child))yield return nested;}
    }
    static void VerifySettings()
    {
        using var form=new F.Form{ClientSize=new System.Drawing.Size(920,650)};
        var workspace=new SettingsWorkspace();form.Controls.Add(workspace);
        var access=workspace.AddPage("access","Πρόσβαση","Πρόσβαση","Ασφάλεια",MenuSymbol.Shield);
        var general=workspace.AddPage("general","Γενικά","Γενικά","Προτιμήσεις",MenuSymbol.Settings);
        var card=SettingsWorkspace.Card("Ασφάλεια","",MenuSymbol.Shield);
        var secret=new F.TextBox{UseSystemPasswordChar=true,Text="test-password",AccessibleName="Κωδικός"};
        var reveal=new SettingsToggle{Text="Εμφάνιση κωδικού"};reveal.CheckedChanged+=(_,_)=>secret.UseSystemPasswordChar=!reveal.Checked;
        int saved=0;var save=new F.Button{Text="Αποθήκευση"};save.Click+=(_,_)=>saved++;
        SettingsWorkspace.Add(card,secret,reveal,save);SettingsWorkspace.Add(access,card);
        var startup=new SettingsToggle{Text="Εκκίνηση με Windows"};SettingsWorkspace.Add(general,startup);
        using var presentation=new WpfSettingsPresentation(workspace,form);presentation.Attach();form.Show();F.Application.DoEvents();
        var host=form.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single();
        var root=(W.FrameworkElement)host.Child;
        Check(Descendants<C.Border>(root).Any(mark=>mark.Child is System.Windows.Shapes.Path flame&&flame.Data!=null&&flame.Fill is M.LinearGradientBrush),"settings render the transparent violet vector flame mark");
        var password=Descendants<C.PasswordBox>(root).Single();Check(password.Password==secret.Text,"settings password is populated");
        root.UpdateLayout();Capture(root,"settings-access");
        password.Password="updated-password";Check(secret.Text==password.Password,"settings edits reach storage source");
        var toggle=Descendants<C.Primitives.ToggleButton>(root).Single();toggle.IsChecked=true;
        toggle.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
        Check(!secret.UseSystemPasswordChar&&password.Visibility==W.Visibility.Collapsed,"show password switches to readable input");
        var plain=Descendants<C.TextBox>(root).Single();Check(plain.Text==secret.Text&&plain.Visibility==W.Visibility.Visible,"revealed field preserves the edited value");
        var saveAction=Descendants<C.Button>(root).Single(b=>b.Content is string text&&text=="Αποθήκευση");
        saveAction.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));Check(saved==1,"settings save runs once");
        workspace.Enabled=false;Check(!root.IsEnabled,"asynchronous settings operation disables the full workspace");workspace.Enabled=true;
        var generalNav=Descendants<C.Button>(root).Single(b=>W.Automation.AutomationProperties.GetName(b)=="Γενικά");
        generalNav.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
        Check(Descendants<C.PasswordBox>(root).Count()==0,"changing page removes previous controls");
        var startupToggle=Descendants<C.Primitives.ToggleButton>(root).Single();startup.Checked=true;
        Check(startupToggle.IsChecked==true,"native preference changes reach the active WPF page");
        var accessNav=Descendants<C.Button>(root).Single(b=>W.Automation.AutomationProperties.GetName(b)=="Πρόσβαση");
        for(int i=0;i<4;i++){
            accessNav.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
            generalNav.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
        }
        accessNav.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
        reveal.Checked=false;
        Check(Descendants<C.PasswordBox>(root).Single().Visibility==W.Visibility.Visible,"password can be masked again after leaving and returning to the page");
        generalNav.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
        startup.Checked=false;Check(Descendants<C.Primitives.ToggleButton>(root).Single().IsChecked==false,"repeated page changes keep a single live binding");
        root.UpdateLayout();Capture(root,"settings-general");form.Close();
    }
    internal static void PreviewApplicationSettings(F.Form dialog)
    {
        if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")!="1"||
           Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true")return;
        if(dialog.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().FirstOrDefault()?.Child is not C.Grid root)return;
        var links=Descendants<C.Button>(root).Where(b=>b.HorizontalContentAlignment==W.HorizontalAlignment.Left).ToArray();
        foreach(var link in links){
            string? section=W.Automation.AutomationProperties.GetName(link) switch{
                "Γενικά"=>"general","Οθόνη & Ροή"=>"display","Ήχος"=>"audio","Αρχεία"=>"files",
                "Για προχωρημένους"=>"advanced","Σχετικά"=>"about",_=>null
            };
            if(section==null)continue;
            link.RaiseEvent(new W.RoutedEventArgs(C.Primitives.ButtonBase.ClickEvent));
            foreach(var element in Descendants<C.StackPanel>(root)){
                element.BeginAnimation(W.UIElement.OpacityProperty,null);
                if(element.RenderTransform is M.TranslateTransform shift&&!shift.IsFrozen)
                    shift.BeginAnimation(M.TranslateTransform.YProperty,null);
            }
            Capture(root,"preferences-"+section);
        }
    }
    static void VerifyTray()
    {
        using var owner=new F.Form();using var source=new F.ContextMenuStrip();
        source.Items.Add("Διαθέσιμο για σύνδεση").Enabled=false;
        int clicks=0;var action=source.Items.Add("Άνοιγμα FlameDesk");action.Click+=(_,_)=>clicks++;
        var hidden=source.Items.Add("Αποσύνδεση");hidden.Available=false;
        source.Items.Add(new F.ToolStripSeparator());
        var files=new F.ToolStripMenuItem("Μεταφορά αρχείων"){Checked=true};source.Items.Add(files);
        using var tray=new WpfTrayPresentation(owner,source,()=>{});tray.Show();F.Application.DoEvents();
        var menu=tray.View!;Check(menu.Items.Count==4,"tray retains separators and omits unavailable actions");
        Check(((C.MenuItem)menu.Items[0]).Icon is C.Border logo&&logo.Child is System.Windows.Shapes.Path flame&&flame.Data!=null&&flame.Fill is M.LinearGradientBrush,"tray popup shares the transparent vector flame mark");
        Check(!((C.MenuItem)menu.Items[0]).IsEnabled&&((C.MenuItem)menu.Items[3]).IsChecked,"tray preserves disabled and checked state");
        if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")=="1"){
            var glyphs=new C.Primitives.UniformGrid{Columns=9,Width=396,Height=132,Background=WpfDesign.Brush("#1E1E2C")};
            WpfDesign.Install(glyphs);
            foreach(string name in new[]{"flame","arrow-right","warning","check","copy","connect","history","settings","shield","display",
                "audio","files","trash","pause","resume","disconnect","exit","minimize","maximize","restore","close","download","refresh","advanced","info"}){
                var icon=WpfDesign.Icon(name,20);icon.Margin=new W.Thickness(0);glyphs.Children.Add(icon);
            }
            glyphs.Measure(new W.Size(396,132));glyphs.Arrange(new W.Rect(0,0,396,132));
            Capture(glyphs,"workspace-icons");
            menu.BeginAnimation(W.UIElement.OpacityProperty,null);
            Capture(menu,"tray-menu");
        }
        ((C.MenuItem)menu.Items[1]).RaiseEvent(new W.RoutedEventArgs(C.MenuItem.ClickEvent));
        Check(clicks==1&&!menu.IsOpen,"tray command executes once and dismisses popup");
        files.Checked=false;tray.Show();F.Application.DoEvents();
        Check(!((C.MenuItem)tray.View!.Items[3]).IsChecked,"reopening tray refreshes current state");
        tray.Dispose();Check(tray.View==null,"disposing owner closes shell popup");
    }
    static void Capture(W.FrameworkElement view,string name)
    {
        if(Environment.GetEnvironmentVariable("FLAMESUPPORT_UI_PREVIEW")!="1")return;
        view.UpdateLayout();
        var bitmap=new M.Imaging.RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(view.ActualWidth)),Math.Max(1,(int)Math.Ceiling(view.ActualHeight)),96,96,M.PixelFormats.Pbgra32);
        bitmap.Render(view);var encoder=new M.Imaging.PngBitmapEncoder();encoder.Frames.Add(M.Imaging.BitmapFrame.Create(bitmap));
        // WPF encoders are single-use: encode once and reuse the exact bytes
        // for the artifact and remote visual inspection.
        using var buffer=new MemoryStream();encoder.Save(buffer);
        var bytes=buffer.ToArray();Directory.CreateDirectory("ui-previews");
        File.WriteAllBytes(Path.Combine("ui-previews",name+".png"),bytes);
        var encoded=Convert.ToBase64String(bytes);
        for(int i=0;i<encoded.Length;i+=1000)Console.WriteLine("WPF_PREVIEW "+name+" "+encoded.Substring(i,Math.Min(1000,encoded.Length-i)));
    }
}
