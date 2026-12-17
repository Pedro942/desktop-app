using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;

namespace DesktopApp
{
    internal partial class HardwarePage
    {
        TextBlock lightStatus;
        Button displayButton;
        readonly Border[] preview = new Border[5];

        Border LightingCard()
        {
            var panel = new StackPanel();
            var row = new DockPanel();
            var toggle = Ui.Switch(Services.Config.ScreenLighting);
            toggle.IsEnabled = !Services.ReadOnly;
            toggle.ToolTip = Loc.S("Synchroniser les lumières avec l’écran");
            System.Windows.Automation.AutomationProperties.SetName(toggle, "Couleurs de l’écran en direct");
            toggle.Click += delegate {
                Services.Config.ScreenLighting = toggle.IsChecked == true;
                Services.Save();
                ScreenLighting.Configure();
                UpdateLights();
            };
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            row.Children.Add(Ui.H2("Couleurs de l’écran en direct"));
            panel.Children.Add(row);
            panel.Children.Add(Ui.Para("Les lumières suivent les couleurs de l’écran, même quand Desktop App est réduit. Aucune image n’est enregistrée ni envoyée.", 12.5, Ui.DimB));
            var band = new UniformGrid { Columns = 5, Margin = new Thickness(-2, 12, -2, 10) };
            for (int i = 0; i < preview.Length; i++)
            {
                preview[i] = new Border { Height = 10, CornerRadius = new CornerRadius(4), Margin = new Thickness(2, 0, 2, 0) };
                band.Children.Add(preview[i]);
            }
            panel.Children.Add(band);
            lightStatus = Ui.Para("", 13, Ui.DimB);
            panel.Children.Add(lightStatus);
            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            displayButton = Ui.Mini("Écran principal", delegate {
                var options = new List<string> { null };
                options.AddRange(Screen.AllScreens.Where(s => !s.Primary).Select(s => s.DeviceName));
                int idx = options.IndexOf(Services.Config.LightingDisplay);
                Services.Config.LightingDisplay = options[(idx + 1) % options.Count];
                Services.Save();
                ScreenLighting.Configure();
                UpdateLights();
            });
            displayButton.ToolTip = Loc.S("Cliquer pour passer à l’écran suivant");
            displayButton.IsEnabled = !Services.ReadOnly;
            displayButton.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(displayButton);
            buttons.Children.Add(Ui.Mini("Éclairage dynamique Windows", delegate { OpenUrl("ms-settings:personalization-lighting"); }));
            panel.Children.Add(buttons);
            var card = Ui.Card(panel);
            card.Margin = new Thickness(0, 12, 0, 0);
            UpdateLights();
            return card;
        }

        void UpdateLights()
        {
            var status = ScreenLighting.State;
            string display = Services.Config.LightingDisplay;
            displayButton.Content = string.IsNullOrEmpty(display) ? Loc.S("Écran principal  ›") : Loc.F("Écran {0}  ›", display.Replace(@"\\.\DISPLAY", ""));
            lightStatus.Text = Loc.S(status.Message);
            lightStatus.Foreground = status.Active ? Ui.B(Ui.Green) : Ui.DimB;
            for (int i = 0; i < preview.Length; i++)
            {
                if (status.Preview == null) preview[i].Background = Ui.LineB;
                else {
                    var c = status.Preview[i];
                    preview[i].Background = Ui.B(Color.FromRgb(c.R, c.G, c.B));
                }
            }
        }
    }
}
