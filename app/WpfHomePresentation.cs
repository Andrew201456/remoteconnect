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
    readonly C.Border local,remote;
    bool disposed;
    Action? updateState,copyState;
    internal void RefreshUpdateIndicator()=>updateState?.Invoke();
    internal void RefreshCopyIndicator()=>copyState?.Invoke();
    internal W.FrameworkElement View=>root;
    internal WpfHomePresentation(F.Control container,F.Control native,F.TextBox own,F.TextBox peer,F.TextBox secret,
        F.Button copy,F.Button connect,F.Button settings,F.Button history,F.Button update,F.Button exit,
        F.Button stop,F.Button resume,F.Button retry,F.Label status,F.Label updateProgress,F.Control connecting,Action<C.Button> showHistory)
    {
        root=(C.Grid)W.Markup.XamlReader.Parse(Layout);WpfDesign.Install(root);
        root.Background=(M.Brush)root.FindResource("Backdrop");
        cards=Find<C.Grid>("Cards");local=Find<C.Border>("LocalCard");remote=Find<C.Border>("RemoteCard");
        foreach(var card in new[]{local,remote})card.SetResourceReference(W.FrameworkElement.StyleProperty,"Card");
        Find<C.ContentControl>("BrandIcon").Content=WpfDesign.Icon("flame",34);
        Find<C.ContentControl>("LocalIcon").Content=WpfDesign.Icon("display",25);
        Find<C.ContentControl>("RemoteIcon").Content=WpfDesign.Icon("connect",25);
        BindText(own,Find<C.TextBox>("DeviceId"));BindText(peer,Find<C.TextBox>("PeerId"));
        var password=Find<C.PasswordBox>("PeerPassword");bool changing=false;
        password.PasswordChanged+=(_,_)=>{if(!changing)secret.Text=password.Password;};
        Observe(secret,()=>{changing=true;try{if(password.Password!=secret.Text)password.Password=secret.Text;password.IsEnabled=secret.Enabled;}finally{changing=false;}});
        EventHandler focusPassword=(_,_)=>password.Focus();secret.GotFocus+=focusPassword;release.Add(()=>secret.GotFocus-=focusPassword);
        var id=Find<C.TextBox>("PeerId");
        id.PreviewKeyDown+=(_,e)=>{if(e.Key==W.Input.Key.Enter){e.Handled=true;password.Focus();}};
        password.PreviewKeyDown+=(_,e)=>{if(e.Key==W.Input.Key.Enter){e.Handled=true;connect.PerformClick();}};
        BindButton(copy,"Copy","copy","");BindButton(connect,"Connect","connect");
        Find<C.Button>("Connect").SetResourceReference(C.Control.BackgroundProperty,"Accent");
        copyState=()=>Find<C.Button>("Copy").Content=WpfDesign.Label("",copy is ActionButton {Glyph:ButtonGlyph.Check}?"check":"copy");
        BindButton(settings,"Settings","settings");BindButton(update,"Update","refresh","Έλεγχος νέων εκδόσεων");BindButton(exit,"Exit","exit");
        BindButton(stop,"Stop","shield");BindButton(resume,"Resume","shield");BindButton(retry,"Retry","refresh");
        var historyAction=Find<C.Button>("History");historyAction.Content=WpfDesign.Label("Ιστορικό","history");
        historyAction.Click+=(_,_)=>showHistory(historyAction);
        Observe(history,()=>historyAction.IsEnabled=history.Enabled);
        Find<C.TextBlock>("Version").Text="v"+Updater.Current.ToString(3);
        Observe(status,()=>{
            Find<C.TextBlock>("ConnectionStatus").Text=status.Text;
            Find<System.Windows.Shapes.Ellipse>("StatusDot").Fill=WpfDesign.Brush(status.Text.StartsWith("Online",StringComparison.Ordinal)?"#65DEB7":"#B69BCF");
        });
        Observe(connecting,()=>Find<C.ProgressBar>("Connecting").Visibility=connecting.Visible?W.Visibility.Visible:W.Visibility.Collapsed);
        updateState=()=>{
            var text=Find<C.TextBlock>("UpdateStatus");text.Text=updateProgress.Text;
            text.Visibility=updateProgress.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            var progress=Find<C.ProgressBar>("Download");
            progress.Visibility=updateProgress.Visible&&update is ActionButton {ShowsUpdateProgress:true}?W.Visibility.Visible:W.Visibility.Collapsed;
            int? percent=(update as ActionButton)?.UpdatePercent;
            progress.IsIndeterminate=!percent.HasValue;progress.Value=percent??0;
        };
        Observe(updateProgress,updateState);
        host=new ElementHost{Name="WpfHomeHost",Dock=F.DockStyle.Fill,Child=root,TabIndex=0};
        // Native accessibility fallback is built once, then covered. Tab traversal
        // belongs exclusively to WPF while that presentation is active.
        void DisableTabs(F.Control control){control.TabStop=false;foreach(F.Control child in control.Controls)DisableTabs(child);}
        DisableTabs(native);container.Controls.Add(host);host.BringToFront();
        root.SizeChanged+=(_,_)=>ArrangeCards();ArrangeCards();
    }
    internal T Find<T>(string name) where T:W.FrameworkElement=>(T)root.FindName(name);
    internal static bool StackCards(double width)=>width<760;
    void ArrangeCards(){
        bool stack=StackCards(root.ActualWidth);
        C.Grid.SetColumn(remote,stack?0:1);C.Grid.SetRow(remote,stack?1:0);
        local.Margin=new W.Thickness(0,0,stack?0:10,stack?16:0);
        remote.Margin=new W.Thickness(stack?0:10,0,0,0);
        cards.ColumnDefinitions[1].Width=stack?new W.GridLength(0):new W.GridLength(1,W.GridUnitType.Star);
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
        Observe(source,()=>{button.Content=WpfDesign.Label(caption??source.Text,icon);button.IsEnabled=source.Enabled;
            button.Visibility=source.Visible?W.Visibility.Visible:W.Visibility.Collapsed;
            W.Automation.AutomationProperties.SetName(button,source.AccessibleName??source.Text);});
    }
    void Observe(F.Control source,Action sync){
        void Update(object? sender,EventArgs e){if(!disposed)sync();}
        source.TextChanged+=Update;source.EnabledChanged+=Update;source.VisibleChanged+=Update;
        release.Add(()=>{source.TextChanged-=Update;source.EnabledChanged-=Update;source.VisibleChanged-=Update;});sync();
    }
    public void Dispose(){if(disposed)return;disposed=true;foreach(var action in release)action();release.Clear();updateState=copyState=null;if(!host.IsDisposed){host.Child=null;host.Dispose();}}
    const string Layout="""
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Name="HomeWorkspace" KeyboardNavigation.TabNavigation="Cycle">
 <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
 <Grid IsHitTestVisible="False" Grid.RowSpan="3" ClipToBounds="True"><Ellipse Width="670" Height="460" HorizontalAlignment="Left" VerticalAlignment="Top" Margin="-170,-260,0,0"><Ellipse.Fill><RadialGradientBrush><GradientStop Color="#386D3FA5"/><GradientStop Color="#006D3FA5" Offset="1"/></RadialGradientBrush></Ellipse.Fill></Ellipse><Ellipse Width="650" Height="650" HorizontalAlignment="Right" VerticalAlignment="Bottom" Margin="0,0,-300,-350"><Ellipse.Fill><RadialGradientBrush><GradientStop Color="#283F6B9E"/><GradientStop Color="#003F6B9E" Offset="1"/></RadialGradientBrush></Ellipse.Fill></Ellipse></Grid>
 <Grid Margin="26,19,26,12"><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions><ContentControl Name="BrandIcon" VerticalAlignment="Center"/><StackPanel Grid.Column="1"><TextBlock Text="FlameDesk" FontSize="26" FontWeight="SemiBold"/><TextBlock Text="Απομακρυσμένη υποστήριξη" Foreground="#B2A5C8" FontSize="12"/></StackPanel><Button Name="History" Grid.Column="2" Margin="0,0,8,0" VerticalAlignment="Center"/><Button Name="Settings" Grid.Column="3" VerticalAlignment="Center"/></Grid>
 <ScrollViewer Grid.Row="1" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" Padding="26,16,26,22">
 <Grid Name="Cards" MaxWidth="1160" VerticalAlignment="Center"><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
  <Border Name="LocalCard" VerticalAlignment="Top"><StackPanel>
   <StackPanel Orientation="Horizontal" Margin="0,0,0,22"><ContentControl Name="LocalIcon"/><TextBlock Text="Ο υπολογιστής μου" FontSize="20" FontWeight="SemiBold" VerticalAlignment="Center"/></StackPanel>
   <TextBlock Text="ID ΣΥΣΚΕΥΗΣ" Foreground="#B8A7CB" FontSize="11" Margin="0,0,0,8"/>
   <Grid><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions><TextBox Name="DeviceId" FontSize="26" FontWeight="SemiBold" AutomationProperties.Name="Το ID μου"/><Button Name="Copy" Grid.Column="1" Margin="8,0,0,0" Padding="12" ToolTip="Αντιγραφή του ID"/></Grid>
   <TextBlock Text="Μοιράσου το ID σου για να δεχτείς σύνδεση." Foreground="#B6A9C8" FontSize="12" TextWrapping="Wrap" Margin="0,12,0,20"/>
   <Border Background="#70202431" BorderBrush="#42566F65" BorderThickness="1" CornerRadius="12" Padding="13"><StackPanel><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions><Ellipse Name="StatusDot" Width="7" Height="7" Margin="0,5,10,0" VerticalAlignment="Top"/><TextBlock Name="ConnectionStatus" Grid.Column="1" TextWrapping="Wrap" FontSize="13" AutomationProperties.LiveSetting="Polite"/></Grid><ProgressBar Name="Connecting" Height="4" Margin="0,12,0,0" IsIndeterminate="True" Foreground="#BB8AF3" Background="#302D3B"/></StackPanel></Border>
   <WrapPanel Margin="0,14,0,0"><Button Name="Stop" Margin="0,0,8,0" Background="#65304449"/><Button Name="Resume" Margin="0,0,8,0"/><Button Name="Retry"/></WrapPanel>
  </StackPanel></Border>
  <Border Name="RemoteCard" Grid.Column="1" VerticalAlignment="Top"><StackPanel>
   <StackPanel Orientation="Horizontal" Margin="0,0,0,22"><ContentControl Name="RemoteIcon"/><TextBlock Text="Σύνδεση σε άλλο PC" FontSize="20" FontWeight="SemiBold" VerticalAlignment="Center"/></StackPanel>
   <Label Target="{Binding ElementName=PeerId}" Content="ID υπολογιστή" Foreground="#C6B9D8" Padding="0,0,0,7"/>
   <TextBox Name="PeerId" AutomationProperties.Name="ID υπολογιστή"/>
   <Label Target="{Binding ElementName=PeerPassword}" Content="Κωδικός πρόσβασης" Foreground="#C6B9D8" Padding="0,16,0,7"/>
   <PasswordBox Name="PeerPassword" MaxLength="256" AutomationProperties.Name="Κωδικός πρόσβασης"/>
   <Button Name="Connect" FontWeight="SemiBold" FontSize="16" MinHeight="49" Margin="0,22,0,0"/>
  </StackPanel></Border>
 </Grid></ScrollViewer>
 <Border Grid.Row="2" BorderBrush="#354E3E63" BorderThickness="0,1,0,0" Background="#40140F21" Padding="26,12"><Grid><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions><Button Name="Update" HorizontalAlignment="Left"/><TextBlock Name="Version" Grid.Column="1" Foreground="#A89CB9" VerticalAlignment="Center" Margin="15,0"/><Button Name="Exit" Grid.Column="2" Background="#492C263C"/><TextBlock Name="UpdateStatus" Grid.Row="1" Grid.ColumnSpan="3" TextWrapping="Wrap" Margin="0,7,0,0" FontSize="12" Foreground="#D5B6F9" AutomationProperties.LiveSetting="Polite"/><ProgressBar Name="Download" Grid.Row="2" Grid.ColumnSpan="3" Height="3" Foreground="#B688ED" Background="#31263D" Margin="0,7,0,0"/></Grid></Border>
</Grid>
""";
}
