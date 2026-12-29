using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace TuckDock.Views;

/// <summary>
/// 设置窗口与应用中心共用的视觉主题与零依赖手写控件工厂（Win11 浅色卡片风，保持 net48 零外部依赖）。
/// </summary>
internal static class SettingsTheme
{
    internal static readonly SolidColorBrush PageBg = Brush(244, 247, 251);
    internal static readonly SolidColorBrush SidebarBg = Brush(237, 242, 250);
    internal static readonly SolidColorBrush CardBg = Brushes.White;
    internal static readonly SolidColorBrush CardBorder = Brush(224, 232, 244);
    internal static readonly SolidColorBrush Divider = Brush(238, 242, 249);
    internal static readonly SolidColorBrush Ink = Brush(30, 48, 75);
    internal static readonly SolidColorBrush Muted = Brush(100, 116, 139);
    internal static readonly SolidColorBrush Accent = Brush(30, 103, 210);
    internal static readonly SolidColorBrush AccentPale = Brush(230, 240, 253);
    internal static readonly SolidColorBrush AccentHover = Brush(214, 230, 252);
    internal static readonly SolidColorBrush SubtleBg = Brush(241, 245, 249);
    internal static readonly SolidColorBrush NavActiveBg = Brush(222, 235, 253);
    internal static readonly SolidColorBrush SoftSurface = Brush(248, 250, 253);
    internal static readonly SolidColorBrush SoftBorder = Brush(226, 236, 248);
    internal static readonly SolidColorBrush TrackMuted = Brush(226, 234, 246);
    internal static readonly SolidColorBrush DangerDot = Brush(239, 68, 68);
    internal static readonly SolidColorBrush DangerText = Brush(220, 38, 38);
    internal static readonly SolidColorBrush ErrorText = Brush(200, 40, 40);
    internal static readonly SolidColorBrush DangerBg = Brush(254, 242, 242);
    internal static readonly SolidColorBrush DangerBorder = Brush(254, 202, 202);

