using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopApp
{
    /// <summary>
    /// The background watch ("Veille"): every minute it quietly checks the machine and the network and records
    /// anything that changed — a new unknown device joining, the antivirus or firewall going off, a new port opening
    /// to the network. It reuses the same read-only engines as the tabs; it never changes a setting on its own.
    /// </summary>
    internal class Watchdog
    {
        public static readonly object Gate = new object();

        readonly Action<WatchEvent, bool> sink; // raised on a background thread: (event, wantNotification)
        Thread thread;
        readonly ManualResetEvent stopEvent = new ManualResetEvent(false);
        readonly AutoResetEvent pulseEvent = new AutoResetEvent(false);

        readonly HashSet<string> knownMacs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<int> portBaseline = new HashSet<int>();
        readonly HashSet<string> persistBaseline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> adminBaseline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> netAuditBaseline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int lastAv, lastFw;

        public volatile bool Running;
        public volatile bool Scanning;
        public DateTime LastCheck, LastDeviceScan;
        int tick;

        public Watchdog(Action<WatchEvent, bool> sink) { this.sink = sink; }

        public int KnownCount { get { lock (Gate) return knownMacs.Count; } }

        public void Start()
        {
            if (Running) return;
            AppConfig c = Services.Config;
            lock (Gate)
            {
                knownMacs.Clear();
                if (c != null) foreach (KnownDevice d in c.KnownDevices) if (!string.IsNullOrEmpty(d.Mac)) knownMacs.Add(d.Mac);
                portBaseline.Clear();
                if (c != null) foreach (int p in c.PortBaseline) portBaseline.Add(p);
                lastAv = c != null ? c.LastAv : 0;
                lastFw = c != null ? c.LastFw : 0;
                persistBaseline.Clear();
                if (c != null) foreach (string e in c.PersistBaseline) if (!string.IsNullOrEmpty(e)) persistBaseline.Add(e);
                adminBaseline.Clear();
                if (c != null) foreach (string a in c.AdminBaseline) if (!string.IsNullOrEmpty(a)) adminBaseline.Add(a);
                netAuditBaseline.Clear();
                if (c != null) foreach (string k in c.NetAuditBaseline) if (!string.IsNullOrEmpty(k)) netAuditBaseline.Add(k);
            }
            stopEvent.Reset();
            Running = true;
            tick = 0;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "DesktopApp.Watch";
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Start();
        }

        public void Stop()
        {
            if (!Running) return;
            Running = false;
            stopEvent.Set();
        }

        /// <summary>Runs a full check right now (the "Vérifier maintenant" button).</summary>
        public void CheckNow() { pulseEvent.Set(); }

        void Loop()
        {
            var handles = new WaitHandle[] { stopEvent, pulseEvent };
            while (true)
            {
                bool forced = false;
                try { forced = Pulse(); }
                catch (Exception ex) { Log.Write("Veille : " + ex.Message); }
                LastCheck = DateTime.Now;
                int i = WaitHandle.WaitAny(handles, 60000);
                if (i == 0) break;   // stop
                // i == 1 (forced pulse) or timeout: loop again
                forced = i == 1;
                if (forced) tick = DeviceEvery(); // a manual check also sweeps the network
            }
        }

        int DeviceEvery()
        {
            AppConfig c = Services.Config;
            return c != null ? Math.Max(1, c.WatchDeviceMinutes) : 5;
        }

        /// <summary>One round of checks. Returns nothing meaningful; kept bool for symmetry.</summary>
        bool Pulse()
        {
            AppConfig c = Services.Config;
            if (c == null || !c.WatchEnabled) return false;
            if (c.WatchSecurity) CheckSecurity(c);
            if (c.WatchPorts) CheckPorts(c);
            if (c.WatchNet && tick % DeviceEvery() == 0) CheckDevices(c);
            if (c.WatchPersist && tick % DeviceEvery() == 0) CheckPersistence(c);
            if (c.WatchNetAudit && !Services.ReadOnly && Due(c.LastNetAudit, 7)) CheckNetAudit(c);
            CheckAuto(c);
            tick++;
            return false;
        }

        // ------------------------------------------------------------------ security posture

        void CheckSecurity(AppConfig c)
        {
            Protection p = SecurityScan.ReadProtection();
            int av = p.AntivirusOn ? 1 : 2, fw = p.FirewallOn ? 1 : 2;
            int wasAv, wasFw;
            lock (Gate) { wasAv = lastAv; wasFw = lastFw; lastAv = av; lastFw = fw; }
            Persist(c);
            if (wasAv == 0 || wasFw == 0) return; // first reading: no alert
            if (wasAv == 1 && av == 2) Emit("security", 2, Loc.S("Antivirus désactivé"), Loc.F("{0} n'est plus actif. Votre PC n'est plus protégé en temps réel.", p.Antivirus), true);
            else if (wasAv == 2 && av == 1) Emit("security", 0, Loc.S("Antivirus réactivé"), Loc.F("{0} est de nouveau actif.", p.Antivirus), false);
            if (wasFw == 1 && fw == 2) Emit("security", 2, Loc.S("Pare-feu désactivé"), Loc.S("Le pare-feu n'est plus actif. Les connexions entrantes ne sont plus filtrées."), true);
            else if (wasFw == 2 && fw == 1) Emit("security", 0, Loc.S("Pare-feu réactivé"), Loc.S("Le pare-feu est de nouveau actif."), false);
        }

        // ------------------------------------------------------------------ listening ports

        void CheckPorts(AppConfig c)
        {
            List<Listener> listeners;
            try { listeners = Audit.Listeners(); } catch { return; }
            var now = new HashSet<int>();
            var fresh = new List<Listener>();
            foreach (Listener l in listeners)
            {
                // Only stable, network-facing ports. Ephemeral browser/call UDP sockets churn constantly and would spam the log.
                if (!l.AllInterfaces || l.Port == 0 || l.Ephemeral) continue;
                now.Add(l.Port);
            }
            bool seed;
            lock (Gate)
            {
                seed = portBaseline.Count == 0;
                foreach (int port in now)
                    if (portBaseline.Add(port) && !seed)
                        foreach (Listener l in listeners) if (l.Port == port && l.AllInterfaces) { fresh.Add(l); break; }
            }
            Persist(c);
            if (seed) return;
            foreach (Listener l in fresh)
            {
                string svc = Audit.PortName(l.Proto, l.Port);
                Emit("port", 1, Loc.F("Nouveau port à l'écoute : {0} {1}", l.Proto, l.Port),
                    (svc != null ? svc + " — " : "") + Loc.F("{0} accepte désormais des connexions depuis le réseau.", l.Name ?? Loc.S("programme inconnu")), true);
            }
        }

        // ------------------------------------------------------------------ network devices

        void CheckDevices(AppConfig c)
        {
            LanAudit.NetworkScope scope = LanAudit.Scope();
            if (scope == null) return;
            Scanning = true;
            Dictionary<string, string> macs;
            try { macs = LanAudit.DiscoverMacs(scope); }
            finally { Scanning = false; }
            LastDeviceScan = DateTime.Now;

            var newcomers = new List<KeyValuePair<string, string>>();
            bool seed;
            lock (Gate)
            {
                seed = knownMacs.Count == 0;
                foreach (KeyValuePair<string, string> kv in macs)
                {
                    if (Oui.IsRandom(kv.Key)) continue; // phones rotate their MAC: tracking them only makes noise
                    if (knownMacs.Add(kv.Key) && !seed) newcomers.Add(kv);
                    Remember(c, kv.Key, kv.Value, false);
                }
            }
            Persist(c);
            foreach (KeyValuePair<string, string> kv in newcomers)
            {
                string name = LanAudit.NetBiosName(System.Net.IPAddress.Parse(kv.Value));
                string vendor = Oui.Vendor(kv.Key);
                string who = name ?? (vendor != null ? Loc.F("appareil {0}", vendor) : Loc.S("appareil inconnu"));
                lock (Gate) Remember(c, kv.Key, kv.Value, true, name);
                Emit("device", 1, Loc.S("Nouvel appareil sur le réseau"),
                    Loc.F("{0} ({1}, {2}) vient d'apparaître sur votre réseau.", who, kv.Value, kv.Key), true);
            }
        }

        static void Remember(AppConfig c, string mac, string ip, bool setName, string name)
        {
            string nowIso = DateTime.UtcNow.ToString("o");
            foreach (KnownDevice d in c.KnownDevices)
                if (string.Equals(d.Mac, mac, StringComparison.OrdinalIgnoreCase))
                {
                    d.LastSeen = nowIso; d.Ip = ip;
                    if (setName && !string.IsNullOrEmpty(name)) d.Name = name;
                    return;
                }
            c.KnownDevices.Add(new KnownDevice { Mac = mac, Ip = ip, Name = name, FirstSeen = nowIso, LastSeen = nowIso });
        }

        static void Remember(AppConfig c, string mac, string ip, bool setName) { Remember(c, mac, ip, setName, null); }

        // ------------------------------------------------------------------ persistence & admin accounts

        void CheckPersistence(AppConfig c)
        {
            Dictionary<string, string> now;
            try { now = Persistence.Snapshot(); } catch { return; }
            List<string> admins = null;
            try { admins = Persistence.Admins(); } catch { }

            var freshP = new List<string>();
            bool seedP;
            lock (Gate)
            {
                seedP = persistBaseline.Count == 0;
                foreach (KeyValuePair<string, string> kv in now)
                    if (persistBaseline.Add(kv.Key) && !seedP) freshP.Add(kv.Value);
            }
            var freshA = new List<string>();
            bool seedA = true;
            if (admins != null)
                lock (Gate)
                {
                    seedA = adminBaseline.Count == 0;
                    foreach (string a in admins)
                        if (adminBaseline.Add(a) && !seedA) freshA.Add(a);
                }
            Persist(c);
            if (!seedP)
                foreach (string d in freshP)
                    Emit("persist", 1, Loc.S("Nouveau programme au démarrage"), Loc.F("{0} — vient d'apparaître. Si vous ne l'avez pas installé vous-même, vérifiez.", d), true);
            if (!seedA)
                foreach (string a in freshA)
                    Emit("persist", 2, Loc.S("Nouveau compte administrateur"), Loc.F("Le compte « {0} » a été ajouté aux administrateurs de ce PC.", a), true);
        }

        // ------------------------------------------------------------------ weekly deep network audit

        void CheckNetAudit(AppConfig c)
        {
            List<DeviceAudit> audits;
            Scanning = true;
            try { audits = DeepAudit.Run(null); }
            catch { Scanning = false; return; }
            Scanning = false;
            LastDeviceScan = DateTime.Now;

            var fresh = new List<KeyValuePair<DeviceAudit, Weakness>>();
            bool seed;
            lock (Gate)
            {
                seed = netAuditBaseline.Count == 0;
                foreach (DeviceAudit a in audits)
                    foreach (Weakness w in a.Weaknesses)
                        if (netAuditBaseline.Add(DeepAudit.Key(a, w)) && !seed) fresh.Add(new KeyValuePair<DeviceAudit, Weakness>(a, w));
            }
            c.LastNetAudit = DateTime.UtcNow.ToString("o");
            Persist(c);
            if (seed) return;
            foreach (KeyValuePair<DeviceAudit, Weakness> kv in fresh)
            {
                Weakness w = kv.Value;
                Emit("netaudit", w.Sev == VulnSev.High ? 2 : 1, Loc.F("Nouvelle faiblesse réseau : {0}", Loc.S(w.Title)),
                    Loc.F("{0} ({1}) — {2}", kv.Key.Device.Name, kv.Key.Device.Ip, Loc.S(w.Detail)), true);
            }
        }

        // ------------------------------------------------------------------ scheduled tasks

        static bool Due(string lastIso, int days)
        {
            if (string.IsNullOrEmpty(lastIso)) return true; // never run yet
            DateTime last;
            if (!DateTime.TryParse(lastIso, null, System.Globalization.DateTimeStyles.RoundtripKind, out last)) return true;
            return (DateTime.UtcNow - last.ToUniversalTime()).TotalDays >= days;
        }

        void CheckAuto(AppConfig c)
        {
            if (Services.ReadOnly) return;
            if (c.AutoClean && Due(c.LastAutoClean, c.AutoCleanDays)) AutoClean(c);
            if (c.AutoReport && Due(c.LastAutoReport, c.AutoReportDays)) AutoReport(c);
        }

        void AutoClean(AppConfig c)
        {
            long freed = 0;
            int cats = 0;
            try
            {
                List<Cleaning.CleanItem> items = Cleaning.Catalog.Build();
                Cleaning.Selection.Apply(items);
                foreach (Cleaning.CleanItem item in items)
                {
                    // Only the safe, ticked, non-admin cache/temp categories. Never the Recycle Bin or an action.
                    if (!item.IsChecked || item.NeedsAdmin || item.IsAction || item.Id == "recycle") continue;
                    try { Cleaning.Stats s = Cleaning.CleanEngine.Clean(item, CancellationToken.None); freed += s.Bytes; if (s.Files > 0) cats++; }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Write("Nettoyage auto : " + ex.Message); }
            c.LastAutoClean = DateTime.UtcNow.ToString("o");
            Persist(c);
            Emit("auto", 0, Loc.S("Nettoyage automatique effectué"), freed > 0 ? Loc.F("{0} libérés dans {1}.", Fr.Size(freed), Fr.Count(cats, "catégorie", "catégories")) : Loc.S("Rien à nettoyer cette fois."), false);
        }

        void AutoReport(AppConfig c)
        {
            string path = null;
            try
            {
                string dir = System.IO.Path.Combine(AppConfig.Dir, "rapports");
                System.IO.Directory.CreateDirectory(dir);
                path = System.IO.Path.Combine(dir, "Rapport " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + ".html");
                Reporting.Write(path, Reporting.Build(null));
            }
            catch (Exception ex) { Log.Write("Rapport auto : " + ex.Message); }
            c.LastAutoReport = DateTime.UtcNow.ToString("o");
            Persist(c);
            if (path != null) Emit("auto", 0, Loc.S("Rapport de sécurité généré"), Loc.S("Enregistré dans le dossier « rapports » des réglages de Desktop App."), false);
        }

        // ------------------------------------------------------------------ plumbing

        void Persist(AppConfig c)
        {
            lock (Gate)
            {
                c.PortBaseline = new List<int>(portBaseline);
                c.LastAv = lastAv;
                c.LastFw = lastFw;
                c.PersistBaseline = new List<string>(persistBaseline);
                c.AdminBaseline = new List<string>(adminBaseline);
                c.NetAuditBaseline = new List<string>(netAuditBaseline);
            }
            sink(null, false); // ask the UI thread to save
        }

        void Emit(string kind, int severity, string title, string detail, bool notify)
        {
            var ev = new WatchEvent { Time = DateTime.UtcNow.ToString("o"), Kind = kind, Severity = severity, Title = title, Detail = detail };
            lock (Gate)
            {
                AppConfig c = Services.Config;
                if (c != null) { c.WatchEvents.Insert(0, ev); while (c.WatchEvents.Count > 200) c.WatchEvents.RemoveAt(c.WatchEvents.Count - 1); }
            }
            sink(ev, notify && Services.Config != null && Services.Config.WatchNotify);
        }
    }

    /// <summary>Read-only snapshot of the usual auto-start ("persistence") spots and the local administrators.</summary>
    internal static class Persistence
    {
        public static Dictionary<string, string> Snapshot()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            RunKeys(d);
            StartupFolders(d);
            Tasks(d);
            Services(d);
            return d;
        }

        static void RunKeys(Dictionary<string, string> d)
        {
            AddRun(d, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU");
            AddRun(d, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", "HKCU");
            AddRun(d, RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM");
            AddRun(d, RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", "HKLM");
            AddRun(d, RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM32");
        }

        static void AddRun(Dictionary<string, string> d, RegistryHive hive, RegistryView view, string path, string tag)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey k = baseKey.OpenSubKey(path))
                {
                    if (k == null) return;
                    foreach (string name in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(name)) continue;
                        string val = Convert.ToString(k.GetValue(name));
                        d["run|" + tag + "|" + name] = Loc.F("Démarrage ({0}) : {1}", tag, name) + (string.IsNullOrEmpty(val) ? "" : " → " + val);
                    }
                }
            }
            catch { }
        }

        static void StartupFolders(Dictionary<string, string> d)
        {
            Folder(d, Environment.SpecialFolder.Startup, Loc.S("Dossier Démarrage (vous)"));
            Folder(d, Environment.SpecialFolder.CommonStartup, Loc.S("Dossier Démarrage (tous)"));
        }

        static void Folder(Dictionary<string, string> d, Environment.SpecialFolder which, string label)
        {
            try
            {
                string dir = Environment.GetFolderPath(which);
                if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir)) return;
                foreach (string f in System.IO.Directory.GetFiles(dir))
                {
                    string nm = System.IO.Path.GetFileName(f);
                    if (string.Equals(nm, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    d["startup|" + which + "|" + nm.ToLowerInvariant()] = label + " : " + nm;
                }
            }
            catch { }
        }

        static void Tasks(Dictionary<string, string> d)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return;
                dynamic svc = Activator.CreateInstance(t);
                svc.Connect();
                dynamic root = svc.GetFolder("\\");
                dynamic tasks = root.GetTasks(1); // 1 = include hidden
                int n = (int)tasks.Count;
                for (int i = 1; i <= n; i++) // Task Scheduler collections are 1-based
                {
                    dynamic task = tasks[i];
                    string name = Convert.ToString(task.Name);
                    if (string.IsNullOrEmpty(name)) continue;
                    d["task|" + name.ToLowerInvariant()] = Loc.F("Tâche planifiée : {0}", name);
                }
            }
            catch { }
        }

        static void Services(Dictionary<string, string> d)
        {
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("root\\CIMV2", "SELECT Name, DisplayName FROM Win32_Service WHERE StartMode='Auto'"))
                using (var found = s.Get())
                    foreach (System.Management.ManagementBaseObject o in found)
                    {
                        string name = Convert.ToString(o["Name"]);
                        string disp = Convert.ToString(o["DisplayName"]);
                        o.Dispose();
                        if (string.IsNullOrEmpty(name)) continue;
                        d["svc|" + name.ToLowerInvariant()] = Loc.F("Service automatique : {0}", string.IsNullOrEmpty(disp) ? name : disp);
                    }
            }
            catch { }
        }

        public static List<string> Admins()
        {
            var names = new List<string>();
            using (var gs = new System.Management.ManagementObjectSearcher("root\\CIMV2", "SELECT * FROM Win32_Group WHERE SID='S-1-5-32-544'"))
            using (var groups = gs.Get())
                foreach (System.Management.ManagementObject g in groups)
                {
                    try
                    {
                        using (var members = g.GetRelated("Win32_UserAccount"))
                            foreach (System.Management.ManagementBaseObject m in members)
                            {
                                string n = Convert.ToString(m["Name"]);
                                m.Dispose();
                                if (!string.IsNullOrEmpty(n)) names.Add(n);
                            }
                    }
                    finally { g.Dispose(); }
                }
            return names;
        }
    }

    internal class WatchPage : HubPage
    {
        public override string Key { get { return "veille"; } }
        public override string Title { get { return "Veille"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Red; } }

        StatCard stateCard, devicesCard, checkCard;
        TextBlock subtitle;
        StackPanel log;
        CheckBox swEnabled, swNet, swSec, swPorts, swPersist, swNetAudit, swNotify;
        StackPanel filterChips;
        string logFilter = "all";
        int shownCount = -1;

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
            stateCard = new StatCard("", "Surveillance", Ui.Red);
            devicesCard = new StatCard("", "Appareils connus", Ui.Pink);
            checkCard = new StatCard("", "Dernière vérification", Ui.Blue);
            foreach (StatCard c in new[] { stateCard, devicesCard, checkCard })
            {
                c.Root.Margin = new Thickness(6, 0, 6, 0);
                stats.Children.Add(c.Root);
            }
            body.Children.Add(stats);

            var opts = new StackPanel();
            var optHead = new DockPanel();
            Button now = Ui.Ghost("", "Vérifier maintenant", delegate { if (Services.Watchdog != null) Services.Watchdog.CheckNow(); });
            DockPanel.SetDock(now, Dock.Right);
            optHead.Children.Add(now);
            optHead.Children.Add(Ui.H2("Ce que la veille surveille"));
            opts.Children.Add(optHead);
            AppConfig cfg = Services.Config;
            swEnabled = Toggle(opts, "Activer la veille en arrière-plan", "Desktop App vérifie régulièrement, même fenêtre fermée.", cfg.WatchEnabled, delegate(bool v)
            {
                cfg.WatchEnabled = v;
                if (Services.Watchdog != null) { if (v) Services.Watchdog.Start(); else Services.Watchdog.Stop(); }
            });
            swNet = Toggle(opts, "Nouvel appareil sur le réseau", "Alerte quand un appareil jamais vu rejoint votre réseau.", cfg.WatchNet, delegate(bool v) { cfg.WatchNet = v; });
            swSec = Toggle(opts, "Antivirus ou pare-feu désactivé", "Alerte si votre protection s'arrête.", cfg.WatchSecurity, delegate(bool v) { cfg.WatchSecurity = v; });
            swPorts = Toggle(opts, "Nouveau port exposé", "Alerte quand un programme se met à accepter des connexions depuis le réseau.", cfg.WatchPorts, delegate(bool v) { cfg.WatchPorts = v; });
            swPersist = Toggle(opts, "Nouvelle persistance ou compte admin", "Alerte quand un programme s'ajoute au démarrage (clé Run, dossier Démarrage, tâche, service) ou qu'un compte administrateur apparaît.", cfg.WatchPersist, delegate(bool v) { cfg.WatchPersist = v; });
            swNetAudit = Toggle(opts, "Audit réseau approfondi hebdomadaire", "Analyse en profondeur vos appareils une fois par semaine (ports, services, certificats) et alerte quand une nouvelle faiblesse ou un service à risque apparaît.", cfg.WatchNetAudit, delegate(bool v) { cfg.WatchNetAudit = v; });
            swNotify = Toggle(opts, "Me notifier", "Affiche une bulle dans la zone de notification pour les alertes.", cfg.WatchNotify, delegate(bool v) { cfg.WatchNotify = v; });
            body.Children.Add(Gap(Ui.Card(opts)));

            var auto = new StackPanel();
            auto.Children.Add(Ui.H2("Automatisation"));
            auto.Children.Add(Ui.T("Tâches hebdomadaires, désactivées par défaut. Elles tournent en arrière-plan quand la veille est active.", 12, Ui.DimB));
            Toggle(auto, "Nettoyage automatique chaque semaine", Loc.S("Vide les fichiers temporaires et caches sûrs (jamais la Corbeille, jamais vos documents). ") + LastRun(cfg.LastAutoClean), cfg.AutoClean, delegate(bool v) { cfg.AutoClean = v; });
            Toggle(auto, "Rapport de sécurité automatique chaque semaine", Loc.S("Enregistre un bilan HTML dans le dossier « rapports » des réglages. ") + LastRun(cfg.LastAutoReport), cfg.AutoReport, delegate(bool v) { cfg.AutoReport = v; });
            body.Children.Add(Gap(Ui.Card(auto)));

            var logCard = new StackPanel();
            var logHead = new DockPanel();
            Button clear = Ui.Mini("Effacer le journal", delegate
            {
                if (Services.ReadOnly) return;
                lock (Watchdog.Gate) Services.Config.WatchEvents.Clear();
                Services.Save();
                shownCount = -1;
                RenderLog();
            });
            DockPanel.SetDock(clear, Dock.Right);
            logHead.Children.Add(clear);
            logHead.Children.Add(Ui.H2("Journal de veille"));
            logCard.Children.Add(logHead);
            filterChips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            Chip("all", "Tout"); Chip("alert", "Alertes"); Chip("device", "Appareils");
            Chip("security", "Sécurité"); Chip("port", "Ports"); Chip("persist", "Persistance"); Chip("netaudit", "Réseau");
            UpdateChips();
            logCard.Children.Add(filterChips);
            log = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            logCard.Children.Add(log);
            body.Children.Add(Gap(Ui.Card(logCard)));

            return Frame(Loc.S("La surveillance de fond de votre PC et de votre réseau."), out subtitle, null, Ui.Scroll(body));
        }

        static FrameworkElement Gap(FrameworkElement e) { e.Margin = new Thickness(0, 12, 0, 0); return e; }

        static string LastRun(string iso)
        {
            DateTime d;
            if (!string.IsNullOrEmpty(iso) && DateTime.TryParse(iso, null, System.Globalization.DateTimeStyles.RoundtripKind, out d))
                return Loc.F("Dernière fois : {0}.", Fr.When(d.ToLocalTime()));
            return Loc.S("Jamais encore exécuté.");
        }

        CheckBox Toggle(StackPanel into, string text, string desc, bool value, Action<bool> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            CheckBox sw = Ui.Switch(value);
            sw.Click += delegate
            {
                if (Services.ReadOnly) return;
                set(sw.IsChecked == true);
                Services.Save();
                Refresh();
            };
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            sp.Children.Add(Ui.T(text, 13.5, Ui.ForeB));
            sp.Children.Add(Ui.Para(desc, 12, Ui.DimB));
            row.Children.Add(sp);
            into.Children.Add(row);
            return sw;
        }

        public override void Shown() { shownCount = -1; Refresh(); RenderLog(); }

        public override void Tick(SysSample s) { Refresh(); RenderLog(); }

        void Refresh()
        {
            Watchdog w = Services.Watchdog;
            AppConfig c = Services.Config;
            bool on = c != null && c.WatchEnabled && w != null && w.Running;
            stateCard.Set(on ? "Active" : "Arrêtée", on ? "Vérifie toutes les minutes" : "Désactivée", -1);
            stateCard.Warn(!on);
            int known = w != null ? w.KnownCount : (c != null ? c.KnownDevices.Count : 0);
            devicesCard.Set(known.ToString(), "déjà vus sur le réseau", -1);
            if (w != null && w.Scanning) checkCard.Set("en cours…", "analyse du réseau", -1);
            else if (w != null && w.LastCheck > DateTime.MinValue) checkCard.Set(w.LastCheck.ToString("HH:mm:ss"), w.LastDeviceScan > DateTime.MinValue ? Loc.F("réseau à {0}", w.LastDeviceScan.ToString("HH:mm")) : "posture et ports", -1);
            else checkCard.Set("—", on ? "première vérification imminente" : "veille arrêtée", -1);

            int alerts = 0;
            if (c != null) foreach (WatchEvent e in c.WatchEvents) if (e.Severity >= 1) alerts++;
            subtitle.Text = on
                ? (alerts > 0 ? Fr.Count(alerts, "alerte dans le journal", "alertes dans le journal") : Loc.S("Rien à signaler pour l'instant."))
                : Loc.S("La veille est désactivée.");
        }

        void RenderLog()
        {
            AppConfig c = Services.Config;
            if (c == null || log == null) return;
            int count;
            lock (Watchdog.Gate) count = c.WatchEvents.Count;
            if (count == shownCount) return;
            shownCount = count;
            log.Children.Clear();
            List<WatchEvent> events;
            lock (Watchdog.Gate) events = new List<WatchEvent>(c.WatchEvents);
            int n = 0;
            foreach (WatchEvent e in events)
            {
                if (!PassFilter(e)) continue;
                if (++n > 60) break;
                log.Children.Add(BuildEvent(e));
            }
            if (n == 0)
            {
                TextBlock none = Ui.T(count == 0 ? "Aucun événement. Les changements remarqués apparaîtront ici." : "Aucun événement pour ce filtre.", 12.5, Ui.DimB);
                none.Margin = new Thickness(12, 6, 12, 8);
                log.Children.Add(none);
            }
        }

        bool PassFilter(WatchEvent e)
        {
            if (logFilter == "all") return true;
            if (logFilter == "alert") return e.Severity >= 1;
            return e.Kind == logFilter;
        }

        void Chip(string key, string label)
        {
            var b = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(11, 4, 11, 5), Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand, Tag = key };
            b.Child = Ui.T(label, 12, Ui.DimB);
            b.MouseLeftButtonUp += delegate { logFilter = key; shownCount = -1; UpdateChips(); RenderLog(); };
            filterChips.Children.Add(b);
        }

        void UpdateChips()
        {
            foreach (object o in filterChips.Children)
            {
                var b = o as Border;
                if (b == null) continue;
                bool on = (string)b.Tag == logFilter;
                b.Background = on ? Ui.B(Ui.Red, 0x2E) : Ui.B(Ui.Fore, 0x10);
                ((TextBlock)b.Child).Foreground = on ? Ui.B(Ui.Red) : Ui.DimB;
            }
        }

        FrameworkElement BuildEvent(WatchEvent e)
        {
            Color tint = e.Severity >= 2 ? Ui.Red : (e.Severity == 1 ? Ui.Orange : Ui.Green);
            string glyph = e.Kind == "device" ? "" : (e.Kind == "port" ? "" : (e.Kind == "security" ? "" : (e.Kind == "auto" ? "" : "")));
            var dock = new DockPanel();
            DateTime when;
            TextBlock time = Ui.T(DateTime.TryParse(e.Time, null, System.Globalization.DateTimeStyles.RoundtripKind, out when) ? Fr.When(when.ToLocalTime()) : "", 12, Ui.DimB);
            time.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(time, Dock.Right);
            dock.Children.Add(time);
            Border badge = Ui.Badge(glyph, tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.T(e.Title, 13.5, Ui.ForeB));
            sp.Children.Add(Ui.Para(e.Detail, 12, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        public override string Report()
        {
            AppConfig c = Services.Config;
            var sb = new System.Text.StringBuilder();
            Watchdog w = Services.Watchdog;
            sb.AppendLine("running=" + (w != null && w.Running) + " known=" + (w != null ? w.KnownCount : -1) + " events=" + (c == null ? -1 : c.WatchEvents.Count)
                + " enabled=" + (c != null && c.WatchEnabled) + " net=" + (c != null && c.WatchNet) + " sec=" + (c != null && c.WatchSecurity) + " ports=" + (c != null && c.WatchPorts));
            if (c != null) foreach (WatchEvent e in c.WatchEvents) sb.AppendLine("event | S" + e.Severity + " | " + e.Kind + " | " + e.Title + " | " + e.Detail);
            return sb.ToString();
        }
    }
}
