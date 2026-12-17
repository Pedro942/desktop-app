using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopApp
{
    internal enum VulnSev { Info, Low, Medium, High }

    /// <summary>One weakness found on this PC: a missing update, an out-of-date program, or a setting to harden.</summary>
    internal class VulnFinding
    {
        public string Category;     // "patch", "software", "hardening"
        public string Title, Detail;
        public VulnSev Severity = VulnSev.Low;
        public string FixId;        // non-null => a whitelisted one-click fix exists (applied elevated)
        public string FixLabel;
        public string FixWarn;      // optional caution shown before applying
        public string Setting;      // optional ms-settings:/windowsdefender: link
        public string SettingLabel;

        public Color Tint
        {
            get
            {
                switch (Severity)
                {
                    case VulnSev.High: return Ui.Red;
                    case VulnSev.Medium: return Ui.Orange;
                    case VulnSev.Low: return Ui.Yellow;
                    default: return Ui.Green;
                }
            }
        }

        public string SevLabel
        {
            get
            {
                switch (Severity)
                {
                    case VulnSev.High: return "Élevé";
                    case VulnSev.Medium: return "Moyen";
                    case VulnSev.Low: return "Faible";
                    default: return "Info";
                }
            }
        }
    }

    /// <summary>
    /// A vulnerability check-up of THIS PC only: missing Windows security updates, out-of-date / end-of-life
    /// software, and weak security settings. It reads the machine and reports; it changes nothing on its own.
    /// The hardening fixes are applied, with the user's consent, by a separate elevated step (see Harden).
    /// </summary>
    internal static class VulnScan
    {
        public static List<VulnFinding> Run()
        {
            var list = new List<VulnFinding>();
            try { Hardening(list); } catch (Exception ex) { Log.Write("Durcissement : " + ex.Message); }
            try { Software(list); } catch (Exception ex) { Log.Write("Logiciels : " + ex.Message); }
            try { Patches(list); } catch (Exception ex) { Log.Write("Correctifs : " + ex.Message); }
            list.Sort(delegate(VulnFinding a, VulnFinding b)
            {
                int c = ((int)b.Severity).CompareTo((int)a.Severity);
                if (c != 0) return c;
                return string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        // ------------------------------------------------------------------ weak settings (with one-click fixes)

        /// <summary>The hardening checklist. Each weak point carries the id of a safe, whitelisted fix.</summary>
        public static void Hardening(List<VulnFinding> list)
        {
            // SMBv1 — the old file-sharing protocol behind WannaCry.
            int? smbStart = Audit.HklmDword(@"SYSTEM\CurrentControlSet\Services\mrxsmb10", "Start");
            int? smb1 = Audit.HklmDword(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1");
            if (!(smbStart == 4 || smb1 == 0) && (smbStart.HasValue || smb1.HasValue))
                list.Add(new VulnFinding
                {
                    Category = "hardening", Severity = VulnSev.High, Title = "Partage de fichiers SMBv1 activé",
                    Detail = "Ce vieux protocole de partage, visé par WannaCry, devrait être désactivé s'il n'est pas indispensable.",
                    FixId = "smb1-off", FixLabel = "Désactiver SMBv1"
                });

            // LLMNR — name-resolution broadcast that lets an attacker on the LAN impersonate a server (Responder).
            int? llmnr = Audit.HklmDword(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast");
            if (llmnr != 0)
                list.Add(new VulnFinding
                {
                    Category = "hardening", Severity = VulnSev.Medium, Title = "Résolution de noms LLMNR activée",
                    Detail = "LLMNR permet à un appareil du réseau de se faire passer pour un autre et de capter des identifiants. À désactiver.",
                    FixId = "llmnr-off", FixLabel = "Désactiver LLMNR"
                });

            // NetBIOS over TCP/IP (NBT-NS) — same family of LAN spoofing as LLMNR.
            if (NbtEnabled())
                list.Add(new VulnFinding
                {
                    Category = "hardening", Severity = VulnSev.Medium, Title = "NetBIOS sur TCP/IP (NBT-NS) activé",
                    Detail = "Comme LLMNR, NBT-NS peut être détourné sur le réseau local pour capter des identifiants. À désactiver s'il n'est pas utile.",
                    FixId = "nbtns-off", FixLabel = "Désactiver NBT-NS"
                });

            // NTLMv1 / LM — weak authentication still accepted.
            int? lm = Audit.HklmDword(@"SYSTEM\CurrentControlSet\Control\Lsa", "LmCompatibilityLevel");
            if (lm.HasValue && lm.Value < 3)
                list.Add(new VulnFinding
                {
                    Category = "hardening", Severity = VulnSev.Medium, Title = "Authentification LM/NTLMv1 autorisée",
                    Detail = "Ce PC accepte des protocoles d'authentification anciens et cassables. Exiger NTLMv2 uniquement.",
                    FixId = "ntlm-hardlevel", FixLabel = "Exiger NTLMv2", FixWarn = "Peut gêner l'accès à de très vieux partages réseau."
                });

            // RDP — remote control surface.
            int? deny = Audit.HklmDword(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections");
            if (deny == 0)
            {
                int? nla = Audit.HklmDword(@"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp", "UserAuthentication");
                list.Add(new VulnFinding
                {
                    Category = "hardening", Severity = nla == 1 ? VulnSev.Medium : VulnSev.High,
                    Title = Loc.S("Bureau à distance (RDP) activé") + (nla == 1 ? "" : Loc.S(" sans authentification réseau")),
                    Detail = Loc.S("Ce PC peut être piloté à distance.") + (nla == 1 ? Loc.S(" L'authentification réseau est exigée.") : Loc.S(" Sans authentification réseau préalable (NLA) : surface d'attaque importante.")),
                    FixId = "rdp-off", FixLabel = "Désactiver RDP", FixWarn = "Ne le désactivez que si vous n'utilisez pas le Bureau à distance.",
                    Setting = "ms-settings:remotedesktop", SettingLabel = "Réglage"
                });
            }

            // Guest account.
            if (GuestEnabled())
                list.Add(new VulnFinding
                {
                    Category = "hardening", Severity = VulnSev.Medium, Title = "Compte Invité activé",
                    Detail = "Le compte Invité donne un accès sans mot de passe à ce PC. À désactiver.",
                    FixId = "guest-off", FixLabel = "Désactiver le compte Invité"
                });

            // AutoRun / AutoPlay — classic USB malware spread.
            int? nodt = Audit.HklmDword(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun");
            if (nodt != 0xFF)
                list.Add(new VulnFinding
                {
                    Category = "hardening", Severity = VulnSev.Low, Title = "Exécution automatique (AutoRun) non bloquée",
                    Detail = "AutoRun peut lancer un programme dès qu'une clé USB est branchée — un vecteur classique de logiciels malveillants.",
                    FixId = "autorun-off", FixLabel = "Bloquer l'exécution automatique"
                });
        }

        static bool GuestEnabled()
        {
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("root\\CIMV2", "SELECT Disabled, SID FROM Win32_UserAccount WHERE LocalAccount=True"))
                using (var found = s.Get())
                    foreach (System.Management.ManagementBaseObject o in found)
                    {
                        string sid = Convert.ToString(o["SID"]);
                        bool dis = o["Disabled"] is bool && (bool)o["Disabled"];
                        o.Dispose();
                        if (sid != null && sid.EndsWith("-501")) return !dis;
                    }
            }
            catch { }
            return false;
        }

        static bool NbtEnabled()
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey ifaces = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces"))
                {
                    if (ifaces == null) return false;
                    foreach (string name in ifaces.GetSubKeyNames())
                        using (RegistryKey k = ifaces.OpenSubKey(name))
                        {
                            object v = k == null ? null : k.GetValue("NetbiosOptions");
                            if (v is int && (int)v == 1) return true; // 0 = default (enabled), 1 = enabled, 2 = disabled
                            if (v == null) return true;                // no value => default-on
                        }
                }
            }
            catch { }
            return false;
        }

        // ------------------------------------------------------------------ out-of-date / end-of-life software

        class SwRule
        {
            public string Match; public string MinSafe; public VulnSev Sev; public string Why;
            public SwRule(string m, string min, VulnSev s, string w) { Match = m; MinSafe = min; Sev = s; Why = w; }
        }

        static readonly SwRule[] Rules = new[]
        {
            new SwRule("Adobe Flash", null, VulnSev.High, "En fin de vie depuis 2021, plus aucun correctif. À désinstaller."),
            new SwRule("Shockwave", null, VulnSev.High, "En fin de vie, sans correctif de sécurité. À désinstaller."),
            new SwRule("QuickTime", null, VulnSev.High, "Plus corrigé sous Windows depuis 2016 (failles connues). À désinstaller."),
            new SwRule("Silverlight", null, VulnSev.Medium, "En fin de vie (2021)."),
            new SwRule("Java 7", null, VulnSev.Medium, "Version de Java très ancienne et vulnérable."),
            new SwRule("Java 6", null, VulnSev.Medium, "Version de Java très ancienne et vulnérable."),
            new SwRule("Python 2", null, VulnSev.Low, "Python 2 est en fin de vie depuis 2020."),
            new SwRule("WinRAR", "6.23", VulnSev.Medium, "Versions avant 6.23 vulnérables (CVE-2023-38831). Mettez à jour."),
        };

        public static void Software(List<VulnFinding> list)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] row in Installed())
            {
                string name = row[0], ver = row[1];
                if (string.IsNullOrEmpty(name)) continue;
                foreach (SwRule r in Rules)
                {
                    if (name.IndexOf(r.Match, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (r.MinSafe != null && !Below(ver, r.MinSafe)) continue;
                    string key = name.ToLowerInvariant();
                    if (!seen.Add(key)) continue;
                    list.Add(new VulnFinding
                    {
                        Category = "software", Severity = r.Sev,
                        Title = name + (string.IsNullOrEmpty(ver) ? "" : " " + ver),
                        Detail = r.Why
                    });
                    break;
                }
            }
        }

        static bool Below(string ver, string min)
        {
            Version a = ParseVer(ver), b = ParseVer(min);
            if (a == null || b == null) return false;
            return a < b;
        }

        static Version ParseVer(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s) { if (char.IsDigit(ch) || ch == '.') sb.Append(ch); else if (sb.Length > 0) break; }
            string[] parts = sb.ToString().Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            int[] n = new int[Math.Min(4, parts.Length)];
            for (int i = 0; i < n.Length; i++) if (!int.TryParse(parts[i], out n[i])) n[i] = 0;
            try
            {
                return new Version(n.Length > 0 ? n[0] : 0, n.Length > 1 ? n[1] : 0, n.Length > 2 ? n[2] : 0, n.Length > 3 ? n[3] : 0);
            }
            catch { return null; }
        }

        static IEnumerable<string[]> Installed()
        {
            var rows = new List<string[]>();
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, rows);
            Read(RegistryHive.LocalMachine, RegistryView.Registry32, rows);
            Read(RegistryHive.CurrentUser, RegistryView.Default, rows);
            return rows;
        }

        static void Read(RegistryHive hive, RegistryView view, List<string[]> rows)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey root = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (root == null) return;
                    foreach (string sub in root.GetSubKeyNames())
                        using (RegistryKey k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string name = k.GetValue("DisplayName") as string;
                            if (string.IsNullOrEmpty(name)) continue;
                            object sysComp = k.GetValue("SystemComponent");
                            if (sysComp is int && (int)sysComp == 1) continue;
                            string ver = k.GetValue("DisplayVersion") as string;
                            rows.Add(new[] { name, ver ?? "" });
                        }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ missing Windows security updates

        public static void Patches(List<VulnFinding> list)
        {
            if (Services.ReadOnly) return; // the off-screen capture must not block on an online Windows Update search
            try
            {
                Type t = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (t == null) return;
                dynamic session = Activator.CreateInstance(t);
                dynamic searcher = session.CreateUpdateSearcher();
                dynamic result = searcher.Search("IsInstalled=0 and Type='Software' and IsHidden=0");
                dynamic updates = result.Updates;
                int count = updates.Count;
                int sec = 0, critical = 0;
                var titles = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    dynamic u = updates[i];
                    string sev = "";
                    try { sev = Convert.ToString(u.MsrcSeverity); } catch { }
                    bool isSecurity = !string.IsNullOrEmpty(sev);
                    try
                    {
                        dynamic cats = u.Categories;
                        for (int j = 0; j < cats.Count; j++)
                            if (Convert.ToString(cats[j].Name).IndexOf("Security", StringComparison.OrdinalIgnoreCase) >= 0) { isSecurity = true; break; }
                    }
                    catch { }
                    if (!isSecurity) continue;
                    sec++;
                    if (string.Equals(sev, "Critical", StringComparison.OrdinalIgnoreCase)) critical++;
                    if (titles.Count < 5) { try { titles.Add(Convert.ToString(u.Title)); } catch { } }
                }
                if (sec > 0)
                    list.Add(new VulnFinding
                    {
                        Category = "patch", Severity = critical > 0 ? VulnSev.High : VulnSev.Medium,
                        Title = Fr.Count(sec, "mise à jour de sécurité en attente", "mises à jour de sécurité en attente"),
                        Detail = (critical > 0 ? Loc.F("{0}. ", Fr.Count(critical, "critique", "critiques")) : "") + Loc.S("Les plus récentes : ") + string.Join(" · ", titles.ToArray()),
                        Setting = "ms-settings:windowsupdate", SettingLabel = "Windows Update"
                    });
            }
            catch (Exception ex) { Log.Write("Recherche de correctifs : " + ex.Message); }
        }
    }

    /// <summary>
    /// Applies ONE whitelisted hardening fix, running elevated ("DesktopApp.exe --harden &lt;id&gt;"). Only these
    /// known, safe, reversible settings can be changed — never an arbitrary command. The user approves each one
    /// through the Windows UAC prompt that the elevated launch triggers.
    /// </summary>
    internal static class Harden
    {
        public static int Apply(string id)
        {
            string msg;
            int r = ApplyOne(id, out msg);
            if (r == 2) return 2; // unknown id — do nothing
            try
            {
                MessageBox.Show(msg, "Desktop App – Durcissement", MessageBoxButton.OK,
                    r == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch { }
            return r;
        }

        /// <summary>Applies several whitelisted fixes in one elevated run (one UAC). Ids are comma-separated.</summary>
        public static int ApplyMany(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return 2;
            var lines = new List<string>();
            int done = 0, fail = 0;
            foreach (string raw in csv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string msg;
                int r = ApplyOne(raw.Trim(), out msg);
                if (r == 2) continue;
                lines.Add((r == 0 ? "✓ " : "✗ ") + (msg ?? raw));
                if (r == 0) done++; else fail++;
            }
            string summary = Fr.Count(done, "correction appliquée", "corrections appliquées")
                + (fail > 0 ? Loc.F(", {0} en échec", fail) : "") + ".\n\n" + string.Join("\n", lines.ToArray());
            try
            {
                MessageBox.Show(summary, "Desktop App – Tout corriger", MessageBoxButton.OK,
                    fail == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch { }
            return fail == 0 ? 0 : 1;
        }

        /// <summary>Applies one fix. Returns 0 (ok), 1 (failed) or 2 (unknown id); sets a human message (null if unknown).</summary>
        static int ApplyOne(string id, out string msg)
        {
            bool ok = true;
            msg = null;
            try
            {
                switch (id)
                {
                    case "smb1-off":
                        SetHklmDword(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1", 0);
                        SetHklmDword(@"SYSTEM\CurrentControlSet\Services\mrxsmb10", "Start", 4);
                        msg = Loc.S("SMBv1 désactivé. Un redémarrage peut être nécessaire.");
                        break;
                    case "llmnr-off":
                        SetHklmDword(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast", 0);
                        msg = Loc.S("LLMNR désactivé.");
                        break;
                    case "nbtns-off":
                        int done = DisableNbt();
                        msg = Loc.F("{0} interface(s) : NetBIOS sur TCP/IP désactivé.", done);
                        break;
                    case "ntlm-hardlevel":
                        SetHklmDword(@"SYSTEM\CurrentControlSet\Control\Lsa", "LmCompatibilityLevel", 5);
                        msg = Loc.S("NTLMv2 désormais exigé (LM/NTLMv1 refusés).");
                        break;
                    case "rdp-off":
                        SetHklmDword(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", 1);
                        msg = Loc.S("Bureau à distance (RDP) désactivé.");
                        break;
                    case "guest-off":
                        ok = RunNet("user Guest /active:no");
                        msg = ok ? Loc.S("Compte Invité désactivé.") : Loc.S("Compte Invité : échec.");
                        break;
                    case "autorun-off":
                        SetHklmDword(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 0xFF);
                        msg = Loc.S("Exécution automatique (AutoRun) bloquée.");
                        break;
                    default:
                        return 2;
                }
            }
            catch (Exception ex) { ok = false; msg = Loc.S("Échec : ") + ex.Message; }
            return ok ? 0 : 1;
        }

        static void SetHklmDword(string path, string name, int value)
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey k = baseKey.CreateSubKey(path))
            {
                if (k == null) throw new Exception(Loc.F("clé de registre inaccessible : {0}", path));
                k.SetValue(name, value, RegistryValueKind.DWord);
            }
        }

        static int DisableNbt()
        {
            int n = 0;
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey ifaces = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces", true))
            {
                if (ifaces == null) return 0;
                foreach (string name in ifaces.GetSubKeyNames())
                    using (RegistryKey k = ifaces.OpenSubKey(name, true))
                        if (k != null) { k.SetValue("NetbiosOptions", 2, RegistryValueKind.DWord); n++; }
            }
            return n;
        }

        static bool RunNet(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo("net.exe", arguments) { UseShellExecute = false, CreateNoWindow = true };
                using (Process p = Process.Start(psi)) { p.WaitForExit(8000); return p.HasExited && p.ExitCode == 0; }
            }
            catch { return false; }
        }
    }

    internal class VulnPage : HubPage
    {
        public static string LastSummary;

        public override string Key { get { return "vuln"; } }
        public override string Title { get { return "Vulnérabilités"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Orange; } }

        TextBlock subtitle, note;
        StackPanel pills, findList;
        Button runBtn, fixAllBtn;
        List<VulnFinding> findings;
        bool working;

        public override bool Busy { get { return working; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();
            var card = new StackPanel();
            card.Children.Add(Ui.H2("Vulnérabilités de ce PC"));
            note = Ui.Para("Correctifs de sécurité manquants, logiciels en fin de vie et réglages à renforcer — sur cette machine uniquement. "
                + "Les corrections proposées demandent votre accord (fenêtre Windows UAC) ; rien n'est modifié sans vous.", 12.5, Ui.DimB);
            card.Children.Add(note);
            pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            card.Children.Add(pills);
            findList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            findList.Children.Add(Pad(Ui.T("Lancez l'analyse pour vérifier ce PC.", 12.5, Ui.DimB)));
            card.Children.Add(findList);
            body.Children.Add(Ui.Card(card));

            runBtn = Ui.Primary("", "Analyser", Run);
            fixAllBtn = Ui.Ghost("", "Tout corriger", DoFixAll);
            fixAllBtn.Visibility = Visibility.Collapsed;
            fixAllBtn.Margin = new Thickness(0, 0, 8, 0);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(fixAllBtn);
            actions.Children.Add(runBtn);
            return Frame("Un scan de vulnérabilités de votre propre machine.", out subtitle, actions, Ui.Scroll(body));
        }

        static FrameworkElement Pad(FrameworkElement e) { e.Margin = new Thickness(12, 6, 12, 8); return e; }

        public override void Shown() { if (findings == null && !working) Run(); }

        public override void Command(string name) { if (name == "scan") Run(); }

        void Run()
        {
            if (working) return;
            working = true;
            runBtn.IsEnabled = false;
            Ui.SetLabel(runBtn, null, "Analyse…");
            Ui.Run<List<VulnFinding>>(delegate { return VulnScan.Run(); }, delegate(List<VulnFinding> f)
            {
                working = false;
                runBtn.IsEnabled = true;
                Ui.SetLabel(runBtn, null, "Analyser à nouveau");
                findings = f ?? new List<VulnFinding>();
                Render();
            });
        }

        void Render()
        {
            int high = 0, med = 0, low = 0;
            foreach (VulnFinding f in findings)
            {
                if (f.Severity == VulnSev.High) high++;
                else if (f.Severity == VulnSev.Medium) med++;
                else if (f.Severity == VulnSev.Low) low++;
            }
            int total = high + med + low;
            LastSummary = total == 0 ? "Aucune vulnérabilité notable" : Fr.Count(total, "point à corriger", "points à corriger");
            subtitle.Text = total == 0 ? Loc.S("Rien de notable : ce PC est à jour et bien réglé.") : Loc.F("{0} à traiter en priorité sur {1}.", (high + med), Fr.Count(total, "point détecté", "points détectés"));

            pills.Children.Clear();
            pills.Visibility = Visibility.Visible;
            if (high > 0) AddPill(Fr.Count(high, "élevé", "élevés"), Ui.Red);
            if (med > 0) AddPill(Fr.Count(med, "moyen", "moyens"), Ui.Orange);
            if (low > 0) AddPill(Fr.Count(low, "faible", "faibles"), Ui.Yellow);
            if (total == 0) AddPill(Loc.S("tout est au vert"), Ui.Green);

            int batch = 0;
            foreach (VulnFinding f in findings) if (f.FixId != null && string.IsNullOrEmpty(f.FixWarn)) batch++;
            fixAllBtn.Visibility = batch >= 2 ? Visibility.Visible : Visibility.Collapsed;
            if (batch >= 2) Ui.SetLabel(fixAllBtn, null, Loc.F("Tout corriger ({0})", batch));

            findList.Children.Clear();
            if (findings.Count == 0)
            {
                findList.Children.Add(Pad(Ui.T("Aucune vulnérabilité détectée. Correctifs, logiciels et réglages vérifiés.", 12.5, Ui.DimB)));
                return;
            }
            foreach (VulnFinding f in findings) findList.Children.Add(BuildRow(f));
        }

        void DoFixAll()
        {
            if (Services.ReadOnly || findings == null) return;
            var ids = new List<string>();
            foreach (VulnFinding f in findings) if (f.FixId != null && string.IsNullOrEmpty(f.FixWarn)) ids.Add(f.FixId);
            if (ids.Count == 0) return;
            MessageBoxResult r = MessageBox.Show(Loc.F("Appliquer d'un coup {0} ? Une seule confirmation Windows (UAC) sera demandée.\n\nLes corrections qui peuvent gêner un usage (RDP, NTLMv1…) restent à appliquer une par une.", Fr.Count(ids.Count, "correction sûre", "corrections sûres")),
                "Desktop App – Tout corriger", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;
            string csv = string.Join(",", ids.ToArray());
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            var t = new Thread(delegate()
            {
                bool launched = false;
                try
                {
                    var psi = new ProcessStartInfo(exe, "--harden-all " + csv) { UseShellExecute = true, Verb = "runas" };
                    using (Process p = Process.Start(psi)) { launched = true; if (p != null) p.WaitForExit(); }
                }
                catch (System.ComponentModel.Win32Exception) { /* UAC refusé */ }
                catch (Exception ex) { Log.Write("Tout corriger : " + ex.Message); }
                if (launched) Application.Current.Dispatcher.Invoke((Action)delegate { Run(); });
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void AddPill(string text, Color c)
        {
            Border p = Ui.Pill(text, c);
            p.Margin = new Thickness(0, 0, 8, 0);
            pills.Children.Add(p);
        }

        FrameworkElement BuildRow(VulnFinding f)
        {
            var dock = new DockPanel();

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            if (f.FixId != null)
            {
                Button fix = Ui.Mini(f.FixLabel ?? "Corriger", delegate { DoFix(f); });
                fix.ToolTip = f.FixWarn != null ? f.FixWarn + Loc.S("\n\nUne confirmation Windows (UAC) sera demandée.") : Loc.S("Applique la correction (confirmation Windows UAC demandée).");
                actions.Children.Add(fix);
            }
            if (f.Setting != null)
            {
                Button open = Ui.Mini(f.SettingLabel ?? "Ouvrir", delegate { OpenSetting(f.Setting); });
                open.Margin = new Thickness(f.FixId != null ? 8 : 0, 0, 0, 0);
                actions.Children.Add(open);
            }
            if (actions.Children.Count > 0) { DockPanel.SetDock(actions, Dock.Right); dock.Children.Add(actions); }

            Border badge = Ui.Badge("", f.Tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(f.Title, 13.5, Ui.ForeB, FontWeights.SemiBold));
            Border pill = Ui.Pill(f.SevLabel, f.Tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            string cat = f.Category == "patch" ? "correctif" : (f.Category == "software" ? "logiciel" : "réglage");
            Border catPill = Ui.Pill(cat, Ui.Gray);
            catPill.Margin = new Thickness(6, 0, 0, 0);
            line.Children.Add(catPill);
            sp.Children.Add(line);
            sp.Children.Add(Ui.Para(f.Detail, 12, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void DoFix(VulnFinding f)
        {
            if (Services.ReadOnly || f.FixId == null) return;
            if (!string.IsNullOrEmpty(f.FixWarn))
            {
                MessageBoxResult r = MessageBox.Show(f.FixWarn + Loc.S("\n\nContinuer ? Une confirmation Windows (UAC) sera ensuite demandée."),
                    "Desktop App – " + (f.FixLabel ?? Loc.S("Corriger")), MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (r != MessageBoxResult.OK) return;
            }
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            var t = new Thread(delegate()
            {
                bool launched = false;
                try
                {
                    var psi = new ProcessStartInfo(exe, "--harden " + f.FixId) { UseShellExecute = true, Verb = "runas" };
                    using (Process p = Process.Start(psi)) { launched = true; if (p != null) p.WaitForExit(); }
                }
                catch (System.ComponentModel.Win32Exception) { /* UAC refusé */ }
                catch (Exception ex) { Log.Write("Correction " + f.FixId + " : " + ex.Message); }
                if (launched) Application.Current.Dispatcher.Invoke((Action)delegate { Run(); });
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void OpenSetting(string target)
        {
            if (Services.ReadOnly) return;
            var t = new Thread(delegate()
            {
                try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write("Ouverture de " + target + " : " + ex.Message); }
            });
            t.IsBackground = true;
            t.Start();
        }

        public override string Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("findings=" + (findings == null ? -1 : findings.Count) + " summary=" + LastSummary);
            sb.AppendLine("subtitle=" + (subtitle != null ? subtitle.Text : ""));
            if (findings != null) foreach (VulnFinding f in findings) sb.AppendLine("vuln | " + f.Severity + " | " + f.Category + " | " + f.Title + " | fix=" + (f.FixId ?? "-"));
            return sb.ToString();
        }
    }
}
