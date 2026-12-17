using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WF = System.Windows.Forms;
using Slot = DesktopApp.WallpaperEngine.Slot;

namespace DesktopApp
{
    /// <summary>"Fonds d'écran": a light Win Dynamic Desktop — pick wallpapers, assign them to times
    /// of day, and let the app rotate them. Simple by default, fully customizable underneath.</summary>
    internal class WallpaperPage : HubPage
    {
        public override string Key { get { return "fonds"; } }
        public override string Title { get { return "Fonds d'écran"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Violet; } }

        StackPanel statusHost, gridHostCol;
        WrapPanel grid;
        StackPanel advBox;
        TextBlock advArrow;
        bool advOpen;
        TextBox hDawn, hDay, hDusk, hNight;

        public override FrameworkElement Build()
        {
            var col = new StackPanel();

            statusHost = new StackPanel();
            col.Children.Add(Ui.Card(statusHost));

            // library
            gridHostCol = new StackPanel();
            gridHostCol.Children.Add(Ui.H2("Mes fonds d'écran"));
            var libActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 12) };
            libActions.Children.Add(Ui.Primary("", "Ajouter des fonds…", delegate { DoAdd(); }));
            var b2 = Ui.Ghost("", "Changer le dossier…", delegate { DoPickFolder(); }); b2.Margin = new Thickness(8, 0, 0, 0);
            libActions.Children.Add(b2);
            var b3 = Ui.Ghost("", "Ouvrir le dossier", delegate { DoOpenFolder(); }); b3.Margin = new Thickness(8, 0, 0, 0);
            libActions.Children.Add(b3);
            gridHostCol.Children.Add(libActions);
            grid = new WrapPanel();
            gridHostCol.Children.Add(grid);
            col.Children.Add(Ui.Card(gridHostCol));

            // details (collapsed)
            col.Children.Add(DetailsCard());

