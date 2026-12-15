using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

// One resource dictionary for the home, settings and shell popups. Kept in C# so
// the existing regression executable compiles exactly the same UI resources.
internal static class WpfDesign
{
    internal static M.SolidColorBrush Brush(string color) => new((M.Color)M.ColorConverter.ConvertFromString(color));
    internal static void Install(W.FrameworkElement root)
    {
        root.Resources.MergedDictionaries.Add((W.ResourceDictionary)W.Markup.XamlReader.Parse(Resources));
        root.UseLayoutRounding=true;
        root.SnapsToDevicePixels=true;
        root.SetValue(C.TextBlock.FontFamilyProperty,new M.FontFamily("Segoe UI"));
        root.SetValue(C.TextBlock.ForegroundProperty,Brush("#F4EEFF"));
        root.SetValue(C.TextBlock.FontSizeProperty,14d);
    }
    internal static C.TextBlock Text(string text,double size=14,bool strong=false)=>new(){Text=text,FontSize=size,
        FontWeight=strong?W.FontWeights.SemiBold:W.FontWeights.Normal,TextWrapping=W.TextWrapping.Wrap,Foreground=Brush(strong?"#FAF7FF":"#C0B6D3")};
    internal static C.Grid Label(string text,string icon)
    {
        var row=new C.Grid{VerticalAlignment=W.VerticalAlignment.Center};
        var glyph=Icon(icon);glyph.Margin=new W.Thickness(0);
        row.ColumnDefinitions.Add(new C.ColumnDefinition{Width=W.GridLength.Auto});
        row.Children.Add(glyph);
        if(!string.IsNullOrEmpty(text)){
            row.ColumnDefinitions.Add(new C.ColumnDefinition());
            var label=new C.TextBlock{Text=text,TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(10,0,0,0),VerticalAlignment=W.VerticalAlignment.Center};
            C.Grid.SetColumn(label,1);row.Children.Add(label);
        }
        return row;
    }

    internal static W.FrameworkElement Icon(string name,double size=20)
    {
        if(name=="flame")return AppBrand.CreateLogo(size);
        string data=name switch {
            "check"=>"M3,12 L9,18 22,4",
            "copy"=>"M8,7 L20,7 20,22 8,22 Z M4,17 L3,17 3,2 15,2 15,3",
            "connect"=>"M3,5 L17,5 17,16 3,16 Z M7,21 L13,21 M10,16 L10,21 M14,11 L23,11 M20,8 L23,11 20,14",
            "history"=>"M4,8 A9,9 0 1 1 3,16 M4,2 L4,8 10,8 M12,6 L12,12 16,15",
            "settings" or "general"=>"M12,8 A4,4 0 1 1 11.99,8 M10,2 L14,2 15,5 18,6 21,5 23,9 21,12 23,15 21,19 18,18 15,20 14,23 10,23 9,20 6,18 3,19 1,15 3,12 1,9 3,5 6,6 9,5 Z",
            "shield" or "access"=>"M12,2 L21,5 20,15 Q18,20 12,23 Q6,20 4,15 L3,5 Z M8,12 L11,15 17,9",
            "display"=>"M2,3 L22,3 22,17 2,17 Z M12,17 L12,22 M7,22 L17,22",
            "audio"=>"M3,9 L7,9 13,4 13,20 7,15 3,15 Z M17,7 Q23,12 17,17",
            "files"=>"M2,7 L10,7 12,4 22,4 22,21 2,21 Z",
            "exit"=>"M10,3 L3,3 3,21 10,21 M9,12 L23,12 M18,7 L23,12 18,17",
            "minimize"=>"M4,17 L20,17",
            "maximize"=>"M4,4 L20,4 20,20 4,20 Z",
            "restore"=>"M7,4 L20,4 20,17 M4,7 L17,7 17,20 4,20 Z",
            "close"=>"M5,5 L19,19 M19,5 L5,19",
            "download"=>"M12,2 L12,16 M7,11 L12,16 17,11 M3,17 L3,22 21,22 21,17",
            "refresh"=>"M20,7 A9,9 0 1 0 21,16 M20,2 L20,8 14,8",
            "advanced"=>"M3,5 L21,5 M3,12 L21,12 M3,19 L21,19 M8,2 L8,8 M16,9 L16,15 M10,16 L10,22",
            _=>"M12,2 A10,10 0 1 1 11.99,2 M12,10 L12,18 M12,6 L12,7"
        };
        // A fixed design canvas includes stroke clearance. The Viewbox scales
        // the whole glyph, including its stroke, into even the smallest badge.
        var canvas=new C.Canvas{Width=28,Height=28};
        canvas.Children.Add(new System.Windows.Shapes.Path{Data=M.Geometry.Parse(data),Stroke=Brush("#D8C6F9"),StrokeThickness=1.6,
            StrokeStartLineCap=M.PenLineCap.Round,StrokeEndLineCap=M.PenLineCap.Round,StrokeLineJoin=M.PenLineJoin.Round,
            RenderTransform=new M.TranslateTransform(2,2),IsHitTestVisible=false});
        return new C.Viewbox{Child=canvas,Stretch=M.Stretch.Uniform,StretchDirection=C.StretchDirection.DownOnly,
            Width=size,Height=size,Margin=new W.Thickness(0,0,10,0),VerticalAlignment=W.VerticalAlignment.Center,IsHitTestVisible=false};
    }

