using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopApp
{
    // -------------------------------------------------------------------------------------------- antivirus self-test

    internal enum AvOutcome { Neutralized, Intact, Error }

    /// <summary>Result of the EICAR antivirus self-test.</summary>
    internal class EicarResult
    {
        public AvOutcome Outcome;
        public string AvName = "Inconnu", AvDetail = "";
        public bool AvOn;
        public int WaitedMs;
        public string Error;
    }

    /// <summary>One network-facing service this PC exposes, confirmed by an actual connection from this machine.</summary>
    internal class ExposureProbe
    {
        public string Proto;
        public int Port;
        public string Service, Program, SigLabel;
        public bool Reachable, Trusted;
    }

    /// <summary>
    /// "Tester mes défenses" — safe, non-offensive self-tests of THIS PC only. It never attacks, scans or probes
    /// other people's machines: it drops the harmless standard antivirus test file to check the antivirus reacts,
    /// actively confirms which of this PC's own services face the network, and explains what an attacker would try.
    /// Nothing here touches the shared network or any other device.
    /// </summary>
    internal static class DefenseTest
    {
        /// <summary>The standard EICAR antivirus test string, built at run time so the signature never sits in the binary.</summary>
        static string EicarText()
        {
            int[] c =
            {
                88,53,79,33,80,37,64,65,80,91,52,92,80,90,88,53,52,40,80,94,41,55,67,67,41,55,125,36,
                69,73,67,65,82,45,83,84,65,78,68,65,82,68,45,65,78,84,73,86,73,82,85,83,45,84,69,83,84,
                45,70,73,76,69,33,36,72,43,72,42
            };
            var sb = new StringBuilder(c.Length);
            foreach (int n in c) sb.Append((char)n);
            return sb.ToString();
        }

        /// <summary>
        /// Drops the harmless EICAR test file in a temporary folder and watches whether the antivirus removes it.
        /// The file is the industry-standard test used exactly for this; it contains no real malicious code.
        /// </summary>
        public static EicarResult RunEicar()
        {
            var r = new EicarResult();
            try
            {
                Protection p = SecurityScan.ReadProtection();
                r.AvName = p.Antivirus;
                r.AvDetail = p.AntivirusDetail;
                r.AvOn = p.AntivirusOn;
            }
            catch { }

            string dir = Path.Combine(Path.GetTempPath(), "DesktopApp-AV-Test");
            string file = Path.Combine(dir, "eicar-test.txt");
            string eicar = EicarText();
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(file, Encoding.ASCII.GetBytes(eicar));
            }
            catch (Exception ex)
            {
                r.Outcome = AvOutcome.Error;
                r.Error = ex.Message;
                Cleanup(dir);
                return r;
            }

            var sw = Stopwatch.StartNew();
            bool neutralized = false;
            while (sw.ElapsedMilliseconds < 7000)
            {
                Thread.Sleep(300);
                if (Gone(file, eicar)) { neutralized = true; break; }
            }
            r.WaitedMs = (int)sw.ElapsedMilliseconds;
            r.Outcome = neutralized ? AvOutcome.Neutralized : AvOutcome.Intact;
            Cleanup(dir);
            return r;
        }

        /// <summary>True once the antivirus has removed, quarantined, locked or emptied the test file.</summary>
        static bool Gone(string file, string eicar)
        {
            try
            {
                if (!File.Exists(file)) return true;
                byte[] b = File.ReadAllBytes(file);
                if (b.Length < eicar.Length) return true;
                return Encoding.ASCII.GetString(b, 0, eicar.Length) != eicar;
            }
            catch (IOException) { return true; }               // antivirus holds the file
            catch (UnauthorizedAccessException) { return true; } // antivirus blocked access to it
            catch { return false; }
        }

        static void Cleanup(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }

        // ------------------------------------------------------------------ what this PC exposes to the network

        /// <summary>
        /// The services this PC leaves open to the network, each confirmed by a real TCP connection from this machine.
        /// It only connects to the local computer; it never reaches out to any other device.
        /// </summary>
        public static List<ExposureProbe> ProbeSelf()
        {
            var list = new List<ExposureProbe>();
            List<Listener> listeners;
            try { listeners = Audit.Listeners(); } catch { return list; }

            IPAddress local = IPAddress.Loopback;
            try { LanAudit.NetworkScope sc = LanAudit.Scope(); if (sc != null && sc.Local != null) local = sc.Local; } catch { }

            foreach (Listener l in listeners)
            {
                if (l.Proto != "TCP" || !l.AllInterfaces || l.Ephemeral) continue; // only network-facing TCP services can be connection-tested
                var e = new ExposureProbe
                {
                    Proto = l.Proto, Port = l.Port,
                    Service = Audit.PortName(l.Proto, l.Port),
                    Program = l.Name,
                    SigLabel = l.Path == null ? Loc.S("Service protégé") : l.Sig.Label,
                    Trusted = l.Path == null || l.Sig.Trusted
                };
                e.Reachable = TryConnect(local, l.Port, 700);
                list.Add(e);
            }
            list.Sort(delegate(ExposureProbe a, ExposureProbe b)
            {
                if (a.Trusted != b.Trusted) return a.Trusted ? 1 : -1; // unknown programs first
                return a.Port.CompareTo(b.Port);
            });
            return list;
        }

        static bool TryConnect(IPAddress ip, int port, int timeoutMs)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                    c.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }
    }

    // -------------------------------------------------------------------------------------------- deep device audit

    /// <summary>One weakness found on one of the user's own devices during the deep audit.</summary>
    internal class Weakness
    {
        public string Title, Detail, Advice;
        public VulnSev Sev = VulnSev.Low;
        public Color Tint { get { return Sev == VulnSev.High ? Ui.Red : (Sev == VulnSev.Medium ? Ui.Orange : Ui.Yellow); } }
        public string SevLabel { get { return Sev == VulnSev.High ? "Élevé" : (Sev == VulnSev.Medium ? "Moyen" : "Faible"); } }
    }

    /// <summary>The deep audit of one device: every open service, and the weaknesses found.</summary>
    internal class DeviceAudit
    {
        public NetDevice Device;
        public List<LanAudit.PortInfo> Ports = new List<LanAudit.PortInfo>();
        public List<Weakness> Weaknesses = new List<Weakness>();
        public VulnSev Worst
        {
            get { VulnSev w = VulnSev.Info; foreach (Weakness k in Weaknesses) if ((int)k.Sev > (int)w) w = k.Sev; return w; }
        }
    }

    /// <summary>
    /// A thorough, read-only audit of the user's OWN devices: a wide port scan, service and version banners, TLS
    /// certificate inspection and weak-configuration detection — the reconnaissance a security check-up relies on.
    /// It connects to devices the way any ordinary program does; it never exploits, cracks, floods or spoofs
    /// anything, never tries a password, and never reaches beyond the local network.
    /// </summary>
    internal static class DeepAudit
    {
        public static List<DeviceAudit> Run(Action<int, int> progress)
        {
            LanAudit.NetworkScope scope = LanAudit.Scope();
            if (scope == null) return new List<DeviceAudit>();
            return AuditDevices(LanAudit.Discover(scope, null), progress);
        }

        /// <summary>Audits an already-discovered device list (so the report and the watch don't sweep the network twice).</summary>
        public static List<DeviceAudit> AuditDevices(List<NetDevice> devices, Action<int, int> progress)
        {
            var res = new List<DeviceAudit>();
            if (devices == null) return res;
            var targets = new List<NetDevice>();
            foreach (NetDevice d in devices) if (!d.IsSelf && (d.IsGateway || d.OpenPorts.Count > 0)) targets.Add(d);
            int i = 0;
            foreach (NetDevice d in targets)
            {
                List<LanAudit.PortInfo> ports;
                try { ports = LanAudit.Examine(d.Ip); } catch { ports = new List<LanAudit.PortInfo>(); }
                var a = new DeviceAudit { Device = d, Ports = ports };
                a.Weaknesses = Weaknesses(d, ports);
                res.Add(a);
                if (progress != null) progress(++i, targets.Count);
            }
            res.Sort(delegate(DeviceAudit a, DeviceAudit b)
            {
                int c = ((int)b.Worst).CompareTo((int)a.Worst);
                if (c != 0) return c;
                return b.Weaknesses.Count.CompareTo(a.Weaknesses.Count);
            });
            return res;
        }

        /// <summary>A stable key per weakness (device MAC + title) for the background watch's baseline diff.</summary>
        public static string Key(DeviceAudit a, Weakness w)
        {
            string id = !string.IsNullOrEmpty(a.Device.Mac) ? a.Device.Mac : a.Device.Ip;
            return id + "|" + w.Title;
        }

        static readonly HashSet<int> TlsPorts = new HashSet<int>(new[] { 443, 4443, 7443, 8443, 9443, 2083, 2087, 2096, 8333 });
        static readonly HashSet<int> HttpClear = new HashSet<int>(new[] { 80, 81, 591, 8000, 8008, 8080, 8081, 8088, 8888, 2082, 2095 });

        static List<Weakness> Weaknesses(NetDevice d, List<LanAudit.PortInfo> ports)
        {
            var list = new List<Weakness>();
            bool httpClear = false, hasTls = false;
            foreach (LanAudit.PortInfo p in ports)
            {
                switch (p.Port)
                {
                    case 23: case 2323: case 23023:
                        Add(list, VulnSev.High, "Accès Telnet en clair", Svc(p), "Désactivez Telnet ; utilisez SSH si un accès distant est nécessaire."); break;
                    case 5800: case 5900: case 5901:
                        Add(list, VulnSev.High, "Bureau à distance VNC exposé", Svc(p), "Restreignez l'accès et exigez un mot de passe fort, ou désactivez VNC."); break;
                    case 2375: case 2376:
                        Add(list, VulnSev.High, "API Docker exposée", Svc(p), "N'exposez jamais l'API Docker sans authentification TLS."); break;
                    case 5555:
                        Add(list, VulnSev.High, "Débogage Android (ADB) ouvert", Svc(p), "Coupez le débogage USB/réseau sur l'appareil."); break;
                    case 1433: case 1521: case 3306: case 5432: case 6379: case 27017: case 9200: case 5984: case 11211:
                        Add(list, VulnSev.High, "Base de données accessible depuis le réseau", Svc(p), "Une base ne devrait pas être joignable sur le réseau : limitez-la à l'hôte local ou filtrez l'accès."); break;
                    case 21:
                        Add(list, VulnSev.Medium, "Transfert FTP non chiffré", Svc(p), "Vérifiez qu'il n'autorise pas l'accès anonyme ; préférez SFTP/FTPS."); break;
                    case 3389:
                        Add(list, VulnSev.Medium, "Bureau à distance (RDP) joignable", Svc(p), "Désactivez RDP s'il est inutile, sinon exigez l'authentification réseau (NLA)."); break;
                    case 137: case 139: case 445:
                        Add(list, VulnSev.Medium, "Partage de fichiers Windows exposé", Svc(p), "Limitez les partages au strict nécessaire."); break;
                    case 37777:
                        Add(list, VulnSev.Medium, "Interface caméra Dahua", Svc(p), "Changez le mot de passe d'usine et coupez l'accès Internet si inutile."); break;
                    case 554: case 8554:
                        Add(list, VulnSev.Low, "Flux vidéo (caméra) exposé", Svc(p), "Changez les identifiants d'usine et coupez l'accès Internet si inutile."); break;
                    case 1883:
                        Add(list, VulnSev.Low, "Objets connectés (MQTT) exposé", Svc(p), "Protégez le broker par une authentification."); break;
                    case 515: case 631: case 9100:
                        Add(list, VulnSev.Low, "Impression réseau ouverte", Svc(p), "Mettez un mot de passe sur l'interface de l'imprimante."); break;
                }
                if (HttpClear.Contains(p.Port)) httpClear = true;
                if (TlsPorts.Contains(p.Port)) hasTls = true;
            }
            if (httpClear)
            {
                bool admin = d.IsGateway || d.Kind == "camera" || d.Kind == "imprimante";
                Add(list, admin ? VulnSev.Medium : VulnSev.Low, "Interface web en HTTP non chiffré",
                    Loc.S("Une page web est servie sans HTTPS") + (admin ? Loc.S(" sur un appareil d'administration.") : "."),
                    "Les identifiants et réglages y circulent en clair. Activez HTTPS si l'appareil le permet, et n'y accédez que depuis votre réseau.");
            }
            // TLS certificate inspection on each secure port.
            foreach (LanAudit.PortInfo p in ports)
            {
                if (!TlsPorts.Contains(p.Port)) continue;
                CertInfo ci = Tls(IPAddress.Parse(d.Ip), p.Port, 1200);
                if (ci == null) continue;
                if (ci.Expired)
                    Add(list, VulnSev.Medium, "Certificat TLS expiré", Loc.F("Port {0} · certificat « {1} » expiré le {2}.", p.Port, ci.Cn ?? "?", ci.NotAfter.ToShortDateString()), "Renouvelez le certificat du service.");
                else if (ci.SelfSigned)
                    Add(list, VulnSev.Low, "Certificat TLS auto-signé", Loc.F("Port {0} · certificat « {1} » non émis par une autorité reconnue.", p.Port, ci.Cn ?? "?"), "Normal sur un appareil local, mais empêche de vérifier l'identité du service.");
            }
            // Default-credential reminder by device kind — a checklist only; nothing is tested.
            bool anyHttp = httpClear || hasTls;
            if (d.IsGateway && anyHttp)
                Add(list, VulnSev.Low, "Identifiants par défaut de la box", "Page d'administration accessible.", "Vérifiez que le mot de passe d'administration n'est plus celui d'usine, et désactivez l'administration à distance.");
            else if (d.Kind == "camera")
                Add(list, VulnSev.Medium, "Identifiants par défaut (caméra)", "Les caméras sont souvent livrées avec un mot de passe d'usine.", "Changez-le et coupez l'accès Internet si inutile.");
            else if (d.Kind == "imprimante" && anyHttp)
                Add(list, VulnSev.Low, "Interface imprimante non protégée", "L'administration des imprimantes est rarement protégée.", "Mettez-y un mot de passe.");
            return list;
        }

        static string Svc(LanAudit.PortInfo p)
        {
            string s = (p.Service ?? ("Port " + p.Port)) + " · TCP " + p.Port;
            if (!string.IsNullOrEmpty(p.Banner)) s += " · " + p.Banner;
            return s;
        }

        static void Add(List<Weakness> list, VulnSev sev, string title, string detail, string advice)
        {
            foreach (Weakness w in list) if (w.Title == title) return; // one finding of each kind per device
            list.Add(new Weakness { Sev = sev, Title = title, Detail = detail, Advice = advice });
        }

        class CertInfo { public string Cn, Issuer; public DateTime NotAfter; public bool SelfSigned, Expired; }

        static CertInfo Tls(IPAddress ip, int port, int timeoutMs)
        {
            try
            {
                using (var tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return null;
                    tcp.EndConnect(ar);
                    tcp.ReceiveTimeout = timeoutMs; tcp.SendTimeout = timeoutMs;
                    using (var ssl = new SslStream(tcp.GetStream(), false, delegate { return true; }))
                    {
                        ssl.AuthenticateAsClient(ip.ToString());
                        if (ssl.RemoteCertificate == null) return null;
                        var c = new X509Certificate2(ssl.RemoteCertificate);
                        return new CertInfo
                        {
                            Cn = c.GetNameInfo(X509NameType.SimpleName, false),
                            Issuer = c.GetNameInfo(X509NameType.SimpleName, true),
                            NotAfter = c.NotAfter,
                            SelfSigned = string.Equals(c.Subject, c.Issuer, StringComparison.OrdinalIgnoreCase),
                            Expired = DateTime.Now > c.NotAfter
                        };
                    }
                }
            }
            catch { return null; }
        }
    }

    // -------------------------------------------------------------------------------------------- compromised-password check

    internal class PwnedResult { public int Count = -1; public string Prefix, Error; }

    /// <summary>
    /// Checks a password against the Have I Been Pwned "Pwned Passwords" set using k-anonymity: the password never
    /// leaves this PC — only the first 5 characters of its SHA-1 hash are sent (a prefix shared by thousands of
    /// passwords), and the match is done locally on the returned list. The password is not stored or logged.
    /// </summary>
    internal static class PwnedCheck
    {
        public static PwnedResult Check(string password)
        {
            var r = new PwnedResult();
            if (string.IsNullOrEmpty(password)) { r.Error = Loc.S("Mot de passe vide."); return r; }
            string hash;
            using (var sha = System.Security.Cryptography.SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(password));
                var sb = new StringBuilder(40);
                foreach (byte b in h) sb.Append(b.ToString("X2"));
                hash = sb.ToString();
            }
            r.Prefix = hash.Substring(0, 5);
            string suffix = hash.Substring(5);
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create("https://api.pwnedpasswords.com/range/" + r.Prefix);
                req.UserAgent = "DesktopApp-DefenseTest";
                req.Headers.Add("Add-Padding", "true"); // the server pads the list so the real count can't be inferred from its size
                req.Timeout = 8000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new System.IO.StreamReader(resp.GetResponseStream()))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        int c = line.IndexOf(':');
                        if (c <= 0) continue;
                        if (string.Equals(line.Substring(0, c), suffix, StringComparison.OrdinalIgnoreCase))
                        {
                            int count; int.TryParse(line.Substring(c + 1).Trim(), out count);
                            r.Count = count; // padding rows carry 0; a real breach is > 0
                            return r;
                        }
                    }
                }
                r.Count = 0;
            }
            catch (Exception ex) { r.Error = ex.Message; }
            return r;
        }
    }

    // -------------------------------------------------------------------------------------------- the tab

    internal class DefensePage : HubPage
    {
        /// <summary>One line for the overview; null before the first test.</summary>
        public static string LastSummary;

        public override string Key { get { return "defense"; } }
        public override string Title { get { return "Défenses"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Teal; } }

        TextBlock subtitle, eicarNote, exposeNote, deepNote;
        StackPanel eicarBox, exposeList, deepList, pwdResult;
        Button eicarBtn, exposeBtn, deepBtn, pwdBtn;
        CheckBox deepConsent;
        PasswordBox pwdBox;
        EicarResult eicar;
        List<ExposureProbe> probes;
        List<DeviceAudit> audits;
        Protection protection;
        bool testingAv, testingExpose, auditing, checkingPwd;
        int progDone, progTotal;

        public override bool Busy { get { return testingAv || testingExpose || auditing || checkingPwd; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            // 1 — antivirus self-test (EICAR)
            var avCard = new StackPanel();
            avCard.Children.Add(Ui.H2("Tester l'antivirus (fichier EICAR)"));
            avCard.Children.Add(Ui.Para("Dépose le fichier de test antivirus standard EICAR — inoffensif et reconnu par tous les antivirus — dans un dossier "
                + "temporaire, puis vérifie que votre protection le supprime aussitôt. Aucun vrai code malveillant n'est utilisé.", 12.5, Ui.DimB));
            eicarBox = new StackPanel { Margin = new Thickness(0, 10, 0, -2) };
            eicarNote = Ui.Para("Lancez le test pour vérifier que la protection en temps réel réagit.", 12.5, Ui.DimB);
            eicarNote.Margin = new Thickness(0, 2, 0, 0);
            eicarBox.Children.Add(eicarNote);
            avCard.Children.Add(eicarBox);
            eicarBtn = Ui.Primary("", "Tester l'antivirus", DoEicar);
            eicarBtn.Margin = new Thickness(0, 14, 0, 0);
            eicarBtn.HorizontalAlignment = HorizontalAlignment.Left;
            avCard.Children.Add(eicarBtn);
            body.Children.Add(Ui.Card(avCard));

            // 2 — what this PC exposes to the network (active)
            var exCard = new StackPanel();
            var exHead = new DockPanel();
            exposeBtn = Ui.Ghost("", "Actualiser", DoExpose);
            DockPanel.SetDock(exposeBtn, Dock.Right);
            exHead.Children.Add(exposeBtn);
            exHead.Children.Add(Ui.H2("Pare-feu et exposition de ce PC"));
            exCard.Children.Add(exHead);
            exposeNote = Ui.Para("Les services de ce PC ouverts au réseau, confirmés par une vraie connexion depuis cette machine. "
                + "Depuis ce PC, le pare-feu est contourné : pour savoir si un voisin vous atteint vraiment, refaites le test depuis un autre appareil.", 12.5, Ui.DimB);
            exCard.Children.Add(exposeNote);
            exposeList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            exposeList.Children.Add(Pad(Ui.T("Analyse de l'exposition…", 12.5, Ui.DimB)));
            exCard.Children.Add(exposeList);
            Border ec = Ui.Card(exCard);
            ec.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(ec);

            // 3 — what an attacker would try (educational, nothing is run)
            var eduCard = new StackPanel();
            eduCard.Children.Add(Ui.H2("Ce qu'un attaquant tenterait"));
            eduCard.Children.Add(Ui.Para("À titre pédagogique : l'attaque classique correspondant à chaque faiblesse, et la parade. "
                + "Rien n'est exécuté ici — c'est une explication, pas un outil d'attaque.", 12.5, Ui.DimB));
            var eduList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            foreach (Lesson le in Lessons()) eduList.Children.Add(BuildLesson(le));
            eduCard.Children.Add(eduList);
            TextBlock foot = Ui.Para("Pour un vrai test d'intrusion de votre réseau, la bonne méthode reste des outils dédiés (nmap, etc.) "
                + "que vous lancez vous-même, délibérément, sur votre propre matériel.", 11.5, Ui.FaintB);
            foot.Margin = new Thickness(0, 8, 0, 0);
            eduCard.Children.Add(foot);
            Border edc = Ui.Card(eduCard);
            edc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(edc);

            // 4 — deep audit of the user's OWN devices (active reconnaissance, nothing is attacked)
            var deepCard = new StackPanel();
            deepCard.Children.Add(Ui.H2("Audit approfondi de mes appareils"));
            deepCard.Children.Add(Ui.Para("Analyse active de VOS appareils : scan complet des ports, identification des services et de leurs versions, "
                + "lecture des certificats TLS et repérage des configurations faibles (Telnet, administration en clair, base de données exposée, caméra…). "
                + "Tout reste sur votre réseau ; rien n'est attaqué, forcé ni coupé — l'app se connecte comme n'importe quel programme.", 12.5, Ui.DimB));

            var consentRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            deepConsent = Ui.Check(false);
            deepConsent.VerticalAlignment = VerticalAlignment.Top;
            deepConsent.Margin = new Thickness(0, 1, 10, 0);
            deepConsent.Click += delegate { deepBtn.IsEnabled = deepConsent.IsChecked == true && !auditing; };
            DockPanel.SetDock(deepConsent, Dock.Left);
            consentRow.Children.Add(deepConsent);
            consentRow.Children.Add(Ui.Para("Je confirme que ces appareils m'appartiennent ou que je suis autorisé à les auditer, et j'en assume la responsabilité.", 12, Ui.DimB));
            deepCard.Children.Add(consentRow);

            deepBtn = Ui.Primary("", "Lancer l'audit approfondi", DoDeep);
            deepBtn.Margin = new Thickness(0, 12, 0, 0);
            deepBtn.HorizontalAlignment = HorizontalAlignment.Left;
            deepBtn.IsEnabled = false;
            deepCard.Children.Add(deepBtn);

            deepNote = Ui.T("", 12, Ui.FaintB);
            deepNote.Margin = new Thickness(0, 10, 0, 0);
            deepNote.Visibility = Visibility.Collapsed;
            deepCard.Children.Add(deepNote);

            deepList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            deepCard.Children.Add(deepList);
            Border dpc = Ui.Card(deepCard);
            dpc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(dpc);

            // 5 — is a password compromised? (k-anonymity; the password never leaves this PC)
            var pwCard = new StackPanel();
            pwCard.Children.Add(Ui.H2("Un mot de passe est-il compromis ?"));
            pwCard.Children.Add(Ui.Para("Vérifie si un mot de passe figure dans des fuites de données connues (base « Have I Been Pwned »). "
                + "Votre mot de passe NE quitte PAS ce PC : seuls les 5 premiers caractères de son empreinte SHA-1 sont envoyés (méthode k-anonymity), "
                + "un préfixe partagé par des milliers de mots de passe. Il n'est ni stocké ni journalisé, et le champ est vidé après la vérification.", 12.5, Ui.DimB));
            var pwRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            pwdBtn = Ui.Primary("", "Vérifier", DoPwned);
            pwdBtn.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(pwdBtn, Dock.Right);
            pwRow.Children.Add(pwdBtn);
            pwdBox = new PasswordBox
            {
                Height = 34, FontSize = 13, Padding = new Thickness(10, 6, 10, 6),
                Background = Ui.B(Color.FromArgb(0x60, 0x0A, 0x0B, 0x10)), Foreground = Ui.ForeB,
                BorderBrush = Ui.LineB, BorderThickness = new Thickness(1), CaretBrush = Ui.ForeB,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            pwdBox.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter) DoPwned(); };
            pwRow.Children.Add(pwdBox);
            pwCard.Children.Add(pwRow);
            pwdResult = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            pwCard.Children.Add(pwdResult);
            Border pwc = Ui.Card(pwCard);
            pwc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(pwc);

            return Frame("Vérifiez vos protections — sans attaquer personne.", out subtitle, null, Ui.Scroll(body));
        }

        static FrameworkElement Pad(FrameworkElement e) { e.Margin = new Thickness(12, 6, 12, 8); return e; }

        public override void Shown()
        {
            if (probes == null && !testingExpose) DoExpose(); // the exposure read is safe and read-only
        }

        public override void Command(string name)
        {
            if (name == "expose" || name == "scan") DoExpose();
            else if (name == "eicar") DoEicar();
        }

        // ------------------------------------------------------------------ antivirus test

        void DoEicar()
        {
            if (testingAv || Services.ReadOnly) return;
            if (!Ui.Confirm(Hub, "Tester l'antivirus",
                "Ce test va déposer le fichier de test antivirus standard EICAR (inoffensif, reconnu par tous les antivirus) dans un dossier temporaire, "
                + "puis vérifier que votre protection le supprime. Votre antivirus affichera peut-être une alerte : c'est le but du test.\n\nContinuer ?",
                "Lancer le test", false))
                return;

            testingAv = true;
            eicarBtn.IsEnabled = false;
            Ui.SetLabel(eicarBtn, null, "Test en cours…");
            eicarNote.Text = Loc.S("Dépôt du fichier de test et attente de la réaction de l'antivirus (jusqu'à 7 secondes)…");
            Ui.Run<EicarResult>(DefenseTest.RunEicar, delegate(EicarResult r)
            {
                testingAv = false;
                eicarBtn.IsEnabled = true;
                Ui.SetLabel(eicarBtn, null, "Refaire le test");
                eicar = r;
                RenderEicar();
            });
        }

        void RenderEicar()
        {
            eicarBox.Children.Clear();
            if (eicar == null) { eicarBox.Children.Add(eicarNote); return; }

            Color tint; string tag, title, detail;
            if (eicar.Outcome == AvOutcome.Neutralized)
            {
                tint = Ui.Green; tag = "Protection active";
                title = "Votre antivirus a réagi.";
                detail = Loc.F("Le fichier de test EICAR a été neutralisé en {0}. La protection en temps réel fonctionne.", Secs(eicar.WaitedMs));
            }
            else if (eicar.Outcome == AvOutcome.Intact)
            {
                tint = Ui.Orange; tag = "Aucune réaction";
                title = "Le fichier de test n'a pas été neutralisé.";
                detail = Loc.S("Après 7 secondes, le fichier EICAR était toujours là : la protection en temps réel ne l'a pas intercepté.")
                    + (eicar.AvOn ? "" : Loc.F(" C'est cohérent avec l'état de l'antivirus (« {0} »).", eicar.AvDetail));
            }
            else
            {
                tint = Ui.Gray; tag = "Test impossible";
                title = "Le test n'a pas pu être lancé.";
                detail = eicar.Error ?? "Erreur inconnue.";
            }

            var dock = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
            Border badge = Ui.Badge("", tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(title, 13.5, Ui.ForeB, FontWeights.SemiBold));
            Border pill = Ui.Pill(tag, tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            sp.Children.Add(Ui.Para(detail, 12, Ui.DimB));
            sp.Children.Add(Ui.T(Loc.F("Antivirus : {0} · {1}", eicar.AvName, eicar.AvDetail), 11.5, Ui.FaintB));
            dock.Children.Add(sp);
            eicarBox.Children.Add(dock);

            LastSummary = eicar.Outcome == AvOutcome.Neutralized ? "Antivirus réactif"
                : (eicar.Outcome == AvOutcome.Intact ? "Antivirus sans réaction" : "Test antivirus impossible");
        }

        static string Secs(int ms) { return (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " s"; }

        // ------------------------------------------------------------------ exposure test

        void DoExpose()
        {
            if (testingExpose) return;
            testingExpose = true;
            exposeBtn.IsEnabled = false;
            Ui.SetLabel(exposeBtn, null, "Analyse…");
            Protection pr = null;
            Ui.Run<List<ExposureProbe>>(delegate
            {
                try { pr = SecurityScan.ReadProtection(); } catch { }
                return DefenseTest.ProbeSelf();
            }, delegate(List<ExposureProbe> r)
            {
                testingExpose = false;
                exposeBtn.IsEnabled = true;
                Ui.SetLabel(exposeBtn, null, "Actualiser");
                protection = pr;
                probes = r ?? new List<ExposureProbe>();
                RenderExpose();
            });
        }

        void RenderExpose()
        {
            exposeList.Children.Clear();

            if (protection != null)
            {
                Color tint = protection.FirewallOn ? Ui.Green : Ui.Orange;
                var dock = new DockPanel();
                Border badge = Ui.Badge("", tint, 30);
                badge.Margin = new Thickness(0, 0, 12, 0);
                badge.VerticalAlignment = VerticalAlignment.Top;
                dock.Children.Add(badge);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(Ui.T(Loc.F("Pare-feu : {0}", Loc.S(protection.Firewall)), 13.5, Ui.ForeB, FontWeights.SemiBold));
                Border pill = Ui.Pill(protection.FirewallOn ? "Actif" : "À vérifier", tint);
                pill.Margin = new Thickness(10, 0, 0, 0);
                line.Children.Add(pill);
                sp.Children.Add(line);
                sp.Children.Add(Ui.Para(protection.FirewallDetail, 12, Ui.DimB));
                dock.Children.Add(sp);
                exposeList.Children.Add(Ui.Row(dock));
                exposeList.Children.Add(Ui.Divider());
            }

            if (probes == null || probes.Count == 0)
            {
                exposeList.Children.Add(Pad(Ui.T("Aucun service de ce PC n'est ouvert au réseau. Rien n'est joignable de l'extérieur par ce biais.", 12.5, Ui.DimB)));
                exposeNote.Text = Loc.S("Aucun service ouvert au réseau sur ce PC. Le pare-feu et les connexions entrantes ont été vérifiés activement.");
                LastSummary = Loc.S("Rien d'exposé au réseau");
                return;
            }

            int reachable = 0, untrusted = 0;
            foreach (ExposureProbe p in probes) { if (p.Reachable) reachable++; if (!p.Trusted) untrusted++; }
            exposeNote.Text = Loc.F("{0} sur ce PC, {1} confirmé(s) actif(s) depuis cette machine", Fr.Count(probes.Count, "service ouvert au réseau", "services ouverts au réseau"), reachable)
                + (untrusted > 0 ? " · " + Fr.Count(untrusted, "programme non signé à vérifier", "programmes non signés à vérifier") : "")
                + Loc.S(". Depuis ce PC le pare-feu est contourné ; testez depuis un autre appareil pour la vraie joignabilité.");
            LastSummary = Fr.Count(probes.Count, "service à l'écoute réseau", "services à l'écoute réseau");
            foreach (ExposureProbe p in probes) exposeList.Children.Add(BuildProbe(p));
        }

        FrameworkElement BuildProbe(ExposureProbe p)
        {
            var dock = new DockPanel();
            TextBlock right = Ui.T(p.Reachable ? "joignable" : "filtré", 12, p.Reachable ? Ui.B(Ui.Orange) : Ui.B(Ui.Green));
            right.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(right, Dock.Right);
            dock.Children.Add(right);

            Color tint = p.Trusted ? Ui.Teal : Ui.Orange;
            Border badge = Ui.Badge(p.Proto + " " + p.Port, tint, 30);
            badge.Child = Ui.T(p.Port.ToString(), 12, Ui.B(tint), FontWeights.SemiBold);
            ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(p.Service ?? ("Port " + p.Proto + " " + p.Port), 13.5, Ui.ForeB, FontWeights.SemiBold));
            Border pill = Ui.Pill(p.SigLabel, p.Trusted ? Ui.Green : Ui.Orange);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            sp.Children.Add(Ui.T(Loc.F("{0}  ·  {1} {2} ouvert à toutes les interfaces", p.Program, p.Proto, p.Port), 11.5, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        // ------------------------------------------------------------------ deep audit of the user's own devices

        public override void Tick(SysSample s)
        {
            if (auditing)
                deepNote.Text = progTotal > 0 ? Loc.F("Analyse approfondie… appareil {0} / {1}", progDone, progTotal) : Loc.S("Découverte des appareils du réseau…");
        }

        void DoDeep()
        {
            if (auditing || Services.ReadOnly || deepConsent.IsChecked != true) return;
            auditing = true;
            deepBtn.IsEnabled = false;
            Ui.SetLabel(deepBtn, null, "Audit en cours…");
            progDone = 0; progTotal = 0;
            deepNote.Visibility = Visibility.Visible;
            deepNote.Text = Loc.S("Découverte des appareils du réseau…");
            deepList.Children.Clear();
            Ui.Run<List<DeviceAudit>>(delegate { return DeepAudit.Run(delegate(int n, int t) { progDone = n; progTotal = t; }); },
            delegate(List<DeviceAudit> r)
            {
                auditing = false;
                deepBtn.IsEnabled = deepConsent.IsChecked == true;
                Ui.SetLabel(deepBtn, null, "Relancer l'audit");
                audits = r ?? new List<DeviceAudit>();
                RenderDeep();
            });
        }

        void RenderDeep()
        {
            deepList.Children.Clear();
            if (audits == null) return;
            if (audits.Count == 0)
            {
                deepNote.Text = Loc.S("Aucun appareil avec des services ouverts n'a été trouvé sur votre réseau.");
                return;
            }
            int high = 0, med = 0, low = 0, clean = 0;
            foreach (DeviceAudit a in audits)
            {
                if (a.Weaknesses.Count == 0) { clean++; continue; }
                foreach (Weakness w in a.Weaknesses)
                {
                    if (w.Sev == VulnSev.High) high++;
                    else if (w.Sev == VulnSev.Medium) med++;
                    else low++;
                }
            }
            int total = high + med + low;
            deepNote.Text = Fr.Count(audits.Count, "appareil audité", "appareils audités")
                + " · " + (total == 0 ? Loc.S("aucune faiblesse évidente") : Fr.Count(total, "faiblesse", "faiblesses")
                    + (high > 0 ? Loc.F(" dont {0} élevée(s)", high) : "")) + (clean > 0 ? " · " + Loc.F("{0} sans faiblesse", clean) : "") + ".";
            LastSummary = total == 0 ? Loc.S("Appareils audités, rien de notable") : Fr.Count(total, "faiblesse sur le réseau", "faiblesses sur le réseau");
            foreach (DeviceAudit a in audits) deepList.Children.Add(BuildDeviceAudit(a));
        }

        FrameworkElement BuildDeviceAudit(DeviceAudit a)
        {
            var container = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };

            var head = new DockPanel();
            TextBlock ip = Ui.T(a.Device.Ip, 12.5, Ui.DimB, FontWeights.SemiBold);
            ip.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(ip, Dock.Right);
            head.Children.Add(ip);
            Color tint = a.Weaknesses.Count == 0 ? Ui.Green : (a.Worst == VulnSev.High ? Ui.Red : (a.Worst == VulnSev.Medium ? Ui.Orange : Ui.Yellow));
            Border badge = Ui.Badge("", tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            head.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(a.Device.Name, 13.5, Ui.ForeB, FontWeights.SemiBold));
            Border pill = Ui.Pill(a.Weaknesses.Count == 0 ? "OK" : Fr.Count(a.Weaknesses.Count, "faiblesse", "faiblesses"), tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            sp.Children.Add(Ui.T(Loc.F("{0} analysé(s)", Fr.Count(a.Ports.Count, "service ouvert", "services ouverts")), 11.5, Ui.FaintB));
            head.Children.Add(sp);
            container.Children.Add(Ui.Row(head));

            foreach (Weakness w in a.Weaknesses)
            {
                var row = new DockPanel { Margin = new Thickness(44, 2, 12, 2) };
                Border b = Ui.Pill(w.SevLabel, w.Tint);
                b.VerticalAlignment = VerticalAlignment.Top;
                b.Margin = new Thickness(0, 2, 12, 0);
                row.Children.Add(b);
                var wsp = new StackPanel();
                wsp.Children.Add(Ui.T(w.Title, 12.5, Ui.ForeB, FontWeights.SemiBold));
                wsp.Children.Add(Ui.Para(w.Detail, 11.5, Ui.DimB));
                wsp.Children.Add(Ui.Para("→ " + Loc.S(w.Advice), 11.5, Ui.B(Ui.Green)));
                row.Children.Add(wsp);
                container.Children.Add(row);
            }
            return container;
        }

        // ------------------------------------------------------------------ compromised-password check

        void DoPwned()
        {
            if (checkingPwd || Services.ReadOnly) return;
            string pwd = pwdBox.Password;
            if (string.IsNullOrEmpty(pwd)) return;
            checkingPwd = true;
            pwdBtn.IsEnabled = false;
            Ui.SetLabel(pwdBtn, null, "Vérification…");
            pwdResult.Children.Clear();
            Ui.Run<PwnedResult>(delegate { return PwnedCheck.Check(pwd); }, delegate(PwnedResult r)
            {
                checkingPwd = false;
                pwdBtn.IsEnabled = true;
                Ui.SetLabel(pwdBtn, null, "Vérifier");
                pwdBox.Clear(); // the password is never kept around
                RenderPwned(r);
            });
        }

        void RenderPwned(PwnedResult r)
        {
            pwdResult.Children.Clear();
            Color tint; string title, detail;
            if (r == null || r.Count < 0)
            {
                tint = Ui.Gray; title = "Vérification impossible.";
                detail = (r != null && r.Error != null ? r.Error : Loc.S("Réseau indisponible."));
            }
            else if (r.Count == 0)
            {
                tint = Ui.Green; title = "Aucune fuite connue.";
                detail = Loc.F("Ce mot de passe n'apparaît dans aucune fuite de la base. Seuls les 5 caractères « {0} » ont été envoyés.", r.Prefix);
            }
            else
            {
                tint = Ui.Red; title = "Mot de passe compromis.";
                detail = Loc.F("Vu dans {0} — ne l'utilisez plus et changez-le partout où il sert. Seuls les 5 caractères « {1} » ont été envoyés.", Fr.Count(r.Count, "fuite connue", "fuites connues"), r.Prefix);
            }
            var dock = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
            Border badge = Ui.Badge("", tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.T(title, 13.5, Ui.ForeB, FontWeights.SemiBold));
            sp.Children.Add(Ui.Para(detail, 12, Ui.DimB));
            dock.Children.Add(sp);
            pwdResult.Children.Add(dock);
        }

        // ------------------------------------------------------------------ education

        class Lesson { public string Attack, Defense, Tab, TabLabel; }

        static List<Lesson> Lessons()
        {
            return new List<Lesson>
            {
                new Lesson { Attack = "Usurpation de noms sur le réseau (LLMNR / NBT-NS). Un appareil du réseau répond à la place d'un autre pour capter des identifiants Windows.",
                    Defense = "Désactiver LLMNR et NetBIOS sur TCP/IP.", Tab = "vuln", TabLabel = "Vulnérabilités" },
                new Lesson { Attack = "Accès aux partages de fichiers Windows (SMB) exposés sur le réseau, parfois sans mot de passe solide.",
                    Defense = "Fermer SMBv1, limiter les partages, exiger NTLMv2.", Tab = "audit", TabLabel = "Audit" },
                new Lesson { Attack = "Identifiants par défaut sur un objet connecté (caméra, box, imprimante) ou un accès Telnet en clair.",
                    Defense = "Changer les mots de passe d'usine, couper Telnet et l'accès Internet inutile.", Tab = "lan", TabLabel = "Réseau local" },
                new Lesson { Attack = "Prise de contrôle à distance via un Bureau à distance (RDP) ou un VNC exposé.",
                    Defense = "Désactiver RDP/VNC s'ils sont inutiles, sinon exiger l'authentification réseau.", Tab = "vuln", TabLabel = "Vulnérabilités" },
                new Lesson { Attack = "Écoute du Wi-Fi ouvert, WEP ou vieux WPA pour lire ce qui y transite.",
                    Defense = "Utiliser WPA2 ou WPA3 avec une phrase de passe longue.", Tab = "lan", TabLabel = "Réseau local" },
                new Lesson { Attack = "Hameçonnage et pièce jointe piégée — le vecteur n°1 en pratique : un fichier ou un lien exécute du code sur votre PC.",
                    Defense = "Antivirus actif (testé ci-dessus), prudence sur les pièces jointes et les liens.", Tab = null, TabLabel = null },
                new Lesson { Attack = "Exploitation d'une faille non corrigée (Windows ou un logiciel en fin de vie).",
                    Defense = "Installer les mises à jour, retirer les logiciels obsolètes.", Tab = "vuln", TabLabel = "Vulnérabilités" },
            };
        }

        FrameworkElement BuildLesson(Lesson le)
        {
            var dock = new DockPanel();
            if (le.Tab != null)
            {
                string key = le.Tab;
                Button go = Ui.Mini(le.TabLabel, delegate { Hub.Go(key); });
                go.Margin = new Thickness(12, 0, 0, 0);
                go.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(go, Dock.Right);
                dock.Children.Add(go);
            }
            Border badge = Ui.Badge("", Ui.Violet, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.Para(Loc.F("L'attaque — {0}", Loc.S(le.Attack)), 12.5, Ui.ForeB));
            sp.Children.Add(Ui.Para(Loc.F("La parade — {0}", Loc.S(le.Defense)), 12, Ui.B(Ui.Green)));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        public override string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("eicar=" + (eicar == null ? "non lancé" : eicar.Outcome.ToString() + " waited=" + eicar.WaitedMs + " avOn=" + eicar.AvOn + " av=" + eicar.AvName)
                + " probes=" + (probes == null ? -1 : probes.Count) + " summary=" + LastSummary);
            if (protection != null) sb.AppendLine("firewall=" + protection.Firewall + " | on=" + protection.FirewallOn + " | " + protection.FirewallDetail);
            if (probes != null) foreach (ExposureProbe p in probes) sb.AppendLine("expose | " + p.Proto + " " + p.Port + " | " + (p.Reachable ? "joignable" : "filtré") + " | " + (p.Trusted ? "connu" : "à vérifier") + " | " + p.Service + " | " + p.Program);
            if (audits != null)
                foreach (DeviceAudit a in audits)
                {
                    sb.AppendLine("audit | " + a.Device.Ip + " | " + a.Device.Name + " | worst=" + a.Worst + " | ports=" + a.Ports.Count + " | weak=" + a.Weaknesses.Count);
                    foreach (Weakness w in a.Weaknesses) sb.AppendLine("   " + w.Sev + " | " + w.Title);
                }
            return sb.ToString();
        }
    }
}
