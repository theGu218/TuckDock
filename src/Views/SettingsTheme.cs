using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using TuckDock.Services;

namespace TuckDock.Views;

/// <summary>
/// 设置窗口与应用中心共用的视觉主题与零依赖手写控件工厂。
/// 双 Skin：<see cref="Skin.Light"/> 为 Win11 浅色卡片风（应用中心沿用）；
/// <see cref="Skin.Glass"/> 为方案B「玻璃同源」：半透明玻璃窗壳 + 竖Dock 导航 + 无卡片盒分组行。
/// 静态门面保持旧签名，全部委托 Light，确保应用中心零波及。
/// </summary>
internal static class SettingsTheme
{
    internal sealed class Skin
    {
        internal static readonly Skin Light = new(false);
        internal static readonly Skin Glass = new(true);

        internal readonly bool IsGlass;
        internal readonly SolidColorBrush PageBg, SidebarBg, CardBg, CardBorder, Divider, Ink, Muted,
            Accent, AccentPale, AccentHover, SubtleBg, NavActiveBg, SoftSurface, SoftBorder, TrackMuted,
            DangerDot, DangerText, ErrorText, DangerBg, DangerBorder;
        // 玻璃附加色（紫蓝星云高对比星空方案）
        internal readonly SolidColorBrush WindowBg, WindowBorder, RailBg, Hairline, GhostHover, GhostPress,
            MenuBg, TitleInk, ThumbBg, WarnBg, WarnText, WarnBorder, TrackOff, TrackOffBorder, SectionInk, ContentScrim, TitleBarBg;
        private static ImageBrush? _galaxyBackdrop;

        internal readonly Style ToggleSwitchStyle, PillButtonStyle, PrimaryButtonStyle, SwatchStyle,
            InputStyle, SlimScrollBarStyle, SliderStyle, ComboStyle, ToolTipStyle, FocusVisual, NavButtonStyle;
        // 玻璃强调色槽：设置窗 Build 时按用户底板色写入（填色用原色、文字用可读色）
        internal Brush AccentRaw = Brush(30, 103, 210);
        internal Brush AccentInk = Brushes.White;
        internal Brush AccentRead = Brush(30, 103, 210);

