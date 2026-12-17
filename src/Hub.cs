using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopApp
{
    /// <summary>One tab of the main window.</summary>
    internal abstract class HubPage
    {
        public HubWindow Hub;
        public FrameworkElement View;

        public abstract string Key { get; }
        public abstract string Title { get; }
        public abstract string Glyph { get; }
        public abstract Color Accent { get; }

        public abstract FrameworkElement Build();
        public virtual void Shown() { }
        public virtual void Hidden() { }
        /// <summary>Called about once a second while the page is on screen.</summary>
        public virtual void Tick(SysSample s) { }
        /// <summary>True while the page is working (test captures wait for it).</summary>
        public virtual bool Busy { get { return false; } }
        /// <summary>Starts one of the page's read-only actions by name (overview shortcuts, test captures).</summary>
        public virtual void Command(string name) { }
        /// <summary>Plain-text account of what the page shows, for test captures.</summary>
        public virtual string Report() { return ""; }

        /// <summary>Title, subtitle and action buttons on top; the body fills the rest.</summary>
        protected FrameworkElement Frame(string subtitle, out TextBlock subtitleText, UIElement actions, UIElement body)
        {
            var dock = new DockPanel();
            var head = new Grid { Margin = new Thickness(0, 0, 0, 18) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(Ui.Badge(Glyph, Accent, 42));
            // The titles take what the buttons leave: a long subtitle ends with "…" instead of sliding under them.
            var tt = new StackPanel { Margin = new Thickness(14, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            TextBlock t = Ui.T(Title, 23, Ui.ForeB, FontWeights.SemiBold);
            t.FontFamily = Ui.Display;
            tt.Children.Add(t);
            subtitleText = Ui.T(subtitle, 13, Ui.DimB);
            subtitleText.Margin = new Thickness(0, 1, 0, 0);
            tt.Children.Add(subtitleText);
            Grid.SetColumn(tt, 1);
            head.Children.Add(tt);
            if (actions != null)
            {
                var a = new ContentControl { Content = actions, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
                Grid.SetColumn(a, 2);
                head.Children.Add(a);
            }
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            dock.Children.Add(body);
            return dock;
        }
    }

    /// <summary>The main window: every tool of Desktop App behind one list of tabs.</summary>
    internal class HubWindow : Window
    {
        readonly List<HubPage> pages = new List<HubPage>();
        readonly Dictionary<string, RadioButton> nav = new Dictionary<string, RadioButton>();
        readonly Border host = new Border();
        readonly DispatcherTimer timer;
        bool sampling;
        TextBox navSearch;

        public HubPage Current;

        public HubWindow()
        {
            Title = "Desktop App";
            Width = 1100;
            Height = 730;
            MinWidth = 940;
            MinHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.WindowB;
            Foreground = Ui.ForeB;
            FontFamily = Ui.Text;
            FontSize = 13;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Ui.SetAppIcon(this);
            Ui.DarkChrome(this);

            pages.Add(new HomePage());
            pages.Add(new BoosterPage());
            pages.Add(new CleanerPage());
            pages.Add(new StoragePage());
            pages.Add(new DriversPage());
            pages.Add(new HardwarePage());
            pages.Add(new NetworkPage());
            pages.Add(new LanPage());
            pages.Add(new ProxyPage());
            pages.Add(new SecurityPage());
            pages.Add(new AuditPage());
            pages.Add(new VulnPage());
            pages.Add(new DefensePage());
            pages.Add(new WatchPage());
            pages.Add(new WallpaperPage());
            pages.Add(new VoicePage());
            pages.Add(new DeskPage());
            pages.Add(new AppSettingsPage());
            foreach (HubPage p in pages) p.Hub = this;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(224) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(BuildSide());
            host.Margin = new Thickness(30, 24, 30, 22);
            Grid.SetColumn(host, 1);
            grid.Children.Add(host);
            Content = grid;

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            timer.Tick += delegate { Beat(); };
            Loaded += delegate { Beat(); timer.Start(); };
            Closed += delegate
            {
                timer.Stop();
                if (Current != null) Current.Hidden();
            };
            Go("accueil");
        }

        UIElement BuildSide()
        {
            var side = new Border { Background = Ui.SideB, BorderBrush = Ui.LineB, BorderThickness = new Thickness(0, 0, 1, 0) };
            var dock = new DockPanel();

            var logo = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 22, 16, 20) };
            var img = new Image { Width = 34, Height = 34, Source = Icon };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            logo.Children.Add(img);
            var names = new StackPanel { Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            TextBlock n = Ui.T("Desktop App", 16, Ui.ForeB, FontWeights.SemiBold);
            n.FontFamily = Ui.Display;
            names.Children.Add(n);
            names.Children.Add(Ui.T("Bureau, vitesse, sécurité", 11.5, Ui.DimB));
            logo.Children.Add(names);
            DockPanel.SetDock(logo, Dock.Top);
            dock.Children.Add(logo);

            // Global hub search: type to filter the tabs, Enter jumps to the first match.
            var searchWrap = new Grid { Margin = new Thickness(16, 0, 16, 12) };
            navSearch = new TextBox
            {
                Height = 32, FontSize = 12.5, Background = Ui.FieldB,
                Foreground = Ui.ForeB, CaretBrush = Ui.ForeB, BorderBrush = Ui.LineB, BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 4, 9, 4), VerticalContentAlignment = VerticalAlignment.Center
            };
            TextBlock ph = Ui.T("Rechercher un outil…", 12.5, Ui.FaintB);
            ph.Margin = new Thickness(11, 0, 0, 0);
            ph.IsHitTestVisible = false;
            navSearch.TextChanged += delegate { ph.Visibility = string.IsNullOrEmpty(navSearch.Text) ? Visibility.Visible : Visibility.Collapsed; FilterNav(navSearch.Text); };
            navSearch.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Enter) JumpFirst();
                else if (e.Key == System.Windows.Input.Key.Escape) navSearch.Text = "";
            };
            searchWrap.Children.Add(navSearch);
            searchWrap.Children.Add(ph);
            DockPanel.SetDock(searchWrap, Dock.Top);
            dock.Children.Add(searchWrap);

            var foot = new StackPanel { Margin = new Thickness(14, 0, 14, 16) };

            // Language, theme and accent colour now live in the "Paramètres globaux" tab (AppSettingsPage).

            Button settings = Ui.Ghost("", "Paramètres des casiers", delegate
            {
                if (Services.Manager != null) Services.Manager.ShowSettings();
            });
            settings.HorizontalAlignment = HorizontalAlignment.Stretch;
            settings.IsEnabled = Services.Manager != null;
            foot.Children.Add(settings);
            TextBlock ver = Ui.T("Version " + typeof(HubWindow).Assembly.GetName().Version.ToString(2), 11, Ui.FaintB);
            ver.Margin = new Thickness(4, 10, 0, 0);
            foot.Children.Add(ver);
            DockPanel.SetDock(foot, Dock.Bottom);
            dock.Children.Add(foot);

            var list = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            Style navStyle = (Style)Application.Current.FindResource("HubNav");
            foreach (HubPage p in pages)
            {
                HubPage page = p;
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new TextBlock { Text = p.Glyph, FontFamily = Ui.Icons, FontSize = 16, Width = 24, VerticalAlignment = VerticalAlignment.Center });
                content.Children.Add(new TextBlock { Text = Loc.S(p.Title), FontSize = 13.5, Margin = new Thickness(8, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center });
                var rb = new RadioButton { Style = navStyle, Content = content, GroupName = "hub" };
                rb.Checked += delegate { if (Current != page) Go(page.Key); };
                nav[p.Key] = rb;
                list.Children.Add(rb);
            }
            list.Margin = new Thickness(12, 0, 12, 10);
            dock.Children.Add(Ui.Scroll(list)); // scroll when the window is too short to show every tab (e.g. Dictée vocale at the bottom)
            side.Child = dock;
            return side;
        }

        public HubPage Page(string key)
        {
            foreach (HubPage p in pages) if (p.Key == key) return p;
            return null;
        }

        /// <summary>Filters the sidebar tabs as the user types in the search box.</summary>
        void FilterNav(string text)
        {
            string q = TextUtil.Normalize(text ?? "");
            foreach (HubPage p in pages)
            {
                RadioButton rb;
                if (!nav.TryGetValue(p.Key, out rb)) continue;
                rb.Visibility = q.Length == 0 || TextUtil.Normalize(SearchTerms(p)).Contains(q) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void JumpFirst()
        {
            string q = TextUtil.Normalize(navSearch != null ? navSearch.Text : "");
            if (q.Length == 0) return;
            foreach (HubPage p in pages)
                if (TextUtil.Normalize(SearchTerms(p)).Contains(q)) { navSearch.Text = ""; Go(p.Key); return; }
        }

        static string SearchTerms(HubPage p)
        {
            string extra;
            switch (p.Key)
            {
                case "accueil": extra = "vue ensemble santé score rapport tableau de bord export"; break;
                case "accelerateur": extra = "mémoire ram démarrage boot vitesse accélérer fermer processus impact"; break;
                case "nettoyeur": extra = "nettoyage temporaires cache corbeille espace disque"; break;
                case "stockage": extra = "gros fichiers doublons programmes désinstaller résidus restes"; break;
                case "pilotes": extra = "drivers mise à jour windows update périphériques"; break;
                case "materiel": extra = "disque smart santé batterie souris clavier écran gpu carte graphique casque manette périphériques ghub logitech réglages"; break;
                case "reseau": extra = "internet connexions applications débit pare-feu bloquer historique"; break;
                case "lan": extra = "réseau local appareils wifi exposition ports score"; break;
                case "proxy": extra = "proxy webshare vpn hotspot shield nordvpn serveur ip anonyme relais tunnel sortie internet changer pays"; break;
                case "securite": extra = "signature antivirus pare-feu virustotal programmes"; break;
                case "audit": extra = "configuration sécurité uac rdp smb hosts dns ports extensions"; break;
                case "vuln": extra = "vulnérabilités correctifs durcissement llmnr tout corriger"; break;
                case "defense": extra = "eicar antivirus exposition audit approfondi mot de passe compromis pwned test attaque"; break;
                case "veille": extra = "surveillance alerte journal persistance automatisation audit réseau"; break;
                case "bureau": extra = "casiers icônes recherche disposition réglages"; break;
                case "reglages": extra = "paramètres globaux langue thème clair sombre couleur accent apparence settings"; break;
                default: extra = ""; break;
            }
            return p.Title + " " + extra;
        }

        /// <summary>Shows a tab.</summary>
        public void Go(string key)
        {
            HubPage p = Page(key) ?? pages[0];
            if (p == Current) return;
            if (Current != null) Current.Hidden();
            Current = p;
            if (p.View == null) p.View = p.Build();
            host.Child = p.View;
            RadioButton rb;
            if (nav.TryGetValue(p.Key, out rb) && rb.IsChecked != true) rb.IsChecked = true;
            p.View.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)));
            p.Shown();
            p.Tick(SysInfo.Current);
        }

        /// <summary>Shows a tab and starts one of its actions.</summary>
        public void Go(string key, string command)
        {
            Go(key);
            if (Current != null && command != null) Current.Command(command);
        }

        void Beat()
        {
            if (sampling || !IsVisible) return;
            sampling = true;
            Ui.Run<SysSample>(SysInfo.Sample, delegate(SysSample s)
            {
                sampling = false;
                if (s != null && Current != null && IsVisible) Current.Tick(s);
            });
        }

        public void BringToFront()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show();
            Activate();
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
        }
    }

    // ------------------------------------------------------------------------------------------ overview

    internal class HomePage : HubPage
    {
        public override string Key { get { return "accueil"; } }
        public override string Title { get { return "Vue d'ensemble"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Blue; } }

        StatCard cpu, mem, disk, net;
        TextBlock subtitle;
        Button exportBtn;
        bool exporting, healthBusy, hwBusy, hwDone;
        Border healthHost, hwHost;
        List<DiskHealth> hwDisks;
        BatteryInfo hwBat;
        readonly Dictionary<string, TextBlock> status = new Dictionary<string, TextBlock>();

        public override bool Busy { get { return exporting || healthBusy || hwBusy; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            healthHost = new Border { Margin = new Thickness(0, 0, 0, 16) };
            body.Children.Add(healthHost);

            var stats = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 0, -6, 0) };
            cpu = new StatCard("", "Processeur", Ui.Blue);
            mem = new StatCard("", "Mémoire", Ui.Violet);
            disk = new StatCard("", "Disque système", Ui.Teal);
            net = new StatCard("", "Réseau", Ui.Green);
            foreach (StatCard c in new[] { cpu, mem, disk, net })
            {
                c.Root.Margin = new Thickness(6, 0, 6, 0);
                stats.Children.Add(c.Root);
            }
            body.Children.Add(stats);

            hwHost = new Border { Margin = new Thickness(0, 16, 0, 0) };
            body.Children.Add(hwHost);
            ShowHardwarePlaceholder();

            TextBlock h = Ui.H2("Vos outils");
            h.Margin = new Thickness(0, 24, 0, 12);
            body.Children.Add(h);

            var tools = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
            foreach (string key in new[] { "accelerateur", "nettoyeur", "stockage", "pilotes", "materiel", "reseau", "lan", "securite", "audit", "vuln", "defense", "veille", "bureau" })
                tools.Children.Add(Tool(Hub.Page(key)));
            body.Children.Add(tools);

            exportBtn = Ui.Ghost("", "Exporter un rapport", Export);
            FrameworkElement frame = Frame("Tout ce que Desktop App fait pour ce PC, au même endroit.", out subtitle, exportBtn, Ui.Scroll(body));
            ShowHealthPlaceholder();
            return frame;
        }

        bool healthDone;

        public override void Shown()
        {
            if (!healthDone && !healthBusy) ComputeHealth();
            if (!hwDone && !hwBusy) ComputeHardware();
        }

        void ShowHardwarePlaceholder()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.T("Lecture du matériel (SMART, batterie)…", 13, Ui.DimB));
            hwHost.Child = Ui.Card(sp);
        }

        void ComputeHardware()
        {
            hwBusy = true;
            Ui.Run<bool>(delegate
            {
                try { hwDisks = Hardware.Disks(); hwBat = Hardware.Battery(); }
                catch { hwDisks = null; hwBat = null; }
                return true;
            },
            delegate(bool ok)
            {
                hwBusy = false; hwDone = true;
                if (HardwarePage.LastSummary == null && hwDisks != null && hwBat != null)
                {
                    int bad = 0;
                    foreach (DiskHealth d in hwDisks) if (d.Status != "OK") bad++;
                    HardwarePage.LastSummary = (bad > 0 ? Fr.Count(bad, "disque à surveiller", "disques à surveiller") : Fr.Count(hwDisks.Count, "disque sain", "disques sains"))
                        + (hwBat.Present && hwBat.HasCapacity ? " · batterie " + hwBat.WearPercent + " % d'usure" : "");
                }
                RenderHardware();
            });
        }

        static Border Dot(Color c)
        {
            return new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.B(c), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        }

        void RenderHardware()
        {
            var body = new StackPanel();

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock t = Ui.T("Disques & batterie", 15, Ui.ForeB, FontWeights.SemiBold);
            t.FontFamily = Ui.Display;
            head.Children.Add(t);
            Button more = Ui.Mini("Détails", delegate { if (Hub != null) Hub.Go("materiel"); });
            Grid.SetColumn(more, 1);
            head.Children.Add(more);
            body.Children.Add(head);

            if (hwDisks == null)
            {
                TextBlock warn = Ui.T("Lecture du matériel indisponible sur ce PC.", 12.5, Ui.DimB);
                warn.Margin = new Thickness(0, 8, 0, 0);
                body.Children.Add(warn);
                hwHost.Child = Ui.Card(body);
                return;
            }

            foreach (DiskHealth d in hwDisks)
            {
                bool ok = d.Status == "OK";
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                row.Children.Add(Dot(ok ? Ui.Green : Ui.Orange));
                string gb = d.Size > 0 ? " · " + Fr.Size(d.Size) : "";
                string media = string.IsNullOrEmpty(d.Media) ? "" : " · " + d.Media;
                TextBlock lbl = Ui.T((string.IsNullOrEmpty(d.Model) ? "Disque" : d.Model) + media + gb, 12.5, Ui.ForeB);
                lbl.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(lbl);
                Border pill = Ui.Pill(ok ? "SMART OK" : (string.IsNullOrEmpty(d.Status) ? "Alerte" : d.Status), ok ? Ui.Green : Ui.Orange);
                pill.Margin = new Thickness(10, 0, 0, 0);
                pill.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(pill);
                body.Children.Add(row);
            }

            if (hwBat != null && hwBat.Present)
            {
                int wear = hwBat.WearPercent;
                Color wc = !hwBat.HasCapacity ? Ui.Gray : (wear < 15 ? Ui.Green : (wear < 30 ? Ui.Yellow : Ui.Orange));
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                row.Children.Add(Dot(wc));
                TextBlock lbl = Ui.T("Batterie" + (string.IsNullOrEmpty(hwBat.Name) ? "" : " " + hwBat.Name) + " · charge " + hwBat.ChargePercent + " %", 12.5, Ui.ForeB);
                lbl.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(lbl);
                if (hwBat.HasCapacity)
                {
                    Border pill = Ui.Pill(wear + " % d'usure", wc);
                    pill.Margin = new Thickness(10, 0, 0, 0);
                    pill.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(pill);
                }
                body.Children.Add(row);
            }
            else
            {
                TextBlock none = Ui.T("Pas de batterie (poste fixe).", 12.5, Ui.DimB);
                none.Margin = new Thickness(18, 10, 0, 0);
                body.Children.Add(none);
            }

            hwHost.Child = Ui.Card(body);
        }

        void ShowHealthPlaceholder()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.T("Calcul de la santé du PC…", 13, Ui.DimB));
            healthHost.Child = Ui.Card(sp);
        }

        void ComputeHealth()
        {
            healthBusy = true;
            Ui.Run<HealthReport>(Health.Compute, delegate(HealthReport r)
            {
                healthBusy = false;
                healthDone = true;
                RenderHealth(r);
            });
        }

        void RenderHealth(HealthReport r)
        {
            Color c = r.Score >= 85 ? Ui.Green : (r.Score >= 70 ? Ui.Teal : (r.Score >= 50 ? Ui.Yellow : Ui.Orange));
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            FrameworkElement ring = Ui.ScoreRing(r.Score, c, 118);
            ring.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(ring);

            var mid = new StackPanel { Margin = new Thickness(22, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock t = Ui.T("Santé du PC", 20, Ui.ForeB, FontWeights.SemiBold);
            t.FontFamily = Ui.Display;
            titleRow.Children.Add(t);
            Border pill = Ui.Pill(r.Grade, c);
            pill.Margin = new Thickness(12, 0, 0, 0);
            titleRow.Children.Add(pill);
            mid.Children.Add(titleRow);

            List<HealthItem> issues = r.Issues();
            TextBlock sub = Ui.T(issues.Count == 0 ? Loc.S("Rien à signaler : tout est au vert.") : Loc.F("{0} · {1} points à regagner.", Fr.Count(issues.Count, "point à améliorer", "points à améliorer"), (100 - r.Score)), 13, Ui.DimB);
            sub.Margin = new Thickness(0, 3, 0, 0);
            mid.Children.Add(sub);

            int n = 0;
            foreach (HealthItem i in issues)
            {
                if (++n > 3) break;
                var row = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
                HealthItem item = i;
                Button fix = Ui.Mini(i.ActionText ?? "Corriger", delegate { Fix(item); });
                fix.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(fix, Dock.Right);
                row.Children.Add(fix);
                var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.B(i.Status >= 2 ? Ui.Orange : Ui.Yellow), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                row.Children.Add(dot);
                TextBlock lbl = Ui.T(i.Label, 12.5, Ui.ForeB);
                lbl.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(lbl);
                mid.Children.Add(row);
            }
            Grid.SetColumn(mid, 1);
            grid.Children.Add(mid);

            Button recompute = Ui.Ghost("", "Recalculer", delegate { ShowHealthPlaceholder(); ComputeHealth(); });
            recompute.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(recompute, 2);
            grid.Children.Add(recompute);

            Border card = Ui.Card(grid);
            card.BorderBrush = Ui.B(c, 0x5A);
            healthHost.Child = card;
        }

        void Fix(HealthItem i)
        {
            if (string.IsNullOrEmpty(i.Action)) return;
            if (i.Action.StartsWith("ms-settings") || i.Action.StartsWith("windowsdefender") || i.Action.IndexOf("://") > 0 || i.Action.EndsWith(".exe"))
            {
                if (Services.ReadOnly) return;
                var th = new System.Threading.Thread(delegate()
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(i.Action) { UseShellExecute = true }); }
                    catch (Exception ex) { Log.Write("Santé/action : " + ex.Message); }
                });
                th.IsBackground = true;
                th.Start();
            }
            else Hub.Go(i.Action);
        }

        void Export()
        {
            if (exporting || Services.ReadOnly) return;
            string path;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Enregistrer le rapport de sécurité",
                FileName = Reporting.DefaultName(),
                Filter = "Page web (*.html)|*.html",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (dlg.ShowDialog(Hub) != true) return;
            path = dlg.FileName;
            exporting = true;
            exportBtn.IsEnabled = false;
            Ui.SetLabel(exportBtn, null, "Génération…");
            Ui.Run<string>(delegate
            {
                string html = Reporting.Build(null);
                Reporting.Write(path, html);
                return path;
            }, delegate(string done)
            {
                exporting = false;
                exportBtn.IsEnabled = true;
                Ui.SetLabel(exportBtn, null, "Exporter un rapport");
                if (done != null) Reporting.Open(done);
            });
        }

        FrameworkElement Tool(HubPage p)
        {
            string hint;
            switch (p.Key)
            {
                case "accelerateur": hint = "Libère de la mémoire et allège le démarrage de Windows."; break;
                case "nettoyeur": hint = "Fichiers temporaires, caches et Corbeille."; break;
                case "stockage": hint = "Gros fichiers, doublons et programmes installés."; break;
                case "pilotes": hint = "Pilotes installés et mises à jour de Windows Update."; break;
                case "materiel": hint = "Disques (SMART), batterie et tous vos périphériques."; break;
                case "reseau": hint = "Qui utilise Internet, avec alerte et blocage."; break;
                case "lan": hint = "Les appareils de votre réseau et ce qu'ils exposent."; break;
                case "securite": hint = "Signatures des programmes, antivirus et pare-feu."; break;
                case "audit": hint = "Réglages de sécurité de ce PC et ports à l'écoute."; break;
                case "vuln": hint = "Correctifs manquants, logiciels en fin de vie et réglages à renforcer."; break;
                case "defense": hint = "Tests sûrs de vos protections : antivirus, pare-feu, exposition."; break;
                case "veille": hint = "Surveillance de fond : nouvel appareil, protection coupée, port exposé."; break;
                default: hint = "Casiers du bureau, recherche rapide, dispositions."; break;
            }
            var sp = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(Ui.Badge(p.Glyph, p.Accent, 36));
            TextBlock name = Ui.T(p.Title, 15, Ui.ForeB, FontWeights.SemiBold);
            name.FontFamily = Ui.Display;
            name.Margin = new Thickness(12, 0, 0, 0);
            head.Children.Add(name);
            sp.Children.Add(head);
            TextBlock d = Ui.Para(hint, 12.5, Ui.DimB);
            d.Margin = new Thickness(0, 11, 0, 10);
            d.Height = 38;
            sp.Children.Add(d);
            TextBlock st = Ui.T(" ", 12.5, Ui.B(p.Accent), FontWeights.SemiBold);
            status[p.Key] = st;
            sp.Children.Add(st);

            Border card = Ui.Card(sp);
            card.Margin = new Thickness(6, 0, 6, 12);
            card.Cursor = System.Windows.Input.Cursors.Hand;
            string key = p.Key;
            card.MouseEnter += delegate { card.BorderBrush = Ui.B(p.Accent, 0x90); };
            card.MouseLeave += delegate { card.BorderBrush = Ui.CardEdgeB; };
            card.MouseLeftButtonUp += delegate { Hub.Go(key); };
            return card;
        }

        public override void Tick(SysSample s)
        {
            if (cpu == null || s == null) return;
            cpu.Set(Fr.Percent(s.Cpu), Loc.F("{0} cœurs logiques", Environment.ProcessorCount), s.Cpu);
            double memPct = s.MemTotal > 0 ? 100.0 * s.MemUsed / s.MemTotal : 0;
            mem.Set(Fr.Percent(memPct), Loc.F("{0} sur {1}", Fr.Size(s.MemUsed), Fr.Size(s.MemTotal)), memPct);
            double diskPct = s.DiskTotal > 0 ? 100.0 * (s.DiskTotal - s.DiskFree) / s.DiskTotal : 0;
            disk.Set(Fr.Size(s.DiskFree), Loc.F("libres sur {0} ({1})", Fr.Size(s.DiskTotal), s.DiskName), diskPct);
            disk.Tint(diskPct >= 90 ? Ui.Orange : Ui.Teal); // a nearly full system drive deserves a second look
            net.Set("↓ " + Fr.Speed(s.Down), "↑ " + Fr.Speed(s.Up), -1);

            status["accelerateur"].Text = Loc.F("Mémoire utilisée à {0}", Fr.Percent(memPct));
            status["nettoyeur"].Text = CleanerPage.LastTotal >= 0 ? Loc.F("{0} à libérer", Fr.Size(CleanerPage.LastTotal)) : Loc.S("Pas encore analysé");
            status["stockage"].Text = Loc.S("Gros fichiers, doublons, programmes");
            status["pilotes"].Text = DriversPage.LastSummary ?? Loc.S("Pas encore vérifié");
            status["materiel"].Text = HardwarePage.LastSummary ?? Loc.S("Disques, batterie, périphériques");
            NetMonitor nm = Services.Net;
            status["reseau"].Text = nm != null && nm.Running
                ? Fr.Count(nm.AppCount, "application connectée", "applications connectées")
                : Loc.S("Surveillance arrêtée");
            status["lan"].Text = LanPage.LastSummary ?? Loc.S("Pas encore analysé");
            status["securite"].Text = SecurityPage.LastSummary ?? Loc.S("Pas encore analysé");
            status["audit"].Text = AuditPage.LastSummary ?? Loc.S("Pas encore vérifié");
            status["defense"].Text = DefensePage.LastSummary ?? Loc.S("Teste antivirus, pare-feu, exposition");
            Watchdog wd = Services.Watchdog;
            status["veille"].Text = wd != null && wd.Running ? Fr.Count(wd.KnownCount, "appareil suivi", "appareils suivis") : Loc.S("Veille arrêtée");
            BoxManager m = Services.Manager;
            status["bureau"].Text = m != null ? Fr.Count(m.Config.Boxes.Count, "casier", "casiers") + " · " + Fr.Count(m.DesktopItemCount, "élément", "éléments") : Loc.S("Casiers du bureau");
        }

        public override string Report()
        {
            SysSample s = SysInfo.Current;
            return "cpu=" + Math.Round(s.Cpu) + " mem=" + s.MemUsed + "/" + s.MemTotal + " disk=" + s.DiskFree + "/" + s.DiskTotal + " down=" + Math.Round(s.Down) + " up=" + Math.Round(s.Up);
        }
    }

    // ------------------------------------------------------------------------------------------ desktop boxes

    internal class DeskPage : HubPage
    {
        public override string Key { get { return "bureau"; } }
        public override string Title { get { return "Bureau"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Yellow; } }

        TextBlock subtitle;

        public override FrameworkElement Build()
        {
            BoxManager m = Services.Manager;
            var body = new StackPanel();

            var actions = new WrapPanel();
            actions.Children.Add(Gap(Ui.Primary("", "Recherche rapide", delegate { if (m != null) m.ShowSearch(); })));
            actions.Children.Add(Gap(Ui.Ghost("", "Ranger par catégories", delegate { if (m != null) m.AutoOrganize(); })));
            actions.Children.Add(Gap(Ui.Ghost("", "Réaligner les casiers", delegate { if (m != null) m.Realign(); })));
            actions.Children.Add(Gap(Ui.Ghost("", "Masquer / afficher", delegate { if (m != null) m.ToggleBoxes(); })));
            actions.Children.Add(Gap(Ui.Ghost("", "Tous les paramètres", delegate { if (m != null) m.ShowSettings(); })));
            actions.IsEnabled = m != null;
            var actionCard = new StackPanel();
            actionCard.Children.Add(Ui.H2("Actions"));
            actions.Margin = new Thickness(0, 12, 0, -8);
            actionCard.Children.Add(actions);
            body.Children.Add(Ui.Card(actionCard));

            var opts = new StackPanel();
            opts.Children.Add(Ui.H2("Réglages courants"));
            AppConfig c = Services.Config;
            opts.Children.Add(Option("Lancer Desktop App au démarrage de Windows", "Les casiers sont en place dès l'ouverture de session.",
                m != null && m.AutoStart, delegate(bool v) { if (m != null) m.AutoStart = v; }));
            opts.Children.Add(Option("Masquer les icônes Windows d'origine", "Elles sont affichées dans les casiers à la place. Rien n'est déplacé.",
                c.HideNativeIcons, delegate(bool v) { c.HideNativeIcons = v; }));
            opts.Children.Add(Option("Double-clic sur le fond d'écran", "Masque ou réaffiche tous les casiers.",
                c.DoubleClickToggle, delegate(bool v) { c.DoubleClickToggle = v; }));
            opts.Children.Add(Option("Déplier au survol", "Un casier replié s'ouvre quand la souris passe dessus.",
                c.PeekOnHover, delegate(bool v) { c.PeekOnHover = v; }));
            opts.Children.Add(Option("Verrouiller les casiers", "Empêche de les déplacer ou de les redimensionner par accident.",
                c.Locked, delegate(bool v) { c.Locked = v; }));
            Border optCard = Ui.Card(opts);
            optCard.Margin = new Thickness(0, 12, 0, 0);
            optCard.IsEnabled = m != null;
            body.Children.Add(optCard);

            string sub = m != null
                ? Loc.F("{0} rangent {1} du bureau.", Fr.Count(m.Config.Boxes.Count, "casier", "casiers"), Fr.Count(m.DesktopItemCount, "élément", "éléments"))
                : "Les casiers qui rangent les icônes du bureau.";
            return Frame(sub, out subtitle, null, Ui.Scroll(body));
        }

        static FrameworkElement Gap(FrameworkElement e)
        {
            e.Margin = new Thickness(0, 0, 8, 8);
            return e;
        }

        FrameworkElement Option(string text, string desc, bool value, Action<bool> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            CheckBox sw = Ui.Switch(value);
            sw.Click += delegate
            {
                set(sw.IsChecked == true);
                if (Services.Manager != null) Services.Manager.ApplySettings();
            };
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            var sp = new StackPanel();
            sp.Children.Add(Ui.T(text, 13.5, Ui.ForeB));
            sp.Children.Add(Ui.T(desc, 12, Ui.DimB));
            row.Children.Add(sp);
            return row;
        }
    }

    // ------------------------------------------------------------------------------------------ test captures

    /// <summary>
    /// "DesktopApp.exe --hub-shot out.png --page nettoyeur [--do scan] [--wait ms]" draws one tab of the main
    /// window off-screen into a picture, with a text report next to it, and exits. Read-only: it never
    /// writes the configuration, the log or the registry, and runs beside the real instance.
    /// </summary>
    internal static class HubShot
    {
        static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        public static int Run(string[] args, string outPath)
        {
            Services.ReadOnly = true;
            Cleaning.Selection.ReadOnly = true;
            string page = Arg(args, "--page") ?? "accueil";
            string command = Arg(args, "--do");
            int wait, max;
            if (!int.TryParse(Arg(args, "--wait") ?? "", out wait)) wait = 2500;
            if (!int.TryParse(Arg(args, "--max") ?? "", out max)) max = 180000;

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Services.Config = AppConfig.Load();
            if (!Loc.Forced && Services.Config != null) Loc.Lang = Services.Config.Lang;
            if (Array.IndexOf(args, "--light") >= 0) Services.Config.LightTheme = true;
            if (Array.IndexOf(args, "--dark") >= 0) Services.Config.LightTheme = false;
            if (Services.Config != null && Ui.IsAccent(Services.Config.Accent)) Ui.AccentName = Services.Config.Accent;
            int ai = Array.IndexOf(args, "--accent");
            if (ai >= 0 && ai + 1 < args.Length && Ui.IsAccent(args[ai + 1])) Ui.AccentName = args[ai + 1];
            Ui.ApplyTheme(Services.Config.LightTheme);
            app.Resources.MergedDictionaries.Add(Theme.Load());
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                try { File.AppendAllText(outPath + ".err.txt", e.Exception + Environment.NewLine); } catch { }
                e.Handled = true;
            };

            IconLoader.Start();
            Services.Net = new NetMonitor();
            if (page == "reseau") SeedNetDemo(Services.Config);
            Services.Net.Start();
            Services.Watchdog = new Watchdog(delegate { });
            if (page == "veille")
            {
                SeedWatchDemo(Services.Config);
                Services.Watchdog.Start();
            }

            var hub = new HubWindow();
            hub.WindowStartupLocation = WindowStartupLocation.Manual;
            hub.Left = -30000;
            hub.Top = 60;
            hub.ShowActivated = false;
            hub.ShowInTaskbar = false;
            int w, h;
            if (int.TryParse(Arg(args, "--width") ?? "", out w)) hub.Width = w;
            if (int.TryParse(Arg(args, "--height") ?? "", out h)) hub.Height = h;
            hub.Show();
            hub.Go(page);

            DateTime started = DateTime.UtcNow;
            DateTime idleSince = DateTime.MinValue;
            bool sent = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += delegate
            {
                double ms = (DateTime.UtcNow - started).TotalMilliseconds;
                if (!sent && ms >= 500)
                {
                    sent = true;
                    if (command != null) hub.Current.Command(command);
                    return;
                }
                if (!sent || ms < wait) return;
                if (hub.Current.Busy && ms < max) { idleSince = DateTime.MinValue; return; }
                if (idleSince == DateTime.MinValue) { idleSince = DateTime.UtcNow; return; }
                if ((DateTime.UtcNow - idleSince).TotalMilliseconds < 700) return;
                timer.Stop();
                try
                {
                    Save(hub, outPath);
                    File.WriteAllText(outPath + ".txt", hub.Current.Report());
                }
                catch (Exception ex)
                {
                    try { File.AppendAllText(outPath + ".err.txt", ex + Environment.NewLine); } catch { }
                }
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return 0;
        }

        /// <summary>Capture only: a few example entries so the watch log is not empty in the screenshot (in memory, never saved).</summary>
        static void SeedWatchDemo(AppConfig c)
        {
            DateTime now = DateTime.UtcNow;
            c.WatchEvents.Insert(0, new WatchEvent { Time = now.AddMinutes(-3).ToString("o"), Kind = "device", Severity = 1, Title = "Nouvel appareil sur le réseau", Detail = "appareil Xiaomi (192.168.1.78, 8C:F5:A3:11:22:33) vient d'apparaître sur votre réseau." });
            c.WatchEvents.Insert(0, new WatchEvent { Time = now.AddMinutes(-41).ToString("o"), Kind = "port", Severity = 1, Title = "Nouveau port à l'écoute : TCP 8080", Detail = "Serveur web (HTTP) — node.exe accepte désormais des connexions depuis le réseau." });
            c.WatchEvents.Insert(0, new WatchEvent { Time = now.AddHours(-2).ToString("o"), Kind = "security", Severity = 2, Title = "Antivirus désactivé", Detail = "Avast Antivirus n'est plus actif. Votre PC n'est plus protégé en temps réel." });
            c.WatchEvents.Insert(0, new WatchEvent { Time = now.AddMinutes(-18).ToString("o"), Kind = "netaudit", Severity = 2, Title = "Nouvelle faiblesse réseau : Accès Telnet en clair", Detail = "Caméra IP (192.168.1.64) — Accès distant en clair (Telnet) · TCP 23, apparu depuis le dernier audit." });
        }

        /// <summary>Capture only: a week of example network history (in memory, never saved).</summary>
        static void SeedNetDemo(AppConfig c)
        {
            var rnd = new Random(7);
            var apps = new[] { "Google Chrome|C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", "Claude Code|nom:claude code", "Steam|nom:steam", "Discord|nom:discord", "OneDrive|nom:onedrive", "Spotify|nom:spotify" };
            c.NetHistory = new List<NetDay>();
            for (int d = 0; d < 7; d++)
            {
                var day = new NetDay { Date = DateTime.Today.AddDays(-d).ToString("yyyy-MM-dd"), Down = (long)((2 + rnd.NextDouble() * 9) * 1024 * 1024 * 1024), Up = (long)((0.3 + rnd.NextDouble() * 1.5) * 1024 * 1024 * 1024), Apps = new List<NetUsage>() };
                foreach (string a in apps)
                {
                    string[] p = a.Split('|');
                    day.Apps.Add(new NetUsage { Key = p[1], Name = p[0], Samples = 200 + rnd.Next(6000), PeakConns = 1 + rnd.Next(30) });
                }
                c.NetHistory.Add(day);
            }
        }

        static void Save(HubWindow hub, string outPath)
        {
            var root = (FrameworkElement)hub.Content;
            int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var area = new Rect(0, 0, w, h);
                dc.DrawRectangle(hub.Background, null, area);
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, area);
            }
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (FileStream fs = File.Create(outPath)) enc.Save(fs);
        }
    }
}
