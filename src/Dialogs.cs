using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace DesktopApp
{
    /// <summary>Small modal text prompt.</summary>
    internal static class Prompt
    {
        public static string Ask(string title, string label, string initial)
        {
            var w = new Window
            {
                Title = title, Width = 400, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize,
                Topmost = true, ShowInTaskbar = false, Background = SystemColors.ControlBrush
            };
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock { Text = label });
            var box = new TextBox { Text = initial ?? "", Margin = new Thickness(0, 8, 0, 16), Padding = new Thickness(4, 3, 4, 3) };
            sp.Children.Add(box);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 84, Padding = new Thickness(0, 3, 0, 3) };
            var cancel = new Button { Content = "Annuler", IsCancel = true, MinWidth = 84, Padding = new Thickness(0, 3, 0, 3), Margin = new Thickness(8, 0, 0, 0) };
            row.Children.Add(ok);
            row.Children.Add(cancel);
            sp.Children.Add(row);
            w.Content = sp;

            string result = null;
            ok.Click += delegate { result = box.Text; w.DialogResult = true; };
            w.Loaded += delegate
            {
                w.Activate();
                box.Focus();
                int dot = box.Text.LastIndexOf('.');
                if (dot > 0) box.Select(0, dot); else box.SelectAll();
            };
            return w.ShowDialog() == true ? result : null;
        }
    }

    internal static class Theme
    {
        const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='BoxThumb' TargetType='Thumb'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Thumb'>
          <Border x:Name='b' CornerRadius='3' Background='#66A0A0AA' Margin='3,2,2,2'/>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='b' Property='Background' Value='#B0A0A0AA'/>
            </Trigger>
            <Trigger Property='IsDragging' Value='True'>
              <Setter TargetName='b' Property='Background' Value='#D0A0A0AA'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='BoxPage' TargetType='RepeatButton'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RepeatButton'>
          <Border Background='Transparent'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ToolTip'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Foreground' Value='#F4F4F7'/>
    <Setter Property='FontSize' Value='12'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ToolTip'>
          <Border Background='#F4202228' BorderBrush='#44FFFFFF' BorderThickness='1' CornerRadius='6' Padding='9,5,9,6'>
            <ContentPresenter/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='HubButton' TargetType='Button'>
    <Setter Property='Foreground' Value='#0E1016'/>
    <Setter Property='Background' Value='@ACCENT@'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Padding' Value='16,7,16,8'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' CornerRadius='8' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}' RenderTransformOrigin='0.5,0.5'>
            <Border.RenderTransform><ScaleTransform x:Name='bt' ScaleX='1' ScaleY='1'/></Border.RenderTransform>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='b' Property='Opacity' Value='0.88'/>
            </Trigger>
            <Trigger Property='IsPressed' Value='True'>
              <Setter TargetName='b' Property='Opacity' Value='0.80'/>
              <Trigger.EnterActions>
                <BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleX' To='0.97' Duration='0:0:0.09'/>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleY' To='0.97' Duration='0:0:0.09'/>
                </Storyboard></BeginStoryboard>
              </Trigger.EnterActions>
              <Trigger.ExitActions>
                <BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleX' To='1' Duration='0:0:0.13'/>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleY' To='1' Duration='0:0:0.13'/>
                </Storyboard></BeginStoryboard>
              </Trigger.ExitActions>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter TargetName='b' Property='Opacity' Value='0.35'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='HubGhost' TargetType='Button'>
    <Setter Property='Foreground' Value='@GHOST_FORE@'/>
    <Setter Property='Background' Value='@GHOST_BG@'/>
    <Setter Property='BorderBrush' Value='@GHOST_BORDER@'/>
    <Setter Property='Padding' Value='14,6,14,7'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' Padding='{TemplateBinding Padding}' RenderTransformOrigin='0.5,0.5'>
            <Border.RenderTransform><ScaleTransform x:Name='bt' ScaleX='1' ScaleY='1'/></Border.RenderTransform>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='b' Property='Background' Value='@GHOST_HOVER@'/>
            </Trigger>
            <Trigger Property='IsPressed' Value='True'>
              <Setter TargetName='b' Property='Background' Value='@GHOST_PRESS@'/>
              <Trigger.EnterActions>
                <BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleX' To='0.97' Duration='0:0:0.09'/>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleY' To='0.97' Duration='0:0:0.09'/>
                </Storyboard></BeginStoryboard>
              </Trigger.EnterActions>
              <Trigger.ExitActions>
                <BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleX' To='1' Duration='0:0:0.13'/>
                  <DoubleAnimation Storyboard.TargetName='bt' Storyboard.TargetProperty='ScaleY' To='1' Duration='0:0:0.13'/>
                </Storyboard></BeginStoryboard>
              </Trigger.ExitActions>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter TargetName='b' Property='Opacity' Value='0.4'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='HubNav' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='@NAV_FORE@'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Border x:Name='b' CornerRadius='8' Background='Transparent' Padding='12,9,12,9' Margin='0,1,0,1'>
            <Grid>
              <Border x:Name='bar' Width='3' Height='16' CornerRadius='1.5' HorizontalAlignment='Left' Margin='-9,0,0,0' Background='@ACCENT@' Visibility='Collapsed'/>
              <ContentPresenter/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='b' Property='Background' Value='@NAV_HOVER@'/>
            </Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='b' Property='Background' Value='@NAV_CHECK_BG@'/>
              <Setter TargetName='bar' Property='Visibility' Value='Visible'/>
              <Setter Property='Foreground' Value='@NAV_CHECK_FORE@'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='HubCheck' TargetType='CheckBox'>
    <Setter Property='Foreground' Value='@CHK_FORE@'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <StackPanel Orientation='Horizontal' Background='Transparent'>
            <Border x:Name='box' Width='18' Height='18' CornerRadius='5' BorderThickness='1.5' BorderBrush='@CHK_BORDER@' Background='Transparent' VerticalAlignment='Center'>
              <TextBlock x:Name='tick' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='11' FontWeight='Bold' Foreground='#0E1016' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed'/>
            </Border>
            <ContentPresenter Margin='10,0,0,0' VerticalAlignment='Center'/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='box' Property='BorderBrush' Value='@CHK_HOVER@'/>
            </Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='box' Property='Background' Value='@ACCENT@'/>
              <Setter TargetName='box' Property='BorderBrush' Value='@ACCENT@'/>
              <Setter TargetName='tick' Property='Visibility' Value='Visible'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter Property='Opacity' Value='0.4'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='HubSwitch' TargetType='CheckBox'>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <Grid Background='Transparent' Width='40' Height='22'>
            <Border x:Name='track' CornerRadius='11' Background='@SW_TRACK_OFF@'/>
            <Ellipse x:Name='knob' Width='14' Height='14' Fill='@SW_KNOB_OFF@' HorizontalAlignment='Left' Margin='4,0,0,0'/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='track' Property='Background' Value='@ACCENT@'/>
              <Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
              <Setter TargetName='knob' Property='Margin' Value='0,0,4,0'/>
              <Setter TargetName='knob' Property='Fill' Value='#0E1016'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter Property='Opacity' Value='0.4'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='HubBar' TargetType='ProgressBar'>
    <Setter Property='Height' Value='6'/>
    <Setter Property='Foreground' Value='@ACCENT@'/>
    <Setter Property='Background' Value='@BAR_BG@'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ProgressBar'>
          <Grid>
            <Border x:Name='PART_Track' CornerRadius='3' Background='{TemplateBinding Background}'/>
            <Border x:Name='PART_Indicator' CornerRadius='3' Background='{TemplateBinding Foreground}' HorizontalAlignment='Left'/>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Width' Value='10'/>
    <Setter Property='MinWidth' Value='10'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Grid Background='Transparent'>
            <Track x:Name='PART_Track' IsDirectionReversed='True'>
              <Track.DecreaseRepeatButton>
                <RepeatButton Style='{StaticResource BoxPage}' Command='ScrollBar.PageUpCommand'/>
              </Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Style='{StaticResource BoxThumb}'/>
              </Track.Thumb>
              <Track.IncreaseRepeatButton>
                <RepeatButton Style='{StaticResource BoxPage}' Command='ScrollBar.PageDownCommand'/>
              </Track.IncreaseRepeatButton>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        public static ResourceDictionary Load()
        {
            bool light = Ui.LightTheme;
            string x = Xaml;
            x = x.Replace("@ACCENT@",         light ? "#2F6AD6" : "#7FB0FF");
            x = x.Replace("@GHOST_FORE@",     light ? "#1B1D24" : "#F4F4F7");
            x = x.Replace("@GHOST_BG@",       light ? "#14000000" : "#1CFFFFFF");
            x = x.Replace("@GHOST_BORDER@",   light ? "#22000000" : "#26FFFFFF");
            x = x.Replace("@GHOST_HOVER@",    light ? "#1C000000" : "#30FFFFFF");
            x = x.Replace("@GHOST_PRESS@",    light ? "#2A000000" : "#44FFFFFF");
            x = x.Replace("@NAV_FORE@",       light ? "#53596B" : "#B4B8C6");
            x = x.Replace("@NAV_HOVER@",      light ? "#0F000000" : "#12FFFFFF");
            x = x.Replace("@NAV_CHECK_BG@",   light ? "#16000000" : "#20FFFFFF");
            x = x.Replace("@NAV_CHECK_FORE@", light ? "#14161C" : "#FFFFFF");
            x = x.Replace("@CHK_FORE@",       light ? "#1B1D24" : "#F4F4F7");
            x = x.Replace("@CHK_BORDER@",     light ? "#55000000" : "#70FFFFFF");
            x = x.Replace("@CHK_HOVER@",      light ? "#80000000" : "#C0FFFFFF");
            x = x.Replace("@SW_TRACK_OFF@",   light ? "#18000000" : "#30FFFFFF");
            x = x.Replace("@SW_KNOB_OFF@",    light ? "#8A90A0" : "#D4D7E0");
            x = x.Replace("@BAR_BG@",         light ? "#16000000" : "#22FFFFFF");
            return (ResourceDictionary)XamlReader.Parse(x);
        }
    }
}
