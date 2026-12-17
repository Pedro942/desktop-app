using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DesktopApp.Cleaning;

namespace DesktopApp
{
    internal enum SigState { Unknown, Signed, Catalog, Unsigned, Invalid }

    /// <summary>What Windows says about a program file's digital signature.</summary>
    internal class SigInfo
    {
        public SigState State;
        public string Publisher;   // who signed it, when known
        public string Detail;      // why the signature is refused
        public bool Trusted { get { return State == SigState.Signed || State == SigState.Catalog; } }

        public string Label
        {
            get
            {
                switch (State)
                {
                    case SigState.Signed: return string.IsNullOrEmpty(Publisher) ? Loc.S("Signé") : Loc.F("Signé · {0}", Publisher);
                    case SigState.Catalog: return "Signé · composant Windows";
                    case SigState.Unsigned: return "Non signé";
                    case SigState.Invalid: return "Signature refusée";
                    default: return "Non vérifié";
                }
            }
        }

        public Color Tint
        {
            get
            {
                switch (State)
                {
                    case SigState.Signed: case SigState.Catalog: return Ui.Green;
                    case SigState.Unsigned: return Ui.Yellow;
                    case SigState.Invalid: return Ui.Red;
                    default: return Ui.Gray;
                }
            }
        }
    }

