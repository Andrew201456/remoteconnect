using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;
using F=System.Windows.Forms;
using System.Windows.Forms.Integration;

// Render the existing settings model in WPF. Original controls remain the
// authoritative state and execute the existing handlers, including validation.
internal sealed class WpfSettingsPresentation : IDisposable
{
    readonly SettingsWorkspace source;
    readonly F.Form owner;
    readonly ElementHost host=new(){Dock=F.DockStyle.Fill};
    readonly C.Grid root=new();
    readonly C.StackPanel nav=new();
    readonly C.StackPanel page=new();
    readonly C.ScrollViewer scroll=new(){VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=C.ScrollBarVisibility.Disabled};
    readonly List<Action> unsubscribe=[];
    readonly List<Action> refresh=[];
    readonly Dictionary<F.Control,C.Button> links=[];
    readonly HashSet<F.TextBox> passwordInputs=[];
    bool disposed;
    string active="access";
    static M.SolidColorBrush B(string hex)=>new((M.Color)M.ColorConverter.ConvertFromString(hex));
    static W.Thickness T(double v)=>new(v);
    static C.TextBlock Text(string text,double size=14,bool strong=false)=>new(){
        Text=text,FontSize=size,FontWeight=strong?W.FontWeights.SemiBold:W.FontWeights.Normal,
        Foreground=B(strong?Appearance.InkHex:Appearance.MutedHex),TextWrapping=W.TextWrapping.Wrap
    };
    internal WpfSettingsPresentation(SettingsWorkspace source,F.Form owner){this.source=source;this.owner=owner;}
    internal void Attach(){
        if(F.SystemInformation.HighContrast)return;
        foreach(var input in Descendants(source).OfType<F.TextBox>().Where(x=>x.UseSystemPasswordChar))passwordInputs.Add(input);
        InstallDarkResources(root);
        root.SetValue(W.Input.KeyboardNavigation.TabNavigationProperty,W.Input.KeyboardNavigationMode.Cycle);
        root.ColumnDefinitions.Add(new C.ColumnDefinition{Width=new W.GridLength(228)});
        root.SizeChanged+=(_,_)=>{root.ColumnDefinitions[0].Width=new W.GridLength(root.ActualWidth<760?196:228);page.Margin=T(root.ActualWidth<760?16:28);};
        root.ColumnDefinitions.Add(new C.ColumnDefinition());
        var side=new C.Border{BorderThickness=new W.Thickness(0,0,1,0),Padding=new W.Thickness(16,16,12,16),Child=new C.ScrollViewer{Content=nav,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=C.ScrollBarVisibility.Disabled}};
        side.Name="SettingsSide";
        var lights=new C.StackPanel{Orientation=C.Orientation.Horizontal,Margin=new W.Thickness(4,0,0,18)};
        lights.Children.Add(Traffic("Κλείσιμο","#FF5F57",()=>owner.Close()));
        lights.Children.Add(Traffic("Ελαχιστοποίηση","#FEBC2E",()=>owner.WindowState=F.FormWindowState.Minimized));
        lights.Children.Add(Traffic("Μεγιστοποίηση","#28C840",()=>owner.WindowState=owner.WindowState==F.FormWindowState.Maximized?F.FormWindowState.Normal:F.FormWindowState.Maximized));
        nav.Children.Add(lights);
        var brand=new C.StackPanel{Orientation=C.Orientation.Horizontal,Margin=new W.Thickness(4,0,0,18)};
        var logo=AppBrand.CreateLogo(30);logo.Margin=new W.Thickness(0,0,9,0);brand.Children.Add(logo);
        brand.Children.Add(Text(Program.AppName,18,true));nav.Children.Add(brand);
        root.Children.Add(side);
        page.Margin=T(28);scroll.Content=page;C.Grid.SetColumn(scroll,1);root.Children.Add(scroll);
        foreach(var button in Descendants(source).OfType<ActionButton>().Where(x=>x.Name.StartsWith("SettingsNav_",StringComparison.Ordinal))){
            string key=button.Name["SettingsNav_".Length..];
            var link=Button(button.Text,()=>Select(key));link.Content=WpfDesign.Label(button.Text,key);
            W.Automation.AutomationProperties.SetName(link,button.Text);link.HorizontalContentAlignment=W.HorizontalAlignment.Left;
            link.MinHeight=40;link.Padding=new W.Thickness(12,8,12,8);link.Margin=new W.Thickness(0,1,0,2);nav.Children.Add(link);links.Add(button,link);
        }
        // Keep the original controls mounted for native event handlers and
        // effective Enabled/Visible state; the opaque WPF host covers them.
        foreach(var control in Descendants(source))control.TabStop=false;
        host.Child=root;owner.Controls.Add(host);host.BringToFront();
        owner.Shown+=OnShown;
        source.EnabledChanged+=OnSourceEnabled;
        Appearance.Changed+=OnAppearance;
        if(owner.FormBorderStyle==F.FormBorderStyle.None){
            side.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount<2)WindowChrome.BeginMoveOrResize(owner,2);};
            root.PreviewMouseLeftButtonDown+=(_,e)=>{
                if(owner.WindowState!=F.FormWindowState.Normal)return;
                var point=e.GetPosition(root);
                int hit=WindowChrome.ResizeHit(point.X,point.Y,root.ActualWidth,root.ActualHeight,8);
                if(hit==0)return;e.Handled=true;WindowChrome.BeginMoveOrResize(owner,hit);
            };
        }
        ApplyChrome();
        Select(active);
    }
    void OnAppearance(){if(disposed)return;root.Dispatcher.Invoke(()=>{ApplyChrome();Select(active);});}
    void ApplyChrome(){
        root.Background=new M.LinearGradientBrush(B(Appearance.Light?"#F7FBFF":"#242428").Color,B(Appearance.CanvasHex).Color,new W.Point(0,0),new W.Point(1,1));
        if(root.Children.OfType<C.Border>().FirstOrDefault() is C.Border side){
            side.Background=new M.LinearGradientBrush(B(Appearance.Light?"#F8FBFF":"#2C2C2E").Color,B(Appearance.Light?"#F3F6F4":"#242426").Color,new W.Point(0,0),new W.Point(0,1));
            side.BorderBrush=B(Appearance.LineHex);
        }
    }
    C.Button Traffic(string tip,string hex,Action click){
        var button=new C.Button{Width=14,Height=14,MinHeight=14,MinWidth=14,Padding=T(0),Margin=new W.Thickness(0,0,8,0),Background=B(hex),BorderThickness=T(0),ToolTip=tip,Focusable=false};
        W.Automation.AutomationProperties.SetName(button,tip);
        button.Click+=(_,_)=>click();return button;
    }
    void OnSourceEnabled(object? sender,EventArgs e)=>root.IsEnabled=source.Enabled;
    void OnShown(object? sender,EventArgs e)=>Select(active);
    static IEnumerable<F.Control> Descendants(F.Control c){
        foreach(F.Control child in c.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}
    }
    void Select(string key){
        if(disposed||!source.Enabled)return;
        active=key;source.SelectPage(key);
        foreach(var pair in links){
            bool selected=pair.Key.Name=="SettingsNav_"+key;
            PaintNav(pair.Value,pair.Key.Name["SettingsNav_".Length..],selected);
        }
        foreach(var release in unsubscribe)release();unsubscribe.Clear();refresh.Clear();page.Children.Clear();
        var current=Descendants(source).FirstOrDefault(c=>c.Name=="SettingsPage_"+key);
        if(current==null)return;
        foreach(F.Control child in current.Controls)Render(child,page);
        scroll.ScrollToTop();WpfDesign.Reveal(page);
    }
    void PaintNav(C.Button link,string key,bool selected){
        link.Background=selected?B("#0A84FF"):M.Brushes.Transparent;
        link.BorderBrush=M.Brushes.Transparent;
        link.Foreground=selected?B("#FFFFFF"):B(Appearance.InkHex);
        W.Automation.AutomationProperties.SetItemStatus(link,selected?"Επιλεγμένο":"");
        if(link.Content is W.DependencyObject content)
            WpfDesign.Ink(content,selected?"#FFFFFF":key switch{"access" or "display"=>"#0A84FF","audio"=>"#5E5CE6","files"=>"#FF9F0A","advanced"=>"#8E8E93","about"=>"#30D158",_=>"#8E8E93"});
    }
    static C.Button Button(string title,Action click){
        var button=new C.Button{Content=title,HorizontalContentAlignment=W.HorizontalAlignment.Center,MinHeight=44,Padding=new W.Thickness(16,10,16,10)};
        button.Click+=(_,_)=>click();return button;
    }
    void Watch(F.Control original,W.FrameworkElement target,Action update){
        void Apply(){target.Visibility=original.Visible?W.Visibility.Visible:W.Visibility.Collapsed;target.IsEnabled=original.Enabled;update();}
        void Sync(object? s,EventArgs e){if(!disposed)Apply();}
        EventHandler focus=(_,_)=>{if(target is C.Grid grid){foreach(W.UIElement child in grid.Children)if(child.IsVisible&&child.Focusable){child.Focus();break;}}else target.Focus();};
        original.GotFocus+=focus;
        unsubscribe.Add(()=>original.GotFocus-=focus);
        original.TextChanged+=Sync;original.EnabledChanged+=Sync;original.VisibleChanged+=Sync;
        unsubscribe.Add(()=>{original.TextChanged-=Sync;original.EnabledChanged-=Sync;original.VisibleChanged-=Sync;});
        refresh.Add(Apply);Apply();
    }
    static void InstallDarkResources(C.Grid root)=>WpfDesign.Install(root);
    static void Add(C.Panel parent,W.FrameworkElement child){child.Margin=new W.Thickness(0,0,0,12);parent.Children.Add(child);}
    void Render(F.Control c,C.Panel parent){
        if(c is F.TextBox input){
            if(passwordInputs.Contains(input)){
                var password=new C.PasswordBox{Password=input.Text,MaxLength=input.MaxLength,Background=B(Appearance.FieldHex),Foreground=B(Appearance.InkHex),BorderBrush=B(Appearance.LineHex),CaretBrush=B("#0A84FF"),Padding=T(10),FontSize=16};
                var plain=new C.TextBox{Text=input.Text,MaxLength=input.MaxLength,Background=B(Appearance.FieldHex),Foreground=B(Appearance.InkHex),BorderBrush=B(Appearance.LineHex),CaretBrush=B("#0A84FF"),Padding=T(10),FontSize=16};
                var holder=new C.Grid();holder.Children.Add(password);holder.Children.Add(plain);
                bool syncing=false;
                password.PasswordChanged+=(_,_)=>{if(!syncing)input.Text=password.Password;};
                plain.TextChanged+=(_,_)=>{if(!syncing)input.Text=plain.Text;};
                void SyncPassword(){syncing=true;try{
                    if(password.Password!=input.Text)password.Password=input.Text;
                    if(plain.Text!=input.Text)plain.Text=input.Text;
                    password.Visibility=input.UseSystemPasswordChar?W.Visibility.Visible:W.Visibility.Collapsed;
                    plain.Visibility=input.UseSystemPasswordChar?W.Visibility.Collapsed:W.Visibility.Visible;
                    holder.IsEnabled=input.Enabled;
                }finally{syncing=false;}}
                W.Automation.AutomationProperties.SetName(password,input.AccessibleName??"Κωδικός πρόσβασης");
                W.Automation.AutomationProperties.SetName(plain,input.AccessibleName??"Κωδικός πρόσβασης");
                Watch(input,holder,SyncPassword);Add(parent,holder);return;
            }
            var field=new C.TextBox{Text=input.Text,IsReadOnly=input.ReadOnly,MaxLength=input.MaxLength,AcceptsReturn=input.Multiline,TextWrapping=W.TextWrapping.Wrap,
                VerticalScrollBarVisibility=input.Multiline?C.ScrollBarVisibility.Auto:C.ScrollBarVisibility.Disabled,
                MinHeight=input.Multiline?100:40,Padding=T(10),Background=B(Appearance.FieldHex),Foreground=B(Appearance.InkHex),BorderBrush=B(Appearance.LineHex),CaretBrush=B("#0A84FF"),FontSize=15};
            W.Automation.AutomationProperties.SetName(field,input.AccessibleName??input.PlaceholderText);
            field.TextChanged+=(_,_)=>{if(input.Text!=field.Text)input.Text=field.Text;};
            Watch(input,field,()=>{if(field.Text!=input.Text)field.Text=input.Text;field.IsEnabled=input.Enabled;});Add(parent,field);return;
        }
        if(c is F.CheckBox check){
            var row=new C.Grid{MinHeight=40};row.ColumnDefinitions.Add(new C.ColumnDefinition());row.ColumnDefinitions.Add(new C.ColumnDefinition{Width=new W.GridLength(54)});
            var label=Text(check.Text);label.VerticalAlignment=W.VerticalAlignment.Center;label.Margin=new W.Thickness(0,0,12,0);row.Children.Add(label);
            var toggle=new C.Primitives.ToggleButton{VerticalAlignment=W.VerticalAlignment.Center};
            W.Automation.AutomationProperties.SetName(toggle,check.Text);
            C.Grid.SetColumn(toggle,1);row.Children.Add(toggle);
            toggle.Click+=(_,_)=>check.Checked=toggle.IsChecked==true;
            void SyncCheck(){toggle.IsChecked=check.Checked;toggle.IsEnabled=check.Enabled;label.Text=check.Text;}
            EventHandler handler=(_,_)=>{if(!disposed)foreach(var sync in refresh.ToArray())sync();};check.CheckedChanged+=handler;unsubscribe.Add(()=>check.CheckedChanged-=handler);
            var surfaceRow=new C.Border{Child=row,Background=B(Appearance.CardHex),BorderBrush=B(Appearance.LineHex),BorderThickness=new W.Thickness(1),CornerRadius=new W.CornerRadius(12),Padding=new W.Thickness(14,6,10,6)};
            Watch(check,surfaceRow,SyncCheck);Add(parent,surfaceRow);return;
        }
        if(c is F.Button button){
            var action=Button(button.Text,()=>{button.PerformClick();if(!disposed&&!owner.IsDisposed)foreach(var sync in refresh.ToArray())sync();});
            if(button.Text.StartsWith("Αποθήκευση",StringComparison.Ordinal)){action.Background=(M.Brush)root.FindResource("Accent");action.Foreground=B("#FFFFFF");action.BorderBrush=B("#0A84FF");}
            else if(button.Text.StartsWith("Απενεργοποίηση",StringComparison.Ordinal)){action.Background=B("#FFF1F0");action.Foreground=B("#FF3B30");action.BorderBrush=B("#FFD5D2");}
            else{action.Background=B(Appearance.CardHex);action.Foreground=B(Appearance.InkHex);action.BorderBrush=B(Appearance.LineHex);}
            Watch(button,action,()=>{action.Content=button.Text;action.IsEnabled=button.Enabled;action.Visibility=button.Visible?W.Visibility.Visible:W.Visibility.Collapsed;});
            Add(parent,action);return;
        }
        if(c is F.Label labelControl){
            var text=Text(labelControl.Text,Math.Clamp(labelControl.Font.Size*1.35,13,25),labelControl.Font.Bold||labelControl.Font.Size>=14);
            Watch(labelControl,text,()=>{text.Text=labelControl.Text;text.Visibility=labelControl.Visible?W.Visibility.Visible:W.Visibility.Collapsed;});
            Add(parent,text);return;
        }
        if(c is Surface surface&&surface.Name=="SettingsCard"){
            var content=new C.StackPanel();
            var card=new C.Border{Child=content,Padding=T(root.ActualWidth<760?16:20),Background=B(Appearance.CardHex),BorderBrush=B(Appearance.LineHex),BorderThickness=new W.Thickness(1),CornerRadius=new W.CornerRadius(16),
                Effect=new M.Effects.DropShadowEffect{BlurRadius=22,ShadowDepth=1,Opacity=Appearance.Light?0.08:0.22,Color=M.Colors.Black}};
            foreach(F.Control child in surface.Controls)Render(child,content);Add(parent,card);return;
        }
        foreach(F.Control child in c.Controls)Render(child,parent);
    }
    public void Dispose(){
        if(disposed)return;disposed=true;owner.Shown-=OnShown;source.EnabledChanged-=OnSourceEnabled;Appearance.Changed-=OnAppearance;
        foreach(var release in unsubscribe)release();unsubscribe.Clear();refresh.Clear();
        if(!host.IsDisposed){host.Child=null;host.Dispose();}
    }
}
