using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopApp
{
    /// <summary>App-wide settings tab: language, theme (light/dark) and accent colour, each applied live.</summary>
    internal class AppSettingsPage : HubPage
    {
        public override string Key { get { return "reglages"; } }
        public override string Title { get { return "Paramètres"; } }
        public override string Glyph { get { return ""; } } // Settings (gear)
        public override Color Accent { get { return Ui.Blue; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            // Language: one chip per language, shown in its own native name.
            var langRow = new WrapPanel();
            foreach (string c in Loc.All)
            {
                string code = c;
                bool on = (code == Loc.Lang);
                langRow.Children.Add(Chip(TextOnly(Loc.Name(code), on), on, delegate
                {
                    if (Services.Manager != null) Services.Manager.SetLanguage(code, Key);
                }));
            }
            body.Children.Add(Section("Langue", "La langue de toute l'interface.", langRow));

            // Theme: dark or light.
            var themeRow = new WrapPanel();
            themeRow.Children.Add(Chip(Glyphed("", "Sombre", !Ui.LightTheme), !Ui.LightTheme, delegate
            {
                if (Services.Manager != null) Services.Manager.ToggleTheme(false, Key);
            }));
            themeRow.Children.Add(Chip(Glyphed("", "Clair", Ui.LightTheme), Ui.LightTheme, delegate
            {
                if (Services.Manager != null) Services.Manager.ToggleTheme(true, Key);
            }));
            body.Children.Add(Section("Thème", "Apparence claire ou sombre.", themeRow));

            // Accent colour: a swatch + name per palette.
            var accRow = new WrapPanel();
            foreach (string a in Ui.Accents)
            {
                string name = a;
                bool on = (name == Ui.AccentName);
                accRow.Children.Add(Chip(Swatched(name, on), on, delegate
                {
                    if (Services.Manager != null) Services.Manager.SetAccent(name, Key);
                }));
            }
            body.Children.Add(Section("Couleur d'accent", "La couleur de mise en avant de l'application.", accRow));

            TextBlock sub;
            return Frame("Langue, thème et couleur de l'application.", out sub, null, Ui.Scroll(body));
        }

        static Border Chip(UIElement content, bool active, Action onClick)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 9, 14, 10),
                Margin = new Thickness(0, 0, 10, 10),
                Background = active ? Ui.B(Ui.Blue, 0x2A) : Ui.HoverB,
                BorderBrush = active ? Ui.B(Ui.Blue) : Ui.LineB,
                BorderThickness = new Thickness(active ? 1.6 : 1),
                Cursor = Cursors.Hand,
                Child = content
            };
            b.MouseLeftButtonUp += delegate { if (onClick != null) onClick(); };
            return b;
        }

        static TextBlock TextOnly(string label, bool active)
        {
            return new TextBlock
            {
                Text = label, // native language name, left untranslated on purpose
                FontSize = 13,
                Foreground = active ? Ui.ForeB : Ui.DimB,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        static UIElement Glyphed(string glyph, string label, bool active)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = Ui.Icons, FontSize = 14,
                Foreground = active ? Ui.B(Ui.Blue) : Ui.DimB,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = Loc.S(label), FontSize = 13,
                Foreground = active ? Ui.ForeB : Ui.DimB,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            });
            return sp;
        }

        static UIElement Swatched(string name, bool active)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new Border
            {
                Width = 15, Height = 15, CornerRadius = new CornerRadius(8),
                Background = Ui.B(Ui.AccentColor(name, Ui.LightTheme)),
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = Loc.S(AccentLabel(name)), FontSize = 13,
                Foreground = active ? Ui.ForeB : Ui.DimB,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            });
            return sp;
        }

        static string AccentLabel(string name)
        {
            switch (name)
            {
                case "cyan": return "Cyan";
                case "emeraude": return "Émeraude";
                case "ambre": return "Ambre";
                case "amethyste": return "Améthyste";
                case "rose": return "Rose";
                default: return "Bleu";
            }
        }

        UIElement Section(string title, string desc, UIElement content)
        {
            var sp = new StackPanel();
            sp.Children.Add(Ui.T(title, 15.5, Ui.ForeB, FontWeights.SemiBold));
            TextBlock d = Ui.T(desc, 12.5, Ui.DimB);
            d.Margin = new Thickness(0, 2, 0, 0);
            d.TextWrapping = TextWrapping.Wrap;
            d.TextTrimming = TextTrimming.None;
            sp.Children.Add(d);
            sp.Children.Add(new ContentControl { Content = content, Margin = new Thickness(0, 14, 0, 0), Focusable = false });
            Border card = Ui.Card(sp);
            card.Margin = new Thickness(0, 0, 0, 16);
            return card;
        }
    }
}
