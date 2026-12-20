using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
partial class Desktop
{
    static ControlTemplate buttonSkin = (ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
 <Border Name='edge' CornerRadius='7' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}' BorderThickness='1' BorderBrush='Transparent'>
 <Grid><Border Name='hover' Background='#176290FF' CornerRadius='5' Visibility='Collapsed'/><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Grid></Border>
 <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='edge' Property='BorderBrush' Value='#789DEB'/><Setter TargetName='hover' Property='Visibility' Value='Visible'/></Trigger>
 <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='edge' Property='BorderBrush' Value='#6290FF'/></Trigger>
 <Trigger Property='IsPressed' Value='True'><Setter TargetName='edge' Property='Opacity' Value='0.72'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
    FrameworkElement Symbol(int index, Brush color, int size = 19)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(vectors[index]), Stroke = color, StrokeThickness = 1.85, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        return new Viewbox { Child = canvas, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }
    Button Tool(int index, string label, Action action, string hint, bool selected = false)
    {
        var b = Btn("", action); var row = Row(); var color = selected ? (dark ? Brushes.LightSkyBlue : blue) : ink;
        row.Children.Add(Symbol(index, selected ? color : dim));
        if (label.Length > 0) row.Children.Add(new TextBlock { Text = label, Foreground = color, FontSize = 13, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        b.Content = row; b.ToolTip = hint; b.Padding = new Thickness(12, 8, 12, 8);
        b.Margin = new Thickness(7, 1, 7, 1);
        if (selected) b.Background = ColorOf(dark ? "#263F66" : "#E7EFFF");
        System.Windows.Automation.AutomationProperties.SetName(b, hint); return b;
    }
    FrameworkElement Brand()
    {
        var row = Row(); row.Margin = new Thickness(15, 17, 4, 19);
        row.Children.Add(new Image { Source = Icon, Width = 40, Height = 40 });
        if (!mini)
        {
            var block = new StackPanel { Margin = new Thickness(9, 0, 0, 0) };
            block.Children.Add(new TextBlock { Text = "Smart Access", FontWeight = FontWeights.Bold, FontSize = 20, Foreground = ink });
            block.Children.Add(new TextBlock { Text = "VEHICLE CONTROL    /    " + version, FontSize = 10, Foreground = dim }); row.Children.Add(block);
        }
        return row;
    }
}