    internal static void Reveal(W.UIElement element)
    {
        if(!W.SystemParameters.ClientAreaAnimation)return;
        element.BeginAnimation(W.UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(160)));
    }
    internal const string Resources="""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <LinearGradientBrush x:Key="Backdrop" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#17161E"/><GradientStop Color="#111217" Offset=".48"/><GradientStop Color="#15141B" Offset="1"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="Glass" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#E0272532"/><GradientStop Color="#F01C1C26" Offset="1"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="Accent" StartPoint="0,0" EndPoint="1,.8"><GradientStop Color="#9657EE"/><GradientStop Color="#6B3AC9" Offset=".55"/><GradientStop Color="#AD4BC8" Offset="1"/></LinearGradientBrush>
 <Style x:Key="Card" TargetType="Border"><Setter Property="Background" Value="{StaticResource Glass}"/><Setter Property="BorderBrush" Value="#514A60"/><Setter Property="BorderThickness" Value="1"/><Setter Property="CornerRadius" Value="22"/><Setter Property="Padding" Value="26"/><Setter Property="Effect"><Setter.Value><DropShadowEffect BlurRadius="28" ShadowDepth="9" Opacity=".22" Color="#080512"/></Setter.Value></Setter></Style>
 <LinearGradientBrush x:Key="ButtonGlass" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#624B3E61"/><GradientStop Offset="1" Color="#752B243C"/></LinearGradientBrush>
 <Style TargetType="Button">
  <Setter Property="Foreground" Value="#F7F1FF"/><Setter Property="Background" Value="{StaticResource ButtonGlass}"/><Setter Property="BorderBrush" Value="#79628F"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="16,10"/><Setter Property="MinHeight" Value="40"/><Setter Property="HorizontalContentAlignment" Value="Center"/><Setter Property="VerticalContentAlignment" Value="Center"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/><Setter Property="FontSize" Value="14"/><Setter Property="Cursor" Value="Hand"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
   <Border x:Name="Frame" CornerRadius="11" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
    <Grid><Border x:Name="Highlight" CornerRadius="10" Background="White" Opacity="0" IsHitTestVisible="False"/>
     <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" RecognizesAccessKey="True"/>
    </Grid>
   </Border>
   <ControlTemplate.Triggers>
    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Highlight" Property="Opacity" Value=".055"/><Setter TargetName="Frame" Property="BorderBrush" Value="#A08AB8"/></Trigger>
    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#E0C0FF"/></Trigger>
    <Trigger Property="IsPressed" Value="True"><Setter TargetName="Highlight" Property="Background" Value="#100A1F"/><Setter TargetName="Highlight" Property="Opacity" Value=".22"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".45"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="TextBox"><Setter Property="Background" Value="#A0141224"/><Setter Property="Foreground" Value="#F8F3FF"/><Setter Property="CaretBrush" Value="#E5C5FF"/><Setter Property="BorderBrush" Value="#746087"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="14,11"/><Setter Property="MinHeight" Value="44"/><Setter Property="FontSize" Value="16"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox"><Border x:Name="Frame" CornerRadius="11" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"><ScrollViewer x:Name="PART_ContentHost"/></Border><ControlTemplate.Triggers><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#CEA2FF"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".45"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="PasswordBox"><Setter Property="Background" Value="#A0141224"/><Setter Property="Foreground" Value="#F8F3FF"/><Setter Property="CaretBrush" Value="#E5C5FF"/><Setter Property="BorderBrush" Value="#746087"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="14,11"/><Setter Property="MinHeight" Value="44"/><Setter Property="FontSize" Value="16"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="PasswordBox"><Border x:Name="Frame" CornerRadius="11" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"><ScrollViewer x:Name="PART_ContentHost"/></Border><ControlTemplate.Triggers><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#CEA2FF"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".45"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="ToggleButton"><Setter Property="Width" Value="46"/><Setter Property="Height" Value="26"/><Setter Property="Cursor" Value="Hand"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToggleButton"><Border x:Name="Track" CornerRadius="13" Background="#51465F" BorderBrush="#857198" BorderThickness="1"><Border x:Name="Knob" Background="#FAF7FF" Width="18" Height="18" CornerRadius="9" Margin="3" HorizontalAlignment="Left"/></Border><ControlTemplate.Triggers><Trigger Property="IsChecked" Value="True"><Setter TargetName="Track" Property="Background" Value="{StaticResource Accent}"/><Setter TargetName="Knob" Property="HorizontalAlignment" Value="Right"/></Trigger><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Track" Property="BorderBrush" Value="White"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".4"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="ProgressBar"><Setter Property="Height" Value="4"/><Setter Property="Background" Value="#382B46"/><Setter Property="Foreground" Value="{StaticResource Accent}"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ProgressBar">
   <Grid x:Name="PART_Track" ClipToBounds="True"><Border CornerRadius="2" Background="{TemplateBinding Background}"/>
    <Border x:Name="PART_Indicator" HorizontalAlignment="Left" CornerRadius="2" Background="{TemplateBinding Foreground}"/>
    <Border x:Name="Pending" CornerRadius="2" Background="{TemplateBinding Foreground}" Opacity=".35" Visibility="Collapsed"/>
   </Grid><ControlTemplate.Triggers><Trigger Property="IsIndeterminate" Value="True"><Setter TargetName="PART_Indicator" Property="Visibility" Value="Collapsed"/><Setter TargetName="Pending" Property="Visibility" Value="Visible"/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ScrollBar"><Setter Property="Width" Value="10"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar"><Border Background="#171326" CornerRadius="5"><Track x:Name="PART_Track" IsDirectionReversed="True"><Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#76558E" CornerRadius="5" Margin="2"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton></Track></Border></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="ContextMenu"><Setter Property="Background" Value="#F51E182E"/><Setter Property="Foreground" Value="#EEE5FA"/><Setter Property="BorderBrush" Value="#725986"/><Setter Property="Padding" Value="7"/><Setter Property="MaxWidth" Value="420"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ContextMenu"><Border CornerRadius="14" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" Padding="{TemplateBinding Padding}"><ScrollViewer VerticalScrollBarVisibility="Auto" CanContentScroll="True"><StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle"/></ScrollViewer></Border></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="MenuItem"><Setter Property="Padding" Value="12,10"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem"><Border x:Name="Item" CornerRadius="8" Background="Transparent" Padding="{TemplateBinding Padding}"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="28"/><ColumnDefinition Width="*"/><ColumnDefinition Width="22"/></Grid.ColumnDefinitions><ContentPresenter ContentSource="Icon" VerticalAlignment="Center"/><ContentPresenter Grid.Column="1" ContentSource="Header" VerticalAlignment="Center"/><Ellipse x:Name="Check" Grid.Column="2" Width="6" Height="6" Fill="#BD89F3" Visibility="Collapsed"/></Grid></Border><ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Item" Property="Background" Value="#58436F"/></Trigger><Trigger Property="IsChecked" Value="True"><Setter TargetName="Check" Property="Visibility" Value="Visible"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".55"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="Separator"><Setter Property="Margin" Value="10,5"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Separator"><Border Height="1" Background="#50405F"/></ControlTemplate></Setter.Value></Setter></Style>
</ResourceDictionary>
""";
}
