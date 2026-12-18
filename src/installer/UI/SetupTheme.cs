using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace MpvNetKit.Setup
{
    // Sharing styles, rather than control instances, keeps the native Button,
    // CheckBox and TextBox automation peers intact throughout page changes.
    static class SetupTheme
    {
        const string StyleSheet = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Action' TargetType='Button'>
    <Setter Property='MinHeight' Value='34'/>
    <Setter Property='Padding' Value='13,5'/>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/>
    <Setter Property='Background' Value='{DynamicResource ButtonFace}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource Edge}'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border Name='Surface' CornerRadius='5' BorderThickness='1'
                  BorderBrush='{TemplateBinding BorderBrush}' Padding='{TemplateBinding Padding}'
                  Background='{TemplateBinding Background}'>
            <ContentPresenter VerticalAlignment='Center'
                              HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsPressed' Value='True'>
              <Setter TargetName='Surface' Property='Opacity' Value='0.78'/>
            </Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'>
              <Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Focus}'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter TargetName='Surface' Property='Opacity' Value='0.5'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource Hover}'/>
      </Trigger>
    </Style.Triggers>
  </Style>
  <Style x:Key='Primary' TargetType='Button' BasedOn='{StaticResource Action}'>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Foreground' Value='{DynamicResource OnFill}'/>
    <Setter Property='Background' Value='{DynamicResource Fill}'/>
    <Setter Property='BorderBrush' Value='Transparent'/>
    <Setter Property='MinWidth' Value='116'/>
    <Style.Triggers>
      <Trigger Property='IsMouseOver' Value='True'>
        <Setter Property='Background' Value='{DynamicResource ActiveFill}'/>
      </Trigger>
    </Style.Triggers>
  </Style>
  <Style x:Key='Caution' TargetType='Button' BasedOn='{StaticResource Action}'>
    <Setter Property='Foreground' Value='{DynamicResource Danger}'/>
  </Style>
  <Style x:Key='Plain' TargetType='Button' BasedOn='{StaticResource Action}'>
    <Setter Property='MinHeight' Value='30'/>
    <Setter Property='Padding' Value='5,3'/>
    <Setter Property='BorderBrush' Value='Transparent'/>
    <Setter Property='Background' Value='Transparent'/>
  </Style>
  <Style x:Key='Link' TargetType='Button' BasedOn='{StaticResource Plain}'>
    <Setter Property='Foreground' Value='{DynamicResource Accent}'/>
    <Setter Property='FontSize' Value='13'/>
  </Style>
  <Style x:Key='Option' TargetType='CheckBox'>
    <Setter Property='MinHeight' Value='25'/>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <Border Name='Frame' Background='Transparent' BorderThickness='1' Margin='-1' CornerRadius='3'>
            <DockPanel>
              <Border Name='Square' DockPanel.Dock='Left' BorderBrush='{DynamicResource Outline}'
                      CornerRadius='4' Width='17' Height='17' Margin='0,0,8,0'
                      VerticalAlignment='Center' BorderThickness='1'>
                <Path x:Name='Tick' Data='M 0,5 L 4,9 11,1' StrokeThickness='1.6'
                      Stretch='Uniform' Width='12' Height='10'
                      Stroke='{DynamicResource OnFill}' StrokeLineJoin='Round'
                      StrokeStartLineCap='Round' StrokeEndLineCap='Round' Visibility='Hidden'/>
              </Border>
              <ContentPresenter VerticalAlignment='Center'/>
            </DockPanel>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='Square' Property='Background' Value='{DynamicResource Fill}'/>
              <Setter TargetName='Square' Property='BorderBrush' Value='{DynamicResource Fill}'/>
              <Setter TargetName='Tick' Property='Visibility' Value='Visible'/>
            </Trigger>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='Square' Property='BorderBrush' Value='{DynamicResource Accent}'/>
            </Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'>
              <Setter TargetName='Frame' Property='BorderBrush' Value='{DynamicResource Focus}'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter TargetName='Frame' Property='Opacity' Value='0.48'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Style.Triggers>
      <Trigger Property='Orientation' Value='Vertical'>
        <Setter Property='Width' Value='14'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
              <Grid Background='{DynamicResource Paper}'>
                <Track Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
                  <Track.DecreaseRepeatButton>
                    <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>
                  </Track.DecreaseRepeatButton>
                  <Track.Thumb>
                    <Thumb MinHeight='24'>
                      <Thumb.Template>
                        <ControlTemplate TargetType='Thumb'>
                          <Border Background='Transparent'>
                            <Border Name='Bar' Margin='4,2' CornerRadius='3' Background='{DynamicResource Outline}'/>
                          </Border>
                          <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'>
                              <Setter TargetName='Bar' Property='Margin' Value='2,2'/>
                            </Trigger>
                          </ControlTemplate.Triggers>
                        </ControlTemplate>
                      </Thumb.Template>
                    </Thumb>
                  </Track.Thumb>
                  <Track.IncreaseRepeatButton>
                    <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>
                  </Track.IncreaseRepeatButton>
                </Track>
              </Grid>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>
</ResourceDictionary>";

        static readonly string[] Keys = {
            "Paper", "Chrome", "Raised", "Field", "ButtonFace", "Hover", "Line", "Edge",
            "Ink", "Soft", "Outline", "Accent", "Fill", "OnFill", "ActiveFill", "Focus", "Warn", "Danger"
        };
        static readonly string[] Light = {
            "#fdfdfd", "#f4f4f5", "#fafafa", "#f8f8f8", "#ffffff", "#f0f1f2", "#e4e5e7", "#cbced1",
            "#202124", "#454a4e", "#61666c", "#006b9c", "#006e9e", "#ffffff", "#005c88", "#007db3", "#895500", "#ab2014"
        };
        static readonly string[] Dark = {
            "#161616", "#1d1d1d", "#232323", "#242424", "#2c2c2c", "#363636", "#353535", "#494949",
            "#f4f4f4", "#cacaca", "#aaaaaa", "#63c9f4", "#107ba8", "#ffffff", "#0b86b9", "#8ad7f6", "#f4be71", "#ff968d"
        };

        internal static void Apply(Window window)
        {
            window.FontFamily = new FontFamily(SystemFonts.MessageFontFamily.Source +
                ", Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
            window.Language = XmlLanguage.GetLanguage("zh-CN");
            window.FontSize = 14;
            window.UseLayoutRounding = true;
            window.SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
            window.Resources = (ResourceDictionary)XamlReader.Parse(StyleSheet);
            window.SetResourceReference(Window.BackgroundProperty, "Paper");
            window.SetResourceReference(Window.ForegroundProperty, "Ink");
            SetColors(window, IntPtr.Zero);
            window.SourceInitialized += delegate {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                SetColors(window, hwnd);
                HwndSource.FromHwnd(hwnd).AddHook(delegate(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled) {
                    if (message == 0x001A || message == 0x031A) // WM_SETTINGCHANGE, WM_THEMECHANGED
                        SetColors(window, h);
                    return IntPtr.Zero;
                });
            };
        }

        static bool DarkApps()
        {
            try
            {
                object light = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                return light is int && (int)light == 0;
            }
            catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.IO.IOException) { return false; }
        }

        static void SetColors(Window window, IntPtr hwnd)
        {
            bool contrast = SystemParameters.HighContrast;
            bool dark = !contrast && DarkApps();
            for (int i = 0; i < Keys.Length; ++i)
            {
                var brush = contrast ? Contrast(Keys[i]) :
                    (SolidColorBrush)new BrushConverter().ConvertFromString((dark ? Dark : Light)[i]);
                if (brush.CanFreeze) brush.Freeze();
                window.Resources[Keys[i]] = brush;
            }
            if (hwnd != IntPtr.Zero)
            {
                int enabled = dark ? 1 : 0;
                // Older Windows builds keep their default title bar.
                DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int));
            }
        }

        static SolidColorBrush Contrast(string key)
        {
            switch (key)
            {
                case "Fill": case "ActiveFill": return SystemColors.HighlightBrush;
                case "OnFill": return SystemColors.HighlightTextBrush;
                case "Accent": return SystemColors.HotTrackBrush;
                case "Paper": case "Field": case "ButtonFace": case "Raised":
                case "Chrome": case "Hover": return SystemColors.WindowBrush;
                default: return SystemColors.WindowTextBrush;
            }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int length);
    }
}
