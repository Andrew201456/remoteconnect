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
        M.TextOptions.SetTextFormattingMode(root,M.TextFormattingMode.Display);
        M.TextOptions.SetTextRenderingMode(root,M.TextRenderingMode.Grayscale);
        root.SetValue(C.TextBlock.FontFamilyProperty,new M.FontFamily("Segoe UI"));
        root.SetValue(C.TextBlock.ForegroundProperty,Brush("#F5F5F7"));
        root.SetValue(C.TextBlock.FontSizeProperty,14d);
        if(root is C.ContextMenu popup)popup.Opened+=(_,_)=>Reveal(popup);
    }
    internal static C.TextBlock Text(string text,double size=14,bool strong=false)=>new(){Text=text,FontSize=size,
        FontWeight=strong?W.FontWeights.SemiBold:W.FontWeights.Normal,TextWrapping=W.TextWrapping.Wrap,Foreground=Brush(strong?"#FFFFFF":"#98989D")};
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
            "arrow-right"=>"M4,12 L20,12 M14,6 L20,12 14,18",
            "warning"=>"M12,3 L22,21 2,21 Z M12,9 L12,14 M12,17 L12,18",
            "check"=>"M5,12 L10,17 20,7",
            "copy"=>"M9,8 L19,8 Q21,8 21,10 L21,20 Q21,22 19,22 L9,22 Q7,22 7,20 L7,10 Q7,8 9,8 Z M16,4 L5,4 Q3,4 3,6 L3,17",
            "connect"=>"M3,5 Q3,3 5,3 L17,3 Q19,3 19,5 L19,9 M3,5 L3,15 Q3,17 5,17 L13,17 M8,21 L14,21 M11,17 L11,21 M14,12 L23,12 M19,8 L23,12 19,16",
            "history"=>"M3,11 A9,9 0 1 1 5,18 M3,4 L3,11 10,11 M12,7 L12,12 16,14",
            "clock"=>"M12,4 A8,8 0 1 1 11.9,4 M12,8 L12,12 L16,14",
            "pencil"=>"M14,3 L21,10 L9,22 L3,22 L3,16 Z M12,5 L19,12",
            "lock"=>"M8,11 L8,8 A4,4 0 0 1 16,8 L16,11 M6,11 L18,11 Q20,11 20,13 L20,20 Q20,22 18,22 L6,22 Q4,22 4,20 L4,13 Q4,11 6,11",
            "sun"=>"M12,7 A5,5 0 1 1 11.9,7 M12,1 L12,3 M12,21 L12,23 M1,12 L3,12 M21,12 L23,12 M4,4 L5.5,5.5 M18.5,18.5 L20,20 M20,4 L18.5,5.5 M5.5,18.5 L4,20",
            "moon"=>"M21,14 C19,21 10,24 4.8,18 C-0.2,12 3.5,3.8 10,3 C6.5,10 13.5,17.5 21,14 Z",
            "settings" or "general"=>"M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 M10,2 L14,2 15,5 18,6 21,5 23,9 21,12 23,15 21,19 18,18 15,20 14,23 10,23 9,20 6,18 3,19 1,15 3,12 1,9 3,5 6,6 9,5 Z",
            "shield" or "access"=>"M12,2 L21,5 20,15 Q18,20 12,23 Q6,20 4,15 L3,5 Z M8,12 L11,15 17,9",
            "display"=>"M4,3 L20,3 Q22,3 22,5 L22,16 Q22,18 20,18 L4,18 Q2,18 2,16 L2,5 Q2,3 4,3 Z M12,18 L12,22 M8,22 L16,22",
            "audio"=>"M3,9 L7,9 13,4 13,20 7,15 3,15 Z M17,7 Q23,12 17,17",
            "files"=>"M2,6 Q2,4 4,4 L9,4 12,7 20,7 Q22,7 22,9 L22,18 Q22,20 20,20 L4,20 Q2,20 2,18 Z M2,10 L22,10",
            "trash"=>"M3,6 L21,6 M9,6 L9,3 15,3 15,6 M5,6 L6,20 Q6,21 8,21 L16,21 Q18,21 18,20 L19,6 M10,10 L10,17 M14,10 L14,17",
            "pause"=>"M8,5 L8,19 M16,5 L16,19",
            "resume"=>"M6,4 L20,12 6,20 Z",
            "disconnect"=>"M8,4 L12,8 8,12 M16,12 L12,16 16,20 M2,12 L8,12 M16,12 L22,12",
            "exit"=>"M10,3 L5,3 Q3,3 3,5 L3,19 Q3,21 5,21 L10,21 M10,12 L22,12 M18,8 L22,12 18,16",
            "minimize"=>"M4,17 L20,17",
            "maximize"=>"M4,4 L20,4 20,20 4,20 Z",
            "restore"=>"M7,4 L20,4 20,17 M4,7 L17,7 17,20 4,20 Z",
            "close"=>"M5,5 L19,19 M19,5 L5,19",
            "download"=>"M12,3 L12,15 M7,10 L12,15 17,10 M3,16 L3,20 Q3,22 5,22 L19,22 Q21,22 21,20 L21,16",
            "refresh"=>"M21,10 A9,9 0 0 0 5,6 L2,9 M2,3 L2,9 8,9 M3,14 A9,9 0 0 0 19,18 L22,15 M16,15 L22,15 22,21",
            "advanced"=>"M3,5 L21,5 M3,12 L21,12 M3,19 L21,19 M8,2 L8,8 M16,9 L16,15 M10,16 L10,22",
            _=>"M12,2 A10,10 0 1 1 11.99,2 M12,10 L12,18 M12,6 L12,7"
        };
        // A fixed design canvas includes stroke clearance. The Viewbox scales
        // the whole glyph, including its stroke, into even the smallest badge.
        var canvas=new C.Canvas{Width=26,Height=26,SnapsToDevicePixels=false};
        canvas.Children.Add(new System.Windows.Shapes.Path{Data=M.Geometry.Parse(data),Stroke=Brush("#F5F5F7"),StrokeThickness=1.95,
            StrokeStartLineCap=M.PenLineCap.Round,StrokeEndLineCap=M.PenLineCap.Round,StrokeLineJoin=M.PenLineJoin.Round,
            RenderTransform=new M.TranslateTransform(1,1),IsHitTestVisible=false});
        return new C.Viewbox{Child=canvas,Stretch=M.Stretch.Uniform,StretchDirection=C.StretchDirection.Both,
            Width=size,Height=size,Margin=new W.Thickness(0,0,10,0),VerticalAlignment=W.VerticalAlignment.Center,IsHitTestVisible=false};
    }
    internal static void Ink(W.DependencyObject node,string hex){
        if(node is System.Windows.Shapes.Path path)path.Stroke=Brush(hex);
        foreach(object child in W.LogicalTreeHelper.GetChildren(node))
            if(child is W.DependencyObject next)Ink(next,hex);
    }

    internal static void Reveal(W.UIElement element)
    {
        if(!W.SystemParameters.ClientAreaAnimation||W.SystemParameters.HighContrast)return;
        var ease=new M.Animation.CubicEase{EasingMode=M.Animation.EasingMode.EaseOut};
        var duration=TimeSpan.FromMilliseconds(145);
        element.BeginAnimation(W.UIElement.OpacityProperty,new M.Animation.DoubleAnimation(.15,1,duration){EasingFunction=ease,FillBehavior=M.Animation.FillBehavior.Stop});
        if(element.RenderTransform==M.Transform.Identity||element.RenderTransform is M.TranslateTransform){
            var slide=new M.TranslateTransform();element.RenderTransform=slide;
            slide.BeginAnimation(M.TranslateTransform.YProperty,new M.Animation.DoubleAnimation(4,0,duration){EasingFunction=ease,FillBehavior=M.Animation.FillBehavior.Stop});
        }
    }
    internal const string Resources="""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <LinearGradientBrush x:Key="Backdrop" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#1C1C1E"/><GradientStop Color="#161618" Offset=".48"/><GradientStop Color="#1C1C1E" Offset="1"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="Glass" StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#2C2C2E"/><GradientStop Color="#242426" Offset="1"/></LinearGradientBrush>
 <LinearGradientBrush x:Key="Accent" StartPoint="0,0" EndPoint="1,.8"><GradientStop Color="#409CFF"/><GradientStop Color="#0A84FF" Offset=".55"/><GradientStop Color="#0066CC" Offset="1"/></LinearGradientBrush>
 <Style x:Key="Card" TargetType="Border"><Setter Property="Background" Value="{StaticResource Glass}"/><Setter Property="BorderBrush" Value="#3A3A3C"/><Setter Property="BorderThickness" Value="1"/><Setter Property="CornerRadius" Value="18"/><Setter Property="Padding" Value="26"/></Style>
 <LinearGradientBrush x:Key="ButtonGlass" StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#3A3A3C"/><GradientStop Offset="1" Color="#2C2C2E"/></LinearGradientBrush>
 <Style TargetType="ToolTip"><Setter Property="Background" Value="#2C2C2E"/><Setter Property="Foreground" Value="#F5F5F7"/><Setter Property="BorderBrush" Value="#48484A"/><Setter Property="Padding" Value="11,7"/><Setter Property="FontSize" Value="13"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToolTip"><Border Background="{TemplateBinding Background}" CornerRadius="8" Padding="{TemplateBinding Padding}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1"><ContentPresenter/></Border></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="Button">
  <Setter Property="Foreground" Value="#F5F5F7"/><Setter Property="Background" Value="{StaticResource ButtonGlass}"/><Setter Property="BorderBrush" Value="#48484A"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="16,10"/><Setter Property="MinHeight" Value="40"/><Setter Property="HorizontalContentAlignment" Value="Center"/><Setter Property="VerticalContentAlignment" Value="Center"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/><Setter Property="FontSize" Value="14"/><Setter Property="Cursor" Value="Hand"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
   <Border x:Name="Frame" CornerRadius="11" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
    <Grid><Border x:Name="Highlight" CornerRadius="10" Background="White" Opacity="0" IsHitTestVisible="False"/>
     <Border x:Name="Press" CornerRadius="10" Background="#000000" Opacity="0" IsHitTestVisible="False"/>
     <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" RecognizesAccessKey="True"/>
    </Grid>
   </Border>
   <ControlTemplate.Triggers>
    <Trigger Property="IsMouseOver" Value="True"><Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Highlight" Storyboard.TargetProperty="Opacity" To=".075" Duration="0:0:0.12" DecelerationRatio=".85"/></Storyboard></BeginStoryboard></Trigger.EnterActions><Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Highlight" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.12" DecelerationRatio=".85"/></Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger>
    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#0A84FF"/></Trigger>
    <Trigger Property="IsPressed" Value="True"><Setter TargetName="Press" Property="Opacity" Value=".17"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".63"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="TextBox"><Setter Property="Background" Value="#1C1C1E"/><Setter Property="Foreground" Value="#F5F5F7"/><Setter Property="CaretBrush" Value="#0A84FF"/><Setter Property="BorderBrush" Value="#48484A"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="14,11"/><Setter Property="MinHeight" Value="44"/><Setter Property="FontSize" Value="16"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox"><Border x:Name="Frame" CornerRadius="11" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"><ScrollViewer x:Name="PART_ContentHost"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#636366"/></Trigger><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#0A84FF"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".63"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="PasswordBox"><Setter Property="Background" Value="#1C1C1E"/><Setter Property="Foreground" Value="#F5F5F7"/><Setter Property="CaretBrush" Value="#0A84FF"/><Setter Property="BorderBrush" Value="#48484A"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="14,11"/><Setter Property="MinHeight" Value="44"/><Setter Property="FontSize" Value="16"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="PasswordBox"><Border x:Name="Frame" CornerRadius="11" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"><ScrollViewer x:Name="PART_ContentHost"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#636366"/></Trigger><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#0A84FF"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".63"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="ToggleButton"><Setter Property="Width" Value="46"/><Setter Property="Height" Value="26"/><Setter Property="Cursor" Value="Hand"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToggleButton"><Border x:Name="Track" CornerRadius="13" Background="#48484A" BorderBrush="#636366" BorderThickness="1"><Border x:Name="Knob" Background="#FFFFFF" Width="18" Height="18" CornerRadius="9" Margin="3" HorizontalAlignment="Left"><Border.RenderTransform><TranslateTransform/></Border.RenderTransform></Border></Border><ControlTemplate.Triggers><Trigger Property="IsChecked" Value="True"><Setter TargetName="Track" Property="Background" Value="{StaticResource Accent}"/><Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Knob" Storyboard.TargetProperty="(UIElement.RenderTransform).(TranslateTransform.X)" To="20" Duration="0:0:0.12" DecelerationRatio=".85"/></Storyboard></BeginStoryboard></Trigger.EnterActions><Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Knob" Storyboard.TargetProperty="(UIElement.RenderTransform).(TranslateTransform.X)" To="0" Duration="0:0:0.12" DecelerationRatio=".85"/></Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Track" Property="BorderBrush" Value="#0A84FF"/></Trigger><Trigger Property="IsPressed" Value="True"><Setter TargetName="Knob" Property="Background" Value="#D1D1D6"/></Trigger><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Track" Property="BorderBrush" Value="White"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".4"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="ProgressBar"><Setter Property="Height" Value="4"/><Setter Property="Background" Value="#3A3A3C"/><Setter Property="Foreground" Value="{StaticResource Accent}"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ProgressBar">
   <Grid x:Name="PART_Track" ClipToBounds="True"><Border CornerRadius="2" Background="{TemplateBinding Background}"/>
    <Border x:Name="PART_Indicator" HorizontalAlignment="Left" CornerRadius="2" Background="{TemplateBinding Foreground}"/>
    <Border x:Name="Pending" CornerRadius="2" Background="{TemplateBinding Foreground}" Opacity=".35" Visibility="Collapsed"/>
   </Grid><ControlTemplate.Triggers><Trigger Property="IsIndeterminate" Value="True"><Setter TargetName="PART_Indicator" Property="Visibility" Value="Collapsed"/><Setter TargetName="Pending" Property="Visibility" Value="Visible"/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ScrollBar"><Setter Property="Width" Value="10"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar"><Border Background="#1C1C1E" CornerRadius="5"><Track x:Name="PART_Track" IsDirectionReversed="True"><Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#636366" CornerRadius="5" Margin="2"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton></Track></Border></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="ContextMenu"><Setter Property="Background" Value="#2C2C2E"/><Setter Property="Foreground" Value="#F5F5F7"/><Setter Property="BorderBrush" Value="#48484A"/><Setter Property="Padding" Value="7"/><Setter Property="MaxWidth" Value="420"/><Setter Property="HasDropShadow" Value="True"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ContextMenu"><Border CornerRadius="15" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" Padding="{TemplateBinding Padding}"><ScrollViewer VerticalScrollBarVisibility="Auto" CanContentScroll="True"><StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle"/></ScrollViewer></Border></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="MenuItem"><Setter Property="Padding" Value="13,10"/><Setter Property="Margin" Value="3,2"/><Setter Property="Foreground" Value="#F5F5F7"/><Setter Property="FontSize" Value="13"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem"><Border x:Name="Item" CornerRadius="9" Background="Transparent" Padding="{TemplateBinding Padding}"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="28"/><ColumnDefinition Width="*"/><ColumnDefinition Width="22"/></Grid.ColumnDefinitions><ContentPresenter ContentSource="Icon" VerticalAlignment="Center"/><ContentPresenter Grid.Column="1" ContentSource="Header" VerticalAlignment="Center"/><Ellipse x:Name="Check" Grid.Column="2" Width="6" Height="6" Fill="#0A84FF" Visibility="Collapsed"/></Grid></Border><ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Item" Property="Background" Value="#3A3A3C"/><Setter Property="Foreground" Value="#FFFFFF"/></Trigger><Trigger Property="IsChecked" Value="True"><Setter TargetName="Check" Property="Visibility" Value="Visible"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".72"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="Separator"><Setter Property="Margin" Value="10,6"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Separator"><Border Height="1" Background="#3A3A3C"/></ControlTemplate></Setter.Value></Setter></Style>
</ResourceDictionary>
""";
}
