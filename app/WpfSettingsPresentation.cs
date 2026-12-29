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
        Foreground=B(strong?"#F7F6FF":"#D8D7E9"),TextWrapping=W.TextWrapping.Wrap
    };
    internal WpfSettingsPresentation(SettingsWorkspace source,F.Form owner){this.source=source;this.owner=owner;}
    internal void Attach(){
        if(F.SystemInformation.HighContrast)return;
        foreach(var input in Descendants(source).OfType<F.TextBox>().Where(x=>x.UseSystemPasswordChar))passwordInputs.Add(input);
        root.Background=new M.RadialGradientBrush((M.Color)M.ColorConverter.ConvertFromString("#28233C"),(M.Color)M.ColorConverter.ConvertFromString("#11111A")){Center=new W.Point(.18,.05),GradientOrigin=new W.Point(.18,.05),RadiusX=.9,RadiusY=.8};
        InstallDarkResources(root);
        root.Background=(M.Brush)root.FindResource("Backdrop");
        root.SetValue(W.Input.KeyboardNavigation.TabNavigationProperty,W.Input.KeyboardNavigationMode.Cycle);
        root.ColumnDefinitions.Add(new C.ColumnDefinition{Width=new W.GridLength(228)});
        root.SizeChanged+=(_,_)=>{root.ColumnDefinitions[0].Width=new W.GridLength(root.ActualWidth<760?196:228);page.Margin=T(root.ActualWidth<760?16:28);};
        root.ColumnDefinitions.Add(new C.ColumnDefinition());
        var side=new C.Border{Background=B("#CC191925"),BorderBrush=B("#39374B"),BorderThickness=new W.Thickness(0,0,1,0),Padding=new W.Thickness(16,22,16,16),Child=new C.ScrollViewer{Content=nav,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=C.ScrollBarVisibility.Disabled}};
        var brand=new C.StackPanel{Orientation=C.Orientation.Horizontal,Margin=new W.Thickness(0,0,0,3)};
        var logo=AppBrand.CreateLogo(30);logo.Margin=new W.Thickness(0,0,9,0);brand.Children.Add(logo);
        brand.Children.Add(Text(Program.AppName,20,true));nav.Children.Add(brand);
        var caption=Text("ΡΥΘΜΙΣΕΙΣ",12);caption.Margin=new W.Thickness(0,5,0,24);nav.Children.Add(caption);
        root.Children.Add(side);
        page.Margin=T(28);scroll.Content=page;C.Grid.SetColumn(scroll,1);root.Children.Add(scroll);
        foreach(var button in Descendants(source).OfType<ActionButton>().Where(x=>x.Name.StartsWith("SettingsNav_",StringComparison.Ordinal))){
            string key=button.Name["SettingsNav_".Length..];
            var link=Button(button.Text,()=>Select(key));link.Content=WpfDesign.Label(button.Text,key);
            W.Automation.AutomationProperties.SetName(link,button.Text);link.HorizontalContentAlignment=W.HorizontalAlignment.Left;
            link.MinHeight=48;link.Padding=new W.Thickness(12,10,12,10);link.Margin=new W.Thickness(0,0,0,8);nav.Children.Add(link);links.Add(button,link);
        }
        // Keep the original controls mounted for native event handlers and
        // effective Enabled/Visible state; the opaque WPF host covers them.
        foreach(var control in Descendants(source))control.TabStop=false;
        host.Child=root;owner.Controls.Add(host);host.BringToFront();
        owner.Shown+=OnShown;
        source.EnabledChanged+=OnSourceEnabled;
        Select(active);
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
            pair.Value.Background=selected?B("#3C305D"):M.Brushes.Transparent;
            pair.Value.BorderBrush=selected?B("#685494"):M.Brushes.Transparent;
            W.Automation.AutomationProperties.SetItemStatus(pair.Value,selected?"Επιλεγμένο":"");
        }
        foreach(var release in unsubscribe)release();unsubscribe.Clear();refresh.Clear();page.Children.Clear();
        var current=Descendants(source).FirstOrDefault(c=>c.Name=="SettingsPage_"+key);
        if(current==null)return;
        foreach(F.Control child in current.Controls)Render(child,page);
        scroll.ScrollToTop();WpfDesign.Reveal(page);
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
                var password=new C.PasswordBox{Password=input.Text,MaxLength=input.MaxLength,Background=B("#151520"),Foreground=B("#F5EFFF"),BorderBrush=B("#4A495F"),Padding=T(10),FontSize=16};
                var plain=new C.TextBox{Text=input.Text,MaxLength=input.MaxLength,Background=B("#151520"),Foreground=B("#F5EFFF"),BorderBrush=B("#4A495F"),Padding=T(10),FontSize=16};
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
                MinHeight=input.Multiline?100:40,Padding=T(10),Background=B("#151520"),Foreground=B("#F5EFFF"),BorderBrush=B("#4A495F"),FontSize=15};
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
            var surfaceRow=new C.Border{Child=row,Background=B("#302D2B40"),CornerRadius=new W.CornerRadius(10),Padding=new W.Thickness(12,4,8,4)};
            Watch(check,surfaceRow,SyncCheck);Add(parent,surfaceRow);return;
        }
        if(c is F.Button button){
            var action=Button(button.Text,()=>{button.PerformClick();if(!disposed&&!owner.IsDisposed)foreach(var sync in refresh.ToArray())sync();});
            if(button.Text.StartsWith("Αποθήκευση",StringComparison.Ordinal)){action.Background=(M.Brush)root.FindResource("Accent");action.BorderBrush=B("#956DF4");}
            if(button.Text.StartsWith("Απενεργοποίηση",StringComparison.Ordinal)){action.Background=B("#51263D");action.BorderBrush=B("#98516D");}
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
            var card=new C.Border{Child=content,Padding=T(root.ActualWidth<760?20:26)};card.SetResourceReference(W.FrameworkElement.StyleProperty,"Card");
            foreach(F.Control child in surface.Controls)Render(child,content);Add(parent,card);return;
        }
        foreach(F.Control child in c.Controls)Render(child,parent);
    }
    public void Dispose(){
        if(disposed)return;disposed=true;owner.Shown-=OnShown;source.EnabledChanged-=OnSourceEnabled;
        foreach(var release in unsubscribe)release();unsubscribe.Clear();refresh.Clear();
        if(!host.IsDisposed){host.Child=null;host.Dispose();}
    }
}
