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
    bool disposed;
    string active="access";
    static M.SolidColorBrush B(string hex)=>new((M.Color)M.ColorConverter.ConvertFromString(hex));
    static W.Thickness T(double v)=>new(v);
    static C.TextBlock Text(string text,double size=14,bool strong=false)=>new(){
        Text=text,FontSize=size,FontWeight=strong?W.FontWeights.SemiBold:W.FontWeights.Normal,
        Foreground=B(strong?"#FAF6FF":"#D7CEE8"),TextWrapping=W.TextWrapping.Wrap
    };
    internal WpfSettingsPresentation(SettingsWorkspace source,F.Form owner){this.source=source;this.owner=owner;}
    internal void Attach(){
        if(F.SystemInformation.HighContrast)return;
        root.Background=new M.RadialGradientBrush((M.Color)M.ColorConverter.ConvertFromString("#34204E"),(M.Color)M.ColorConverter.ConvertFromString("#100E20")){Center=new W.Point(.18,.05),GradientOrigin=new W.Point(.18,.05),RadiusX=.9,RadiusY=.8};
        InstallDarkResources(root);
        root.ColumnDefinitions.Add(new C.ColumnDefinition{Width=new W.GridLength(238)});
        root.ColumnDefinitions.Add(new C.ColumnDefinition());
        var side=new C.Border{Background=B("#211831"),Padding=T(16),Child=nav};
        nav.Children.Add(Text("FlameDesk",27,true));
        var caption=Text("ΡΥΘΜΙΣΕΙΣ",12);caption.Margin=new W.Thickness(0,5,0,24);nav.Children.Add(caption);
        root.Children.Add(side);
        page.Margin=T(28);scroll.Content=page;C.Grid.SetColumn(scroll,1);root.Children.Add(scroll);
        foreach(var button in Descendants(source).OfType<ActionButton>().Where(x=>x.Name.StartsWith("SettingsNav_",StringComparison.Ordinal))){
            string key=button.Name["SettingsNav_".Length..];
            var link=Button((key switch {"access"=>"◇","general"=>"⚙","display"=>"▣","audio"=>"♫","files"=>"▱","advanced"=>"☷",_=>"ⓘ"})+"   "+button.Text,()=>Select(key));link.HorizontalContentAlignment=W.HorizontalAlignment.Left;
            link.Margin=new W.Thickness(0,0,0,7);nav.Children.Add(link);links.Add(button,link);
        }
        // Keep the original controls mounted for native event handlers and
        // effective Enabled/Visible state; the opaque WPF host covers them.
        host.Child=root;owner.Controls.Add(host);host.BringToFront();
        owner.Shown+=OnShown;
        Select(active);
    }
    void OnShown(object? sender,EventArgs e)=>Select(active);
    static IEnumerable<F.Control> Descendants(F.Control c){
        foreach(F.Control child in c.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}
    }
    void Select(string key){
        if(disposed||!source.Enabled)return;
        active=key;source.SelectPage(key);
        foreach(var pair in links)pair.Value.Background=B(pair.Key.Name=="SettingsNav_"+key?"#7037B2":"#211831");
        foreach(var release in unsubscribe)release();unsubscribe.Clear();refresh.Clear();page.Children.Clear();
        var current=Descendants(source).FirstOrDefault(c=>c.Name=="SettingsPage_"+key);
        if(current==null)return;
        foreach(F.Control child in current.Controls)Render(child,page);
        scroll.ScrollToTop();
    }
    static C.Button Button(string title,Action click){
        var b=new C.Button{Content=title,Foreground=B("#F5EFFF"),Background=B("#55308A"),BorderBrush=B("#8053B2"),
            BorderThickness=T(1),Padding=new W.Thickness(14,9,14,9),MinHeight=38,FontSize=14,
            HorizontalContentAlignment=W.HorizontalAlignment.Center,Cursor=W.Input.Cursors.Hand};
        var template=new C.ControlTemplate(typeof(C.Button));
        var border=new W.FrameworkElementFactory(typeof(C.Border));
        border.SetValue(C.Border.CornerRadiusProperty,new W.CornerRadius(10));
        border.SetBinding(C.Border.BackgroundProperty,new W.Data.Binding("Background"){RelativeSource=W.Data.RelativeSource.TemplatedParent});
        border.SetBinding(C.Border.BorderBrushProperty,new W.Data.Binding("BorderBrush"){RelativeSource=W.Data.RelativeSource.TemplatedParent});
        border.SetBinding(C.Border.BorderThicknessProperty,new W.Data.Binding("BorderThickness"){RelativeSource=W.Data.RelativeSource.TemplatedParent});
        var presenter=new W.FrameworkElementFactory(typeof(C.ContentPresenter));
        presenter.SetBinding(W.FrameworkElement.MarginProperty,new W.Data.Binding("Padding"){RelativeSource=W.Data.RelativeSource.TemplatedParent});
        presenter.SetBinding(W.FrameworkElement.HorizontalAlignmentProperty,new W.Data.Binding("HorizontalContentAlignment"){RelativeSource=W.Data.RelativeSource.TemplatedParent});
        presenter.SetValue(W.FrameworkElement.VerticalAlignmentProperty,W.VerticalAlignment.Center);
        border.AppendChild(presenter);template.VisualTree=border;
        var disabled=new W.Trigger{Property=W.UIElement.IsEnabledProperty,Value=false};disabled.Setters.Add(new W.Setter(W.UIElement.OpacityProperty,.45));template.Triggers.Add(disabled);
        var hover=new W.Trigger{Property=W.UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new W.Setter(C.Control.BorderBrushProperty,B("#D6A4FF")));template.Triggers.Add(hover);
        b.Template=template;b.Click+=(_,_)=>click();return b;
    }
    void Watch(F.Control original,W.FrameworkElement target,Action update){
        void Sync(object? s,EventArgs e){if(!disposed)update();}
        original.TextChanged+=Sync;original.EnabledChanged+=Sync;original.VisibleChanged+=Sync;
        unsubscribe.Add(()=>{original.TextChanged-=Sync;original.EnabledChanged-=Sync;original.VisibleChanged-=Sync;});
        refresh.Add(update);update();
    }
    static void InstallDarkResources(C.Grid root){
        const string xaml="""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="10"/>
    <Setter Property="Background" Value="#171326"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ScrollBar">
          <Border Background="{TemplateBinding Background}" CornerRadius="5">
            <Track x:Name="PART_Track" IsDirectionReversed="True">
              <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton>
              <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#76539C" CornerRadius="5" Margin="2"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
              <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton>
            </Track>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="TextBox">
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox">
      <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="9" Padding="{TemplateBinding Padding}">
        <ScrollViewer x:Name="PART_ContentHost"/>
      </Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="PasswordBox">
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="PasswordBox">
      <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="9" Padding="{TemplateBinding Padding}">
        <ScrollViewer x:Name="PART_ContentHost"/>
      </Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>
""";
        root.Resources.MergedDictionaries.Add((W.ResourceDictionary)W.Markup.XamlReader.Parse(xaml));
    }
    static void Add(C.Panel parent,W.FrameworkElement child){child.Margin=new W.Thickness(0,0,0,9);parent.Children.Add(child);}
    void Render(F.Control c,C.Panel parent){
        if(c is F.TextBox input){
            if(input.UseSystemPasswordChar){
                var password=new C.PasswordBox{Password=input.Text,MaxLength=input.MaxLength,Background=B("#171326"),Foreground=B("#F5EFFF"),BorderBrush=B("#77529A"),Padding=T(10),FontSize=16};
                var plain=new C.TextBox{Text=input.Text,MaxLength=input.MaxLength,Background=B("#171326"),Foreground=B("#F5EFFF"),BorderBrush=B("#77529A"),Padding=T(10),FontSize=16};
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
                Watch(input,holder,SyncPassword);Add(parent,holder);return;
            }
            var field=new C.TextBox{Text=input.Text,MaxLength=input.MaxLength,AcceptsReturn=input.Multiline,TextWrapping=W.TextWrapping.Wrap,
                VerticalScrollBarVisibility=input.Multiline?C.ScrollBarVisibility.Auto:C.ScrollBarVisibility.Disabled,
                MinHeight=input.Multiline?100:40,Padding=T(10),Background=B("#171326"),Foreground=B("#F5EFFF"),BorderBrush=B("#77529A"),FontSize=15};
            field.TextChanged+=(_,_)=>{if(input.Text!=field.Text)input.Text=field.Text;};
            Watch(input,field,()=>{if(field.Text!=input.Text)field.Text=input.Text;field.IsEnabled=input.Enabled;});Add(parent,field);return;
        }
        if(c is F.CheckBox check){
            var row=new C.Grid();row.ColumnDefinitions.Add(new C.ColumnDefinition());row.ColumnDefinitions.Add(new C.ColumnDefinition{Width=new W.GridLength(54)});
            var label=Text(check.Text);label.VerticalAlignment=W.VerticalAlignment.Center;label.Margin=new W.Thickness(0,0,12,0);row.Children.Add(label);
            var toggle=new C.Primitives.ToggleButton{Width=46,Height=26,Cursor=W.Input.Cursors.Hand};
            var template=new C.ControlTemplate(typeof(C.Primitives.ToggleButton));
            var track=new W.FrameworkElementFactory(typeof(C.Border),"Track");track.SetValue(C.Border.CornerRadiusProperty,new W.CornerRadius(13));track.SetValue(C.Border.BackgroundProperty,B("#4C435D"));
            var knob=new W.FrameworkElementFactory(typeof(C.Border),"Knob");knob.SetValue(W.FrameworkElement.WidthProperty,18d);knob.SetValue(W.FrameworkElement.HeightProperty,18d);
            knob.SetValue(C.Border.CornerRadiusProperty,new W.CornerRadius(9));knob.SetValue(C.Border.BackgroundProperty,B("#FFFFFF"));knob.SetValue(W.FrameworkElement.MarginProperty,T(4));knob.SetValue(W.FrameworkElement.HorizontalAlignmentProperty,W.HorizontalAlignment.Left);track.AppendChild(knob);
            template.VisualTree=track;
            var on=new W.Trigger{Property=C.Primitives.ToggleButton.IsCheckedProperty,Value=true};
            on.Setters.Add(new W.Setter(C.Border.BackgroundProperty,B("#A34DE5"),"Track"));on.Setters.Add(new W.Setter(W.FrameworkElement.HorizontalAlignmentProperty,W.HorizontalAlignment.Right,"Knob"));template.Triggers.Add(on);
            toggle.Template=template;C.Grid.SetColumn(toggle,1);row.Children.Add(toggle);
            toggle.Click+=(_,_)=>{check.Checked=toggle.IsChecked==true;foreach(var sync in refresh.ToArray())sync();};
            void SyncCheck(){toggle.IsChecked=check.Checked;toggle.IsEnabled=check.Enabled;label.Text=check.Text;}
            EventHandler handler=(_,_)=>SyncCheck();check.CheckedChanged+=handler;unsubscribe.Add(()=>check.CheckedChanged-=handler);
            Watch(check,row,SyncCheck);Add(parent,row);return;
        }
        if(c is F.Button button){
            var action=Button(button.Text,()=>{button.PerformClick();if(!disposed&&!owner.IsDisposed)foreach(var sync in refresh.ToArray())sync();});
            if(button.Text.StartsWith("Απενεργοποίηση",StringComparison.Ordinal)){action.Background=B("#51263D");action.BorderBrush=B("#98516D");}
            Watch(button,action,()=>{action.Content=button.Text;action.IsEnabled=button.Enabled;action.Visibility=button.Visible?W.Visibility.Visible:W.Visibility.Collapsed;});
            Add(parent,action);return;
        }
        if(c is F.Label labelControl){
            var text=Text(labelControl.Text,Math.Clamp(labelControl.Font.Size*1.35,12,25),labelControl.Font.Bold);
            Watch(labelControl,text,()=>{text.Text=labelControl.Text;text.Visibility=labelControl.Visible?W.Visibility.Visible:W.Visibility.Collapsed;});
            Add(parent,text);return;
        }
        if(c is Surface surface&&surface.Name=="SettingsCard"){
            var content=new C.StackPanel();
            var card=new C.Border{CornerRadius=new W.CornerRadius(18),Padding=T(20),BorderThickness=T(1),BorderBrush=B("#695087"),
                Background=new M.LinearGradientBrush((M.Color)M.ColorConverter.ConvertFromString("#342345"),(M.Color)M.ColorConverter.ConvertFromString("#211B34"),55),Child=content};
            foreach(F.Control child in surface.Controls)Render(child,content);Add(parent,card);return;
        }
        foreach(F.Control child in c.Controls)Render(child,parent);
    }
    public void Dispose(){
        if(disposed)return;disposed=true;owner.Shown-=OnShown;
        foreach(var release in unsubscribe)release();unsubscribe.Clear();refresh.Clear();
        host.Dispose();
    }
}
