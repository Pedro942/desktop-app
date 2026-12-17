using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopApp
{
    internal class BrowserExt
    {
        public string Browser, Id, Name, Version;
        public bool Risky;
        public readonly List<string> Permissions = new List<string>();
    }

    internal class HostsInfo
    {
        public int Blocking;        // entries sent to 0.0.0.0 / 127.0.0.1 (ad-block style)
        public int Redirects;       // entries pointing a name at another real IP (suspicious)
        public readonly List<string> RedirectLines = new List<string>();
    }

    /// <summary>Reads what the browsers have installed and the name-resolution set-up — all local, read-only.</summary>
    internal static class BrowserAudit
    {
        // Permissions that let an extension read or change everything you browse.
        static readonly HashSet<string> RiskyPerms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "<all_urls>", "tabs", "webRequest", "webRequestBlocking", "cookies", "proxy", "debugger",
            "nativeMessaging", "history", "management", "declarativeNetRequest", "scripting", "*://*/*", "http://*/*", "https://*/*"
        };

        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        static string X(string raw)
        {
            string e = Environment.ExpandEnvironmentVariables(raw);
            return e.IndexOf('%') >= 0 ? null : e;
        }

        public static List<BrowserExt> Extensions()
        {
            var list = new List<BrowserExt>();
            Add(list, "Chrome", X(@"%LocalAppData%\Google\Chrome\User Data"));
            Add(list, "Edge", X(@"%LocalAppData%\Microsoft\Edge\User Data"));
            Add(list, "Brave", X(@"%LocalAppData%\BraveSoftware\Brave-Browser\User Data"));
            Add(list, "Vivaldi", X(@"%LocalAppData%\Vivaldi\User Data"));
            Add(list, "Opera", X(@"%AppData%\Opera Software\Opera Stable"));
            list.Sort(delegate(BrowserExt a, BrowserExt b)
            {
                if (a.Risky != b.Risky) return a.Risky ? -1 : 1;
                int c = string.Compare(a.Browser, b.Browser, StringComparison.Ordinal);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        static void Add(List<BrowserExt> list, string browser, string userData)
        {
            if (userData == null || !Directory.Exists(userData)) return;
            var profiles = new List<string>();
            foreach (string dir in Safe(userData))
            {
                string name = Path.GetFileName(dir);
                if (name == "Default" || name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)) profiles.Add(dir);
            }
            if (LooksLikeProfile(userData)) profiles.Add(userData);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string profile in profiles)
            {
                string extRoot = Path.Combine(profile, "Extensions");
                if (!Directory.Exists(extRoot)) continue;
                foreach (string idDir in Safe(extRoot))
                {
                    string id = Path.GetFileName(idDir);
                    if (id.Length != 32) continue; // real extension ids are 32 chars
                    if (!seen.Add(browser + "|" + id)) continue;
                    string verDir = NewestChild(idDir);
                    if (verDir == null) continue;
                    BrowserExt e = ReadManifest(browser, id, verDir);
                    if (e != null) list.Add(e);
                }
            }
        }

        static bool LooksLikeProfile(string dir) { return Directory.Exists(Path.Combine(dir, "Extensions")) || File.Exists(Path.Combine(dir, "Preferences")); }

        static IEnumerable<string> Safe(string dir)
        {
            try { return Directory.GetDirectories(dir); } catch { return new string[0]; }
        }

        static string NewestChild(string dir)
        {
            string best = null;
            DateTime newest = DateTime.MinValue;
            foreach (string sub in Safe(dir))
            {
                try { DateTime t = Directory.GetLastWriteTimeUtc(sub); if (t >= newest) { newest = t; best = sub; } } catch { }
            }
            return best;
        }

        static BrowserExt ReadManifest(string browser, string id, string verDir)
        {
            try
            {
                string mf = Path.Combine(verDir, "manifest.json");
                if (!File.Exists(mf)) return null;
                var m = Json.DeserializeObject(File.ReadAllText(mf)) as Dictionary<string, object>;
                if (m == null) return null;
                var e = new BrowserExt { Browser = browser, Id = id, Version = Path.GetFileName(verDir) };
                object nameObj; m.TryGetValue("name", out nameObj);
                string name = nameObj as string ?? "";
                if (name.StartsWith("__MSG_")) name = ResolveMessage(verDir, m, name);
                e.Name = string.IsNullOrEmpty(name) ? "Extension " + id.Substring(0, 8) : name;

                CollectPerms(m, "permissions", e);
                CollectPerms(m, "host_permissions", e);
                CollectPerms(m, "optional_permissions", e);
                foreach (string p in e.Permissions) if (RiskyPerms.Contains(p)) { e.Risky = true; break; }
                return e;
            }
            catch { return null; }
        }

        static void CollectPerms(Dictionary<string, object> m, string key, BrowserExt e)
        {
            object arr;
            if (!m.TryGetValue(key, out arr)) return;
            var list = arr as System.Collections.IEnumerable;
            if (list == null) return;
            foreach (object o in list) { string p = o as string; if (!string.IsNullOrEmpty(p) && !e.Permissions.Contains(p)) e.Permissions.Add(p); }
        }

        static string ResolveMessage(string verDir, Dictionary<string, object> m, string placeholder)
        {
            try
            {
                string key = placeholder.Substring(6, placeholder.Length - 8); // __MSG_x__
                object loc; m.TryGetValue("default_locale", out loc);
                var locales = new List<string>();
                if (loc is string) locales.Add((string)loc);
                locales.Add("en"); locales.Add("en_US"); locales.Add("fr");
                foreach (string l in locales)
                {
                    string msgs = Path.Combine(verDir, "_locales", l, "messages.json");
                    if (!File.Exists(msgs)) continue;
                    var d = Json.DeserializeObject(File.ReadAllText(msgs)) as Dictionary<string, object>;
                    if (d == null) continue;
                    object entry;
                    foreach (string k in d.Keys)
                        if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase) && (entry = d[k]) is Dictionary<string, object>)
                        {
                            object msg; ((Dictionary<string, object>)entry).TryGetValue("message", out msg);
                            if (msg is string) return (string)msg;
                        }
                }
            }
            catch { }
            return "";
        }

        // ------------------------------------------------------------------ hosts file

        public static HostsInfo Hosts()
        {
            var info = new HostsInfo();
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
                if (!File.Exists(path)) return info;
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2) continue;
                    string ip = parts[0];
                    // Blocks (0.0.0.0 / loopback) and redirects to a local/LAN address (Docker, dev tooling) are benign;
                    // only a redirect pointing a name at a PUBLIC address is worth flagging.
                    if (ip == "0.0.0.0" || IsLoopbackOrPrivate(ip)) info.Blocking++;
                    else { info.Redirects++; if (info.RedirectLines.Count < 20) info.RedirectLines.Add(line); }
                }
            }
            catch { }
            return info;
        }

        static bool IsLoopbackOrPrivate(string ip)
        {
            IPAddress a;
            if (!IPAddress.TryParse(ip, out a)) return true; // unparseable: don't alarm
            if (IPAddress.IsLoopback(a)) return true;
            byte[] b = a.GetAddressBytes();
            if (b.Length != 4) return true; // IPv6: treat as non-alarming here
            if (b[0] == 10) return true;                                   // 10.0.0.0/8
            if (b[0] == 192 && b[1] == 168) return true;                   // 192.168.0.0/16
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;      // 172.16.0.0/12
            if (b[0] == 169 && b[1] == 254) return true;                   // link-local
            return false;
        }

        // ------------------------------------------------------------------ DNS

        public static List<string> DnsServers()
        {
            var seen = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    foreach (IPAddress a in ni.GetIPProperties().DnsAddresses)
                    {
                        if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = a.ToString();
                        if (!seen.Contains(s)) seen.Add(s);
                    }
                }
            }
            catch { }
            return seen;
        }

        public static string DnsName(string ip)
        {
            switch (ip)
            {
                case "8.8.8.8": case "8.8.4.4": return "Google";
                case "1.1.1.1": case "1.0.0.1": return "Cloudflare";
                case "9.9.9.9": return "Quad9";
                case "208.67.222.222": case "208.67.220.220": return "OpenDNS";
                case "94.140.14.14": case "94.140.15.15": return "AdGuard";
                default: return null;
            }
        }
    }
}
