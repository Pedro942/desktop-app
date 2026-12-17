using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopApp
{
    /// <summary>The settings window (also what opens when the app is launched while it is already running).</summary>
    internal class SettingsWindow : Window
    {
        static readonly Brush Gray = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x68));
        readonly BoxManager mgr;
        StackPanel layoutsPanel;
        TextBlock hotkeyStatus;

        public SettingsWindow(BoxManager manager)
        {
            mgr = manager;
            Title = "Desktop App – Paramètres";
            Width = 620;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF5));
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            FontSize = 13;
            UseLayoutRounding = true;
            try
            {
                using (var s = typeof(SettingsWindow).Assembly.GetManifestResourceStream("DesktopApp.app.ico"))
                {
                    if (s != null) Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                }
            }
            catch { }

            var tabs = new TabControl { Margin = new Thickness(14), MinHeight = 400 };
            tabs.Items.Add(Tab("Général", General()));
            tabs.Items.Add(Tab("Apparence", Appearance()));
            tabs.Items.Add(Tab("Recherche", SearchTab()));
            tabs.Items.Add(Tab("Dispositions", Layouts()));
            tabs.Items.Add(Tab("Aide", Help()));
            Content = tabs;
        }

        static TabItem Tab(string header, UIElement content)
        {
            return new TabItem { Header = header, Padding = new Thickness(13, 5, 13, 5), Content = new Border { Padding = new Thickness(20, 16, 20, 16), Child = content } };
        }

        static TextBlock Heading(string text)
        {
            return new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) };
        }

        static TextBlock Note(string text)
        {
            return new TextBlock { Text = text, Foreground = Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        }

        static Button Btn(string text, Action click)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), MinWidth = 90 };
            b.Click += delegate { click(); };
            return b;
        }

        FrameworkElement Option(string text, string desc, bool value, Action<bool> set)
        {
            var cb = new CheckBox { IsChecked = value, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, VerticalContentAlignment = VerticalAlignment.Center };
            cb.Click += delegate { set(cb.IsChecked == true); mgr.ApplySettings(); };
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 13) };
            sp.Children.Add(cb);
            if (desc != null)
            {
                var d = Note(desc);
                d.Margin = new Thickness(21, 2, 0, 0);
                sp.Children.Add(d);
            }
            return sp;
        }

        UIElement General()
        {
            var sp = new StackPanel();
            sp.Children.Add(Heading("Fonctionnement"));
            sp.Children.Add(Option("Lancer Desktop App au démarrage de Windows", null, mgr.AutoStart, delegate(bool v) { mgr.AutoStart = v; }));
            sp.Children.Add(Option("Masquer les icônes Windows d'origine",
                "Vos icônes sont affichées dans les casiers à la place. Rien n'est déplacé : elles reviennent dès que vous quittez Desktop App.",
                mgr.Config.HideNativeIcons, delegate(bool v) { mgr.Config.HideNativeIcons = v; }));
            sp.Children.Add(Option("Double-clic sur le fond d'écran pour masquer ou afficher les casiers", null,
                mgr.Config.DoubleClickToggle, delegate(bool v) { mgr.Config.DoubleClickToggle = v; }));
            sp.Children.Add(Option("Déplier au survol les casiers repliés", null,
                mgr.Config.PeekOnHover, delegate(bool v) { mgr.Config.PeekOnHover = v; }));
            sp.Children.Add(Option("Verrouiller les casiers",
                "Empêche de déplacer ou de redimensionner un casier par accident.",
                mgr.Config.Locked, delegate(bool v) { mgr.Config.Locked = v; }));
            return sp;
        }

        UIElement Appearance()
        {
            var sp = new StackPanel();
            sp.Children.Add(Heading("Casiers"));

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var label = new TextBlock { Text = Loc.S("Opacité"), Width = 70, VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { Width = 48, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = Math.Round(mgr.Config.Opacity * 100) + " %" };
            var slider = new Slider { Minimum = 30, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true, Value = Math.Round(mgr.Config.Opacity * 100), VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += delegate
            {
                mgr.Config.Opacity = slider.Value / 100.0;
                value.Text = Math.Round(slider.Value) + " %";
                mgr.ApplyAppearance();
            };
            DockPanel.SetDock(label, Dock.Left);
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(label);
            row.Children.Add(value);
            row.Children.Add(slider);
            sp.Children.Add(row);

            sp.Children.Add(Option("Effet de flou derrière les casiers",
                "Disponible sous Windows 11. Avec le flou, l'opacité est plafonnée pour garder l'effet visible.",
                mgr.Config.Blur, delegate(bool v) { mgr.Config.Blur = v; }));
            sp.Children.Add(Note("La couleur, l'affichage (icônes ou liste) et le tri se règlent casier par casier : clic droit sur le titre d'un casier."));

            var h = Heading("Alignement automatique");
            h.Margin = new Thickness(0, 22, 0, 10);
            sp.Children.Add(h);
            var marginRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            marginRow.Children.Add(new TextBlock { Text = Loc.S("Marge laissée en haut de l'écran (pixels) :"), VerticalAlignment = VerticalAlignment.Center });
            var marginBox = new TextBox { Width = 56, Margin = new Thickness(8, 0, 8, 0), Padding = new Thickness(3, 2, 3, 2), Text = Math.Round(mgr.Config.TopMargin).ToString() };
            marginRow.Children.Add(marginBox);
            sp.Children.Add(marginRow);
            var d = Note("Utile si un bandeau ou un widget occupe le haut de l'écran.");
            d.Margin = new Thickness(0, 0, 0, 10);
            sp.Children.Add(d);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Btn("Réaligner les casiers", delegate
            {
                double m;
                if (double.TryParse(marginBox.Text.Trim(), out m)) mgr.Config.TopMargin = Math.Max(12, Math.Min(400, m));
                marginBox.Text = Math.Round(mgr.Config.TopMargin).ToString();
                mgr.Realign();
            }));
            buttons.Children.Add(Btn("Ranger le bureau par catégories", mgr.AutoOrganize));
            sp.Children.Add(buttons);
            return sp;
        }

        UIElement SearchTab()
        {
            var sp = new StackPanel();
            sp.Children.Add(Heading("Recherche rapide"));

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock { Text = Loc.S("Raccourci clavier :"), VerticalAlignment = VerticalAlignment.Center });
            var combo = new ComboBox { Width = 190, Margin = new Thickness(8, 0, 0, 0) };
            string[] specs = { "Alt+Space", "Ctrl+Alt+Space", "Ctrl+Shift+Space", "" };
            foreach (string spec in specs) combo.Items.Add(spec == "" ? "Désactivé" : BoxManager.HotkeyLabel(spec));
            combo.SelectedIndex = Math.Max(0, Array.IndexOf(specs, mgr.Config.SearchHotkey ?? ""));
            row.Children.Add(combo);
            sp.Children.Add(row);
            hotkeyStatus = Note("");
            hotkeyStatus.Margin = new Thickness(0, 0, 0, 14);
            sp.Children.Add(hotkeyStatus);
            combo.SelectionChanged += delegate
            {
                if (combo.SelectedIndex < 0) return;
                mgr.Config.SearchHotkey = specs[combo.SelectedIndex];
                mgr.ApplySettings();
                UpdateHotkeyStatus();
            };
            UpdateHotkeyStatus();

            sp.Children.Add(Option("Chercher aussi dans Documents, Téléchargements et les dossiers du bureau",
                "Les noms de fichiers sont relevés en arrière-plan, sur deux niveaux de sous-dossiers.",
                mgr.Config.SearchFolders, delegate(bool v) { mgr.Config.SearchFolders = v; }));
            sp.Children.Add(Option("Proposer une recherche sur le web en dernier résultat",
                "Ouvre Google dans votre navigateur avec le texte saisi, uniquement si vous choisissez cette ligne.",
                mgr.Config.SearchWeb, delegate(bool v) { mgr.Config.SearchWeb = v; }));
            sp.Children.Add(Note("Astuce : tapez un calcul (par exemple 12*7 ou (1250+380)/3), puis Entrée pour copier le résultat."));
            return sp;
        }

        void UpdateHotkeyStatus()
        {
            string active = mgr.ActiveHotkey;
            string wanted = mgr.Config.SearchHotkey ?? "";
            if (wanted == "") hotkeyStatus.Text = Loc.S("La recherche reste accessible depuis l'icône de la zone de notification.");
            else if (active == wanted) hotkeyStatus.Text = Loc.S("Raccourci actif.");
            else if (active != "") hotkeyStatus.Text = Loc.F("Ce raccourci est déjà utilisé par une autre application : {0} est utilisé à la place.", BoxManager.HotkeyLabel(active));
            else hotkeyStatus.Text = Loc.S("Ce raccourci est déjà utilisé par une autre application.");
        }

        UIElement Layouts()
        {
            var sp = new StackPanel();
            sp.Children.Add(Heading("Dispositions enregistrées"));
            var d = Note("Une disposition mémorise la position, la taille et l'état replié de chaque casier. Pratique pour retrouver votre rangement après un changement d'écran ou de résolution.");
            d.Margin = new Thickness(0, 0, 0, 12);
            sp.Children.Add(d);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(Btn("Enregistrer la disposition actuelle…", delegate
            {
                string name = Prompt.Ask("Enregistrer la disposition", "Nom de la disposition :", "Disposition " + (mgr.Config.Layouts.Count + 1));
                if (name == null || name.Trim().Length == 0) return;
                mgr.SaveLayout(name.Trim());
                FillLayouts();
            }));
            sp.Children.Add(row);
            layoutsPanel = new StackPanel();
            sp.Children.Add(layoutsPanel);
            FillLayouts();
            return sp;
        }

        void FillLayouts()
        {
            layoutsPanel.Children.Clear();
            if (mgr.Config.Layouts.Count == 0)
            {
                layoutsPanel.Children.Add(Note("Aucune disposition enregistrée pour l'instant."));
                return;
            }
            foreach (var layout in mgr.Config.Layouts.ToArray())
            {
                var l = layout;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var del = Btn("Supprimer", delegate { mgr.DeleteLayout(l); FillLayouts(); });
                del.Margin = new Thickness(0);
                var restore = Btn("Restaurer", delegate { mgr.RestoreLayout(l); });
                DockPanel.SetDock(del, Dock.Right);
                DockPanel.SetDock(restore, Dock.Right);
                row.Children.Add(del);
                row.Children.Add(restore);
                row.Children.Add(new TextBlock { Text = l.Name + "  (" + l.Entries.Count + " casiers)", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                layoutsPanel.Children.Add(row);
            }
        }

        UIElement Help()
        {
            var sp = new StackPanel();
            sp.Children.Add(Heading("Gestes utiles"));
            string[][] tips =
            {
                new[] { "Ouvrir un élément", "double-clic, ou Entrée" },
                new[] { "Sélectionner plusieurs éléments", "Ctrl+clic, Maj+clic, Ctrl+A" },
                new[] { "Filtrer un casier", "cliquez dans le casier puis tapez quelques lettres (Échap pour annuler)" },
                new[] { "Changer un élément de casier", "glissez-le vers un autre casier" },
                new[] { "Supprimer / renommer", "Suppr (Corbeille, après confirmation) / F2" },
                new[] { "Déplacer un casier", "glissez son titre ou une zone vide ; Alt enfoncé = sans aimantation" },
                new[] { "Replier / déplier un casier", "double-clic sur son titre" },
                new[] { "Options d'un casier", "clic droit sur son titre : couleur, liste ou icônes, tri, règle automatique" },
                new[] { "Tout masquer / afficher", "double-clic sur le fond d'écran" },
                new[] { "Recherche rapide", "le raccourci de l'onglet Recherche" }
            };
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(215) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < tips.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var a = new TextBlock { Text = tips[i][0], Margin = new Thickness(0, 0, 10, 7), TextWrapping = TextWrapping.Wrap };
                var b = new TextBlock { Text = tips[i][1], Foreground = Gray, Margin = new Thickness(0, 0, 0, 7), TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(a, i);
                Grid.SetRow(b, i);
                Grid.SetColumn(b, 1);
                grid.Children.Add(a);
                grid.Children.Add(b);
            }
            sp.Children.Add(grid);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Btn("Ouvrir le dossier de configuration", delegate { ShellUtil.Open(AppConfig.Dir); }));
            row.Children.Add(Btn("Quitter Desktop App", delegate { Close(); mgr.Quit(); }));
            sp.Children.Add(row);
            var v = Note(Loc.F("Desktop App {0} — vos fichiers ne sont jamais déplacés sans action de votre part.", typeof(SettingsWindow).Assembly.GetName().Version.ToString(2)));
            v.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(v);
            return sp;
        }
    }
}
