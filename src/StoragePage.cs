using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopApp.Storage;
using WF = System.Windows.Forms;

namespace DesktopApp
{
    internal class StoragePage : HubPage
    {
        public override string Key { get { return "stockage"; } }
        public override string Title { get { return "Stockage"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Teal; } }

        TextBlock subtitle;
        Border host;
        readonly List<Border> segButtons = new List<Border>();
        FrameworkElement filesView, dupesView, progsView;
        string view = "files";

        // Gros fichiers
        string filesRoot, dupesRoot;
        TextBlock filesPath, filesStatus, dupesPath, dupesStatus, progsStatus;
        StackPanel filesList, dupesList, progsList;
        Button filesScan, dupesScan, progsScan, filesStop;
        bool filesBusy, dupesBusy, progsBusy, filesCancelled;
        CancellationTokenSource filesCts, dupesCts;

        /// <summary>Result of a big-files scan: the files, per-file advice, and the total that is safe to delete.</summary>
        class FilesScan
        {
            public List<BigFile> Files;
            public Dictionary<string, FileAdvice> Advice;
            public long SafeTotal;
            public bool Cancelled;
        }

        public override bool Busy { get { return filesBusy || dupesBusy || progsBusy; } }

        public override FrameworkElement Build()
        {
            filesRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            dupesRoot = filesRoot;

            var body = new StackPanel();
            var seg = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            seg.Children.Add(Segment("files", "", "Gros fichiers"));
            seg.Children.Add(Segment("dupes", "", "Doublons"));
            seg.Children.Add(Segment("progs", "", "Programmes"));
            body.Children.Add(seg);

            host = new Border();
            body.Children.Add(host);

            filesView = BuildFiles();
            dupesView = BuildDupes();
            progsView = BuildProgs();
            host.Child = filesView;

            FrameworkElement result = Frame(Loc.S("Ce qui occupe vos disques, et les programmes installés."), out subtitle, null, body);
            Select("files"); // after Frame: subtitle exists now
            return result;
        }

