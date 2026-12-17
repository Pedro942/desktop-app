using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace DesktopApp
{
    /// <summary>Quick launcher: boxes, Start menu, personal folders, a calculator and a web search.</summary>
    internal class SearchWindow : Window
    {
        const int KindFile = 0, KindCalc = 1, KindWeb = 2;

        class Entry
        {
            public string Path, Name, Norm, Where;
            public int Boost, Kind;
        }

        class Row
        {
            public Border Box;
            public Image Icon;
            public TextBlock Glyph, Name, Where;
            public Entry Entry;
        }

        const int MaxRows = 8;
        const string HelpText = "Entrée : ouvrir   ·   Ctrl+Entrée : afficher dans l'Explorateur   ·   Échap : fermer";
        readonly BoxManager mgr;
        readonly List<Row> rows = new List<Row>();
        readonly Brush selBrush = MakeBrush(0x30, 0xFF, 0xFF, 0xFF);
        TextBox input;
        TextBlock hint, footer;
        StackPanel list;
        List<Entry> index = new List<Entry>();
        List<Entry> startMenu, folderFiles;
        DateTime startMenuAt, folderFilesAt;
        bool scanningMenu, scanningFiles;
        int sel, shown;

        static Brush MakeBrush(byte a, byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        public SearchWindow(BoxManager manager)
        {
            mgr = manager;
            Title = "Desktop App – recherche";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 680;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Foreground = Brushes.White;

            var shell = new Border
            {
                Margin = new Thickness(22), CornerRadius = new CornerRadius(12),
                Background = MakeBrush(0xF4, 0x1C, 0x1D, 0x22), BorderBrush = MakeBrush(0x48, 0xFF, 0xFF, 0xFF), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Opacity = 0.5, Color = Colors.Black }
            };
            var stack = new StackPanel();
            shell.Child = stack;
            Content = shell;

            var top = new Grid { Height = 54 };
            top.Children.Add(new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17,
                Foreground = MakeBrush(0xB0, 0xFF, 0xFF, 0xFF), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0)
            });
            hint = new TextBlock
            {
                Text = Loc.S("Rechercher une application, un fichier, un calcul…"), FontSize = 17, Foreground = MakeBrush(0x70, 0xFF, 0xFF, 0xFF),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(52, 0, 16, 0), IsHitTestVisible = false
            };
            input = new TextBox
            {
                FontSize = 17, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(49, 0, 16, 0)
            };
            input.TextChanged += delegate { UpdateResults(); };
            top.Children.Add(hint);
            top.Children.Add(input);
            stack.Children.Add(top);

            list = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
            stack.Children.Add(list);
            for (int i = 0; i < MaxRows; i++) list.Children.Add(MakeRow(i));

            footer = new TextBlock { FontSize = 11, Foreground = MakeBrush(0x80, 0xFF, 0xFF, 0xFF), Margin = new Thickness(18, 6, 18, 10), Text = HelpText };
            stack.Children.Add(footer);

            PreviewKeyDown += OnKey;
            Deactivated += delegate { if (IsVisible) Hide(); };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) { if (!mgr.ShuttingDown) { e.Cancel = true; Hide(); } };
        }

        UIElement MakeRow(int i)
        {
            var r = new Row();
            r.Icon = new Image { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(r.Icon, BitmapScalingMode.HighQuality);
            r.Glyph = new TextBlock
            {
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 18, Foreground = MakeBrush(0xD0, 0xFF, 0xFF, 0xFF),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
            };
            var iconHost = new Grid { Width = 28, Height = 28 };
            iconHost.Children.Add(r.Icon);
            iconHost.Children.Add(r.Glyph);
            r.Name = new TextBlock { FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis };
            r.Where = new TextBlock { FontSize = 11, Foreground = MakeBrush(0x90, 0xFF, 0xFF, 0xFF), TextTrimming = TextTrimming.CharacterEllipsis };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            text.Children.Add(r.Name);
            text.Children.Add(r.Where);
            var dock = new DockPanel();
            DockPanel.SetDock(iconHost, Dock.Left);
            dock.Children.Add(iconHost);
            dock.Children.Add(text);
            r.Box = new Border { Height = 46, CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 0, 12, 0), Background = Brushes.Transparent, Child = dock, Visibility = Visibility.Collapsed };
            int idx = i;
            r.Box.MouseMove += delegate { if (sel != idx) { sel = idx; Paint(); } };
            r.Box.MouseLeftButtonUp += delegate { sel = idx; Launch(false); };
            rows.Add(r);
            return r.Box;
        }

        /// <summary>Starts the background scans so the first search is already complete.</summary>
        public void Preload()
        {
            RefreshSources();
        }

        public void Toggle()
        {
            if (IsVisible) { Hide(); return; }
            RefreshSources();
            BuildIndex();
            input.Text = "";
            UpdateResults();

            POINT p;
            Native.GetCursorPos(out p);
            var scr = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(p.X, p.Y)).Bounds;
            double s = mgr.DpiScale;
            Left = scr.Left / s + (scr.Width / s - Width) / 2;
            Top = scr.Top / s + scr.Height / s * 0.18;
            Show();
            Activate();
            Native.ForceForeground(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            input.Focus();
            Keyboard.Focus(input);
        }

        // ------------------------------------------------------------------ index

        void RefreshSources()
        {
            if (!scanningMenu && (startMenu == null || (DateTime.Now - startMenuAt).TotalMinutes > 30))
            {
                scanningMenu = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    var found = ScanStartMenu();
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        startMenu = found;
                        startMenuAt = DateTime.Now;
                        scanningMenu = false;
                        if (IsVisible) { BuildIndex(); UpdateResults(); }
                    }));
                });
            }
            if (!mgr.Config.SearchFolders) folderFiles = null;
            else if (!scanningFiles && (folderFiles == null || (DateTime.Now - folderFilesAt).TotalMinutes > 10))
            {
                scanningFiles = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    var found = ScanFolders();
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        folderFiles = found;
                        folderFilesAt = DateTime.Now;
                        scanningFiles = false;
                        if (IsVisible) { BuildIndex(); UpdateResults(); }
                    }));
                });
            }
        }

        void BuildIndex()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var idx = new List<Entry>();
            foreach (var pair in mgr.AllItems())
            {
                if (!seen.Add(pair.Value.Path)) continue;
                idx.Add(new Entry { Path = pair.Value.Path, Name = pair.Value.Name, Norm = TextUtil.Normalize(pair.Value.Name), Where = Loc.F("Casier « {0} »", pair.Key.Title), Boost = 12 });
            }
            if (startMenu != null) foreach (var e in startMenu) { if (seen.Add(e.Path)) idx.Add(e); }
            if (folderFiles != null && mgr.Config.SearchFolders) foreach (var e in folderFiles) { if (seen.Add(e.Path)) idx.Add(e); }
            index = idx;
        }

        static List<Entry> ScanStartMenu()
        {
            var found = new List<Entry>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
            {
                if (string.IsNullOrEmpty(root)) continue;
                try
                {
                    foreach (string f in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                    {
                        string n = System.IO.Path.GetFileNameWithoutExtension(f);
                        string norm = TextUtil.Normalize(n);
                        if (norm.Contains("uninstall") || norm.Contains("desinstall")) continue;
                        if (!names.Add(n)) continue;
                        found.Add(new Entry { Path = f, Name = n, Norm = norm, Where = "Menu Démarrer", Boost = 4 });
                    }
                }
                catch { }
            }
            return found;
        }

        /// <summary>Documents, Downloads and the folders that sit on the desktop, two levels deep.</summary>
        static List<Entry> ScanFolders()
        {
            var found = new List<Entry>();
            var roots = new List<string>();
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile)) roots.Add(System.IO.Path.Combine(profile, "Downloads"));
            try
            {
                foreach (string d in Directory.GetDirectories(BoxManager.UserDesktop)) roots.Add(d);
            }
            catch { }
            foreach (string root in roots)
            {
                if (found.Count >= 8000) break;
                Walk(root, 0, found);
            }
            return found;
        }

        static void Walk(string dir, int depth, List<Entry> found)
        {
            if (string.IsNullOrEmpty(dir) || found.Count >= 8000) return;
            try
            {
                foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if (found.Count >= 8000) return;
                    if ((e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    string n = e.Name;
                    if (n.StartsWith(".") || n.StartsWith("~$") || n == "node_modules" || n == "desktop.ini") continue;
                    bool isDir = (e.Attributes & FileAttributes.Directory) != 0;
                    found.Add(new Entry { Path = e.FullName, Name = n, Norm = TextUtil.Normalize(n), Where = dir, Boost = isDir ? 1 : 2 });
                    if (isDir && depth < 1 && (e.Attributes & FileAttributes.ReparsePoint) == 0) Walk(e.FullName, depth + 1, found);
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ matching

        static int Score(Entry e, string q)
        {
            string n = e.Norm;
            int i = n.IndexOf(q, StringComparison.Ordinal);
            int s;
            if (i == 0) s = n.Length == q.Length ? 130 : 100;
            else if (i > 0) s = " -_.([".IndexOf(n[i - 1]) >= 0 ? 82 : 60;
            else if (Initials(n).StartsWith(q, StringComparison.Ordinal)) s = 72;
            else if (q.Length >= 3 && Subsequence(n, q)) s = 30;
            else return 0;
            return s + e.Boost - Math.Min(18, n.Length / 4);
        }

        static string Initials(string n)
        {
            var sb = new StringBuilder();
            bool start = true;
            foreach (char c in n)
            {
                if (char.IsLetterOrDigit(c)) { if (start) sb.Append(c); start = false; }
                else start = true;
            }
            return sb.ToString();
        }

        static bool Subsequence(string n, string q)
        {
            int j = 0;
            for (int i = 0; i < n.Length && j < q.Length; i++) { if (n[i] == q[j]) j++; }
            return j == q.Length;
        }

        /// <summary>"12*(3+4)" -> "84". Only digits, + - * / % ( ) and decimal separators are accepted.</summary>
        static bool TryCalc(string text, out string result)
        {
            result = null;
            string t = text.Trim();
            if (t.Length < 3 || t.Length > 80) return false;
            bool digit = false, op = false;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (char.IsDigit(c)) digit = true;
                else if ("+-*/%".IndexOf(c) >= 0) { if (i > 0) op = true; }
                else if (" .,()".IndexOf(c) < 0) return false;
            }
            if (!digit || !op) return false;
            try
            {
                object v = new System.Data.DataTable().Compute(t.Replace(',', '.'), null);
                if (v == null || v is DBNull) return false;
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) return false;
                result = d.ToString("#,0.##########", CultureInfo.CurrentCulture);
                return true;
            }
            catch { return false; }
        }

        void UpdateResults()
        {
            string raw = input.Text.Trim();
            string q = TextUtil.Normalize(raw);
            hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var final = new List<Entry>();
            int matches = 0;
            if (q.Length > 0)
            {
                string calc;
                if (TryCalc(raw, out calc))
                    final.Add(new Entry { Kind = KindCalc, Name = "= " + calc, Path = calc, Where = "Calcul — Entrée pour copier le résultat" });

                var best = new List<KeyValuePair<int, Entry>>();
                foreach (var e in index)
                {
                    int sc = Score(e, q);
                    if (sc > 0) best.Add(new KeyValuePair<int, Entry>(sc, e));
                }
                best.Sort(delegate(KeyValuePair<int, Entry> a, KeyValuePair<int, Entry> b)
                {
                    int c = b.Key.CompareTo(a.Key);
                    return c != 0 ? c : string.Compare(a.Value.Name, b.Value.Name, StringComparison.CurrentCultureIgnoreCase);
                });
                matches = best.Count;
                int room = MaxRows - final.Count - (mgr.Config.SearchWeb ? 1 : 0);
                for (int i = 0; i < best.Count && i < room; i++) final.Add(best[i].Value);
                if (mgr.Config.SearchWeb)
                    final.Add(new Entry { Kind = KindWeb, Name = Loc.F("Rechercher « {0} » sur le web", raw), Path = raw, Where = Loc.S("Ouvre votre navigateur") });
            }

            shown = final.Count;
            for (int i = 0; i < MaxRows; i++)
            {
                var r = rows[i];
                if (i >= shown) { r.Box.Visibility = Visibility.Collapsed; r.Entry = null; continue; }
                var e = final[i];
                r.Entry = e;
                r.Name.Text = e.Name;
                r.Where.Text = e.Where;
                r.Icon.Source = null;
                r.Glyph.Visibility = e.Kind == KindFile ? Visibility.Collapsed : Visibility.Visible;
                r.Glyph.Text = e.Kind == KindCalc ? "" : "";
                r.Box.Visibility = Visibility.Visible;
                if (e.Kind == KindFile)
                {
                    var row = r;
                    IconLoader.Request(e.Path, 32, delegate(BitmapSource bmp, string name) { if (row.Entry == e && bmp != null) row.Icon.Source = bmp; });
                }
            }
            sel = 0;
            footer.Text = q.Length > 0 && matches == 0 && final.Count <= 1 && !final.Any(delegate(Entry x) { return x.Kind == KindCalc; })
                ? Loc.F("Aucun fichier ni application pour « {0} »", raw)
                : HelpText;
            Paint();
        }

        void Paint()
        {
            for (int i = 0; i < MaxRows; i++) rows[i].Box.Background = i == sel && i < shown ? selBrush : Brushes.Transparent;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            else if (e.Key == Key.Down) { if (shown > 0) { sel = (sel + 1) % shown; Paint(); } e.Handled = true; }
            else if (e.Key == Key.Up) { if (shown > 0) { sel = (sel + shown - 1) % shown; Paint(); } e.Handled = true; }
            else if (e.Key == Key.Enter) { Launch((Keyboard.Modifiers & ModifierKeys.Control) != 0); e.Handled = true; }
        }

        void Launch(bool reveal)
        {
            if (sel < 0 || sel >= shown) return;
            var e = rows[sel].Entry;
            if (e == null) return;
            Hide();
            if (e.Kind == KindCalc)
            {
                try { Clipboard.SetText(e.Path); } catch { }
            }
            else if (e.Kind == KindWeb)
            {
                try { Process.Start("https://www.google.com/search?q=" + Uri.EscapeDataString(e.Path)); } catch { }
            }
            else if (reveal && !e.Path.StartsWith("::")) ShellUtil.Reveal(e.Path);
            else ShellUtil.Open(e.Path);
        }
    }
}