    internal static SolidColorBrush Brush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    internal static readonly Style ToggleSwitchStyle = ParseStyle("CheckBox", @"
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='VerticalAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
    <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Background='Transparent'>
      <Border x:Name='track' Width='40' Height='22' CornerRadius='11' Background='#E2E8F0' BorderBrush='#CBD5E1' BorderThickness='1' VerticalAlignment='Center'>
        <Ellipse x:Name='knob' Width='16' Height='16' Fill='#FFFFFF' HorizontalAlignment='Left' VerticalAlignment='Center' Margin='2,0,2,0'/>
      </Border>
      <ContentPresenter x:Name='cp' Margin='10,0,0,0' VerticalAlignment='Center' RecognizesAccessKey='True'/>
    </StackPanel>
    <ControlTemplate.Triggers>
      <Trigger Property='Content' Value='{x:Null}'><Setter TargetName='cp' Property='Visibility' Value='Collapsed'/></Trigger>
      <Trigger Property='IsChecked' Value='True'>
        <Setter TargetName='track' Property='Background' Value='#1E67D2'/>
        <Setter TargetName='track' Property='BorderBrush' Value='#1E67D2'/>
        <Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
      </Trigger>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='track' Property='Opacity' Value='0.9'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='track' Property='Opacity' Value='0.45'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>");

    internal static readonly Style PillButtonStyle = ParseStyle("Button", @"
  <Setter Property='Foreground' Value='#1E67D2'/>
  <Setter Property='Background' Value='#E6F0FD'/>
  <Setter Property='BorderBrush' Value='#D2E3FA'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='14,6,14,6'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='bd' CornerRadius='8' Background='{TemplateBinding Background}'
            BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
      <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.88'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.45'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>");

    internal static readonly Style InputStyle = ParseStyle("TextBox", @"
  <Setter Property='Padding' Value='8,5,8,5'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Foreground' Value='#1E304B'/>
  <Setter Property='Background' Value='#F8FAFD'/>
  <Setter Property='BorderBrush' Value='#CFDCEB'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
    <Border x:Name='bd' CornerRadius='6' Background='{TemplateBinding Background}'
            BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'>
      <ScrollViewer x:Name='PART_ContentHost' Margin='2,0,2,0'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsKeyboardFocused' Value='True'>
        <Setter TargetName='bd' Property='BorderBrush' Value='#1E67D2'/>
        <Setter TargetName='bd' Property='Background' Value='#FFFFFF'/>
      </Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>");

    internal static readonly Style SlimScrollBarStyle = ParseStyle("ScrollBar", @"
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Margin' Value='2,4,2,4'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Track x:Name='PART_Track' IsDirectionReversed='True'>
      <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
      <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
        <Border x:Name='pill' Width='6' CornerRadius='3' Background='#C6D8F0' HorizontalAlignment='Center'/>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='pill' Property='Background' Value='#8EB3E8'/></Trigger>
          <Trigger Property='IsDragging' Value='True'><Setter TargetName='pill' Property='Background' Value='#1E67D2'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
    </Track>
  </ControlTemplate></Setter.Value></Setter>");

    internal static readonly Style SliderStyle = ParseStyle("Slider", @"
  <Setter Property='VerticalAlignment' Value='Center'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
    <Grid VerticalAlignment='Center' Height='22'>
      <Border Height='4' CornerRadius='2' Background='#DCE6F4' VerticalAlignment='Center'/>
      <Track x:Name='PART_Track'>
        <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template>
          <ControlTemplate TargetType='RepeatButton'><Border Height='4' CornerRadius='2' Background='#1E67D2' VerticalAlignment='Center'/></ControlTemplate>
        </RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
        <Track.Thumb><Thumb Cursor='Hand'><Thumb.Template>
          <ControlTemplate TargetType='Thumb'><Ellipse Width='16' Height='16' Fill='#FFFFFF' Stroke='#1E67D2' StrokeThickness='2.5'/></ControlTemplate>
        </Thumb.Template></Thumb></Track.Thumb>
      </Track>
    </Grid>
  </ControlTemplate></Setter.Value></Setter>");

    private static Style ParseStyle(string targetType, string body) => (Style)XamlReader.Parse(
        $"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{targetType}'>{body}</Style>");

    internal static TextBlock Label(string text, double size = 13.5, Brush? fg = null, bool bold = false,
        bool wrap = false, bool ellipsis = false, Thickness margin = default) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = fg ?? Ink,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = ellipsis ? TextTrimming.CharacterEllipsis : TextTrimming.None,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = margin,
    };

    internal static TextBlock IconGlyph(string code, double size, Brush fg, Thickness margin = default)
    {
        var g = DockWindow.Glyph(code, size);
        g.Effect = null;
        g.Foreground = fg;
        g.Margin = margin;
        return g;
    }

    internal static System.Windows.Shapes.Ellipse UpdateDot(Thickness margin, bool visible = true) => new()
    {
        Width = 7,
        Height = 7,
        Fill = DangerDot,
        Margin = margin,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = visible ? Visibility.Visible : Visibility.Collapsed,
    };

    internal static StackPanel HStack(params UIElement[] children)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children) sp.Children.Add(child);
        return sp;
    }

    internal static void BindCommit(TextBox box, Action commit)
    {
        box.LostKeyboardFocus += (_, _) => commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { commit(); e.Handled = true; } };
    }

    internal static TextBlock SectionTitle(string text, bool first = false) =>
        Label(text, 13.5, Ink, bold: true, margin: new Thickness(2, first ? 2 : 16, 0, 6));

    internal static Border Card(params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
                stack.Children.Add(new Border { Height = 1, Background = Divider, Margin = new Thickness(14, 0, 14, 0) });
            stack.Children.Add(rows[i]);
        }
        return new Border
        {
            Background = CardBg,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 0, 8),
            Child = stack,
        };
    }

    internal static Grid CardRow(string title, string? subtitle, UIElement rightControl, double padY = 10)
    {
        var row = new Grid { Margin = new Thickness(14, padY, 14, padY) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        textPanel.Children.Add(Label(title, 13.5, Ink, wrap: true));
        if (!string.IsNullOrWhiteSpace(subtitle))
            textPanel.Children.Add(Label(subtitle!, 12, Muted, wrap: true, margin: new Thickness(0, 2, 0, 0)));
        row.Children.Add(textPanel);
        Grid.SetColumn(rightControl, 1);
        if (rightControl is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(rightControl);
        return row;
    }

    internal static Button StyledButton(string label, Action click, bool primary = false, bool subtle = false, Thickness? margin = null)
    {
        var btn = new Button { Content = label, Style = PillButtonStyle };
        if (primary) { btn.Background = Accent; btn.Foreground = Brushes.White; btn.BorderBrush = Accent; }
        else if (subtle) { btn.Background = SubtleBg; btn.Foreground = Ink; btn.BorderBrush = CardBorder; }
        if (margin.HasValue) btn.Margin = margin.Value;
        btn.Click += (_, _) => click();
        return btn;
    }

    internal static CheckBox ToggleSwitch(bool isChecked, Action<bool> onChanged, string? name = null, string? accessibleName = null)
    {
        var cb = new CheckBox { IsChecked = isChecked, Style = ToggleSwitchStyle };
        if (!string.IsNullOrEmpty(name)) cb.Name = name;
        if (!string.IsNullOrEmpty(accessibleName))
            System.Windows.Automation.AutomationProperties.SetName(cb, accessibleName);
        cb.Click += (_, _) => onChanged(cb.IsChecked == true);
        return cb;
    }
}