    /// <summary>Checks Authenticode signatures the way Windows does (embedded signature, then the system catalogs), without going online.</summary>
    internal static class Signature
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CryptCATAdminAcquireContext2(out IntPtr admin, IntPtr subsystem, string hashAlgorithm, IntPtr strongHashPolicy, uint flags);

        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin, IntPtr file, ref uint hashSize, byte[] hash, uint flags);

        [DllImport("wintrust.dll", SetLastError = true)]
        static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr admin, byte[] hash, uint hashSize, uint flags, IntPtr previous);

        [DllImport("wintrust.dll")]
        static extern bool CryptCATAdminReleaseCatalogContext(IntPtr admin, IntPtr info, uint flags);

        [DllImport("wintrust.dll")]
        static extern bool CryptCATAdminReleaseContext(IntPtr admin, uint flags);

        static readonly Dictionary<string, SigInfo> cache = new Dictionary<string, SigInfo>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Signature of a program file. Results are remembered until the file changes.</summary>
        public static SigInfo Check(string path)
        {
            if (string.IsNullOrEmpty(path)) return new SigInfo();
            string key;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return new SigInfo();
                key = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            }
            catch { return new SigInfo(); }
            SigInfo info;
            lock (cache) { if (cache.TryGetValue(key, out info)) return info; }
            try { info = Compute(path); }
            catch { info = new SigInfo(); }
            lock (cache) { cache[key] = info; }
            return info;
        }

        static SigInfo Compute(string path)
        {
            var info = new SigInfo();
            uint hr = (uint)Verify(path);
            if (hr == 0)
            {
                info.State = SigState.Signed;
                info.Publisher = PublisherOf(path);
                return info;
            }
            // No embedded signature (or a file type Windows cannot read one from): Windows components are signed through catalogs.
            if (hr == 0x800B0100 || hr == 0x800B0003 || hr == 0x800B0001)
            {
                info.State = InCatalog(path) ? SigState.Catalog : SigState.Unsigned;
                return info;
            }
            info.State = SigState.Invalid;
            info.Publisher = PublisherOf(path);
            switch (hr)
            {
                case 0x80096010: info.Detail = "le fichier a été modifié après sa signature"; break;
                case 0x800B0101: info.Detail = "le certificat de l'éditeur a expiré"; break;
                case 0x800B0109: info.Detail = "l'autorité qui a émis le certificat n'est pas reconnue par Windows"; break;
                case 0x800B010C: info.Detail = "le certificat de l'éditeur a été révoqué"; break;
                case 0x800B0111: info.Detail = "cet éditeur est explicitement refusé sur ce PC"; break;
                case 0x800B0004: info.Detail = "Windows ne fait pas confiance à cette signature"; break;
                default: info.Detail = "signature non valide (code 0x" + hr.ToString("X8") + ")"; break;
            }
            return info;
        }

        static int Verify(string path)
        {
            Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var file = new WINTRUST_FILE_INFO();
            file.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
            file.pcwszFilePath = path;
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            try
            {
                Marshal.StructureToPtr(file, pFile, false);
                var data = new WINTRUST_DATA();
                data.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA));
                data.dwUIChoice = 2;            // no window
                data.fdwRevocationChecks = 0;   // no revocation check
                data.dwUnionChoice = 1;         // a file
                data.pFile = pFile;
                data.dwStateAction = 1;         // verify
                data.dwProvFlags = 0x1000 | 0x10; // answers from the local cache only, no revocation lookup: nothing goes online
                IntPtr none = new IntPtr(-1);
                int hr = WinVerifyTrust(none, ref action, ref data);
                data.dwStateAction = 2;         // release
                WinVerifyTrust(none, ref action, ref data);
                return hr;
            }
            finally
            {
                Marshal.DestroyStructure(pFile, typeof(WINTRUST_FILE_INFO));
                Marshal.FreeHGlobal(pFile);
            }
        }

        static bool InCatalog(string path)
        {
            foreach (string algorithm in new[] { "SHA256", "SHA1" })
            {
                IntPtr admin;
                if (!CryptCATAdminAcquireContext2(out admin, IntPtr.Zero, algorithm, IntPtr.Zero, 0)) continue;
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        IntPtr handle = fs.SafeFileHandle.DangerousGetHandle();
                        uint size = 0;
                        CryptCATAdminCalcHashFromFileHandle2(admin, handle, ref size, null, 0);
                        if (size == 0) continue;
                        var hash = new byte[size];
                        if (!CryptCATAdminCalcHashFromFileHandle2(admin, handle, ref size, hash, 0)) continue;
                        IntPtr found = CryptCATAdminEnumCatalogFromHash(admin, hash, size, 0, IntPtr.Zero);
                        if (found != IntPtr.Zero)
                        {
                            CryptCATAdminReleaseCatalogContext(admin, found, 0);
                            return true;
                        }
                    }
                }
                catch { }
                finally { CryptCATAdminReleaseContext(admin, 0); }
            }
            return false;
        }

        static string PublisherOf(string path)
        {
            try
            {
                X509Certificate cert = X509Certificate.CreateFromSignedFile(path);
                var c2 = new X509Certificate2(cert);
                string name = c2.GetNameInfo(X509NameType.SimpleName, false);
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch { return null; }
        }

        public static string Sha256(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (SHA256 sha = SHA256.Create())
            {
                var sb = new StringBuilder();
                foreach (byte b in sha.ComputeHash(fs)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    /// <summary>A program looked at by the security scan.</summary>
    internal class SecItem
    {
        public string Path, Name, Source, Why;
        public SigInfo Sig;
        public int Level; // 3 signature refused, 2 unsigned in a place anyone can write to, 1 unsigned but installed, 0 signed, -1 trusted by the user
    }

    internal class Protection
    {
        public string Antivirus = "Inconnu", AntivirusDetail = "";
        public bool AntivirusOn;
        public string Firewall = "Inconnu", FirewallDetail = "";
        public bool FirewallOn;
    }

    internal static class SecurityScan
    {
        static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        static readonly string ProgramFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        static bool Under(string path, string folder)
        {
            return !string.IsNullOrEmpty(folder) && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static void Add(Dictionary<string, string> sources, string path, string source)
        {
            if (string.IsNullOrEmpty(path)) return;
            string existing;
            if (sources.TryGetValue(path, out existing))
            {
                if (existing.IndexOf(source, StringComparison.Ordinal) < 0) sources[path] = existing + " · " + source;
            }
            else sources[path] = source;
        }

        /// <summary>Target of a .lnk file. Shell shortcuts must be read on a single-threaded apartment thread.</summary>
        static string ResolveShortcut(string lnk)
        {
            string target = null;
            var t = new Thread(delegate() { target = ShellUtil.ResolveLink(lnk); });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            return t.Join(3000) && !string.IsNullOrEmpty(target) && File.Exists(target) ? target : null;
        }

        /// <summary>Checks the signature of every program that is running, starts with Windows or uses the network.</summary>
        public static List<SecItem> Run()
        {
            var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try { Add(sources, ProcUtil.PathOf(p.Id), "en cours d'exécution"); }
                catch { }
                finally { p.Dispose(); }
            }
            try
            {
                foreach (StartupEntry e in StartupManager.Load())
                {
                    if (!e.Enabled) continue;
                    string program = Booster.CommandPath(e.Command);
                    // A shortcut in the Startup folder: what matters is the program it launches.
                    if (program != null && program.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) program = ResolveShortcut(program);
                    if (program != null && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) Add(sources, program, "au démarrage");
                }
            }
            catch { }
            NetMonitor net = Services.Net;
            if (net != null)
            {
                foreach (NetApp a in net.Snapshot()) Add(sources, a.Path, "connecté au réseau");
            }

            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            var trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AppConfig cfg = Services.Config;
            if (cfg != null && cfg.SecTrusted != null) foreach (string t in cfg.SecTrusted) trusted.Add(t);

            var list = new List<SecItem>();
            foreach (KeyValuePair<string, string> kv in sources)
            {
                var item = new SecItem { Path = kv.Key, Source = kv.Value };
                item.Name = ProcUtil.Describe(kv.Key, System.IO.Path.GetFileNameWithoutExtension(kv.Key));
                item.Sig = Signature.Check(kv.Key);
                Classify(item, trusted, self);
                list.Add(item);
            }
            list.Sort(delegate(SecItem a, SecItem b)
            {
                int c = b.Level.CompareTo(a.Level);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        public static void Classify(SecItem item, HashSet<string> trusted, string self)
        {
            if (item.Sig.Trusted) { item.Level = 0; item.Why = ""; return; }
            if (string.Equals(item.Path, self, StringComparison.OrdinalIgnoreCase))
            {
                item.Level = -1;
                item.Why = Loc.S("Desktop App lui-même, compilé sur ce PC donc non signé");
                return;
            }
            if (trusted.Contains(item.Path))
            {
                item.Level = -1;
                item.Why = Loc.S("Vous faites confiance à ce programme");
                return;
            }
            if (item.Sig.State == SigState.Invalid)
            {
                item.Level = 3;
                item.Why = Loc.S("Signature refusée : ") + item.Sig.Detail;
                return;
            }
            if (item.Sig.State == SigState.Unknown)
            {
                item.Level = 1;
                item.Why = Loc.S("Le fichier n'a pas pu être lu");
                return;
            }
            // Program Files and Windows can only be written with administrator rights; anywhere else, any program can replace the file.
            bool installed = Under(item.Path, Windows) || Under(item.Path, ProgramFiles) || Under(item.Path, ProgramFilesX86);
            item.Level = installed ? 1 : 2;
            item.Why = installed ? Loc.S("Non signé, dans un dossier protégé de Windows") : Loc.S("Non signé, dans un dossier non protégé");
        }

        /// <summary>Antivirus and firewall that Windows Security knows about (read-only).</summary>
        public static Protection ReadProtection()
        {
            var p = new Protection();
            try
            {
                // Windows Security's own record. The state sits in bits 12-15: 1 on, 2 snoozed, 3 expired, 0 off;
                // bits 4-7 are non-zero when the definitions are out of date.
                var rank = new Dictionary<string, int>();
                var stale = new Dictionary<string, bool>();
                using (var s = new ManagementObjectSearcher("root\\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
                using (ManagementObjectCollection found = s.Get())
                {
                    foreach (ManagementBaseObject o in found)
                    {
                        string name = Convert.ToString(o["displayName"]);
                        int state = Convert.ToInt32(o["productState"]);
                        int st = (state >> 12) & 0xF;
                        int r = st == 1 ? 3 : (st == 2 ? 2 : (st == 3 ? 1 : 0));
                        int had;
                        if (!rank.TryGetValue(name, out had) || r > had)
                        {
                            rank[name] = r;
                            stale[name] = ((state >> 4) & 0xF) != 0;
                        }
                        o.Dispose();
                    }
                }
                string best = null;
                foreach (KeyValuePair<string, int> kv in rank)
                {
                    if (best == null || kv.Value > rank[best]
                        || (kv.Value == rank[best] && best.IndexOf("Defender", StringComparison.OrdinalIgnoreCase) >= 0)) best = kv.Key;
                }
                if (best == null)
                {
                    p.Antivirus = Loc.S("Aucun antivirus");
                    p.AntivirusDetail = Loc.S("Windows n'en signale aucun");
                }
                else
                {
                    int r = rank[best];
                    p.AntivirusOn = r == 3;
                    p.Antivirus = best;
                    p.AntivirusDetail = r == 3 ? (stale[best] ? Loc.S("Actif, définitions à mettre à jour") : Loc.S("Actif et à jour"))
                        : (r == 2 ? Loc.S("En pause, d'après Windows") : (r == 1 ? Loc.S("Licence expirée, d'après Windows") : Loc.S("Inactif")));
                    var others = new List<string>();
                    foreach (KeyValuePair<string, int> kv in rank)
                        if (kv.Key != best) others.Add(kv.Key + (kv.Value == 3 ? Loc.S(" actif") : Loc.S(" inactif")));
                    if (others.Count > 0) p.AntivirusDetail += " · " + string.Join(", ", others.ToArray());
                }
            }
            catch (Exception ex) { p.AntivirusDetail = Loc.S("Lecture impossible : ") + ex.Message; }

            try
            {
                var third = new List<string>();
                using (var s = new ManagementObjectSearcher("root\\SecurityCenter2", "SELECT displayName, productState FROM FirewallProduct"))
                using (ManagementObjectCollection found = s.Get())
                {
                    foreach (ManagementBaseObject o in found)
                    {
                        string name = Convert.ToString(o["displayName"]);
                        int state = Convert.ToInt32(o["productState"]);
                        if (((state >> 12) & 0xF) == 1 && !third.Contains(name)) third.Add(name);
                        o.Dispose();
                    }
                }
                bool? windows = Firewall.WindowsFirewallOn();
                p.FirewallOn = third.Count > 0 || windows == true;
                if (third.Count > 0)
                {
                    p.Firewall = string.Join(", ", third.ToArray());
                    p.FirewallDetail = Loc.S("Actif") + (windows == true ? Loc.S(" · pare-feu Windows actif aussi") : Loc.S(" · pare-feu Windows désactivé"));
                }
                else
                {
                    p.Firewall = Loc.S("Pare-feu Windows");
                    p.FirewallDetail = windows == true ? Loc.S("Actif") : (windows == false ? Loc.S("Désactivé") : Loc.S("État inconnu"));
                }
            }
            catch (Exception ex) { p.FirewallDetail = Loc.S("Lecture impossible : ") + ex.Message; }
            return p;
        }
    }

    internal class SecurityPage : HubPage
    {
        /// <summary>One line for the overview; null before the first scan.</summary>
        public static string LastSummary;

        public override string Key { get { return "securite"; } }
        public override string Title { get { return "Sécurité"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Green; } }

        TextBlock subtitle, resultNote;
        StatCard av, fw, last;
        StackPanel list, pills;
        Button scanBtn;
        CheckBox showSigned;
        List<SecItem> items;
        Protection protection;
        bool scanning, loadingProtection;

        public override bool Busy { get { return scanning || loadingProtection; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
            av = new StatCard("", "Antivirus", Ui.Green);
            fw = new StatCard("", "Pare-feu", Ui.Blue);
            last = new StatCard("", "Dernière analyse", Ui.Violet);
            av.Set("…", "Lecture", -1);
            fw.Set("…", "Lecture", -1);
            last.Set("—", "Pas encore lancée", -1);
            foreach (StatCard c in new[] { av, fw, last })
            {
                c.Root.Margin = new Thickness(6, 0, 6, 0);
                stats.Children.Add(c.Root);
            }
            body.Children.Add(stats);

            var res = new StackPanel();
            var head = new DockPanel();
            var toggle = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock tl = Ui.T("Afficher aussi les programmes signés", 12.5, Ui.DimB);
            tl.Margin = new Thickness(0, 0, 10, 0);
            toggle.Children.Add(tl);
            showSigned = Ui.Switch(false);
            showSigned.Click += delegate { Render(); };
            toggle.Children.Add(showSigned);
            DockPanel.SetDock(toggle, Dock.Right);
            head.Children.Add(toggle);
            head.Children.Add(Ui.H2("Signatures des programmes"));
            res.Children.Add(head);
            resultNote = Ui.Para("Une signature prouve qui a publié un programme et qu'il n'a pas été modifié depuis. « Analyser » vérifie celle de tout ce qui "
                + "tourne, se lance au démarrage ou utilise le réseau. Ce n'est pas un antivirus : un programme non signé n'est pas forcément dangereux.", 12.5, Ui.DimB);
            resultNote.Margin = new Thickness(0, 4, 0, 0);
            res.Children.Add(resultNote);
            pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            res.Children.Add(pills);
            list = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            res.Children.Add(list);
            Border card = Ui.Card(res);
            card.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(card);

            scanBtn = Ui.Primary("", "Analyser", Scan);
            return Frame("Qui a publié les programmes de ce PC, et quelle protection est en place.", out subtitle, scanBtn, Ui.Scroll(body));
        }

        public override void Shown()
        {
            if (protection != null || loadingProtection) return;
            loadingProtection = true;
            Ui.Run<Protection>(SecurityScan.ReadProtection, delegate(Protection p)
            {
                loadingProtection = false;
                protection = p ?? new Protection();
                av.Set(protection.Antivirus, protection.AntivirusDetail, -1);
                av.Warn(!protection.AntivirusOn);
                fw.Set(protection.Firewall, protection.FirewallDetail, -1);
                fw.Warn(!protection.FirewallOn);
            });
        }

        public override void Command(string name)
        {
            if (name == "scan") Scan();
            else if (name == "signed") { showSigned.IsChecked = true; Render(); }
        }

        void Scan()
        {
            if (scanning) return;
            scanning = true;
            scanBtn.IsEnabled = false;
            Ui.SetLabel(scanBtn, null, "Analyse…");
            Ui.Run<List<SecItem>>(SecurityScan.Run, delegate(List<SecItem> found)
            {
                scanning = false;
                scanBtn.IsEnabled = true;
                Ui.SetLabel(scanBtn, null, "Analyser à nouveau");
                items = found ?? new List<SecItem>();
                Render();
            });
        }

        void Render()
        {
            if (items == null) return;
            // Copies of one program in several folders (a tool installed per project, say) make a single line.
            var groups = new List<List<SecItem>>();
            var index = new Dictionary<string, List<SecItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (SecItem i in items)
            {
                string key = i.Level + "|" + i.Name + "|" + i.Sig.State + "|" + i.Sig.Publisher;
                List<SecItem> g;
                if (!index.TryGetValue(key, out g))
                {
                    g = new List<SecItem>();
                    index[key] = g;
                    groups.Add(g);
                }
                g.Add(i);
            }
            int signed = 0, unsigned = 0, check = 0, refused = 0, trusted = 0;
            foreach (List<SecItem> g in groups)
            {
                int level = g[0].Level;
                if (level == 0) signed++;
                else if (level == 1) unsigned++;
                else if (level == 2) check++;
                else if (level == 3) refused++;
                else trusted++;
            }
            int alerts = check + refused;
            LastSummary = alerts > 0 ? Fr.Count(alerts, "programme à vérifier", "programmes à vérifier") : "Rien à signaler";
            last.Set(alerts > 0 ? Loc.F("{0} à vérifier", alerts) : Loc.S("Rien à signaler"), Loc.F("{0} à {1}", Fr.Count(items.Count, "fichier contrôlé", "fichiers contrôlés"), DateTime.Now.ToString("HH:mm")), -1);

            pills.Children.Clear();
            pills.Visibility = Visibility.Visible;
            AddPill(Fr.Count(signed, "signé", "signés"), Ui.Green);
            if (refused > 0) AddPill(Fr.Count(refused, "signature refusée", "signatures refusées"), Ui.Red);
            if (check > 0) AddPill(Loc.F("{0} à vérifier", check), Ui.Orange);
            if (unsigned > 0) AddPill(Fr.Count(unsigned, "non signé", "non signés"), Ui.Yellow);
            if (trusted > 0) AddPill(Fr.Count(trusted, "approuvé", "approuvés"), Ui.Blue);

            list.Children.Clear();
            bool all = showSigned.IsChecked == true;
            int shown = 0;
            foreach (List<SecItem> g in groups)
            {
                if (g[0].Level == 0 && !all) continue;
                list.Children.Add(BuildRow(g));
                shown++;
            }
            if (shown == 0)
            {
                TextBlock ok = Ui.T("Tous les programmes contrôlés portent une signature valide.", 12.5, Ui.DimB);
                ok.Margin = new Thickness(12, 6, 12, 8);
                list.Children.Add(ok);
            }
        }

        void AddPill(string text, Color c)
        {
            Border p = Ui.Pill(text, c);
            p.Margin = new Thickness(0, 0, 8, 0);
            pills.Children.Add(p);
        }

        FrameworkElement BuildRow(List<SecItem> group)
        {
            SecItem item = group[0];
            var dock = new DockPanel();

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            if (item.Level > 0)
            {
                Button trust = Ui.Mini("Approuver", delegate { Trust(group); });
                trust.ToolTip = Loc.S("Ne plus signaler ce programme : vous savez d'où il vient.");
                trust.Margin = new Thickness(0, 0, 6, 0);
                buttons.Children.Add(trust);
                Button vt = Ui.Mini("VirusTotal", delegate { OpenVirusTotal(item); });
                vt.ToolTip = Loc.S("Ouvre dans le navigateur la fiche de ce fichier sur VirusTotal, à partir de son empreinte. Le fichier lui-même n'est pas envoyé.");
                vt.Margin = new Thickness(0, 0, 6, 0);
                buttons.Children.Add(vt);
            }
            buttons.Children.Add(Ui.Mini("Emplacement", delegate { if (!Services.ReadOnly) ShellUtil.Reveal(item.Path); }));
            DockPanel.SetDock(buttons, Dock.Right);
            dock.Children.Add(buttons);

            FrameworkElement icon = Ui.AppIcon(item.Path, 24);
            icon.Margin = new Thickness(0, 0, 12, 0);
            dock.Children.Add(icon);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(item.Name, 13.5, Ui.ForeB));
            string tag = item.Level == -1 ? "Approuvé" : (item.Level == 2 ? "À vérifier" : item.Sig.Label);
            Color tint = item.Level == -1 ? Ui.Blue : (item.Level == 2 ? Ui.Orange : item.Sig.Tint);
            Border pill = Ui.Pill(tag, tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            var all = new List<string>();
            foreach (SecItem i in group) all.Add(i.Path);
            TextBlock path = Ui.T(item.Path, 11.5, Ui.DimB);
            path.ToolTip = string.Join("\n", all.ToArray());
            sp.Children.Add(path);
            string why = string.IsNullOrEmpty(item.Why) ? item.Source : item.Why + " · " + item.Source;
            if (group.Count > 1) why += Loc.F(" · {0} exemplaires dans des dossiers différents", group.Count);
            sp.Children.Add(Ui.T(char.ToUpper(why[0]) + why.Substring(1), 11.5, Ui.FaintB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void Trust(List<SecItem> group)
        {
            AppConfig cfg = Services.Config;
            if (cfg == null || Services.ReadOnly) return;
            foreach (SecItem item in group)
            {
                if (!cfg.SecTrusted.Contains(item.Path)) cfg.SecTrusted.Add(item.Path);
                item.Level = -1;
                item.Why = Loc.S("Vous faites confiance à ce programme");
            }
            Services.Save();
            Render();
        }

        void OpenVirusTotal(SecItem item)
        {
            if (Services.ReadOnly) return;
            var t = new Thread(delegate()
            {
                try
                {
                    string hash = Signature.Sha256(item.Path);
                    Process.Start(new ProcessStartInfo("https://www.virustotal.com/gui/file/" + hash) { UseShellExecute = true });
                }
                catch (Exception ex) { Log.Write("VirusTotal : " + ex.Message); }
            });
            t.IsBackground = true;
            t.Start();
        }

        public override string Report()
        {
            var sb = new StringBuilder();
            if (protection != null)
                sb.AppendLine("antivirus=" + protection.Antivirus + " | " + protection.AntivirusDetail + " || firewall=" + protection.Firewall + " | " + protection.FirewallDetail);
            sb.AppendLine("items=" + (items == null ? -1 : items.Count) + " summary=" + LastSummary);
            if (items != null)
                foreach (SecItem i in items) sb.AppendLine("L" + i.Level + " | " + i.Sig.State + " | " + i.Sig.Publisher + " | " + i.Name + " | " + i.Path + " | " + i.Source + " | " + i.Sig.Detail);
            return sb.ToString();
        }
    }
}