        FrameworkElement Segment(string key, string glyph, string label)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Ui.Icons, FontSize = 14, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = Loc.S(label), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var b = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 7, 14, 8), Margin = new Thickness(0, 0, 8, 0), Child = sp, Cursor = System.Windows.Input.Cursors.Hand };
            b.Tag = key;
            b.MouseLeftButtonUp += delegate { Select(key); };
            segButtons.Add(b);
            return b;
        }

        void Select(string key)
        {
            view = key;
            foreach (Border b in segButtons)
            {
                bool on = (string)b.Tag == key;
                b.Background = on ? Ui.B(Ui.Teal, 0x2E) : Ui.B(Ui.Fore, 0x12);
                ((TextBlock)((StackPanel)b.Child).Children[1]).Foreground = on ? Ui.B(Ui.Teal) : Ui.DimB;
                ((TextBlock)((StackPanel)b.Child).Children[0]).Foreground = on ? Ui.B(Ui.Teal) : Ui.DimB;
            }
            host.Child = key == "files" ? filesView : (key == "dupes" ? dupesView : progsView);
            if (key == "progs" && progsList.Children.Count == 0 && !progsBusy) LoadProgs();
            UpdateSubtitle();
        }

        void UpdateSubtitle()
        {
            subtitle.Text = view == "files" ? Loc.S("Les plus gros fichiers d'un dossier, pour faire de la place.")
                : (view == "dupes" ? Loc.S("Les fichiers en double, pour n'en garder qu'un.") : Loc.S("Les programmes installés, du plus lourd au plus léger."));
        }

        IntPtr Owner { get { try { return new WindowInteropHelper(Hub).Handle; } catch { return IntPtr.Zero; } } }

        // ---------------------------------------------------------------- shared folder bar

        FrameworkElement FolderBar(Func<string> get, Action<string> set, TextBlock pathLabel, Action rescan)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
            foreach (DriveInfo dr in SafeDrives())
            {
                string root = dr.Name;
                Button b = Ui.Ghost("", root.TrimEnd('\\'), delegate { set(root); pathLabel.Text = root; });
                b.Margin = new Thickness(0, 0, 8, 8);
                wrap.Children.Add(b);
            }
            Button prof = Ui.Ghost("", "Dossier personnel", delegate { string p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); set(p); pathLabel.Text = p; });
            prof.Margin = new Thickness(0, 0, 8, 8);
            wrap.Children.Add(prof);
            Button browse = Ui.Ghost("", "Parcourir…", delegate
            {
                if (Services.ReadOnly) return;
                using (var dlg = new WF.FolderBrowserDialog())
                {
                    dlg.SelectedPath = get();
                    if (dlg.ShowDialog() == WF.DialogResult.OK) { set(dlg.SelectedPath); pathLabel.Text = dlg.SelectedPath; }
                }
            });
            browse.Margin = new Thickness(0, 0, 8, 8);
            wrap.Children.Add(browse);
            return wrap;
        }

        static IEnumerable<DriveInfo> SafeDrives()
        {
            var list = new List<DriveInfo>();
            try { foreach (DriveInfo d in DriveInfo.GetDrives()) if (d.DriveType == DriveType.Fixed && d.IsReady) list.Add(d); }
            catch { }
            return list;
        }

        // ---------------------------------------------------------------- Gros fichiers

        FrameworkElement BuildFiles()
        {
            var sp = new StackPanel();
            var card = new StackPanel();
            card.Children.Add(Ui.H2("Dossier à analyser"));
            filesPath = Ui.T(filesRoot, 12.5, Ui.DimB);
            filesPath.Margin = new Thickness(0, 2, 0, 10);
            var head = new DockPanel();
            filesScan = Ui.Primary("", "Analyser", ScanFiles);
            filesScan.Margin = new Thickness(8, 0, 0, 0);
            var headBtns = new StackPanel { Orientation = Orientation.Horizontal };
            filesStop = Ui.Ghost("", "Arrêter", delegate { if (filesCts != null) { filesCancelled = true; filesCts.Cancel(); } });
            filesStop.Visibility = Visibility.Collapsed;
            headBtns.Children.Add(filesStop);
            headBtns.Children.Add(filesScan);
            DockPanel.SetDock(headBtns, Dock.Right);
            head.Children.Add(headBtns);
            head.Children.Add(FolderBar(delegate { return filesRoot; }, delegate(string p) { filesRoot = p; }, filesPath, ScanFiles));
            card.Children.Add(head);
            card.Children.Add(filesPath);
            sp.Children.Add(Ui.Card(card));

            var res = new StackPanel();
            filesStatus = Ui.T("Choisissez un dossier puis lancez l'analyse.", 12.5, Ui.DimB);
            res.Children.Add(filesStatus);
            filesList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            res.Children.Add(filesList);
            Border rc = Ui.Card(res);
            rc.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(rc);
            return sp;
        }

        void ScanFiles()
        {
            if (filesBusy) return;
            filesBusy = true;
            filesList.Children.Clear();
            filesScan.IsEnabled = false;
            Ui.SetLabel(filesScan, null, "Analyse…");
            filesStatus.Text = Loc.F("Analyse de {0}…", filesRoot);
            filesCancelled = false;
            if (filesStop != null) filesStop.Visibility = Visibility.Visible;
            filesCts = new CancellationTokenSource();
            string root = filesRoot;
            CancellationToken ct = filesCts.Token;
            System.Windows.Threading.Dispatcher disp = System.Windows.Application.Current.Dispatcher;
            Ui.Run<FilesScan>(delegate
            {
                var r = new FilesScan();
                try
                {
                    List<KeyValuePair<string, string>> progs = Advisor.ProgramRoots();
                    List<BigFile> files = BigFiles.Find(root, 150, ct, delegate(long seen)
                    {
                        long n = seen;
                        disp.BeginInvoke(new Action(delegate { if (filesBusy) filesStatus.Text = Loc.F("Analyse en cours… {0} fichiers parcourus.", n.ToString("N0")); }));
                    });
                    var adv = new Dictionary<string, FileAdvice>(StringComparer.OrdinalIgnoreCase);
                    long safe = 0;
                    foreach (BigFile f in files)
                    {
                        FileAdvice a = Advisor.For(f.Path, progs);
                        adv[f.Path] = a;
                        if (a.Level == Keepness.Safe) safe += f.Size;
                    }
                    r.Files = files; r.Advice = adv; r.SafeTotal = safe;
                }
                catch (OperationCanceledException) { r.Cancelled = true; }
                return r;
            }, delegate(FilesScan r)
            {
                filesBusy = false;
                filesScan.IsEnabled = true;
                if (filesStop != null) filesStop.Visibility = Visibility.Collapsed;
                Ui.SetLabel(filesScan, null, "Analyser à nouveau");
                if (filesCancelled || (r != null && r.Cancelled)) { filesStatus.Text = Loc.S("Analyse arrêtée."); return; }
                if (r == null || r.Files == null || r.Files.Count == 0) { filesStatus.Text = Loc.S("Aucun fichier lisible dans ce dossier."); return; }
                long total = 0;
                foreach (BigFile f in r.Files) total += f.Size;
                string head = Loc.F("Les {0} plus gros fichiers — {1} au total.", r.Files.Count, Fr.Size(total));
                if (r.SafeTotal > 0) head += Loc.F("  Récupérable sans risque : {0}.", Fr.Size(r.SafeTotal));
                filesStatus.Text = head;
                foreach (BigFile f in r.Files)
                {
                    FileAdvice a; r.Advice.TryGetValue(f.Path, out a);
                    filesList.Children.Add(FileRow(f, a));
                }
            });
        }

        static Color AdviceColor(FileAdvice a)
        {
            if (a == null) return Ui.Yellow;
            return a.Level == Keepness.Safe ? Ui.Green : (a.Level == Keepness.Keep ? Ui.Red : Ui.Yellow);
        }

        Border AdvicePill(FileAdvice a)
        {
            Color c = AdviceColor(a);
            var b = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 1, 8, 2),
                Background = Ui.B(c, 0x22),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            b.Child = Ui.T(a.Tag, 10.5, Ui.B(c), FontWeights.SemiBold);
            return b;
        }

        FrameworkElement FileRow(BigFile f, FileAdvice a)
        {
            var dock = new DockPanel();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            TextBlock size = Ui.T(Fr.Size(f.Size), 13, Ui.ForeB, FontWeights.SemiBold);
            size.Width = 90;
            size.TextAlignment = TextAlignment.Right;
            size.Margin = new Thickness(0, 0, 12, 0);
            buttons.Children.Add(size);
            buttons.Children.Add(Ui.Mini("Dossier", delegate { if (!Services.ReadOnly) ShellUtil.Reveal(f.Path); }));
            Button del = Ui.Mini("Corbeille", delegate { RecycleOne(f.Path, f.Size, delegate { filesList.Children.Clear(); ScanFiles(); }); });
            del.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(del);
            DockPanel.SetDock(buttons, Dock.Right);
            dock.Children.Add(buttons);

            FrameworkElement icon = Ui.AppIcon(f.Path, 24);
            icon.Margin = new Thickness(0, 0, 12, 0);
            dock.Children.Add(icon);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            if (a != null) nameRow.Children.Add(AdvicePill(a));
            TextBlock nm = Ui.T(f.Name, 13.5, Ui.ForeB);
            nm.VerticalAlignment = VerticalAlignment.Center;
            nameRow.Children.Add(nm);
            sp.Children.Add(nameRow);
            TextBlock path = Ui.T(f.Path, 11.5, Ui.DimB);
            path.ToolTip = f.Path + "\n" + Loc.F("Modifié le {0}", Fr.Date(f.Modified));
            sp.Children.Add(path);
            if (a != null && !string.IsNullOrEmpty(a.Note))
                sp.Children.Add(Ui.T(a.Note, 11, Ui.B(AdviceColor(a), 0xD0)));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void RecycleOne(string path, long size, Action done)
        {
            if (Services.ReadOnly) return;
            if (!Ui.Confirm(Hub, "Envoyer à la Corbeille ?", path + "\n\n" + Loc.F("{0} seront envoyés à la Corbeille (récupérables tant qu'elle n'est pas vidée).", Fr.Size(size)), "Corbeille", true)) return;
            Ui.Run<bool>(delegate { return ShellUtil.Recycle(new[] { path }, Owner); }, delegate { if (done != null) done(); });
        }

        // ---------------------------------------------------------------- Doublons

        FrameworkElement BuildDupes()
        {
            var sp = new StackPanel();
            var card = new StackPanel();
            card.Children.Add(Ui.H2("Dossier à analyser"));
            dupesPath = Ui.T(dupesRoot, 12.5, Ui.DimB);
            dupesPath.Margin = new Thickness(0, 2, 0, 10);
            var head = new DockPanel();
            dupesScan = Ui.Primary("", "Chercher les doublons", ScanDupes);
            DockPanel.SetDock(dupesScan, Dock.Right);
            head.Children.Add(dupesScan);
            head.Children.Add(FolderBar(delegate { return dupesRoot; }, delegate(string p) { dupesRoot = p; }, dupesPath, ScanDupes));
            card.Children.Add(head);
            card.Children.Add(dupesPath);
            card.Children.Add(Ui.T("Compare le contenu (empreinte SHA-256) des fichiers d'au moins 1 Mo. Les dossiers système et de développement sont ignorés ; une copie est toujours conservée.", 11.5, Ui.FaintB));
            sp.Children.Add(Ui.Card(card));

            var res = new StackPanel();
            dupesStatus = Ui.T("Choisissez un dossier puis lancez la recherche.", 12.5, Ui.DimB);
            res.Children.Add(dupesStatus);
            dupesList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            res.Children.Add(dupesList);
            Border rc = Ui.Card(res);
            rc.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(rc);
            return sp;
        }

        void ScanDupes()
        {
            if (dupesBusy) return;
            dupesBusy = true;
            dupesList.Children.Clear();
            dupesScan.IsEnabled = false;
            Ui.SetLabel(dupesScan, null, "Recherche…");
            dupesStatus.Text = Loc.F("Recherche des doublons dans {0}… (le calcul des empreintes peut durer)", dupesRoot);
            dupesCts = new CancellationTokenSource();
            string root = dupesRoot;
            CancellationToken ct = dupesCts.Token;
            Ui.Run<List<DupeGroup>>(delegate { return Duplicates.Find(root, 1024 * 1024, ct, null); }, delegate(List<DupeGroup> groups)
            {
                dupesBusy = false;
                dupesScan.IsEnabled = true;
                Ui.SetLabel(dupesScan, null, "Chercher à nouveau");
                if (groups == null || groups.Count == 0) { dupesStatus.Text = Loc.S("Aucun doublon d'au moins 1 Mo dans ce dossier."); return; }
                long waste = 0;
                foreach (DupeGroup g in groups) waste += g.Wasted;
                dupesStatus.Text = Loc.F("{0} · {1} récupérables en ne gardant qu'une copie.", Fr.Count(groups.Count, "groupe de doublons", "groupes de doublons"), Fr.Size(waste));
                int n = 0;
                foreach (DupeGroup g in groups) { if (++n > 100) break; dupesList.Children.Add(DupeRow(g)); }
            });
        }

        FrameworkElement DupeRow(DupeGroup g)
        {
            var card = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var head = new DockPanel();
            TextBlock info = Ui.T(Fr.Size(g.Size) + " × " + g.Paths.Count + "  ·  " + Loc.F("{0} récupérables", Fr.Size(g.Wasted)), 13, Ui.B(Ui.Teal), FontWeights.SemiBold);
            head.Children.Add(info);
            card.Children.Add(head);
            var checks = new List<KeyValuePair<CheckBox, string>>();
            var rows = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            for (int i = 0; i < g.Paths.Count; i++)
            {
                string path = g.Paths[i];
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                CheckBox cb = Ui.Check(i > 0); // keep the first by default, propose removing the rest
                DockPanel.SetDock(cb, Dock.Left);
                cb.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(cb);
                checks.Add(new KeyValuePair<CheckBox, string>(cb, path));
                TextBlock t = Ui.T(path, 12, Ui.DimB);
                t.ToolTip = path;
                row.Children.Add(t);
                rows.Children.Add(row);
            }
            card.Children.Add(rows);
            Button del = Ui.Mini("Envoyer les cochés à la Corbeille", delegate
            {
                var picked = new List<string>();
                foreach (var kv in checks) if (kv.Key.IsChecked == true) picked.Add(kv.Value);
                if (picked.Count == 0) return;
                if (picked.Count >= g.Paths.Count) { Ui.Tell(Hub, "Gardez une copie", "Décochez au moins un fichier : il faut toujours conserver une copie."); return; }
                if (!Ui.Confirm(Hub, Loc.F("Supprimer {0} copie(s) ?", picked.Count), string.Join("\n", picked.ToArray()) + "\n\n" + Loc.S("Envoyés à la Corbeille (récupérables)."), "Corbeille", true)) return;
                Ui.Run<bool>(delegate { return ShellUtil.Recycle(picked, Owner); }, delegate { ScanDupes(); });
            });
            del.HorizontalAlignment = HorizontalAlignment.Left;
            del.Margin = new Thickness(0, 6, 0, 0);
            card.Children.Add(del);
            return Ui.Card(card);
        }

        // ---------------------------------------------------------------- Programmes

        FrameworkElement BuildProgs()
        {
            var sp = new StackPanel();
            var res = new StackPanel();
            var head = new DockPanel();
            progsScan = Ui.Ghost("", "Actualiser", LoadProgs);
            DockPanel.SetDock(progsScan, Dock.Right);
            head.Children.Add(progsScan);
            head.Children.Add(Ui.H2("Programmes installés"));
            res.Children.Add(head);
            progsStatus = Ui.T("Lecture…", 12.5, Ui.DimB);
            res.Children.Add(progsStatus);
            progsList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            res.Children.Add(progsList);
            sp.Children.Add(Ui.Card(res));
            return sp;
        }

        void LoadProgs()
        {
            if (progsBusy) return;
            progsBusy = true;
            progsList.Children.Clear();
            progsScan.IsEnabled = false;
            progsStatus.Text = Loc.S("Lecture de la liste des programmes…");
            Ui.Run<List<InstalledProgram>>(Programs.List, delegate(List<InstalledProgram> progs)
            {
                progsBusy = false;
                progsScan.IsEnabled = true;
                if (progs == null || progs.Count == 0) { progsStatus.Text = Loc.S("Aucun programme listé."); return; }
                long known = 0; int withSize = 0;
                foreach (InstalledProgram p in progs) if (p.SizeBytes > 0) { known += p.SizeBytes; withSize++; }
                progsStatus.Text = Loc.F("{0} programmes · {1} pour les {2} dont Windows connaît la taille.", progs.Count, Fr.Size(known), withSize);
                foreach (InstalledProgram p in progs) progsList.Children.Add(ProgRow(p));
            });
        }

        FrameworkElement ProgRow(InstalledProgram p)
        {
            var dock = new DockPanel();
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            TextBlock size = Ui.T(p.SizeBytes > 0 ? Fr.Size(p.SizeBytes) : "", 13, Ui.ForeB, FontWeights.SemiBold);
            size.Width = 90;
            size.TextAlignment = TextAlignment.Right;
            size.Margin = new Thickness(0, 0, 12, 0);
            right.Children.Add(size);
            Button act = Ui.Mini("Désinstaller", null);
            act.Click += delegate
            {
                if ((string)act.Tag == "residue") DoResidues(p);
                else Uninstall(p, act);
            };
            right.Children.Add(act);
            DockPanel.SetDock(right, Dock.Right);
            dock.Children.Add(right);

            FrameworkElement icon = Ui.AppIcon(FindExe(p), 24);
            icon.Margin = new Thickness(0, 0, 12, 0);
            dock.Children.Add(icon);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.T(p.Name, 13.5, Ui.ForeB));
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(p.Publisher)) parts.Add(p.Publisher);
            if (!string.IsNullOrEmpty(p.Version)) parts.Add("v" + p.Version);
            if (p.Installed > DateTime.MinValue) parts.Add(Loc.F("installé le {0}", Fr.Date(p.Installed)));
            sp.Children.Add(Ui.T(string.Join("  ·  ", parts.ToArray()), 11.5, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        static string FindExe(InstalledProgram p)
        {
            try
            {
                if (!string.IsNullOrEmpty(p.Location) && Directory.Exists(p.Location))
                {
                    string[] exes = Directory.GetFiles(p.Location, "*.exe", SearchOption.TopDirectoryOnly);
                    if (exes.Length > 0) return exes[0];
                }
            }
            catch { }
            return null;
        }

        void Uninstall(InstalledProgram p, Button act)
        {
            if (Services.ReadOnly) return;
            if (!Ui.Confirm(Hub, Loc.F("Désinstaller {0} ?", p.Name), Loc.F("Le programme de désinstallation de l'éditeur va s'ouvrir ; suivez-le pour retirer « {0} ». Desktop App ne supprime rien lui-même.\n\nUne fois terminé, revenez ici : le bouton « Chercher les restes » proposera de nettoyer les dossiers laissés derrière (envoi à la Corbeille).", p.Name), "Ouvrir le désinstalleur", false)) return;
            var t = new Thread(delegate()
            {
                try
                {
                    string exe, args;
                    SplitCommand(p.Uninstall, out exe, out args);
                    var psi = new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = true };
                    System.Diagnostics.Process.Start(psi);
                }
                catch (Exception ex) { Log.Write("Désinstallation : " + ex.Message); }
            });
            t.IsBackground = true;
            t.Start();
            if (act != null) { act.Tag = "residue"; Ui.SetLabel(act, null, "Chercher les restes"); }
        }

        void DoResidues(InstalledProgram p)
        {
            if (Services.ReadOnly) return;
            Ui.Run<List<ResidueItem>>(delegate { return Residue.Find(p); }, delegate(List<ResidueItem> items)
            {
                if (items == null || items.Count == 0)
                {
                    Ui.Tell(Hub, "Aucun reste", Loc.F("Aucun dossier résiduel évident n'a été trouvé pour « {0} ».", p.Name));
                    return;
                }
                long total = 0;
                var lines = new List<string>();
                foreach (ResidueItem it in items) { total += it.Size; lines.Add(it.Path + "  (" + Fr.Size(it.Size) + ")"); }
                string msg = Fr.Count(items.Count, "dossier résiduel trouvé", "dossiers résiduels trouvés") + " · " + Fr.Size(total) + " :\n\n"
                    + string.Join("\n", lines.ToArray()) + "\n\n" + Loc.S("Les envoyer à la Corbeille ? (récupérables tant qu'elle n'est pas vidée)");
                if (!Ui.Confirm(Hub, Loc.F("Nettoyer les restes de {0} ?", p.Name), msg, "Corbeille", true)) return;
                var paths = new List<string>();
                foreach (ResidueItem it in items) paths.Add(it.Path);
                Ui.Run<bool>(delegate { return ShellUtil.Recycle(paths.ToArray(), Owner); }, delegate { Ui.Tell(Hub, "Nettoyé", "Les dossiers restants ont été envoyés à la Corbeille."); });
            });
        }

        static void SplitCommand(string cmd, out string exe, out string args)
        {
            exe = cmd; args = "";
            cmd = cmd.Trim();
            if (cmd.StartsWith("\""))
            {
                int end = cmd.IndexOf('"', 1);
                if (end > 1) { exe = cmd.Substring(1, end - 1); args = cmd.Substring(end + 1).Trim(); return; }
            }
            int dot = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (dot > 0 && dot + 4 <= cmd.Length)
            {
                exe = cmd.Substring(0, dot + 4);
                args = cmd.Substring(dot + 4).Trim();
            }
        }

        public override void Command(string name)
        {
            if (name == "programmes" || name == "progs") Select("progs");
            else if (name == "files") { Select("files"); ScanFiles(); }
            else if (name == "dupes") { Select("dupes"); ScanDupes(); }
        }

        public override string Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("view=" + view);
            sb.AppendLine("files: " + (filesStatus != null ? filesStatus.Text : ""));
            sb.AppendLine("dupes: " + (dupesStatus != null ? dupesStatus.Text : ""));
            sb.AppendLine("progs: " + (progsStatus != null ? progsStatus.Text : "") + " rows=" + (progsList != null ? progsList.Children.Count : 0));
            return sb.ToString();
        }
    }
}