        private Skin(bool glass)
        {
            IsGlass = glass;
            if (!glass)
            {
                PageBg = Brush(244, 247, 251); SidebarBg = Brush(237, 242, 250); CardBg = Brushes.White;
                CardBorder = Brush(224, 232, 244); Divider = Brush(238, 242, 249); Ink = Brush(30, 48, 75);
                Muted = Brush(100, 116, 139); Accent = Brush(30, 103, 210); AccentPale = Brush(230, 240, 253);
                AccentHover = Brush(214, 230, 252); SubtleBg = Brush(241, 245, 249); NavActiveBg = Brush(222, 235, 253);
                SoftSurface = Brush(248, 250, 253); SoftBorder = Brush(226, 236, 248); TrackMuted = Brush(226, 234, 246);
                DangerDot = Brush(239, 68, 68); DangerText = Brush(220, 38, 38); ErrorText = Brush(200, 40, 40);
                DangerBg = Brush(254, 242, 242); DangerBorder = Brush(254, 202, 202);
                WindowBg = PageBg; WindowBorder = CardBorder; RailBg = SidebarBg; Hairline = Divider;
                GhostHover = SubtleBg; GhostPress = AccentPale; MenuBg = Brushes.White; TitleInk = Ink;
                ThumbBg = Brushes.White; WarnBg = Brushes.OldLace; WarnText = Brushes.SaddleBrown; WarnBorder = Brush(240, 221, 187);
                TrackOff = Brush(226, 232, 240); TrackOffBorder = Brush(203, 213, 225);
                SectionInk = Ink; ContentScrim = Brushes.Transparent; TitleBarBg = Brushes.Transparent;
            }
            else
            {
                // 紫蓝星云主题：主标题纯白 #FFFFFF，说明小字亮雪白 #DCE6F6，分组标题冰紫白 #C8D9FF，确保任何星云位置文字都清晰锐利。
                Ink = Brushes.White; Muted = Brush(220, 230, 246); TitleInk = Brush(246, 249, 255); SectionInk = Brush(202, 222, 255);
                WindowBg = Brush(14, 12, 34); WindowBorder = Argb(76, 210, 222, 255);
                RailBg = Argb(156, 7, 8, 22); TitleBarBg = Argb(136, 8, 9, 24); ContentScrim = Argb(134, 7, 9, 24);
                PageBg = WindowBg; SidebarBg = RailBg;
                CardBg = Brushes.Transparent; CardBorder = Brushes.Transparent; Divider = Argb(44, 255, 255, 255);
                Hairline = Divider; GhostHover = Argb(52, 255, 255, 255); GhostPress = Argb(76, 255, 255, 255);
                MenuBg = Brush(20, 22, 44); SoftSurface = Argb(32, 255, 255, 255); SoftBorder = Argb(58, 255, 255, 255);
                SubtleBg = Brushes.Transparent; NavActiveBg = Brushes.Transparent; AccentPale = GhostHover; AccentHover = GhostHover;
                TrackMuted = Argb(64, 255, 255, 255); TrackOff = Argb(58, 255, 255, 255); TrackOffBorder = Argb(96, 255, 255, 255);
                ThumbBg = Brush(18, 18, 38); Accent = Brush(96, 165, 250);
                DangerDot = Brush(239, 68, 68); DangerText = Brush(255, 146, 138); ErrorText = Brush(255, 160, 152);
                DangerBg = Argb(62, 255, 80, 60); DangerBorder = Argb(104, 255, 130, 112);
                WarnBg = Brush(58, 42, 26); WarnText = Brush(255, 224, 168); WarnBorder = Argb(120, 245, 190, 110);
            }
            ToggleSwitchStyle = Parse("CheckBox", glass ? GlassToggle : LightToggle);
            PillButtonStyle = Parse("Button", glass ? GlassGhostButton : LightPillButton);
            PrimaryButtonStyle = Parse("Button", glass ? GlassPrimaryButton : LightPrimaryButton);
            SwatchStyle = Parse("Button", glass ? GlassSwatch : LightSwatch);
            InputStyle = Parse("TextBox", glass ? GlassInput : LightInput);
            SlimScrollBarStyle = Parse("ScrollBar", glass ? GlassScrollBar : LightScrollBar);
            SliderStyle = Parse("Slider", glass ? GlassSlider : LightSlider);
            ComboStyle = Parse("ComboBox", glass ? GlassCombo : LightCombo);
            ToolTipStyle = Parse("ToolTip", glass ? GlassToolTip : LightToolTip);
            NavButtonStyle = Parse("Button", NavButton);
            FocusVisual = Parse(FocusVisualXaml);
        }

