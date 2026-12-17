using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DesktopApp.Cleaning;

namespace DesktopApp
{
    /// <summary>The processes of one program, added up.</summary>
    internal class ProcGroup
    {
        public string Key;      // program path, or process name when Windows hides the path
        public string Name;
        public string Path;
        public long Memory;
        public bool HasWindow;
        public readonly List<int> Pids = new List<int>();
    }

    internal static class Booster
    {
        [DllImport("psapi.dll", SetLastError = true)]
        static extern bool EmptyWorkingSet(IntPtr process);

        // Parts of the Windows session itself, and this app: never offered for closing.
        static readonly HashSet<string> Keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "dwm", "csrss", "winlogon", "sihost", "taskhostw", "ctfmon", "fontdrvhost", "svchost", "RuntimeBroker",
            "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost", "conhost", "dllhost", "smartscreen",
            "SecurityHealthSystray", "ApplicationFrameHost", "LockApp", "DesktopApp", "System", "Idle", "Registry", "Memory Compression"
        };

        static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        static bool IsProtected(string path)
        {
            if (path.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase)) return true;
            // Security software is left alone.
            return path.IndexOf("\\Avast Software\\", StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("\\Windows Defender\\", StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("\\AVG\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The programs of this Windows session that hold the most memory.</summary>
        public static List<ProcGroup> HeavyApps(int max)
        {
            var groups = new Dictionary<string, ProcGroup>(StringComparer.OrdinalIgnoreCase);
            int session, me;
            using (Process self = Process.GetCurrentProcess()) { session = self.SessionId; me = self.Id; }
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.SessionId != session || p.Id == me) continue;
                    string name = p.ProcessName;
                    if (Keep.Contains(name)) continue;
                    string path = ProcUtil.PathOf(p.Id);
                    if (path != null && IsProtected(path)) continue;
                    string key = path ?? name;
                    ProcGroup g;
                    if (!groups.TryGetValue(key, out g))
                    {
                        g = new ProcGroup { Key = key, Path = path, Name = name };
                        groups[key] = g;
                    }
                    g.Memory += p.WorkingSet64;
                    g.Pids.Add(p.Id);
                }
                catch { }
                finally { p.Dispose(); }
            }
            var list = new List<ProcGroup>(groups.Values);
            list.Sort(delegate(ProcGroup a, ProcGroup b) { return b.Memory.CompareTo(a.Memory); });
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
            foreach (ProcGroup g in list)
            {
                g.Name = ProcUtil.Describe(g.Path, g.Name);
                foreach (int pid in g.Pids)
                {
                    try
                    {
                        using (Process p = Process.GetProcessById(pid))
                        {
                            if (p.MainWindowHandle != IntPtr.Zero) { g.HasWindow = true; break; }
                        }
                    }
                    catch { }
                }
            }
            return list;
        }

