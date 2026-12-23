using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

namespace HdrSnip
{
    static class Theme
    {
        public static bool Dark = true;
        public static SolidColorBrush Back, Panel, Hover, Text, Muted, Line, Accent;
        static ResourceDictionary cache;

        static Theme() { Apply("System"); }

        public static void Apply(string choice)
        {
            if (choice == "System")
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    Dark = k == null || Convert.ToInt32(k.GetValue("AppsUseLightTheme", 0)) == 0;
            else Dark = choice == "Dark";
            Back = Brush(Dark ? "#1C1C1F" : "#F5F5F7");
            Panel = Brush(Dark ? "#28282D" : "#FFFFFF");
            Hover = Brush(Dark ? "#3A3A42" : "#E8E8EE");
            Text = Brush(Dark ? "#F2F2F4" : "#1B1B1F");
            Muted = Brush(Dark ? "#A0A0AA" : "#666670");
            Line = Brush(Dark ? "#404048" : "#DADAE0");
            Accent = Brush("#2F7CF6");
            cache = null;
        }

        static SolidColorBrush Brush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='Button'>
    <Setter Property='Foreground' Value='@Text'/><Setter Property='Background' Value='@Hover'/>
    <Setter Property='Padding' Value='14,7'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.82'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.65'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.35'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Icon' TargetType='Button' BasedOn='{StaticResource {x:Type Button}}'>
    <Setter Property='Background' Value='Transparent'/><Setter Property='Padding' Value='7'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='@Hover'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.3'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='RadioButton'>
    <Setter Property='Foreground' Value='@Text'/><Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
      <Border x:Name='b' Background='Transparent' CornerRadius='8' Padding='12,7' BorderThickness='1' BorderBrush='Transparent'>
        <ContentPresenter VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='@Hover'/></Trigger>
        <Trigger Property='IsChecked' Value='True'>
          <Setter TargetName='b' Property='Background' Value='@Hover'/><Setter TargetName='b' Property='BorderBrush' Value='@Accent'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='@Text'/><Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <DockPanel Background='Transparent'>
        <Border x:Name='track' DockPanel.Dock='Right' Width='42' Height='22' CornerRadius='11' Background='@Line' VerticalAlignment='Center'>
          <Ellipse x:Name='knob' Width='16' Height='16' Fill='White' HorizontalAlignment='Left' Margin='3,0'/></Border>
        <ContentPresenter VerticalAlignment='Center' Margin='0,0,12,0'/>
      </DockPanel>
      <ControlTemplate.Triggers>
        <Trigger Property='IsChecked' Value='True'>
          <Setter TargetName='track' Property='Background' Value='@Accent'/><Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Foreground' Value='@Text'/><Setter Property='Background' Value='@Back'/><Setter Property='CaretBrush' Value='@Text'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='@Line' BorderThickness='1' CornerRadius='8' Padding='8,6'>
        <ScrollViewer x:Name='PART_ContentHost'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='@Accent'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ToolTip'>
    <Setter Property='Foreground' Value='@Text'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
      <Border Background='@Panel' BorderBrush='@Line' BorderThickness='1' CornerRadius='6' Padding='8,4'><ContentPresenter/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";

        public static ResourceDictionary Resources
        {
            get
            {
                if (cache == null)
                {
                    string x = Xaml;
                    foreach (var pair in new[] { new object[] { "@Text", Text }, new object[] { "@Hover", Hover }, new object[] { "@Accent", Accent },
                        new object[] { "@Panel", Panel }, new object[] { "@Line", Line }, new object[] { "@Back", Back } })
                        x = x.Replace((string)pair[0], ((SolidColorBrush)pair[1]).Color.ToString());
                    cache = (ResourceDictionary)XamlReader.Parse(x);
                }
                return cache;
            }
        }

        public static void Style(Window w)
        {
            w.Resources = Resources;
            w.Background = Back;
            w.Foreground = Text;
            w.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            w.FontSize = 13;
            w.UseLayoutRounding = true;
            w.SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(w).Handle;
                int dark = Dark ? 1 : 0, round = 2;
                Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
                Native.DwmSetWindowAttribute(h, 33, ref round, 4);
            };
        }

        public static FrameworkElement Icon(string data, Brush brush, bool fill)
        {
            var p = new Path
            {
                Data = Geometry.Parse(data), Stroke = brush, StrokeThickness = 1.7,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Fill = fill ? brush : null
            };
            var canvas = new System.Windows.Controls.Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(p);
            return new Viewbox { Width = 19, Height = 19, Child = canvas };
        }

        public static Button IconButton(string data, string tip, Action click)
        {
            var b = new Button { Content = Icon(data, Text, false), ToolTip = tip };
            b.Style = (Style)Resources["Icon"];
            b.Click += delegate { click(); };
            return b;
        }
    }
}
