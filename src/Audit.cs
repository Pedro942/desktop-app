using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopApp
{
    internal enum CheckState { Good, Warn, Weak, Unknown }

    /// <summary>One line of the hardening checklist: a fact about how this PC is set up, and where to change it.</summary>
    internal class AuditCheck
    {
        public string Title, Detail;
        public CheckState State = CheckState.Unknown;
        public string Setting;      // a Windows settings page to open, when there is one
        public string SettingLabel;

        public Color Tint
        {
            get
            {
                switch (State)
                {
                    case CheckState.Good: return Ui.Green;
                    case CheckState.Warn: return Ui.Yellow;
                    case CheckState.Weak: return Ui.Orange;
                    default: return Ui.Gray;
                }
            }
        }

        public string Glyph
        {
            get
            {
                switch (State)
                {
                    case CheckState.Good: return "";   // check
                    case CheckState.Warn: return "";   // warning
                    case CheckState.Weak: return "";   // alert
                    default: return "";                // unknown
                }
            }
        }
    }

    /// <summary>A program on this PC that accepts incoming connections (a listening port).</summary>
    internal class Listener
    {
        public string Proto;        // TCP / UDP
        public int Port;
        public bool AllInterfaces;  // bound to 0.0.0.0 / :: (reachable from the network) rather than 127.0.0.1 only
        public bool Ephemeral { get { return Proto == "UDP" && Port >= 49152; } } // short-lived browser / call sockets, not real services
        public string Path, Name;
        public SigInfo Sig = new SigInfo();
        public readonly List<int> Pids = new List<int>();
    }

    /// <summary>
    /// Reads how securely this PC is set up, and what it exposes on the network. Everything here only looks at the
    /// local machine and changes nothing: it is a check-up, not an attack tool. Fixing a point opens the matching
    /// Windows settings page so the user decides.
    /// </summary>
    internal static class Audit
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);

        const int TcpListen = 2;

        /// <summary>Programs listening for incoming connections, grouped by program and port.</summary>
        public static List<Listener> Listeners()
        {
            var map = new Dictionary<string, Listener>(StringComparer.OrdinalIgnoreCase);
            ReadTcp(2, map);   // IPv4
            ReadTcp(23, map);  // IPv6
            ReadUdp(2, map);
            ReadUdp(23, map);

            foreach (Listener l in map.Values)
            {
                if (l.Path != null) { l.Name = ProcUtil.Describe(l.Path, null); l.Sig = Signature.Check(l.Path); }
                else if (l.Name == null) l.Name = Loc.S("Service Windows");
            }
            var list = new List<Listener>(map.Values);
            list.Sort(delegate(Listener a, Listener b)
            {
                if (a.AllInterfaces != b.AllInterfaces) return a.AllInterfaces ? -1 : 1; // network-facing first
                if (a.Port != b.Port) return a.Port.CompareTo(b.Port);                     // well-known ports first
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        static void Record(Dictionary<string, Listener> map, string proto, byte[] addr, int port, int pid)
        {
            bool loopback;
            try { loopback = IPAddress.IsLoopback(new IPAddress(addr)); } catch { loopback = false; }
            bool all = IsAny(addr);
            string path = ProcUtil.PathOf(pid);
            string name = null;
            if (path == null)
            {
                if (pid <= 4) name = Loc.S("Service Windows");
                else { try { using (Process p = Process.GetProcessById(pid)) name = p.ProcessName; } catch { return; } }
            }
            string key = (path != null ? path.ToLowerInvariant() : "nom:" + (name ?? "").ToLowerInvariant()) + "|" + proto + "|" + port;
            Listener l;
            if (!map.TryGetValue(key, out l))
            {
                l = new Listener { Proto = proto, Port = port, Path = path, Name = path == null ? name : null };
                map[key] = l;
            }
            if (!l.Pids.Contains(pid)) l.Pids.Add(pid);
            if (all || !loopback) l.AllInterfaces = true; // reachable from outside this PC
        }

        static bool IsAny(byte[] addr)
        {
            foreach (byte b in addr) if (b != 0) return false;
            return true;
        }

        /// <summary>A plain name for a well-known port, or null.</summary>
        public static string PortName(string proto, int port)
        {
            switch (port)
            {
                case 7: return "Echo";
                case 21: return "Transfert de fichiers (FTP)";
                case 22: return "Accès distant (SSH)";
                case 23: case 2323: case 23023: return "Accès distant en clair (Telnet)";
                case 25: case 465: case 587: return "Envoi de courriel (SMTP)";
                case 53: return "Résolution de noms (DNS)";
                case 67: case 68: return "Attribution d'adresse (DHCP)";
                case 69: return "Transfert simple (TFTP)";
                case 79: return "Finger";
                case 80: case 81: case 8000: case 8008: case 8080: case 8081: case 8088: case 8888: return "Serveur web (HTTP)";
                case 88: return "Authentification (Kerberos)";
                case 110: case 995: return "Courriel (POP3)";
                case 111: case 2049: return "Partage de fichiers (NFS)";
                case 123: return "Horloge réseau (NTP)";
                case 135: return "Appels de procédure Windows (RPC)";
                case 137: case 138: case 139: return "Partage de fichiers hérité (NetBIOS)";
                case 143: case 993: return "Courriel (IMAP)";
                case 161: case 162: return "Supervision (SNMP)";
                case 389: case 636: return "Annuaire (LDAP)";
                case 445: return "Partage de fichiers Windows (SMB)";
                case 500: case 4500: return "VPN (IPsec)";
                case 515: return "Impression (LPD)";
                case 548: return "Partage de fichiers Apple (AFP)";
                case 554: case 8554: return "Flux vidéo (RTSP)";
                case 593: return "RPC sur HTTP";
                case 623: return "Gestion matérielle (IPMI)";
                case 631: return "Impression (IPP)";
                case 873: return "Synchronisation (rsync)";
                case 902: return "VMware";
                case 990: return "Transfert de fichiers sécurisé (FTPS)";
                case 1433: return "Base de données SQL Server";
                case 1521: return "Base de données Oracle";
                case 1723: return "VPN (PPTP)";
                case 1883: case 8883: return "Objets connectés (MQTT)";
                case 1900: return "Découverte d'appareils (SSDP / UPnP)";
                case 1935: return "Flux vidéo (RTMP)";
                case 2082: case 2083: return "Panneau d'hébergement (cPanel)";
                case 2181: return "Coordination (ZooKeeper)";
                case 2375: case 2376: return "Docker";
                case 3000: return "Serveur web de développement";
                case 3128: return "Proxy web (Squid)";
                case 3306: return "Base de données MySQL";
                case 3389: return "Bureau à distance (RDP)";
                case 3478: return "Traversée de NAT (STUN)";
                case 3689: return "Partage iTunes (DAAP)";
                case 3702: return "Découverte d'appareils (WS-Discovery)";
                case 4443: case 8443: case 9443: return "Serveur web sécurisé (HTTPS)";
                case 5000: case 5001: return "Service web / NAS";
                case 5060: return "Téléphonie (SIP)";
                case 5222: case 5269: return "Messagerie (XMPP)";
                case 5353: return "Découverte locale (mDNS / Bonjour)";
                case 5357: return "Partage réseau (WSD)";
                case 5432: return "Base de données PostgreSQL";
                case 5555: return "Débogage Android (ADB)";
                case 5672: return "File de messages (AMQP)";
                case 5683: return "Objets connectés (CoAP)";
                case 5800: case 5900: case 5901: return "Bureau à distance (VNC)";
                case 5984: return "Base de données CouchDB";
                case 5985: case 5986: case 47001: return "Administration à distance (WinRM)";
                case 6379: return "Base de données Redis";
                case 6667: return "Discussion (IRC)";
                case 7547: return "Gestion à distance box FAI (TR-069)";
                case 8009: return "Diffusion (Chromecast)";
                case 8060: return "Télécommande (Roku)";
                case 8086: return "Base de données InfluxDB";
                case 8096: return "Médiathèque (Jellyfin / Emby)";
                case 8123: return "Domotique (Home Assistant)";
                case 8291: case 8728: case 8729: return "Routeur MikroTik";
                case 9000: case 9090: return "Service web / tableau de bord";
                case 9100: return "Impression brute (RAW / JetDirect)";
                case 9200: return "Recherche (Elasticsearch)";
                case 11211: return "Cache (Memcached)";
                case 25565: return "Serveur Minecraft";
                case 27017: return "Base de données MongoDB";
                case 32400: return "Médiathèque (Plex)";
                case 37777: return "Caméra Dahua";
                case 443: return "Serveur web sécurisé (HTTPS)";
                case 49152: case 49153: case 49154: return "Service dynamique (UPnP / RPC)";
                case 51413: return "Partage (BitTorrent)";
                case 62078: return "Synchronisation iPhone";
                default: return null;
            }
        }

        static void ReadTcp(int family, Dictionary<string, Listener> map)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 5, 0); // TCP_TABLE_OWNER_PID_ALL
            if (size <= 0) return;
            IntPtr buffer = Marshal.AllocHGlobal(size + 4096);
            try
            {
                size += 4096;
                if (GetExtendedTcpTable(buffer, ref size, false, family, 5, 0) != 0) return;
                int count = Marshal.ReadInt32(buffer);
                int rowSize = family == 2 ? 24 : 56;
                int addrLen = family == 2 ? 4 : 16;
                int portOff = family == 2 ? 8 : 20;
                int stateOff = family == 2 ? 0 : 48;
                int pidOff = family == 2 ? 20 : 52;
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = IntPtr.Add(buffer, 4 + i * rowSize);
                    if (Marshal.ReadInt32(row, stateOff) != TcpListen) continue;
                    var addr = new byte[addrLen];
                    Marshal.Copy(IntPtr.Add(row, family == 2 ? 4 : 0), addr, 0, addrLen);
                    int port = (Marshal.ReadByte(row, portOff) << 8) | Marshal.ReadByte(row, portOff + 1);
                    int pid = Marshal.ReadInt32(row, pidOff);
                    Record(map, "TCP", addr, port, pid);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        static void ReadUdp(int family, Dictionary<string, Listener> map)
        {
            int size = 0;
            GetExtendedUdpTable(IntPtr.Zero, ref size, false, family, 1, 0); // UDP_TABLE_OWNER_PID
            if (size <= 0) return;
            IntPtr buffer = Marshal.AllocHGlobal(size + 4096);
            try
            {
                size += 4096;
                if (GetExtendedUdpTable(buffer, ref size, false, family, 1, 0) != 0) return;
                int count = Marshal.ReadInt32(buffer);
                int rowSize = family == 2 ? 12 : 28;
                int addrLen = family == 2 ? 4 : 16;
                int portOff = family == 2 ? 4 : 20;
                int pidOff = family == 2 ? 8 : 24;
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = IntPtr.Add(buffer, 4 + i * rowSize);
                    var addr = new byte[addrLen];
                    Marshal.Copy(IntPtr.Add(row, 0), addr, 0, addrLen);
                    int port = (Marshal.ReadByte(row, portOff) << 8) | Marshal.ReadByte(row, portOff + 1);
                    int pid = Marshal.ReadInt32(row, pidOff);
                    Record(map, "UDP", addr, port, pid);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // ------------------------------------------------------------------ hardening checklist

        public static int? HklmDword(string path, string name)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey(path))
                {
                    if (k == null) return null;
                    object v = k.GetValue(name);
                    return v is int ? (int?)(int)v : null;
                }
            }
            catch { return null; }
        }

        public static List<AuditCheck> Checklist()
        {
            var list = new List<AuditCheck>();
            Protection p = SecurityScan.ReadProtection();

            var av = new AuditCheck { Title = "Antivirus", Setting = "windowsdefender://threat/", SettingLabel = "Sécurité Windows" };
            av.State = p.AntivirusOn ? CheckState.Good : CheckState.Weak;
            av.Detail = p.Antivirus + " · " + p.AntivirusDetail;
            list.Add(av);

            var fw = new AuditCheck { Title = "Pare-feu", Setting = "ms-settings:windowsdefender", SettingLabel = "Ouvrir" };
            fw.State = p.FirewallOn ? CheckState.Good : CheckState.Weak;
            fw.Detail = p.Firewall + " · " + p.FirewallDetail;
            list.Add(fw);

            var uac = new AuditCheck { Title = "Contrôle de compte d'utilisateur (UAC)", Setting = "UserAccountControlSettings.exe", SettingLabel = "Régler" };
            int? lua = HklmDword(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA");
            int? consent = HklmDword(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin");
            if (lua == 0) { uac.State = CheckState.Weak; uac.Detail = "Désactivé : les programmes obtiennent les droits administrateur sans vous le demander."; }
            else if (consent == 0) { uac.State = CheckState.Warn; uac.Detail = "Activé, mais sans demande de confirmation (élévation silencieuse)."; }
            else if (lua == 1) { uac.State = CheckState.Good; uac.Detail = "Activé : une confirmation est demandée avant qu'un programme obtienne les droits administrateur."; }
            else uac.Detail = "État indéterminé.";
            list.Add(uac);

            var rdp = new AuditCheck { Title = "Bureau à distance", Setting = "ms-settings:remotedesktop", SettingLabel = "Ouvrir" };
            int? deny = HklmDword(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections");
            if (deny == 0)
            {
                int? nla = HklmDword(@"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp", "UserAuthentication");
                rdp.State = nla == 1 ? CheckState.Warn : CheckState.Weak;
                rdp.Detail = Loc.S("Activé : ce PC peut être piloté à distance.") + (nla == 1 ? Loc.S(" Authentification réseau exigée.") : Loc.S(" Sans authentification réseau préalable."));
            }
            else { rdp.State = CheckState.Good; rdp.Detail = "Désactivé : personne ne peut prendre la main sur ce PC à distance par ce biais."; }
            list.Add(rdp);

            var smb = new AuditCheck { Title = "Partage de fichiers SMBv1", Setting = "ms-settings:optionalfeatures", SettingLabel = "Fonctionnalités" };
            int? smbStart = HklmDword(@"SYSTEM\CurrentControlSet\Services\mrxsmb10", "Start");
            int? smb1 = HklmDword(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1");
            if (smbStart == 4 || smb1 == 0) { smb.State = CheckState.Good; smb.Detail = "Désactivé. C'est le vieux protocole de partage, visé par d'anciennes attaques (WannaCry)."; }
            else if (smbStart.HasValue || smb1.HasValue) { smb.State = CheckState.Weak; smb.Detail = "Activé : ce protocole ancien et vulnérable devrait être désactivé s'il n'est pas nécessaire."; }
            else { smb.State = CheckState.Good; smb.Detail = "Composant absent (désactivé par défaut sous Windows 11)."; }
            list.Add(smb);

            list.Add(GuestCheck());
            list.Add(UpdateCheck());
            list.Add(BitLockerCheck());
            list.Add(HostsCheck());
            list.Add(DnsCheck());
            return list;
        }

        static AuditCheck GuestCheck()
        {
            var c = new AuditCheck { Title = "Compte Invité", Setting = "ms-settings:otherusers", SettingLabel = "Comptes" };
            try
            {
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, Disabled, SID FROM Win32_UserAccount WHERE LocalAccount=True"))
                using (ManagementObjectCollection found = s.Get())
                {
                    bool? guestDisabled = null;
                    foreach (ManagementBaseObject o in found)
                    {
                        string sid = Convert.ToString(o["SID"]);
                        if (sid != null && sid.EndsWith("-501"))
                            guestDisabled = o["Disabled"] is bool && (bool)o["Disabled"];
                        o.Dispose();
                    }
                    if (guestDisabled == true) { c.State = CheckState.Good; c.Detail = "Désactivé, comme il se doit."; }
                    else if (guestDisabled == false) { c.State = CheckState.Weak; c.Detail = "Activé : un accès sans mot de passe à ce PC. À désactiver."; }
                    else { c.State = CheckState.Good; c.Detail = "Aucun compte Invité actif."; }
                }
            }
            catch (Exception ex) { c.Detail = Loc.S("Lecture impossible : ") + ex.Message; }
            return c;
        }

        static AuditCheck UpdateCheck()
        {
            var c = new AuditCheck { Title = "Mises à jour de Windows", Setting = "ms-settings:windowsupdate", SettingLabel = "Ouvrir" };
            DateTime when = LastUpdateDate();
            if (when > new DateTime(2000, 1, 1))
            {
                int days = (int)(DateTime.Now - when).TotalDays;
                c.State = days <= 45 ? CheckState.Good : (days <= 120 ? CheckState.Warn : CheckState.Weak);
                c.Detail = Loc.F("Dernière mise à jour installée le {0} (il y a {1}).", Fr.Date(when), Fr.Count(Math.Max(0, days), "jour", "jours"));
            }
            else c.Detail = "Date de la dernière mise à jour inconnue. Ouvrez Windows Update pour vérifier.";
            return c;
        }

        /// <summary>Most recent successful Windows update, via the Update agent, then the registry, then installed hotfixes.</summary>
        static DateTime LastUpdateDate()
        {
            try
            {
                Type t = Type.GetTypeFromProgID("Microsoft.Update.AutoUpdate");
                if (t != null)
                {
                    dynamic au = Activator.CreateInstance(t);
                    DateTime d = (DateTime)au.Results.LastInstallationSuccessDate;
                    if (d > new DateTime(2000, 1, 1)) return d.ToLocalTime();
                }
            }
            catch { }
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\Results\Install"))
                {
                    string last = k == null ? null : k.GetValue("LastSuccessTime") as string;
                    DateTime when;
                    if (last != null && DateTime.TryParse(last, null, System.Globalization.DateTimeStyles.AssumeUniversal, out when)) return when.ToLocalTime();
                }
            }
            catch { }
            try
            {
                DateTime best = DateTime.MinValue;
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT InstalledOn FROM Win32_QuickFixEngineering"))
                using (ManagementObjectCollection found = s.Get())
                {
                    foreach (ManagementBaseObject o in found)
                    {
                        DateTime d;
                        string raw = Convert.ToString(o["InstalledOn"]);
                        if (DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)
                            || DateTime.TryParse(raw, out d))
                            if (d > best) best = d;
                        o.Dispose();
                    }
                }
                return best;
            }
            catch { return DateTime.MinValue; }
        }

        static AuditCheck HostsCheck()
        {
            var c = new AuditCheck { Title = "Fichier hosts", Setting = null };
            HostsInfo h = BrowserAudit.Hosts();
            if (h.Redirects > 0)
            {
                c.State = CheckState.Weak;
                c.Detail = Fr.Count(h.Redirects, "redirection de nom de domaine vers une autre adresse", "redirections de noms de domaine vers d'autres adresses")
                    + Loc.F(" (par ex. « {0} ») : à vérifier, c'est parfois le signe d'un logiciel indésirable.", h.RedirectLines[0]);
            }
            else if (h.Blocking > 0) { c.State = CheckState.Good; c.Detail = Fr.Count(h.Blocking, "domaine bloqué", "domaines bloqués") + Loc.S(" dans le fichier hosts (blocage de publicité/pistage), aucune redirection suspecte."); }
            else { c.State = CheckState.Good; c.Detail = "Fichier hosts standard, sans redirection ajoutée."; }
            return c;
        }

        static AuditCheck DnsCheck()
        {
            var c = new AuditCheck { Title = "Serveurs DNS", Setting = "ms-settings:network", SettingLabel = "Réseau" };
            List<string> dns = BrowserAudit.DnsServers();
            if (dns.Count == 0) { c.State = CheckState.Unknown; c.Detail = "Serveurs DNS indéterminés."; return c; }
            var parts = new List<string>();
            foreach (string ip in dns) { string name = BrowserAudit.DnsName(ip); parts.Add(ip + (name != null ? " (" + name + ")" : "")); }
            c.State = CheckState.Good;
            c.Detail = Loc.F("Résolution des noms par {0}. Vérifiez que ce sont bien ceux que vous attendez (votre box ou un DNS connu).", string.Join(", ", parts.ToArray()));
            return c;
        }

        static AuditCheck BitLockerCheck()
        {
            var c = new AuditCheck { Title = "Chiffrement du disque système", Setting = "ms-settings:deviceencryption", SettingLabel = "Ouvrir" };
            try
            {
                string sys = (Environment.GetFolderPath(Environment.SpecialFolder.Windows) ?? "C:").Substring(0, 2);
                using (var s = new ManagementObjectSearcher("root\\CIMV2\\Security\\MicrosoftVolumeEncryption",
                    "SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume"))
                using (ManagementObjectCollection found = s.Get())
                {
                    int? status = null;
                    foreach (ManagementBaseObject o in found)
                    {
                        string letter = Convert.ToString(o["DriveLetter"]);
                        if (string.Equals(letter, sys, StringComparison.OrdinalIgnoreCase))
                            status = Convert.ToInt32(o["ProtectionStatus"]);
                        o.Dispose();
                    }
                    if (status == 1) { c.State = CheckState.Good; c.Detail = Loc.F("Le disque {0} est chiffré : vos données restent illisibles si le PC est volé.", sys); }
                    else if (status == 0) { c.State = CheckState.Warn; c.Detail = Loc.F("Le disque {0} n'est pas chiffré.", sys); }
                    else { c.Detail = Loc.F("État indéterminé pour le disque {0}.", sys); }
                }
            }
            catch
            {
                c.State = CheckState.Unknown;
                c.Detail = "La lecture du chiffrement demande les droits administrateur.";
            }
            return c;
        }
    }

    internal class AuditPage : HubPage
    {
        /// <summary>One line for the overview; null before the first check-up.</summary>
        public static string LastSummary;

        public override string Key { get { return "audit"; } }
        public override string Title { get { return "Audit"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Cyan; } }

        TextBlock subtitle, listenNote, extNote;
        StackPanel pills, checkList, listenList, extList;
        Button runBtn;
        List<AuditCheck> checks;
        List<Listener> listeners;
        List<BrowserExt> extensions;
        bool working;

        public override bool Busy { get { return working; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            var checksCard = new StackPanel();
            checksCard.Children.Add(Ui.H2("Configuration de sécurité de ce PC"));
            checksCard.Children.Add(Ui.Para("Un état des lieux en lecture seule : rien n'est modifié ici. Chaque point qui mérite attention renvoie au réglage Windows "
                + "correspondant, où vous décidez.", 12.5, Ui.DimB));
            pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            checksCard.Children.Add(pills);
            checkList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            checkList.Children.Add(Pad(Ui.T("Lancez la vérification pour voir l'état de ce PC.", 12.5, Ui.DimB)));
            checksCard.Children.Add(checkList);
            body.Children.Add(Ui.Card(checksCard));

            var listenCard = new StackPanel();
            listenCard.Children.Add(Ui.H2("Ports à l'écoute"));
            listenNote = Ui.Para("Les programmes de ce PC qui acceptent des connexions entrantes. Ceux ouverts à « toutes les interfaces » sont joignables "
                + "depuis votre réseau ; ceux en « local » ne le sont que depuis ce PC.", 12.5, Ui.DimB);
            listenCard.Children.Add(listenNote);
            listenList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            listenCard.Children.Add(listenList);
            Border lc = Ui.Card(listenCard);
            lc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(lc);

            var extCard = new StackPanel();
            extCard.Children.Add(Ui.H2("Extensions de navigateur"));
            extNote = Ui.Para("Les extensions installées dans vos navigateurs. Celles qui peuvent lire ou modifier toutes les pages (surlignées) ont beaucoup de pouvoir : ne gardez que celles en qui vous avez confiance.", 12.5, Ui.DimB);
            extCard.Children.Add(extNote);
            extList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            extCard.Children.Add(extList);
            Border ec = Ui.Card(extCard);
            ec.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(ec);

            runBtn = Ui.Primary("", "Lancer la vérification", Run);
            return Frame("Un check-up de sécurité de votre propre machine.", out subtitle, runBtn, Ui.Scroll(body));
        }

        static FrameworkElement Pad(FrameworkElement e)
        {
            e.Margin = new Thickness(12, 6, 12, 8);
            return e;
        }

        public override void Shown()
        {
            if (checks == null && !working) Run();
        }

        public override void Command(string name)
        {
            if (name == "scan") Run();
        }

        void Run()
        {
            if (working) return;
            working = true;
            runBtn.IsEnabled = false;
            Ui.SetLabel(runBtn, null, "Vérification…");
            List<Listener> found = null;
            List<BrowserExt> exts = null;
            Ui.Run<List<AuditCheck>>(delegate
            {
                List<AuditCheck> c = Audit.Checklist();
                try { found = Audit.Listeners(); } catch { found = new List<Listener>(); }
                try { exts = BrowserAudit.Extensions(); } catch { exts = new List<BrowserExt>(); }
                return c;
            }, delegate(List<AuditCheck> c)
            {
                working = false;
                runBtn.IsEnabled = true;
                Ui.SetLabel(runBtn, null, "Vérifier à nouveau");
                checks = c ?? new List<AuditCheck>();
                listeners = found ?? new List<Listener>();
                extensions = exts ?? new List<BrowserExt>();
                RenderChecks();
                RenderListeners();
                RenderExtensions();
            });
        }

        void RenderChecks()
        {
            int good = 0, attn = 0;
            foreach (AuditCheck c in checks) { if (c.State == CheckState.Good) good++; else if (c.State == CheckState.Warn || c.State == CheckState.Weak) attn++; }
            LastSummary = attn > 0 ? Fr.Count(attn, "point à regarder", "points à regarder") : Loc.S("Configuration saine");
            subtitle.Text = attn > 0
                ? Loc.F("{0} points sains, {1}.", good, Fr.Count(attn, "à regarder", "à regarder"))
                : Loc.F("Les {0} points vérifiés sont au vert.", good);

            pills.Children.Clear();
            pills.Visibility = Visibility.Visible;
            AddPill(Loc.F("{0} au vert", good), Ui.Green);
            if (attn > 0) AddPill(Loc.F("{0} à regarder", attn), Ui.Orange);

            checkList.Children.Clear();
            foreach (AuditCheck c in checks) checkList.Children.Add(BuildCheck(c));
        }

        void AddPill(string text, Color c)
        {
            Border p = Ui.Pill(text, c);
            p.Margin = new Thickness(0, 0, 8, 0);
            pills.Children.Add(p);
        }

        FrameworkElement BuildCheck(AuditCheck c)
        {
            var dock = new DockPanel();

            if (c.Setting != null)
            {
                Button open = Ui.Mini(c.SettingLabel ?? "Ouvrir", delegate { OpenSetting(c.Setting); });
                open.Margin = new Thickness(12, 0, 0, 0);
                open.ToolTip = Loc.S("Ouvre le réglage Windows correspondant.");
                DockPanel.SetDock(open, Dock.Right);
                dock.Children.Add(open);
            }

            Border badge = Ui.Badge(c.Glyph, c.Tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(c.Title, 13.5, Ui.ForeB, FontWeights.SemiBold));
            string tag = c.State == CheckState.Good ? "OK" : (c.State == CheckState.Warn ? "À regarder" : (c.State == CheckState.Weak ? "À corriger" : "Inconnu"));
            Border pill = Ui.Pill(tag, c.Tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            sp.Children.Add(Ui.Para(c.Detail, 12, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void RenderListeners()
        {
            listenList.Children.Clear();
            if (listeners.Count == 0)
            {
                listenList.Children.Add(Pad(Ui.T("Aucun port à l'écoute détecté.", 12.5, Ui.DimB)));
                return;
            }
            int exposed = 0, ephemeral = 0, shown = 0;
            foreach (Listener l in listeners)
            {
                if (l.Ephemeral) { ephemeral++; continue; }
                if (l.AllInterfaces) exposed++;
            }
            listenNote.Text = Fr.Count(listeners.Count - ephemeral, "port à l'écoute", "ports à l'écoute") + " · "
                + (exposed > 0 ? Fr.Count(exposed, "ouvert au réseau", "ouverts au réseau") : "aucun ouvert au réseau") + ". "
                + Loc.S("Un port ouvert n'est pas un défaut en soi ; regardez surtout ceux de programmes que vous ne reconnaissez pas.");
            foreach (Listener l in listeners)
            {
                if (l.Ephemeral) continue; // transient browser / call sockets are left out of the list
                listenList.Children.Add(BuildListener(l));
                shown++;
            }
            if (shown == 0) listenList.Children.Add(Pad(Ui.T("Aucun port à l'écoute durable.", 12.5, Ui.DimB)));
            if (ephemeral > 0)
            {
                TextBlock note = Ui.T(Loc.F("+ {0} (navigateurs, visioconférence).", Fr.Count(ephemeral, "socket UDP éphémère masqué", "sockets UDP éphémères masqués")), 11.5, Ui.FaintB);
                note.Margin = new Thickness(12, 8, 12, 4);
                listenList.Children.Add(note);
            }
        }

        FrameworkElement BuildListener(Listener l)
        {
            var dock = new DockPanel();

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            right.Children.Add(Ui.T(l.Proto + " " + l.Port, 13, Ui.ForeB, FontWeights.SemiBold));
            TextBlock scope = Ui.T(l.AllInterfaces ? "toutes interfaces" : "local", 11.5, l.AllInterfaces ? Ui.B(Ui.Orange) : Ui.DimB);
            scope.HorizontalAlignment = HorizontalAlignment.Right;
            right.Children.Add(scope);
            DockPanel.SetDock(right, Dock.Right);
            dock.Children.Add(right);

            FrameworkElement icon = l.Path != null ? Ui.AppIcon(l.Path, 24) : (FrameworkElement)Ui.Badge("", Ui.Gray, 24);
            icon.Margin = new Thickness(0, 0, 12, 0);
            dock.Children.Add(icon);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(l.Name, 13.5, Ui.ForeB));
            // Windows hides the program file of protected services (lsass, the spooler, antivirus) from ordinary programs.
            Border pill = l.Path == null ? Ui.Pill("Service protégé", Ui.Gray) : Ui.Pill(l.Sig.Label, l.Sig.Tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            string service = Audit.PortName(l.Proto, l.Port);
            string detail = service != null
                ? service + (l.Path == null ? "" : " · " + l.Path)
                : (l.Path ?? "Composant système protégé");
            TextBlock sub = Ui.T(detail, 11.5, Ui.DimB);
            sub.ToolTip = l.Path;
            sp.Children.Add(sub);
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void RenderExtensions()
        {
            extList.Children.Clear();
            if (extensions.Count == 0)
            {
                extList.Children.Add(Pad(Ui.T("Aucune extension de navigateur trouvée.", 12.5, Ui.DimB)));
                return;
            }
            int risky = 0;
            foreach (BrowserExt e in extensions) if (e.Risky) risky++;
            extNote.Text = Fr.Count(extensions.Count, "extension installée", "extensions installées")
                + (risky > 0 ? " · " + Fr.Count(risky, "aux droits étendus", "aux droits étendus") : "")
                + Loc.S(". Celles qui peuvent lire ou modifier toutes les pages sont surlignées ; retirez celles que vous ne reconnaissez pas depuis votre navigateur.");
            foreach (BrowserExt e in extensions) extList.Children.Add(BuildExt(e));
        }

        FrameworkElement BuildExt(BrowserExt e)
        {
            var dock = new DockPanel();
            Border browser = Ui.Pill(e.Browser, Ui.Blue);
            browser.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(browser, Dock.Right);
            dock.Children.Add(browser);

            Border badge = Ui.Badge("", e.Risky ? Ui.Orange : Ui.Teal, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(e.Name, 13.5, Ui.ForeB));
            if (e.Risky)
            {
                Border pill = Ui.Pill("accès à toutes les pages", Ui.Orange);
                pill.Margin = new Thickness(10, 0, 0, 0);
                line.Children.Add(pill);
            }
            sp.Children.Add(line);
            string perms = e.Permissions.Count > 0 ? "Autorisations : " + string.Join(", ", e.Permissions.GetRange(0, Math.Min(6, e.Permissions.Count)).ToArray()) + (e.Permissions.Count > 6 ? "…" : "") : "Aucune autorisation particulière.";
            TextBlock pt = Ui.T(perms, 11.5, Ui.DimB);
            pt.ToolTip = string.Join("\n", e.Permissions.ToArray()) + "\n\nID : " + e.Id;
            sp.Children.Add(pt);
            dock.Children.Add(sp);
            return Ui.Row(dock);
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
            var sb = new StringBuilder();
            sb.AppendLine("checks=" + (checks == null ? -1 : checks.Count) + " listeners=" + (listeners == null ? -1 : listeners.Count) + " summary=" + LastSummary);
            sb.AppendLine("subtitle=" + subtitle.Text);
            if (checks != null) foreach (AuditCheck c in checks) sb.AppendLine("check | " + c.State + " | " + c.Title + " | " + c.Detail);
            if (listeners != null) foreach (Listener l in listeners) sb.AppendLine("listen | " + l.Proto + " " + l.Port + " | " + (l.AllInterfaces ? "réseau" : "local") + " | " + l.Sig.State + " | " + l.Name + " | " + l.Path);
            return sb.ToString();
        }
    }
}