            TextBlock st;
            var frame = Frame("Change ton fond d'écran selon l'heure, façon Win Dynamic Desktop.", out st, null, Ui.Scroll(col));
            View = frame;
            return frame;
        }

        public override void Shown() { RenderAll(); }

        public override string Report()
        {
            AppConfig c = Services.Config; if (c == null) return "Fonds d'écran.";
            var sb = new System.Text.StringBuilder();
            sb.Append("Fonds d'écran — rotation ").Append(c.WallpaperAuto ? "activée" : "inactive").Append(". ");
            sb.Append("Créneau actuel : ").Append(WallpaperEngine.LabelFor(WallpaperEngine.CurrentSlot())).Append(". ");
            sb.Append(WallpaperEngine.Scan().Count).Append(" fond(s) dans la bibliothèque.");
            return sb.ToString();
        }

        void RenderAll() { RenderStatus(); RenderGrid(); RenderDetails(); }

        // ---------------------------------------------------------------- status card

        void RenderStatus()
        {
            if (statusHost == null) return;
            statusHost.Children.Clear();
            AppConfig c = Services.Config; if (c == null) return;

            var headRow = new Grid();
            headRow.ColumnDefinitions.Add(new ColumnDefinition());
            headRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(Ui.Badge("", c.WallpaperAuto ? Ui.Green : Ui.Gray, 30));
            var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(Ui.T(c.WallpaperAuto ? "Rotation activée" : "Rotation inactive", 15, Ui.ForeB, FontWeights.SemiBold));
            Slot s = WallpaperEngine.CurrentSlot();
            string img = WallpaperEngine.CurrentImage();
            string name = string.IsNullOrEmpty(img) ? "aucun fond choisi" : Path.GetFileName(img);
            titles.Children.Add(Ui.T(Loc.F("Créneau actuel : {0} · {1}", WallpaperEngine.LabelFor(s), name), 12, Ui.DimB));
            left.Children.Add(titles);
            headRow.Children.Add(left);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (c.WallpaperAuto)
            {
                btns.Children.Add(Ui.Ghost("", "Désactiver", delegate { ToggleAuto(false); }));
            }
            else
            {
                btns.Children.Add(Ui.Primary("", "Activer selon l'heure", delegate { ToggleAuto(true); }));
            }
            var now = Ui.Ghost("", "Appliquer maintenant", delegate { ApplyNow(); }); now.Margin = new Thickness(8, 0, 0, 0);
            btns.Children.Add(now);
            Grid.SetColumn(btns, 1);
            headRow.Children.Add(btns);
            statusHost.Children.Add(headRow);

            // the four slots at a glance
            var slotRow = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            foreach (Slot q in new[] { Slot.Dawn, Slot.Day, Slot.Dusk, Slot.Night })
            {
                Slot qq = q;
                bool current = (qq == s);
                string p = WallpaperEngine.PathFor(qq);
                var tile = new Border
                {
                    Background = Ui.B(SlotColor(qq), (byte)(current ? 0x33 : 0x18)),
                    BorderBrush = Ui.B(SlotColor(qq), (byte)(current ? 0xCC : 0x55)),
                    BorderThickness = new Thickness(current ? 1.5 : 1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(11, 7, 11, 7),
                    Margin = new Thickness(0, 0, 8, 0)
                };
                var sp = new StackPanel();
                sp.Children.Add(Ui.T(WallpaperEngine.LabelFor(qq) + "  ·  " + WallpaperEngine.HourFor(qq).ToString("00") + "h", 11.5, Ui.B(SlotColor(qq)), FontWeights.SemiBold));
                sp.Children.Add(Ui.T(string.IsNullOrEmpty(p) ? "—" : Path.GetFileName(p), 11, Ui.DimB));
                tile.Child = sp;
                slotRow.Children.Add(tile);
            }
            statusHost.Children.Add(slotRow);
        }

        // ---------------------------------------------------------------- library grid

        void RenderGrid()
        {
            if (grid == null) return;
            grid.Children.Clear();
            List<string> imgs = WallpaperEngine.Scan();
            if (imgs.Count == 0)
            {
                grid.Children.Add(Ui.Para("Aucun fond d'écran pour l'instant. Clique « Ajouter des fonds… » pour en importer, ou « Changer le dossier… » pour pointer vers ton dossier d'images.", 12.5, Ui.DimB));
                return;
            }
            foreach (string path in imgs)
            {
                string p = path;
                grid.Children.Add(Tile(p));
            }
        }

        Border Tile(string path)
        {
            var card = new Border
            {
                Width = 212,
                Background = Ui.B(Color.FromArgb(0x50, 0x0A, 0x0B, 0x10)),
                BorderBrush = Ui.LineB,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 12, 12)
            };
            var col = new StackPanel();

            var thumbWrap = new Border { Height = 118, CornerRadius = new CornerRadius(10, 10, 0, 0), ClipToBounds = true, Background = Ui.B(Color.FromArgb(0x60, 0x05, 0x06, 0x0A)) };
            BitmapImage bi = Thumb(path);
            if (bi != null)
            {
                var im = new Image { Source = bi, Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                thumbWrap.Child = im;
            }
            col.Children.Add(thumbWrap);

            var pad = new StackPanel { Margin = new Thickness(10, 8, 10, 10) };
            TextBlock nm = Ui.T(Path.GetFileName(path), 11.5, Ui.ForeB, FontWeights.SemiBold);
            nm.TextTrimming = TextTrimming.CharacterEllipsis;
            pad.Children.Add(nm);

            // which slots use this image
            var used = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            foreach (Slot q in new[] { Slot.Dawn, Slot.Day, Slot.Dusk, Slot.Night })
            {
                if (string.Equals(WallpaperEngine.PathFor(q), path, StringComparison.OrdinalIgnoreCase))
                {
                    var pill = Ui.Pill(WallpaperEngine.LabelFor(q), SlotColor(q)); pill.Margin = new Thickness(0, 0, 5, 0);
                    used.Children.Add(pill);
                }
            }
            if (used.Children.Count > 0) pad.Children.Add(used);

            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var apply = Ui.Mini("Appliquer", delegate { ApplyOne(path); }); apply.Margin = new Thickness(0, 0, 6, 6);
            actions.Children.Add(apply);
            foreach (Slot q in new[] { Slot.Dawn, Slot.Day, Slot.Dusk, Slot.Night })
            {
                Slot qq = q;
                var b = Ui.Mini(WallpaperEngine.LabelFor(qq).Substring(0, 1), delegate { AssignSlot(qq, path); });
                b.Margin = new Thickness(0, 0, 6, 6);
                b.ToolTip = Loc.F("Utiliser ce fond pour « {0} »", WallpaperEngine.LabelFor(qq));
                actions.Children.Add(b);
            }
            pad.Children.Add(actions);
            col.Children.Add(pad);
            card.Child = col;
            return card;
        }

        // ---------------------------------------------------------------- details (customize)

        Border DetailsCard()
        {
            var col = new StackPanel();
            var header = new StackPanel { Orientation = Orientation.Horizontal, Cursor = System.Windows.Input.Cursors.Hand };
            advArrow = Ui.T("▸", 12, Ui.DimB);
            advArrow.Margin = new Thickness(0, 0, 8, 0);
            header.Children.Add(advArrow);
            header.Children.Add(Ui.T("Personnaliser (heures, cadrage, restauration)", 13.5, Ui.ForeB, FontWeights.SemiBold));
            header.MouseLeftButtonUp += delegate { advOpen = !advOpen; RenderDetails(); };
            col.Children.Add(header);

            advBox = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            col.Children.Add(advBox);
            return Ui.Card(col);
        }

        void RenderDetails()
        {
            if (advArrow != null) advArrow.Text = advOpen ? "▾" : "▸";
            if (advBox == null) return;
            advBox.Visibility = advOpen ? Visibility.Visible : Visibility.Collapsed;
            advBox.Children.Clear();
            if (!advOpen) return;
            AppConfig c = Services.Config; if (c == null) return;

            // hours
            advBox.Children.Add(Ui.T("Heures de changement", 12.5, Ui.ForeB, FontWeights.SemiBold));
            advBox.Children.Add(Ui.T("À quelle heure commence chaque créneau (0–23).", 11.5, Ui.DimB));
            var hours = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            hDawn = HourBox(Slot.Dawn, hours);
            hDay = HourBox(Slot.Day, hours);
            hDusk = HourBox(Slot.Dusk, hours);
            hNight = HourBox(Slot.Night, hours);
            var applyH = Ui.Ghost("", "Appliquer les heures", delegate { ApplyHours(); }); applyH.Margin = new Thickness(2, 0, 0, 0); applyH.VerticalAlignment = VerticalAlignment.Center;
            hours.Children.Add(applyH);
            advBox.Children.Add(hours);

            advBox.Children.Add(Ui.Divider());

            // style
            advBox.Children.Add(Ui.T("Cadrage de l'image", 12.5, Ui.ForeB, FontWeights.SemiBold));
            var styleRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            AddStyle(styleRow, "fill", "Remplir");
            AddStyle(styleRow, "fit", "Ajuster");
            AddStyle(styleRow, "stretch", "Étirer");
            AddStyle(styleRow, "center", "Centrer");
            AddStyle(styleRow, "tile", "Mosaïque");
            AddStyle(styleRow, "span", "Étendre");
            advBox.Children.Add(styleRow);

            advBox.Children.Add(Ui.Divider());

            // restore
            advBox.Children.Add(Ui.T("Revenir en arrière", 12.5, Ui.ForeB, FontWeights.SemiBold));
            advBox.Children.Add(Ui.T("Arrête la rotation et remet le fond d'écran que tu avais avant.", 11.5, Ui.DimB));
            var r = Ui.Ghost("", "Restaurer mon fond d'origine", delegate { DoRestore(); }); r.Margin = new Thickness(0, 8, 0, 0);
            advBox.Children.Add(r);
        }

        TextBox HourBox(Slot s, WrapPanel host)
        {
            var wrap = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Ui.B(SlotColor(s)), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            wrap.Children.Add(dot);
            wrap.Children.Add(Ui.T(WallpaperEngine.LabelFor(s), 12, Ui.DimB));
            var tb = new TextBox
            {
                Width = 44, Height = 28, Margin = new Thickness(7, 0, 0, 0), TextAlignment = TextAlignment.Center,
                Text = WallpaperEngine.HourFor(s).ToString(),
                Background = Ui.B(Color.FromArgb(0x50, 0x0A, 0x0B, 0x10)), Foreground = Ui.ForeB, CaretBrush = Ui.ForeB,
                BorderBrush = Ui.LineB, BorderThickness = new Thickness(1), VerticalContentAlignment = VerticalAlignment.Center
            };
            wrap.Children.Add(tb);
            host.Children.Add(wrap);
            return tb;
        }

        void AddStyle(WrapPanel host, string key, string label)
        {
            AppConfig c = Services.Config;
            bool sel = c != null && string.Equals(c.WallpaperStyle, key, StringComparison.OrdinalIgnoreCase);
            string kk = key;
            var b = Ui.Mini(label, delegate { SetStyle(kk); });
            b.Margin = new Thickness(0, 0, 7, 0);
            if (sel) { b.FontWeight = FontWeights.SemiBold; b.BorderBrush = Ui.B(Ui.Violet); }
            host.Children.Add(b);
        }

        // ---------------------------------------------------------------- actions

        void ToggleAuto(bool on)
        {
            if (Services.ReadOnly) return;
            AppConfig c = Services.Config; if (c == null) return;
            c.WallpaperAuto = on;
            Services.Save();
            if (on) WallpaperEngine.ApplyForNow(true);
            RenderAll();
        }

        void ApplyNow()
        {
            if (Services.ReadOnly) return;
            string img = WallpaperEngine.CurrentImage();
            if (string.IsNullOrEmpty(img)) return;
            WallpaperEngine.Apply(img, Services.Config.WallpaperStyle);
            RenderStatus();
        }

        void ApplyOne(string path)
        {
            if (Services.ReadOnly) return;
            WallpaperEngine.Apply(path, Services.Config.WallpaperStyle);
            RenderStatus();
        }

        void AssignSlot(Slot s, string path)
        {
            if (Services.ReadOnly) return;
            AppConfig c = Services.Config; if (c == null) return;
            WallpaperEngine.SetPathFor(s, path);
            Services.Save();
            if (c.WallpaperAuto && WallpaperEngine.CurrentSlot() == s) WallpaperEngine.ApplyForNow(true);
            RenderStatus();
            RenderGrid();
        }

        void ApplyHours()
        {
            if (Services.ReadOnly) return;
            SetHour(Slot.Dawn, hDawn); SetHour(Slot.Day, hDay); SetHour(Slot.Dusk, hDusk); SetHour(Slot.Night, hNight);
            Services.Save();
            if (Services.Config.WallpaperAuto) WallpaperEngine.ApplyForNow(true);
            RenderAll();
        }

        void SetHour(Slot s, TextBox tb)
        {
            if (tb == null) return;
            int h;
            if (int.TryParse(tb.Text.Trim(), out h)) WallpaperEngine.SetHourFor(s, h);
        }

        void SetStyle(string key)
        {
            if (Services.ReadOnly) return;
            AppConfig c = Services.Config; if (c == null) return;
            c.WallpaperStyle = key;
            Services.Save();
            string img = WallpaperEngine.CurrentImage();
            if (!string.IsNullOrEmpty(img)) WallpaperEngine.Apply(img, key);
            RenderDetails();
        }

        void DoAdd()
        {
            if (Services.ReadOnly) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Ajouter des fonds d'écran",
                Multiselect = true,
                Filter = "Images (*.jpg;*.jpeg;*.png;*.bmp;*.jfif;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.jfif;*.gif|Tous les fichiers (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                foreach (string f in dlg.FileNames) WallpaperEngine.Add(f);
                RenderGrid();
            }
        }

        void DoPickFolder()
        {
            if (Services.ReadOnly) return;
            using (var dlg = new WF.FolderBrowserDialog())
            {
                dlg.Description = "Choisis le dossier qui contient tes fonds d'écran";
                if (Directory.Exists(WallpaperEngine.Folder)) dlg.SelectedPath = WallpaperEngine.Folder;
                if (dlg.ShowDialog() == WF.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    Services.Config.WallpaperFolder = dlg.SelectedPath;
                    Services.Save();
                    RenderGrid();
                }
            }
        }

        void DoOpenFolder()
        {
            try
            {
                WallpaperEngine.EnsureFolder();
                if (Directory.Exists(WallpaperEngine.Folder))
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + WallpaperEngine.Folder + "\"");
            }
            catch { }
        }

        void DoRestore()
        {
            if (Services.ReadOnly) return;
            WallpaperEngine.RestoreOriginal();
            RenderAll();
        }

        // ---------------------------------------------------------------- helpers

        static Color SlotColor(Slot s)
        {
            switch (s) { case Slot.Dawn: return Ui.Orange; case Slot.Day: return Ui.Cyan; case Slot.Dusk: return Ui.Violet; default: return Ui.Blue; }
        }

        static BitmapImage Thumb(string path)
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = 220;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }
    }
}