        internal static SolidColorBrush Brush(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b)); br.Freeze(); return br;
        }
        internal static SolidColorBrush Argb(byte a, byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br;
        }

        /// <summary>
        /// 离线绘制一次并冻结缓存的「紫蓝星云」星河星空底板（100% 不透明，零外部图片与第三方依赖）。
        /// </summary>
        internal static Brush GalaxyBackdrop()
        {
            if (_galaxyBackdrop != null) return _galaxyBackdrop;
            const int w = 780, h = 680;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                // 1. 深邃紫蓝宇宙实底（完全隔绝背后网页与桌面文字）
                var baseGrad = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromRgb(10, 7, 27), 0.0),
                        new GradientStop(Color.FromRgb(23, 16, 58), 0.48),
                        new GradientStop(Color.FromRgb(13, 20, 48), 1.0),
                    },
                    new Point(0, 0), new Point(1, 1));
                dc.DrawRectangle(baseGrad, null, new Rect(0, 0, w, h));

                // 2. 斜向银河星河光带（左下 -> 右上）
                dc.PushTransform(new RotateTransform(-26, w * 0.5, h * 0.5));
                var band = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0, 216, 180, 254), 0.0),
                        new GradientStop(Color.FromArgb(44, 216, 180, 254), 0.5),
                        new GradientStop(Color.FromArgb(0, 216, 180, 254), 1.0),
                    },
                    new Point(0.5, 0), new Point(0.5, 1));
                dc.DrawRectangle(band, null, new Rect(-w * 0.35, h * 0.16, w * 1.7, h * 0.68));
                dc.Pop();

                // 3. 四团层次星云（紫罗兰 / 柔粉红 / 冰川蓝 / 深靛蓝）
                void DrawNebula(double cx, double cy, double rx, double ry, Color color)
                {
                    var center = new Point(cx * w, cy * h);
                    var g = new RadialGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B))
                    {
                        Center = center, GradientOrigin = center,
                        RadiusX = rx * w, RadiusY = ry * h,
                        MappingMode = BrushMappingMode.Absolute,
                    };
                    dc.DrawRectangle(g, null, new Rect(0, 0, w, h));
                }
                DrawNebula(0.22, 0.76, 0.56, 0.52, Color.FromArgb(105, 168, 85, 247));
                DrawNebula(0.54, 0.46, 0.48, 0.44, Color.FromArgb(64, 236, 72, 153));
                DrawNebula(0.84, 0.18, 0.50, 0.46, Color.FromArgb(86, 56, 189, 248));
                DrawNebula(0.68, 0.78, 0.42, 0.40, Color.FromArgb(72, 99, 102, 241));

                // 4. 确定性伪随机星河星点（约 60% 沿银河带自然聚散，少数亮星带十字星芒）
                var rand = new Random(20261231);
                const int starCount = 220;
                for (int i = 0; i < starCount; i++)
                {
                    double x, y;
                    if (i < starCount * 0.6)
                    {
                        double t = rand.NextDouble();
                        double spread = (rand.NextDouble() - 0.5) * 0.44 + (rand.NextDouble() - 0.5) * 0.20;
                        x = t * w;
                        y = (0.88 - t * 0.74 + spread) * h;
                    }
                    else
                    {
                        x = rand.NextDouble() * w;
                        y = rand.NextDouble() * h;
                    }
                    if (y < 0 || y > h) continue;
                    double r = rand.NextDouble() < 0.84
                        ? 0.6 + rand.NextDouble() * 0.85
                        : 1.4 + rand.NextDouble() * 0.95;
                    byte a = (byte)(75 + rand.NextDouble() * 170);
                    double tint = rand.NextDouble();
                    Color starColor = tint < 0.66
                        ? Color.FromArgb(a, 255, 255, 255)
                        : tint < 0.86
                            ? Color.FromArgb(a, 196, 232, 255)
                            : Color.FromArgb(a, 254, 240, 205);
                    var starBrush = new SolidColorBrush(starColor);
                    dc.DrawEllipse(starBrush, null, new Point(x, y), r, r);

                    if (r > 1.85 && a > 180)
                    {
                        var halo = new RadialGradientBrush(
                            Color.FromArgb((byte)(a * 0.55), 224, 242, 254),
                            Color.FromArgb(0, 224, 242, 254))
                        {
                            Center = new Point(x, y), GradientOrigin = new Point(x, y),
                            RadiusX = r * 4.5, RadiusY = r * 4.5,
                            MappingMode = BrushMappingMode.Absolute,
                        };
                        dc.DrawEllipse(halo, null, new Point(x, y), r * 4.5, r * 4.5);
                        var rayPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(a * 0.5), 255, 255, 255)), 0.75);
                        dc.DrawLine(rayPen, new Point(x - r * 3.4, y), new Point(x + r * 3.4, y));
                        dc.DrawLine(rayPen, new Point(x, y - r * 3.4), new Point(x, y + r * 3.4));
                    }
                }
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            _galaxyBackdrop = brush;
            return brush;
        }
        private static Style Parse(string body) => (Style)XamlReader.Parse(
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Control'>" + body + "</Style>");
        private static Style Parse(string targetType, string body) => (Style)XamlReader.Parse(
            $"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{targetType}'>{body}</Style>");

        // ---------- 控件模板（浅色 / 玻璃各一套，零第三方依赖） ----------
        private const string LightToggle = @"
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
  </ControlTemplate></Setter.Value></Setter>";
        // 玻璃开关：轨道/ knop 颜色由 TemplateBinding 取 Background/Foreground，状态切换在工厂里同步
        private const string GlassToggle = @"
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='VerticalAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
    <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Background='Transparent'>
      <Border x:Name='track' Width='40' Height='22' CornerRadius='11' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding Background}' BorderThickness='1' VerticalAlignment='Center'>
        <Ellipse x:Name='knob' Width='16' Height='16' Fill='{TemplateBinding Foreground}' HorizontalAlignment='Left' VerticalAlignment='Center' Margin='2,0,2,0'/>
      </Border>
      <ContentPresenter x:Name='cp' Margin='10,0,0,0' VerticalAlignment='Center' RecognizesAccessKey='True'/>
    </StackPanel>
    <ControlTemplate.Triggers>
      <Trigger Property='Content' Value='{x:Null}'><Setter TargetName='cp' Property='Visibility' Value='Collapsed'/></Trigger>
      <Trigger Property='IsChecked' Value='True'>
        <Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
      </Trigger>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='track' Property='Opacity' Value='0.88'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='track' Property='Opacity' Value='0.45'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";
        private const string LightPillButton = @"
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
  </ControlTemplate></Setter.Value></Setter>";
        // 星河次级按钮：柔亮描边半透底 + 纯白字，确保在星空上清晰可见
        private const string GlassGhostButton = @"
  <Setter Property='Foreground' Value='#FFFFFF'/>
  <Setter Property='Background' Value='#24FFFFFF'/>
  <Setter Property='BorderBrush' Value='#3DFFFFFF'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='14,6,14,6'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='bd' CornerRadius='6' Background='{TemplateBinding Background}'
            BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
      <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Background' Value='#38FFFFFF'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='bd' Property='Background' Value='#4DFFFFFF'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.45'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";
        private const string LightPrimaryButton = @"
  <Setter Property='Foreground' Value='White'/>
  <Setter Property='Background' Value='#1E67D2'/>
  <Setter Property='BorderBrush' Value='#1E67D2'/>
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
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.9'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.8'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.45'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";
        private const string GlassPrimaryButton = @"
  <Setter Property='Foreground' Value='White'/>
  <Setter Property='Background' Value='#1E67D2'/>
  <Setter Property='BorderBrush' Value='#1E67D2'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='14,6,14,6'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='bd' CornerRadius='6' Background='{TemplateBinding Background}'
            BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
      <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.92'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.82'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.45'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";
        private const string LightSwatch = @"
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='bd' CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='#668096B4' BorderThickness='1'>
      <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.85'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";
        private const string GlassSwatch = @"
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='bd' CornerRadius='6' Background='{TemplateBinding Background}' BorderBrush='#668096B4' BorderThickness='1'>
      <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.85'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";
        private const string LightInput = @"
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
  </ControlTemplate></Setter.Value></Setter>";
        private const string GlassInput = @"
  <Setter Property='Padding' Value='8,5,8,5'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Foreground' Value='#FFFFFF'/>
  <Setter Property='Background' Value='#22FFFFFF'/>
  <Setter Property='BorderBrush' Value='#42FFFFFF'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='CaretBrush' Value='#FFFFFF'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
    <Border x:Name='bd' CornerRadius='6' Background='{TemplateBinding Background}'
            BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'>
      <ScrollViewer x:Name='PART_ContentHost' Margin='2,0,2,0'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsKeyboardFocused' Value='True'>
        <Setter TargetName='bd' Property='BorderBrush' Value='#80FFFFFF'/>
      </Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";
        private const string LightScrollBar = @"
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
  </ControlTemplate></Setter.Value></Setter>";
        private const string GlassScrollBar = @"
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Margin' Value='2,4,2,4'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Track x:Name='PART_Track' IsDirectionReversed='True'>
      <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
      <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
        <Border x:Name='pill' Width='6' CornerRadius='3' Background='#40FFFFFF' HorizontalAlignment='Center'/>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='pill' Property='Background' Value='#73FFFFFF'/></Trigger>
          <Trigger Property='IsDragging' Value='True'><Setter TargetName='pill' Property='Background' Value='#B3FFFFFF'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
    </Track>
  </ControlTemplate></Setter.Value></Setter>";
        private const string LightSlider = @"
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
  </ControlTemplate></Setter.Value></Setter>";
        // 玻璃滑块：已填段与滑环绑定 TemplatedParent.Foreground（可读强调色）
        private const string GlassSlider = @"
  <Setter Property='VerticalAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
    <Grid VerticalAlignment='Center' Height='22'>
      <Border Height='4' CornerRadius='2' Background='#29FFFFFF' VerticalAlignment='Center'/>
      <Track x:Name='PART_Track'>
        <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template>
          <ControlTemplate TargetType='RepeatButton'><Border Height='4' CornerRadius='2' Background='{Binding RelativeSource={RelativeSource AncestorType=Slider}, Path=Foreground}' VerticalAlignment='Center'/></ControlTemplate>
        </RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
        <Track.Thumb><Thumb Cursor='Hand'><Thumb.Template>
          <ControlTemplate TargetType='Thumb'><Ellipse Width='16' Height='16' Fill='#161C28' Stroke='{Binding RelativeSource={RelativeSource AncestorType=Slider}, Path=Foreground}' StrokeThickness='2.5'/></ControlTemplate>
        </Thumb.Template></Thumb></Track.Thumb>
      </Track>
    </Grid>
  </ControlTemplate></Setter.Value></Setter>";
        private const string LightCombo = @"
  <Setter Property='Foreground' Value='#1E304B'/>
  <Setter Property='Background' Value='White'/>
  <Setter Property='BorderBrush' Value='#E0E8F4'/>
  <Setter Property='Padding' Value='8,5,8,5'/>
  <Setter Property='FontSize' Value='12.5'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
    <Grid>
      <ToggleButton x:Name='tb' Focusable='False' ClickMode='Press'
                    IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
        <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
          <Border x:Name='bd' CornerRadius='7' Background='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=Background}'
                  BorderBrush='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=BorderBrush}' BorderThickness='1' Padding='8,5,8,5'>
            <Grid>
              <ContentPresenter Content='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=SelectionBoxItem}'
                                ContentTemplate='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=SelectionBoxItemTemplate}'
                                VerticalAlignment='Center' Margin='0,0,18,0'/>
              <Path Data='M0,0 L4,4 L8,0' Stroke='#64748B' StrokeThickness='1.4' HorizontalAlignment='Right' VerticalAlignment='Center'/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='#1E67D2'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate></ToggleButton.Template>
      </ToggleButton>
      <Popup x:Name='PART_Popup' AllowsTransparency='True' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' Focusable='False'>
        <Border CornerRadius='9' Background='White' BorderBrush='#E0E8F4' BorderThickness='1' Margin='0,4,0,8'
                MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource AncestorType=ComboBox}}'>
          <Border.Effect><DropShadowEffect BlurRadius='12' ShadowDepth='3' Opacity='0.18' Color='#0A1428'/></Border.Effect>
          <ScrollViewer MaxHeight='260'><ItemsPresenter/></ScrollViewer>
        </Border>
      </Popup>
    </Grid>
  </ControlTemplate></Setter.Value></Setter>
  <Setter Property='ItemContainerStyle'><Setter.Value><Style TargetType='ComboBoxItem'>
    <Setter Property='Padding' Value='10,7,10,7'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Foreground' Value='#1E304B'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
      <Border x:Name='bd' Background='Transparent' Padding='{TemplateBinding Padding}'>
        <ContentPresenter/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Background' Value='#F1F5F9'/></Trigger>
        <Trigger Property='IsSelected' Value='True'>
          <Setter TargetName='bd' Property='Background' Value='#E6F0FD'/>
          <Setter Property='Foreground' Value='#1E67D2'/>
          <Setter Property='FontWeight' Value='SemiBold'/>
        </Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style></Setter.Value></Setter>";
        private const string GlassCombo = @"
  <Setter Property='Foreground' Value='#FFFFFF'/>
  <Setter Property='Background' Value='#22FFFFFF'/>
  <Setter Property='BorderBrush' Value='#3DFFFFFF'/>
  <Setter Property='Padding' Value='8,5,8,5'/>
  <Setter Property='FontSize' Value='12.5'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
    <Grid>
      <ToggleButton x:Name='tb' Focusable='False' ClickMode='Press'
                    IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
        <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
          <Border x:Name='bd' CornerRadius='6' Background='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=Background}'
                  BorderBrush='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=BorderBrush}' BorderThickness='1' Padding='8,5,8,5'>
            <Grid>
              <ContentPresenter Content='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=SelectionBoxItem}'
                                ContentTemplate='{Binding RelativeSource={RelativeSource AncestorType=ComboBox}, Path=SelectionBoxItemTemplate}'
                                VerticalAlignment='Center' Margin='0,0,18,0'/>
              <Path Data='M0,0 L4,4 L8,0' Stroke='#DCE6F6' StrokeThickness='1.5' HorizontalAlignment='Right' VerticalAlignment='Center'/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='#78FFFFFF'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate></ToggleButton.Template>
      </ToggleButton>
      <Popup x:Name='PART_Popup' AllowsTransparency='True' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' Focusable='False'>
        <Border CornerRadius='6' Background='#F414162E' BorderBrush='#3DFFFFFF' BorderThickness='1' Margin='0,4,0,8'
                MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource AncestorType=ComboBox}}'>
          <Border.Effect><DropShadowEffect BlurRadius='14' ShadowDepth='4' Opacity='0.45' Color='#04050F'/></Border.Effect>
          <ScrollViewer MaxHeight='260'><ItemsPresenter/></ScrollViewer>
        </Border>
      </Popup>
    </Grid>
  </ControlTemplate></Setter.Value></Setter>
  <Setter Property='ItemContainerStyle'><Setter.Value><Style TargetType='ComboBoxItem'>
    <Setter Property='Padding' Value='10,7,10,7'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Foreground' Value='#FFFFFF'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
      <Border x:Name='bd' Background='Transparent' Padding='{TemplateBinding Padding}'>
        <ContentPresenter/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Background' Value='#26FFFFFF'/></Trigger>
        <Trigger Property='IsSelected' Value='True'>
          <Setter TargetName='bd' Property='Background' Value='#38FFFFFF'/>
          <Setter Property='FontWeight' Value='SemiBold'/>
        </Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style></Setter.Value></Setter>";
        private const string LightToolTip = @"
  <Setter Property='Foreground' Value='#1E304B'/>
  <Setter Property='FontSize' Value='12'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
    <Border CornerRadius='8' Background='White' BorderBrush='#E0E8F4' BorderThickness='1' Padding='9,5,9,5'>
      <ContentPresenter/>
    </Border>
  </ControlTemplate></Setter.Value></Setter>";
        private const string GlassToolTip = @"
  <Setter Property='Foreground' Value='#E8EEF7'/>
  <Setter Property='FontSize' Value='11.5'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
    <Border CornerRadius='6' Background='#F0141A28' BorderBrush='#24FFFFFF' BorderThickness='1' Padding='9,4,9,4'>
      <ContentPresenter/>
    </Border>
  </ControlTemplate></Setter.Value></Setter>";
        private const string FocusVisualXaml = @"
  <Setter Property='Template'><Setter.Value><ControlTemplate>
    <Border BorderThickness='2' BorderBrush='#6AA5F5' CornerRadius='7' Margin='-3' SnapsToDevicePixels='True'/>
  </ControlTemplate></Setter.Value></Setter>";
        // 竖Dock 导航按钮：无底色无描边，悬停放大由代码驱动
        private const string NavButton = @"
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='BorderThickness' Value='0'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Padding' Value='0'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='bd' CornerRadius='12' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
      <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.45'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>";

        // ---------- 工厂 ----------
        internal TextBlock Label(string text, double size = 13.5, Brush? fg = null, bool bold = false,
            bool wrap = false, bool ellipsis = false, Thickness margin = default) => new()
        {
            Text = text, FontSize = size, Foreground = fg ?? Ink,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = ellipsis ? TextTrimming.CharacterEllipsis : TextTrimming.None,
            VerticalAlignment = VerticalAlignment.Center, Margin = margin,
        };
        internal TextBlock IconGlyph(string code, double size, Brush fg, Thickness margin = default)
        {
            var g = DockWindow.Glyph(code, size); g.Effect = null; g.Foreground = fg; g.Margin = margin; return g;
        }
        internal System.Windows.Shapes.Ellipse UpdateDot(Thickness margin, bool visible = true) => new()
        {
            Width = 7, Height = 7, Fill = DangerDot, Margin = margin,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = visible ? Visibility.Visible : Visibility.Collapsed,
        };
        internal StackPanel HStack(params UIElement[] children)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var child in children) sp.Children.Add(child);
            return sp;
        }
        internal void BindCommit(TextBox box, Action commit)
        {
            box.LostKeyboardFocus += (_, _) => commit();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { commit(); e.Handled = true; } };
        }
        internal TextBlock SectionTitle(string text, bool first = false) => IsGlass
            ? Label(text, 12.5, SectionInk, bold: true, margin: new Thickness(2, first ? 0 : 20, 0, 4))
            : Label(text, 13.5, Ink, bold: true, margin: new Thickness(2, first ? 2 : 16, 0, 6));
        internal Border Card(params UIElement[] rows)
        {
            var stack = new StackPanel();
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0)
                    stack.Children.Add(new Border { Height = 1, Background = Divider, Margin = IsGlass ? new Thickness(0) : new Thickness(14, 0, 14, 0) });
                stack.Children.Add(rows[i]);
            }
            return new Border
            {
                Background = CardBg, BorderBrush = CardBorder,
                BorderThickness = new Thickness(IsGlass ? 0 : 1),
                CornerRadius = new CornerRadius(IsGlass ? 0 : 10),
                Margin = new Thickness(0, 0, 0, IsGlass ? 6 : 8),
                Child = stack,
            };
        }
        internal Grid CardRow(string title, string? subtitle, UIElement rightControl, double padY = 10)
        {
            var row = new Grid { Margin = IsGlass ? new Thickness(2, padY, 2, padY) : new Thickness(14, padY, 14, padY) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            textPanel.Children.Add(Label(title, 13.5, Ink, wrap: true));
            if (!string.IsNullOrWhiteSpace(subtitle))
                textPanel.Children.Add(Label(subtitle!, IsGlass ? 11.5 : 12, Muted, wrap: true, margin: new Thickness(0, 2, 0, 0)));
            row.Children.Add(textPanel);
            Grid.SetColumn(rightControl, 1);
            if (rightControl is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(rightControl);
            return row;
        }
        internal Button StyledButton(string label, Action click, bool primary = false, bool subtle = false, Thickness? margin = null)
        {
            var btn = new Button { Content = label, Style = primary ? PrimaryButtonStyle : PillButtonStyle };
            if (primary) { btn.Background = AccentRaw; btn.Foreground = AccentInk; btn.BorderBrush = AccentRaw; }
            else if (subtle && !IsGlass) { btn.Background = SubtleBg; btn.Foreground = Ink; btn.BorderBrush = CardBorder; }
            if (margin.HasValue) btn.Margin = margin.Value;
            btn.FocusVisualStyle = FocusVisual;
            btn.Click += (_, _) => click();
            return btn;
        }
        internal CheckBox ToggleSwitch(bool isChecked, Action<bool> onChanged, string? name = null, string? accessibleName = null,
            Brush? track = null, Brush? knob = null)
        {
            var cb = new CheckBox { IsChecked = isChecked, Style = ToggleSwitchStyle };
            if (IsGlass)
            {
                var on = track ?? AccentRaw;
                var off = TrackOff;
                var knobOn = knob ?? AccentInk;
                void Sync() { cb.Background = cb.IsChecked == true ? on : off; cb.Foreground = cb.IsChecked == true ? knobOn : Brushes.White; }
                cb.Checked += (_, _) => Sync();
                cb.Unchecked += (_, _) => Sync();
                Sync();
            }
            if (!string.IsNullOrEmpty(name)) cb.Name = name;
            if (!string.IsNullOrEmpty(accessibleName))
                System.Windows.Automation.AutomationProperties.SetName(cb, accessibleName);
            cb.FocusVisualStyle = FocusVisual;
            cb.Click += (_, _) => onChanged(cb.IsChecked == true);
            return cb;
        }
    }

    /// <summary>深色底板强调色提亮到可读（lum&lt;120 时向白混合 55%），供文字/滑环/描边使用。</summary>
    internal static string ReadableAccent(string hex) => AccentMath.ReadableAccent(hex);
    internal static (byte R, byte G, byte B) HexRgb(string hex) => AccentMath.HexRgb(hex);
    internal static double Luminance(string hex) => AccentMath.Luminance(hex);

    // ---------- 静态门面（应用中心沿用，委托 Light） ----------
    internal static SolidColorBrush PageBg => Skin.Light.PageBg;
    internal static SolidColorBrush SidebarBg => Skin.Light.SidebarBg;
    internal static SolidColorBrush CardBg => Skin.Light.CardBg;
    internal static SolidColorBrush CardBorder => Skin.Light.CardBorder;
    internal static SolidColorBrush Divider => Skin.Light.Divider;
    internal static SolidColorBrush Ink => Skin.Light.Ink;
    internal static SolidColorBrush Muted => Skin.Light.Muted;
    internal static SolidColorBrush Accent => Skin.Light.Accent;
    internal static SolidColorBrush AccentPale => Skin.Light.AccentPale;
    internal static SolidColorBrush AccentHover => Skin.Light.AccentHover;
    internal static SolidColorBrush SubtleBg => Skin.Light.SubtleBg;
    internal static SolidColorBrush NavActiveBg => Skin.Light.NavActiveBg;
    internal static SolidColorBrush SoftSurface => Skin.Light.SoftSurface;
    internal static SolidColorBrush SoftBorder => Skin.Light.SoftBorder;
    internal static SolidColorBrush TrackMuted => Skin.Light.TrackMuted;
    internal static SolidColorBrush DangerDot => Skin.Light.DangerDot;
    internal static SolidColorBrush DangerText => Skin.Light.DangerText;
    internal static SolidColorBrush ErrorText => Skin.Light.ErrorText;
    internal static SolidColorBrush DangerBg => Skin.Light.DangerBg;
    internal static SolidColorBrush DangerBorder => Skin.Light.DangerBorder;
    internal static SolidColorBrush Brush(byte r, byte g, byte b) => Skin.Brush(r, g, b);
    internal static Style ToggleSwitchStyle => Skin.Light.ToggleSwitchStyle;
    internal static Style PillButtonStyle => Skin.Light.PillButtonStyle;
    internal static Style InputStyle => Skin.Light.InputStyle;
    internal static Style SlimScrollBarStyle => Skin.Light.SlimScrollBarStyle;
    internal static Style SliderStyle => Skin.Light.SliderStyle;
    internal static TextBlock Label(string text, double size = 13.5, Brush? fg = null, bool bold = false,
        bool wrap = false, bool ellipsis = false, Thickness margin = default) => Skin.Light.Label(text, size, fg, bold, wrap, ellipsis, margin);
    internal static TextBlock IconGlyph(string code, double size, Brush fg, Thickness margin = default) => Skin.Light.IconGlyph(code, size, fg, margin);
    internal static System.Windows.Shapes.Ellipse UpdateDot(Thickness margin, bool visible = true) => Skin.Light.UpdateDot(margin, visible);
    internal static StackPanel HStack(params UIElement[] children) => Skin.Light.HStack(children);
    internal static void BindCommit(TextBox box, Action commit) => Skin.Light.BindCommit(box, commit);
    internal static TextBlock SectionTitle(string text, bool first = false) => Skin.Light.SectionTitle(text, first);
    internal static Border Card(params UIElement[] rows) => Skin.Light.Card(rows);
    internal static Grid CardRow(string title, string? subtitle, UIElement rightControl, double padY = 10) => Skin.Light.CardRow(title, subtitle, rightControl, padY);
    internal static Button StyledButton(string label, Action click, bool primary = false, bool subtle = false, Thickness? margin = null) => Skin.Light.StyledButton(label, click, primary, subtle, margin);
    internal static CheckBox ToggleSwitch(bool isChecked, Action<bool> onChanged, string? name = null, string? accessibleName = null) => Skin.Light.ToggleSwitch(isChecked, onChanged, name, accessibleName);
}