        /// <summary>
        /// Asks Windows to take back the memory that programs hold without using it right now.
        /// Returns how much free memory was gained. "onlyPid" restricts it to one process (tests).
        /// </summary>
        public static long TrimMemory(int onlyPid, out int trimmed)
        {
            trimmed = 0;
            long before = SysInfo.AvailableMemory();
            int session;
            using (Process self = Process.GetCurrentProcess()) session = self.SessionId;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (onlyPid >= 0 ? p.Id != onlyPid : p.SessionId != session) continue;
                    IntPtr h = ProcUtil.OpenProcess(0x1000 | 0x0100, false, p.Id); // QUERY_LIMITED_INFORMATION | SET_QUOTA
                    if (h == IntPtr.Zero) continue;
                    try { if (EmptyWorkingSet(h)) trimmed++; }
                    finally { ProcUtil.CloseHandle(h); }
                }
                catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(500);
            return Math.Max(0, SysInfo.AvailableMemory() - before);
        }

        /// <summary>Closes programs: the normal way when they have a window (they can still ask to save), ended otherwise.</summary>
        public static int Close(IEnumerable<ProcGroup> groups)
        {
            int n = 0;
            foreach (ProcGroup g in groups)
            {
                foreach (int pid in g.Pids)
                {
                    try
                    {
                        using (Process p = Process.GetProcessById(pid))
                        {
                            if (p.MainWindowHandle != IntPtr.Zero) { if (p.CloseMainWindow()) n++; }
                            else if (!g.HasWindow) { p.Kill(); n++; }
                        }
                    }
                    catch { }
                }
            }
            return n;
        }

        /// <summary>The program file inside a start-up command line ("C:\x\app.exe" --flag), or null.</summary>
        public static string CommandPath(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            try
            {
                string c = Environment.ExpandEnvironmentVariables(command.Trim());
                string path;
                if (c.StartsWith("\""))
                {
                    int end = c.IndexOf('"', 1);
                    path = end > 1 ? c.Substring(1, end - 1) : c.Trim('"');
                }
                else
                {
                    int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                    path = exe > 0 ? c.Substring(0, exe + 4) : c;
                }
                return File.Exists(path) ? path : null;
            }
            catch { return null; }
        }
    }

    /// <summary>One program/service/driver that measurably slowed the last Windows start-up.</summary>
    internal class BootItem
    {
        public string Kind, Name;
        public int TotalMs, DegradationMs;
    }

    /// <summary>What Windows measured about the last boot (total time + the slowest starters). Needs admin to read.</summary>
    internal class BootPerf
    {
        public bool Ok;
        public string Error, When;
        public int BootTimeMs, MainPathMs;
        public readonly List<BootItem> Items = new List<BootItem>();

        public string ToText()
        {
            var sb = new System.Text.StringBuilder();
            if (!string.IsNullOrEmpty(Error)) { sb.Append("error=").Append(Error); return sb.ToString(); }
            sb.Append("ok=1\n");
            sb.Append("boottime=").Append(BootTimeMs).Append('\n');
            sb.Append("mainpath=").Append(MainPathMs).Append('\n');
            sb.Append("when=").Append(When ?? "").Append('\n');
            foreach (BootItem i in Items) sb.Append("item=").Append(i.Kind).Append('|').Append((i.Name ?? "").Replace('|', '/')).Append('|').Append(i.TotalMs).Append('|').Append(i.DegradationMs).Append('\n');
            return sb.ToString();
        }

        public static BootPerf Parse(string text)
        {
            var p = new BootPerf();
            if (string.IsNullOrEmpty(text)) { p.Error = "vide"; return p; }
            foreach (string raw in text.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                if (k == "error") p.Error = v;
                else if (k == "ok") p.Ok = v == "1";
                else if (k == "boottime") int.TryParse(v, out p.BootTimeMs);
                else if (k == "mainpath") int.TryParse(v, out p.MainPathMs);
                else if (k == "when") p.When = v;
                else if (k == "item")
                {
                    string[] parts = v.Split('|');
                    if (parts.Length >= 4)
                    {
                        var it = new BootItem { Kind = parts[0], Name = parts[1] };
                        int.TryParse(parts[2], out it.TotalMs);
                        int.TryParse(parts[3], out it.DegradationMs);
                        p.Items.Add(it);
                    }
                }
            }
            return p;
        }
    }

    /// <summary>Reads the Windows boot-performance event log (Diagnostics-Performance). Read-only, but the log needs admin rights.</summary>
    internal static class BootPerfReader
    {
        const string LogName = "Microsoft-Windows-Diagnostics-Performance/Operational";

        public static BootPerf Read()
        {
            var r = new BootPerf();
            try
            {
                Dictionary<string, string> boot = Latest(100);
                if (boot != null)
                {
                    r.Ok = true;
                    r.BootTimeMs = GetInt(boot, "BootTime");
                    r.MainPathMs = GetInt(boot, "MainPathBootTime");
                    r.When = Get(boot, "BootEndTime");
                }
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (int id in new[] { 101, 103, 109 })
                    foreach (Dictionary<string, string> d in Events(id, 10))
                    {
                        string name = Get(d, "FriendlyName");
                        if (string.IsNullOrEmpty(name)) name = Get(d, "Name");
                        if (string.IsNullOrEmpty(name) || !seen.Add(id + "|" + name)) continue;
                        r.Items.Add(new BootItem
                        {
                            Kind = id == 101 ? "Application" : (id == 103 ? "Service" : "Pilote"),
                            Name = name, TotalMs = GetInt(d, "TotalTime"), DegradationMs = GetInt(d, "DegradationTime")
                        });
                    }
                r.Items.Sort(delegate(BootItem a, BootItem b) { return b.TotalMs.CompareTo(a.TotalMs); });
                if (!r.Ok && r.Items.Count == 0) r.Error = "Aucune donnée de démarrage enregistrée pour l'instant.";
            }
            catch (UnauthorizedAccessException) { r.Error = "admin"; }
            catch (Exception ex) { r.Error = ex.Message; }
            return r;
        }

        static Dictionary<string, string> Latest(int id)
        {
            foreach (Dictionary<string, string> d in Events(id, 1)) return d;
            return null;
        }

        static List<Dictionary<string, string>> Events(int id, int max)
        {
            var result = new List<Dictionary<string, string>>();
            var q = new System.Diagnostics.Eventing.Reader.EventLogQuery(LogName,
                System.Diagnostics.Eventing.Reader.PathType.LogName, "*[System[(EventID=" + id + ")]]");
            q.ReverseDirection = true; // newest first
            using (var reader = new System.Diagnostics.Eventing.Reader.EventLogReader(q))
            {
                System.Diagnostics.Eventing.Reader.EventRecord rec;
                while (result.Count < max && (rec = reader.ReadEvent()) != null)
                    using (rec) result.Add(ParseXml(rec.ToXml()));
            }
            return result;
        }

        static Dictionary<string, string> ParseXml(string xml)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var doc = new System.Xml.XmlDocument();
            doc.LoadXml(xml);
            foreach (System.Xml.XmlNode node in doc.GetElementsByTagName("Data"))
            {
                System.Xml.XmlAttribute attr = node.Attributes != null ? node.Attributes["Name"] : null;
                if (attr != null) d[attr.Value] = node.InnerText;
            }
            return d;
        }

        static string Get(Dictionary<string, string> d, string key) { string v; return d.TryGetValue(key, out v) ? v : null; }
        static int GetInt(Dictionary<string, string> d, string key) { string v; int n; return d.TryGetValue(key, out v) && int.TryParse(v, out n) ? n : 0; }
    }

    internal class BoosterPage : HubPage
    {
        public override string Key { get { return "accelerateur"; } }
        public override string Title { get { return "Accélérateur"; } }
        public override string Glyph { get { return "\uEC4A"; } }
        public override Color Accent { get { return Ui.Violet; } }

        StatCard cpu, mem, gain;
        TextBlock subtitle, appsNote, startNote;
        StackPanel appList, startList, bootBox;
        Button boost, closeSel, bootBtn;
        readonly List<KeyValuePair<CheckBox, ProcGroup>> rows = new List<KeyValuePair<CheckBox, ProcGroup>>();
        List<ProcGroup> apps = new List<ProcGroup>();
        List<StartupEntry> startup = new List<StartupEntry>();
        bool busy, loadingApps, startupLoaded, measuring;
        int ticks;

        public override bool Busy { get { return busy || loadingApps || !startupLoaded || measuring; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
            cpu = new StatCard("\uE950", "Processeur", Ui.Blue);
            mem = new StatCard("\uE964", "Mémoire utilisée", Ui.Violet);
            gain = new StatCard("\uEC4A", "Dernière accélération", Ui.Green);
            gain.Set("—", "Pas encore lancée", -1);
            foreach (StatCard c in new[] { cpu, mem, gain })
            {
                c.Root.Margin = new Thickness(6, 0, 6, 0);
                stats.Children.Add(c.Root);
            }
            body.Children.Add(stats);

            // Heavy applications
            var appCard = new StackPanel();
            var appHead = new DockPanel();
            closeSel = Ui.Ghost("\uE711", "Fermer la sélection", CloseSelected);
            closeSel.IsEnabled = false;
            DockPanel.SetDock(closeSel, Dock.Right);
            appHead.Children.Add(closeSel);
            var appTitles = new StackPanel();
            appTitles.Children.Add(Ui.H2("Applications gourmandes"));
            appsNote = Ui.T("Cochez celles à fermer. Windows et les outils de sécurité ne sont jamais proposés.", 12, Ui.DimB);
            appTitles.Children.Add(appsNote);
            appHead.Children.Add(appTitles);
            appCard.Children.Add(appHead);
            appList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            appCard.Children.Add(appList);
            Border ac = Ui.Card(appCard);
            ac.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(ac);

            // Start-up programs
            var startCard = new StackPanel();
            startCard.Children.Add(Ui.H2("Démarrage de Windows"));
            startNote = Ui.T("Ce qui se lance à l'ouverture de session. Désactiver un programme ne le désinstalle pas.", 12, Ui.DimB);
            startCard.Children.Add(startNote);
            startList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            startCard.Children.Add(startList);
            Border sc = Ui.Card(startCard);
            sc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(sc);

            // Start-up impact, measured by Windows (reading the performance log needs admin)
            var impCard = new StackPanel();
            var impHead = new DockPanel();
            bootBtn = Ui.Ghost("", "Mesurer (admin)", DoMeasureBoot);
            DockPanel.SetDock(bootBtn, Dock.Right);
            impHead.Children.Add(bootBtn);
            impHead.Children.Add(Ui.H2("Impact au démarrage"));
            impCard.Children.Add(impHead);
            impCard.Children.Add(Ui.Para("Le temps que Windows a réellement mesuré au dernier démarrage, et les programmes qui l'ont le plus ralenti. "
                + "La lecture du journal de performances de Windows demande les droits administrateur (une confirmation UAC).", 12.5, Ui.DimB));
            bootBox = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            bootBox.Children.Add(Line("Cliquez « Mesurer » pour lire le temps de démarrage réel."));
            impCard.Children.Add(bootBox);
            Border impc = Ui.Card(impCard);
            impc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(impc);

            boost = Ui.Primary("\uEC4A", "Accélérer maintenant", Boost);
            return Frame("Rend de la mémoire aux applications que vous utilisez.", out subtitle, boost, Ui.Scroll(body));
        }

        public override void Shown()
        {
            LoadApps();
            if (!startupLoaded) LoadStartup();
        }

        public override void Tick(SysSample s)
        {
            if (cpu == null || s == null) return;
            cpu.Set(Fr.Percent(s.Cpu), Loc.F("{0} cœurs logiques", Environment.ProcessorCount), s.Cpu);
            double memPct = s.MemTotal > 0 ? 100.0 * s.MemUsed / s.MemTotal : 0;
            mem.Set(Fr.Percent(memPct), Loc.F("{0} libres sur {1}", Fr.Size(s.MemTotal - s.MemUsed), Fr.Size(s.MemTotal)), memPct);
            if (++ticks % 6 == 0 && !AnyChecked()) LoadApps();
        }

        public override void Command(string name)
        {
            if (name == "refresh") LoadApps();
        }

        bool AnyChecked()
        {
            foreach (var r in rows) if (r.Key.IsChecked == true) return true;
            return false;
        }

        void LoadApps()
        {
            if (loadingApps) return;
            loadingApps = true;
            Ui.Run<List<ProcGroup>>(delegate { return Booster.HeavyApps(10); }, delegate(List<ProcGroup> list)
            {
                loadingApps = false;
                if (list == null || AnyChecked()) return;
                apps = list;
                RenderApps();
            });
        }

        void RenderApps()
        {
            appList.Children.Clear();
            rows.Clear();
            long top = 1;
            foreach (ProcGroup g in apps) top = Math.Max(top, g.Memory);
            foreach (ProcGroup g in apps)
            {
                ProcGroup group = g;
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });

                CheckBox cb = Ui.Check(false);
                cb.IsHitTestVisible = false; // the whole row is the click target
                grid.Children.Add(cb);

                FrameworkElement icon = Ui.AppIcon(g.Path, 24);
                icon.Margin = new Thickness(12, 0, 12, 0);
                Grid.SetColumn(icon, 1);
                grid.Children.Add(icon);

                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                names.Children.Add(Ui.T(g.Name, 13.5, Ui.ForeB));
                names.Children.Add(Ui.T(Fr.Count(g.Pids.Count, "processus", "processus") + (g.HasWindow ? " · fenêtre ouverte" : " · en arrière-plan"), 11.5, Ui.DimB));
                Grid.SetColumn(names, 2);
                grid.Children.Add(names);

                ProgressBar bar = Ui.Bar(Ui.Violet);
                bar.Value = 100.0 * g.Memory / top;
                bar.Margin = new Thickness(12, 0, 12, 0);
                bar.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(bar, 3);
                grid.Children.Add(bar);

                TextBlock size = Ui.T(Fr.Size(g.Memory), 13, Ui.ForeB, FontWeights.SemiBold);
                size.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(size, 4);
                grid.Children.Add(size);

                Border row = Ui.Row(grid);
                row.Cursor = System.Windows.Input.Cursors.Hand;
                row.MouseLeftButtonUp += delegate
                {
                    cb.IsChecked = cb.IsChecked != true;
                    closeSel.IsEnabled = AnyChecked();
                };
                rows.Add(new KeyValuePair<CheckBox, ProcGroup>(cb, group));
                appList.Children.Add(row);
            }
            closeSel.IsEnabled = false;
        }

        void Boost()
        {
            if (busy) return;
            busy = true;
            boost.IsEnabled = false;
            Ui.SetLabel(boost, null, "Accélération…");
            int count = 0;
            Ui.Run<long>(delegate { return Booster.TrimMemory(-1, out count); }, delegate(long freed)
            {
                busy = false;
                boost.IsEnabled = true;
                Ui.SetLabel(boost, null, "Accélérer maintenant");
                gain.Set(freed > 0 ? Fr.Size(freed) : "0 octet", Loc.F("rendus à {0} · {1}", DateTime.Now.ToString("HH:mm"), Fr.Count(count, "programme allégé", "programmes allégés")), -1);
                LoadApps();
            });
        }

        void CloseSelected()
        {
            var chosen = new List<ProcGroup>();
            foreach (var r in rows) if (r.Key.IsChecked == true) chosen.Add(r.Value);
            if (chosen.Count == 0) return;
            var names = new List<string>();
            long total = 0;
            foreach (ProcGroup g in chosen) { names.Add(g.Name); total += g.Memory; }
            string message = string.Join(", ", names.ToArray())
                + Loc.F("\n\nEnregistrez votre travail d'abord. Une application avec une fenêtre est fermée normalement ; celles qui tournent en arrière-plan sont arrêtées. Environ {0} de mémoire seront rendus.", Fr.Size(total));
            if (!Ui.Confirm(Hub, chosen.Count > 1 ? Loc.F("Fermer ces {0} applications ?", chosen.Count) : "Fermer cette application ?", message, "Fermer", true)) return;
            busy = true;
            closeSel.IsEnabled = false;
            Ui.Run<int>(delegate { int n = Booster.Close(chosen); Thread.Sleep(1500); return n; }, delegate(int n)
            {
                busy = false;
                foreach (var r in rows) r.Key.IsChecked = false;
                LoadApps();
            });
        }

        void LoadStartup()
        {
            Ui.Run<List<StartupEntry>>(StartupManager.Load, delegate(List<StartupEntry> list)
            {
                startupLoaded = true;
                startup = list ?? new List<StartupEntry>();
                RenderStartup();
            });
        }

        void RenderStartup()
        {
            startList.Children.Clear();
            bool elevated = Sys.IsElevated;
            int enabled = 0;
            foreach (StartupEntry entry in startup)
            {
                StartupEntry e = entry;
                if (e.Enabled) enabled++;
                var dock = new DockPanel();

                CheckBox sw = Ui.Switch(e.Enabled);
                bool locked = e.MachineWide && !elevated;
                if (locked)
                {
                    sw.IsEnabled = false;
                    sw.ToolTip = Loc.S("Ce programme démarre pour tous les comptes : le modifier demande les droits administrateur.");
                }
                sw.Click += delegate
                {
                    if (Services.ReadOnly) return;
                    bool want = sw.IsChecked == true;
                    try { StartupManager.SetEnabled(e, want); }
                    catch (Exception ex)
                    {
                        sw.IsChecked = !want;
                        Ui.Tell(Hub, "Modification impossible", Loc.F("Windows a refusé le changement pour « {0} ».\n\n{1}", e.Name, ex.Message));
                    }
                    UpdateStartNote();
                };
                DockPanel.SetDock(sw, Dock.Right);
                dock.Children.Add(sw);

                Border pill = Ui.Pill(e.MachineWide ? "Tous les comptes" : "Votre compte", e.MachineWide ? Ui.Gray : Ui.Blue);
                pill.Margin = new Thickness(10, 0, 14, 0);
                DockPanel.SetDock(pill, Dock.Right);
                dock.Children.Add(pill);

                FrameworkElement icon = Ui.AppIcon(Booster.CommandPath(e.Command) ?? (File.Exists(e.Command) ? e.Command : null), 24);
                icon.Margin = new Thickness(0, 0, 12, 0);
                dock.Children.Add(icon);

                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                names.Children.Add(Ui.T(e.Name, 13.5, Ui.ForeB));
                TextBlock cmd = Ui.T(e.Command, 11.5, Ui.DimB);
                cmd.ToolTip = e.Command;
                names.Children.Add(cmd);
                dock.Children.Add(names);

                startList.Children.Add(Ui.Row(dock));
            }
            if (startup.Count == 0) startList.Children.Add(Ui.T("Aucun programme ne se lance au démarrage.", 12.5, Ui.DimB));
            UpdateStartNote();
        }

        void UpdateStartNote()
        {
            int on = 0;
            foreach (StartupEntry e in startup) if (e.Enabled) on++;
            startNote.Text = Loc.F("{0} sur {1}", Fr.Count(on, "programme activé", "programmes activés"), startup.Count)
                + Loc.S(". Désactiver un programme ne le désinstalle pas.");
        }

        static FrameworkElement Line(string text)
        {
            TextBlock t = Ui.T(text, 12.5, Ui.DimB);
            t.Margin = new Thickness(12, 6, 12, 8);
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        static string Secs(int ms) { return ms <= 0 ? "—" : (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " s"; }

        static string When(string iso)
        {
            DateTime d;
            return DateTime.TryParse(iso, null, System.Globalization.DateTimeStyles.RoundtripKind, out d) ? Fr.When(d.ToLocalTime()) : "";
        }

        void DoMeasureBoot()
        {
            if (measuring || Services.ReadOnly) return;
            measuring = true;
            bootBtn.IsEnabled = false;
            Ui.SetLabel(bootBtn, null, "Mesure…");
            string file = Path.Combine(Path.GetTempPath(), "DesktopApp-boot.txt");
            try { if (File.Exists(file)) File.Delete(file); } catch { }
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            var t = new Thread(delegate()
            {
                BootPerf perf = null;
                try
                {
                    var psi = new ProcessStartInfo(exe, "--boot-perf \"" + file + "\"") { UseShellExecute = true, Verb = "runas" };
                    using (Process p = Process.Start(psi)) { if (p != null) p.WaitForExit(); }
                    if (File.Exists(file)) perf = BootPerf.Parse(File.ReadAllText(file));
                }
                catch (System.ComponentModel.Win32Exception) { /* UAC refusé */ }
                catch (Exception ex) { Log.Write("Impact démarrage : " + ex.Message); }
                BootPerf result = perf;
                Application.Current.Dispatcher.Invoke((Action)delegate
                {
                    measuring = false;
                    bootBtn.IsEnabled = true;
                    Ui.SetLabel(bootBtn, null, "Mesurer à nouveau");
                    RenderBoot(result);
                });
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void RenderBoot(BootPerf perf)
        {
            bootBox.Children.Clear();
            if (perf == null) { bootBox.Children.Add(Line("Mesure annulée ou refusée (fenêtre UAC non validée).")); return; }
            if (!perf.Ok && !string.IsNullOrEmpty(perf.Error))
            {
                bootBox.Children.Add(Line(perf.Error == "admin" ? "Lecture refusée : les droits administrateur sont nécessaires." : perf.Error));
                return;
            }
            if (perf.BootTimeMs > 0 || perf.MainPathMs > 0)
            {
                var dock = new DockPanel { Margin = new Thickness(12, 2, 12, 10) };
                TextBlock big = Ui.T(Secs(perf.BootTimeMs), 22, Ui.ForeB, FontWeights.SemiBold);
                big.FontFamily = Ui.Display;
                DockPanel.SetDock(big, Dock.Right);
                dock.Children.Add(big);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.T("Dernier démarrage de Windows", 13.5, Ui.ForeB));
                sp.Children.Add(Ui.T("dont " + Secs(perf.MainPathMs) + " de chemin principal" + (string.IsNullOrEmpty(perf.When) ? "" : " · " + When(perf.When)), 11.5, Ui.DimB));
                dock.Children.Add(sp);
                bootBox.Children.Add(dock);
            }
            if (perf.Items.Count == 0) { bootBox.Children.Add(Line("Aucun programme n'a notablement ralenti le dernier démarrage.")); return; }
            TextBlock h = Ui.T("Ont le plus pesé au démarrage :", 12.5, Ui.FaintB);
            h.Margin = new Thickness(12, 2, 12, 2);
            bootBox.Children.Add(h);
            foreach (BootItem it in perf.Items) bootBox.Children.Add(BootRow(it));
        }

        FrameworkElement BootRow(BootItem it)
        {
            Color tint = it.TotalMs >= 10000 ? Ui.Red : (it.TotalMs >= 3000 ? Ui.Orange : Ui.Yellow);
            string level = it.TotalMs >= 10000 ? "Élevé" : (it.TotalMs >= 3000 ? "Moyen" : "Faible");
            var dock = new DockPanel();
            TextBlock t = Ui.T(Secs(it.TotalMs), 13, Ui.ForeB, FontWeights.SemiBold);
            t.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(t, Dock.Right);
            dock.Children.Add(t);
            Border pill = Ui.Pill(level, tint);
            pill.Margin = new Thickness(0, 0, 12, 0);
            pill.VerticalAlignment = VerticalAlignment.Center;
            dock.Children.Add(pill);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.T(it.Name, 13, Ui.ForeB));
            sp.Children.Add(Ui.T(it.Kind + (it.DegradationMs > 0 ? Loc.F(" · {0} de plus que d'habitude", Secs(it.DegradationMs)) : ""), 11.5, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        public override string Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("apps=" + apps.Count + " startup=" + startup.Count);
            foreach (ProcGroup g in apps) sb.AppendLine("app | " + g.Name + " | " + g.Pids.Count + " proc | " + g.Memory + " | window=" + g.HasWindow + " | " + g.Path);
            foreach (StartupEntry e in startup) sb.AppendLine("startup | " + e.Name + " | enabled=" + e.Enabled + " | machine=" + e.MachineWide + " | " + e.Command);
            return sb.ToString();
        }
    }
}
