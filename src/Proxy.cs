using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopApp
{
    // ----------------------------------------------------------------------------------------- model

    /// <summary>One proxy endpoint returned by a provider's API (WebShare and, later, others).</summary>
    internal class ProxyEndpoint
    {
        public string Id, Host, Username, Password, Country, City;
        public int Port;
        public bool Valid;

        public string Flag
        {
            get { return string.IsNullOrEmpty(Country) ? "" : Country.ToUpperInvariant(); }
        }

        /// <summary>A human label: "FR · Paris · 1.2.3.4:8168".</summary>
        public string Label
        {
            get
            {
                var sb = new StringBuilder();
                if (!string.IsNullOrEmpty(Country)) sb.Append(Country.ToUpperInvariant());
                if (!string.IsNullOrEmpty(City)) { if (sb.Length > 0) sb.Append(" · "); sb.Append(City); }
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(Host).Append(":").Append(Port);
                return sb.ToString();
            }
        }
    }

    // ----------------------------------------------------------------------------------------- secret storage (DPAPI)

    /// <summary>
    /// Encrypts secrets (the provider API key, the selected proxy's credentials) at rest with Windows DPAPI, scoped to
    /// the current user. The plaintext never sits in config.json and never leaves this machine. If decryption fails
    /// (config copied to another user/PC) it simply returns empty, so nothing crashes.
    /// </summary>
    internal static class Secret
    {
        static readonly byte[] Entropy = Encoding.ASCII.GetBytes("DesktopApp.Proxy.v1");

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            try
            {
                byte[] b = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(b);
            }
            catch { return ""; }
        }

        public static string Unprotect(string enc)
        {
            if (string.IsNullOrEmpty(enc)) return "";
            try
            {
                byte[] b = ProtectedData.Unprotect(Convert.FromBase64String(enc), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(b);
            }
            catch { return ""; }
        }
    }

    // ----------------------------------------------------------------------------------------- WebShare API

    /// <summary>
    /// Reads the user's own proxy list from the WebShare API (https://proxy.webshare.io/api/v2/proxy/list/).
    /// Only the user's API key is sent, over TLS, to WebShare — nothing else leaves the PC. Read-only: it never
    /// changes anything on the account.
    /// </summary>
    internal static class WebShare
    {
        public static List<ProxyEndpoint> List(string apiKey, out string error)
        {
            error = null;
            var result = new List<ProxyEndpoint>();
            if (string.IsNullOrEmpty(apiKey)) { error = "Clé API vide."; return result; }
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                string url = "https://proxy.webshare.io/api/v2/proxy/list/?mode=direct&page=1&page_size=100";
                int guard = 0;
                while (!string.IsNullOrEmpty(url) && guard++ < 12)
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Timeout = 15000;
                    req.UserAgent = "DesktopApp";
                    req.Headers.Add("Authorization", "Token " + apiKey);
                    string body;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream()))
                        body = sr.ReadToEnd();

                    var root = js.DeserializeObject(body) as Dictionary<string, object>;
                    if (root == null) break;
                    object ro;
                    if (root.TryGetValue("results", out ro) && ro is object[])
                    {
                        foreach (object o in (object[])ro)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            var ep = new ProxyEndpoint
                            {
                                Id = Str(d, "id"),
                                Host = Str(d, "proxy_address", "ip", "address"),
                                Port = IntOf(d, "port"),
                                Username = Str(d, "username"),
                                Password = Str(d, "password"),
                                Country = Str(d, "country_code", "country"),
                                City = Str(d, "city_name", "city"),
                                Valid = BoolOf(d, "valid", true)
                            };
                            if (!string.IsNullOrEmpty(ep.Host) && ep.Port > 0) result.Add(ep);
                        }
                    }
                    url = Str(root, "next");
                }
            }
            catch (WebException wex) { error = Describe(wex); }
            catch (Exception ex) { error = ex.Message; }
            return result;
        }

        static string Describe(WebException wex)
        {
            try
            {
                var r = wex.Response as HttpWebResponse;
                if (r != null)
                {
                    int code = (int)r.StatusCode;
                    if (code == 401 || code == 403) return Loc.F("Clé API refusée ({0}) — vérifiez la clé WebShare.", code);
                    if (code == 429) return "Trop de requêtes (429) — réessayez dans un instant.";
                    return "Erreur WebShare (" + code + ").";
                }
            }
            catch { }
            return Loc.F("Réseau indisponible : {0}", wex.Message);
        }

        static string Str(Dictionary<string, object> d, params string[] keys)
        {
            if (d == null) return null;
            foreach (string k in keys)
            {
                object v;
                if (d.TryGetValue(k, out v) && v != null)
                {
                    string s = v.ToString();
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            return null;
        }

        static int IntOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                int n;
                if (int.TryParse(v.ToString(), out n)) return n;
            }
            return 0;
        }

        static bool BoolOf(Dictionary<string, object> d, string key, bool fallback)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v is bool) return (bool)v;
            return fallback;
        }
    }

    // ----------------------------------------------------------------------------------------- Windows system proxy

    /// <summary>
    /// Sets or clears the Windows per-user system proxy (WinINET). No administrator rights are needed and the change
    /// is fully reversible. Proxy-aware software (browsers and most apps) then routes through it; apps that ignore the
    /// system proxy are not forced through it (that would need a VPN/TUN driver).
    /// </summary>
    internal static class SystemProxy
    {
        const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

        [DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
        const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        const int INTERNET_OPTION_REFRESH = 37;

        public static void Set(string host, int port)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath, true))
            {
                if (k == null) return;
                k.SetValue("ProxyServer", host + ":" + port, RegistryValueKind.String);
                k.SetValue("ProxyOverride", "localhost;127.0.0.1;<local>", RegistryValueKind.String);
                k.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            }
            Flush();
        }

        public static void Clear()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath, true))
            {
                if (k != null) k.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            }
            Flush();
        }

        /// <summary>The proxy currently set at system level, or null if proxying is off. For display only.</summary>
        public static string Current()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath, false))
                {
                    if (k == null) return null;
                    object en = k.GetValue("ProxyEnable", 0);
                    if (Convert.ToInt32(en) != 1) return null;
                    return k.GetValue("ProxyServer") as string;
                }
            }
            catch { return null; }
        }

        static void Flush()
        {
            try
            {
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
            }
            catch { }
        }
    }

    // ----------------------------------------------------------------------------------------- local auth forwarder

    /// <summary>
    /// A tiny local HTTP/HTTPS proxy on 127.0.0.1 that chains to the chosen upstream proxy, adding the upstream's
    /// Basic authentication for every connection. This lets the Windows system proxy use an authenticated WebShare
    /// proxy transparently, without ever storing the credentials in a proxy string. It only listens on loopback, and
    /// it only forwards — it never inspects or stores traffic.
    /// </summary>
    internal class LocalForwarder
    {
        TcpListener listener;
        Thread accept;
        volatile bool running;
        string upHost, authHeader;
        int upPort;
        public int Port { get; private set; }

        public void Start(int localPort, string host, int port, string user, string pass)
        {
            upHost = host;
            upPort = port;
            authHeader = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes((user ?? "") + ":" + (pass ?? "")));
            listener = new TcpListener(IPAddress.Loopback, localPort);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            running = true;
            accept = new Thread(AcceptLoop);
            accept.IsBackground = true;
            accept.Start();
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient client = null;
                try { client = listener.AcceptTcpClient(); }
                catch { if (!running) return; continue; }
                TcpClient c = client;
                ThreadPool.QueueUserWorkItem(delegate { Handle(c); });
            }
        }

        void Handle(TcpClient client)
        {
            TcpClient upstream = null;
            try
            {
                client.NoDelay = true;
                NetworkStream cs = client.GetStream();
                client.ReceiveTimeout = 20000;
                string header = ReadHeaders(cs);
                if (string.IsNullOrEmpty(header)) { client.Close(); return; }

                string[] lines = header.Split(new[] { "\r\n" }, StringSplitOptions.None);
                string[] first = lines[0].Split(' ');
                if (first.Length < 2) { client.Close(); return; }
                string method = first[0];

                upstream = Connect(upHost, upPort, 15000);
                if (upstream == null) { Reply(cs, "502 Bad Gateway"); client.Close(); return; }
                upstream.NoDelay = true;
                NetworkStream us = upstream.GetStream();
                upstream.ReceiveTimeout = 20000;

                if (string.Equals(method, "CONNECT", StringComparison.OrdinalIgnoreCase))
                {
                    string target = first[1];
                    var req = new StringBuilder();
                    req.Append("CONNECT ").Append(target).Append(" HTTP/1.1\r\n");
                    req.Append("Host: ").Append(target).Append("\r\n");
                    req.Append("Proxy-Authorization: ").Append(authHeader).Append("\r\n");
                    req.Append("Proxy-Connection: Keep-Alive\r\n\r\n");
                    Write(us, req.ToString());
                    string up = ReadHeaders(us);
                    if (up.IndexOf(" 200", StringComparison.Ordinal) < 0)
                    {
                        string status = up.Split(new[] { "\r\n" }, StringSplitOptions.None)[0];
                        Reply(cs, string.IsNullOrEmpty(status) ? "502 Bad Gateway" : "502 " + status);
                        client.Close(); upstream.Close(); return;
                    }
                    Reply(cs, "200 Connection established");
                }
                else
                {
                    // Absolute-form request (plain HTTP through a proxy): re-send with upstream auth, force a clean close.
                    var sb = new StringBuilder();
                    sb.Append(lines[0]).Append("\r\n");
                    for (int i = 1; i < lines.Length; i++)
                    {
                        string ln = lines[i];
                        if (ln.Length == 0) break;
                        string low = ln.ToLowerInvariant();
                        if (low.StartsWith("proxy-authorization:") || low.StartsWith("proxy-connection:") || low.StartsWith("connection:")) continue;
                        sb.Append(ln).Append("\r\n");
                    }
                    sb.Append("Proxy-Authorization: ").Append(authHeader).Append("\r\n");
                    sb.Append("Connection: close\r\n\r\n");
                    Write(us, sb.ToString());
                }

                client.ReceiveTimeout = 0;
                upstream.ReceiveTimeout = 0;
                Relay(client, upstream);
            }
            catch
            {
                try { if (client != null) client.Close(); } catch { }
                try { if (upstream != null) upstream.Close(); } catch { }
            }
        }

        static TcpClient Connect(string host, int port, int timeoutMs)
        {
            try
            {
                var c = new TcpClient();
                IAsyncResult ar = c.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) { c.Close(); return null; }
                c.EndConnect(ar);
                return c;
            }
            catch { return null; }
        }

        /// <summary>Reads bytes up to and including the blank line that ends an HTTP header block.</summary>
        static string ReadHeaders(NetworkStream s)
        {
            var buf = new List<byte>(256);
            var one = new byte[1];
            while (buf.Count < 65536)
            {
                int n;
                try { n = s.Read(one, 0, 1); } catch { break; }
                if (n <= 0) break;
                buf.Add(one[0]);
                int c = buf.Count;
                if (c >= 4 && buf[c - 4] == 13 && buf[c - 3] == 10 && buf[c - 2] == 13 && buf[c - 1] == 10) break;
            }
            return Encoding.ASCII.GetString(buf.ToArray());
        }

        static void Write(NetworkStream s, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            s.Write(b, 0, b.Length);
            s.Flush();
        }

        static void Reply(NetworkStream cs, string status)
        {
            try { Write(cs, "HTTP/1.1 " + status + "\r\n\r\n"); } catch { }
        }

        static void Relay(TcpClient a, TcpClient b)
        {
            var t = new Thread(delegate () { Pump(a, b); });
            t.IsBackground = true;
            t.Start();
            Pump(b, a);
            t.Join(4000);
            try { a.Close(); } catch { }
            try { b.Close(); } catch { }
        }

        static void Pump(TcpClient from, TcpClient to)
        {
            try
            {
                NetworkStream fs = from.GetStream();
                NetworkStream ts = to.GetStream();
                var buf = new byte[16384];
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0) { ts.Write(buf, 0, n); ts.Flush(); }
            }
            catch { }
            try { to.Client.Shutdown(SocketShutdown.Send); } catch { }
        }
    }

    // ----------------------------------------------------------------------------------------- orchestrator

    /// <summary>
    /// Turns the chosen proxy on and off for the whole PC: it starts the local auth forwarder and points the Windows
    /// system proxy at it. The proxy is active while Desktop App runs; it re-establishes itself at Windows start-up
    /// (the app auto-starts) and is cleared cleanly when the app exits, so a closed or crashed app never leaves the
    /// connection pointing at a dead relay.
    /// </summary>
    internal static class ProxyEngine
    {
        static readonly object gate = new object();
        static LocalForwarder fwd;

        public static bool Active;
        public static string ActiveLabel;

        public static int LocalPort
        {
            get
            {
                int p = Services.Config != null ? Services.Config.ProxyLocalPort : 0;
                return (p >= 1024 && p <= 65535) ? p : 18080;
            }
        }

        public static bool Enable(ProxyEndpoint ep, out string error)
        {
            error = null;
            if (Services.ReadOnly) { error = "Mode lecture seule."; return false; }
            if (ep == null || string.IsNullOrEmpty(ep.Host) || ep.Port <= 0) { error = "Aucun proxy sélectionné."; return false; }
            lock (gate)
            {
                StopForwarder();
                try
                {
                    fwd = new LocalForwarder();
                    fwd.Start(LocalPort, ep.Host, ep.Port, ep.Username, ep.Password);
                }
                catch (Exception ex) { error = "Relais local : " + ex.Message; fwd = null; return false; }

                try { SystemProxy.Set("127.0.0.1", fwd.Port); }
                catch (Exception ex) { error = Loc.F("Proxy système : {0}", ex.Message); StopForwarder(); return false; }

                Active = true;
                ActiveLabel = ep.Label;
                AppConfig c = Services.Config;
                if (c != null)
                {
                    c.ProxyEnabled = true;
                    c.ProxySelectedId = ep.Id;
                    c.ProxyHost = ep.Host;
                    c.ProxyPort = ep.Port;
                    c.ProxyUserEnc = Secret.Protect(ep.Username);
                    c.ProxyPassEnc = Secret.Protect(ep.Password);
                    c.ProxyLabel = ep.Label;
                    Services.Save();
                }
                Log.Write("Proxy activé : " + ep.Label);
                return true;
            }
        }

        public static void Disable()
        {
            lock (gate)
            {
                try { SystemProxy.Clear(); } catch { }
                StopForwarder();
                Active = false;
                ActiveLabel = null;
                AppConfig c = Services.Config;
                if (c != null && !Services.ReadOnly) { c.ProxyEnabled = false; Services.Save(); }
                Log.Write("Proxy désactivé.");
            }
        }

        /// <summary>Re-applies the saved proxy at start-up if it was left on (also self-heals after a crash).</summary>
        public static void RestoreOnStartup()
        {
            if (Services.ReadOnly) return;
            AppConfig c = Services.Config;
            if (c == null || !c.ProxyEnabled || string.IsNullOrEmpty(c.ProxyHost)) return;
            lock (gate)
            {
                try
                {
                    fwd = new LocalForwarder();
                    fwd.Start(LocalPort, c.ProxyHost, c.ProxyPort, Secret.Unprotect(c.ProxyUserEnc), Secret.Unprotect(c.ProxyPassEnc));
                    SystemProxy.Set("127.0.0.1", fwd.Port);
                    Active = true;
                    ActiveLabel = c.ProxyLabel;
                    Log.Write("Proxy rétabli au démarrage : " + c.ProxyLabel);
                }
                catch (Exception ex) { Log.Write("Proxy au démarrage : " + ex.Message); StopForwarder(); }
            }
        }

        /// <summary>On exit: drop the Windows proxy so a closed app never strands the connection. The saved choice stays, to re-apply next launch.</summary>
        public static void OnAppExit()
        {
            lock (gate)
            {
                if (Active) { try { SystemProxy.Clear(); } catch { } }
                StopForwarder();
                Active = false;
            }
        }

        static void StopForwarder()
        {
            if (fwd != null) { try { fwd.Stop(); } catch { } fwd = null; }
        }
    }

    /// <summary>Reads this PC's public IP three ways: current (what apps see), native (direct), and via a chosen proxy.</summary>
    internal static class PublicIp
    {
        /// <summary>What proxy-aware apps currently egress as — the proxy's IP when the proxy is on, else the real IP.</summary>
        public static string Current(out string error) { return Fetch(WebRequest.GetSystemWebProxy(), out error); }

        /// <summary>The real IP of this machine, measured bypassing the system proxy.</summary>
        public static string Direct(out string error) { return Fetch(null, out error); }

        /// <summary>The exit IP of a specific proxy (works even before it is activated system-wide).</summary>
        public static string Via(string host, int port, string user, string pass, out string error)
        {
            try
            {
                var wp = new WebProxy(host, port);
                if (!string.IsNullOrEmpty(user)) wp.Credentials = new NetworkCredential(user, pass);
                return Fetch(wp, out error);
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        // Backward-compatible alias.
        public static string Get(out string error) { return Current(out error); }

        static string Fetch(IWebProxy proxy, out string error)
        {
            error = null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create("https://api.ipify.org");
                req.Timeout = 7000;
                req.UserAgent = "DesktopApp";
                req.Proxy = proxy; // null = no proxy (direct)
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                    return sr.ReadToEnd().Trim();
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }
    }

    // ----------------------------------------------------------------------------------------- VPN detection

    /// <summary>A VPN client installed on this PC.</summary>
    internal class VpnApp
    {
        public string Name, Publisher, Exe;
        public bool Running;
        public bool CanLaunch { get { return !string.IsNullOrEmpty(Exe) && File.Exists(Exe); } }
    }

    /// <summary>
    /// Detects VPN clients installed on this PC (from the uninstall registry) and whether a VPN tunnel is currently
    /// up (from the network interfaces). It can launch a detected client — the client's own window then handles the
    /// server choice and the connection, which no external app can drive reliably for proprietary VPNs.
    /// </summary>
    internal static class Vpn
    {
        static readonly string[] Vendors =
        {
            "hotspot shield", "nordvpn", "nord vpn", "expressvpn", "express vpn", "protonvpn", "proton vpn",
            "surfshark", "cyberghost", "windscribe", "private internet access", "mullvad", "tunnelbear",
            "ipvanish", "hide.me", "vyprvpn", "atlas vpn", "openvpn", "wireguard", "anyconnect", "forticlient",
            "pulse secure", "globalprotect", "zenmate", "urban vpn", "avg secure vpn", "avast secureline",
            "norton secure vpn", "bitdefender vpn", "kaspersky vpn", "proton vpn", "mozilla vpn", "zerotier"
        };

        public static List<VpnApp> Detect()
        {
            var found = new Dictionary<string, VpnApp>(StringComparer.OrdinalIgnoreCase);
            Scan(RegistryHive.LocalMachine, RegistryView.Registry64, found);
            Scan(RegistryHive.LocalMachine, RegistryView.Registry32, found);
            Scan(RegistryHive.CurrentUser, RegistryView.Registry64, found);

            var procs = RunningExeNames();
            var list = new List<VpnApp>(found.Values);
            foreach (VpnApp v in list)
            {
                if (!string.IsNullOrEmpty(v.Exe))
                {
                    string pn = Path.GetFileNameWithoutExtension(v.Exe).ToLowerInvariant();
                    if (procs.Contains(pn)) v.Running = true;
                }
            }
            list.Sort(delegate (VpnApp a, VpnApp b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            return list;
        }

        static void Scan(RegistryHive hive, RegistryView view, Dictionary<string, VpnApp> into)
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey root = baseKey.OpenSubKey(path))
                {
                    if (root == null) return;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        using (RegistryKey k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string name = k.GetValue("DisplayName") as string;
                            if (string.IsNullOrEmpty(name)) continue;
                            string norm = TextUtil.Normalize(name);
                            if (!MatchesVendor(norm)) continue;
                            if (into.ContainsKey(name)) continue;

                            var v = new VpnApp
                            {
                                Name = name.Trim(),
                                Publisher = (k.GetValue("Publisher") as string ?? "").Trim(),
                                Exe = FindExe(k.GetValue("DisplayIcon") as string, k.GetValue("InstallLocation") as string, norm)
                            };
                            VpnApp old;
                            if (into.TryGetValue(name, out old))
                            {
                                // Several uninstall entries can share a name (bundle, MSI, driver): keep the one that can actually launch.
                                if (string.IsNullOrEmpty(old.Exe) && !string.IsNullOrEmpty(v.Exe)) into[name] = v;
                            }
                            else into[name] = v;
                        }
                    }
                }
            }
            catch { }
        }

        static bool MatchesVendor(string norm)
        {
            foreach (string t in Vendors) if (norm.IndexOf(t, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // Helper exes that are not the client the user wants to open.
        static readonly string[] SkipExe =
        {
            "uninstall", "setup", "install", "update", "crash", "report", "diagnostic", "service", "srv", "svc",
            "daemon", "helper", "driver", "tap", "wireguard", "openvpn", "hydra", "nfregdrv", "node", "cef",
            "gpu", "watchdog", "tray", "notif", "ntf", "redist", "vcredist", "config", "elevat", "repair"
        };
        static readonly string[] PreferExe = { "vpn", "shield", "client", "launcher", "gui", "app", "ui" };

        static string FindExe(string displayIcon, string installLocation, string norm)
        {
            string exe = CleanIcon(displayIcon);
            if (exe != null) return exe;
            if (string.IsNullOrEmpty(installLocation)) return null;
            try
            {
                string dir = installLocation.Trim().Trim('"');
                if (!Directory.Exists(dir)) return null;
                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories);
                string best = null;
                int bestDepth = int.MaxValue;
                foreach (string f in exes)
                {
                    string fn = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    if (Bad(fn)) continue;
                    int depth = f.Split('\\').Length;
                    bool prefer = norm.IndexOf(fn, StringComparison.Ordinal) >= 0 || Pref(fn);
                    if (prefer) return f;                       // a name that looks like the client wins outright
                    if (depth < bestDepth) { best = f; bestDepth = depth; } // otherwise the shallowest plausible exe
                }
                return best;
            }
            catch { return null; }
        }

        static bool Bad(string fn)
        {
            foreach (string t in SkipExe) if (fn.IndexOf(t, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static bool Pref(string fn)
        {
            foreach (string t in PreferExe) if (fn.IndexOf(t, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static string CleanIcon(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) s = s.Substring(1, end - 1);
            }
            else
            {
                int comma = s.LastIndexOf(',');
                if (comma > 0)
                {
                    string tail = s.Substring(comma + 1).Trim();
                    int dummy;
                    if (tail.Length <= 4 && (tail.Length == 0 || int.TryParse(tail, out dummy) || tail.StartsWith("-"))) s = s.Substring(0, comma);
                }
            }
            s = s.Trim();
            try
            {
                if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(s)
                    && !Bad(Path.GetFileNameWithoutExtension(s).ToLowerInvariant())) return s;
            }
            catch { }
            return null;
        }

        static HashSet<string> RunningExeNames()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (Process p in Process.GetProcesses()) { try { set.Add(p.ProcessName.ToLowerInvariant()); } catch { } } }
            catch { }
            return set;
        }

        /// <summary>VPN tunnels that are currently up (TAP/WireGuard/WAN-miniport/etc.), for display.</summary>
        public static List<string> ActiveTunnels()
        {
            var list = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    string d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                    if (d.Contains("vpn") || d.Contains("tap-") || d.Contains("wintun") || d.Contains("wireguard")
                        || d.Contains("nordlynx") || d.Contains("openvpn") || d.Contains("anyconnect") || d.Contains("tunnel")
                        || d.Contains("wan miniport (ikev2)") || d.Contains("wan miniport (l2tp)") || d.Contains("wan miniport (sstp)")
                        || d.Contains("wan miniport (pptp)"))
                        list.Add(ni.Name);
                }
            }
            catch { }
            return list;
        }

        public static bool Launch(VpnApp v)
        {
            if (v == null || !v.CanLaunch) return false;
            try
            {
                var psi = new ProcessStartInfo(v.Exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(v.Exe) };
                Process.Start(psi);
                return true;
            }
            catch (Exception ex) { Log.Write("Lancement VPN : " + ex.Message); return false; }
        }
    }

    // ----------------------------------------------------------------------------------------- the tab

    internal class ProxyPage : HubPage
    {
        public static string LastSummary;

        public override string Key { get { return "proxy"; } }
        public override string Title { get { return "Proxy & VPN"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Cyan; } }

        TextBlock subtitle, listNote, statusTitle, statusDetail, vpnNote;
        TextBlock ipCurrent, ipNative, ipProxy, keyInfo, keyMaskedLabel, advArrow;
        TextBox keyBox, filterBox, portBox;
        WrapPanel countryHost, providerHost;
        StackPanel listHost, vpnList;
        DockPanel keyRow, keyMaskedRow;
        Button fetchBtn, toggleBtn, ipBtn, saveKeyBtn, vpnBtn, changeBtn, keyEditBtn, keyClearBtn, portApply;
        Border statusBadge;
        List<ProxyEndpoint> endpoints = new List<ProxyEndpoint>();
        ProxyEndpoint selected;
        List<VpnApp> vpns = new List<VpnApp>();
        string countryFilter, apiKey;
        bool fetching, togglingIp, detecting, advOpen, keySaved;

        public override bool Busy { get { return fetching || togglingIp || detecting; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            // Status card — what is active right now, big on/off.
            var stCard = new StackPanel();
            var stHead = new DockPanel();
            toggleBtn = Ui.Primary("", ProxyEngine.Active ? "Désactiver le proxy" : "Activer le proxy", DoToggle);
            DockPanel.SetDock(toggleBtn, Dock.Right);
            stHead.Children.Add(toggleBtn);
            stHead.Children.Add(Ui.H2("Proxy de tout le PC"));
            stCard.Children.Add(stHead);

            var stRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            statusBadge = Ui.Badge("", ProxyEngine.Active ? Ui.Green : Ui.Gray, 34);
            statusBadge.Margin = new Thickness(0, 0, 12, 0);
            statusBadge.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(statusBadge, Dock.Left);
            stRow.Children.Add(statusBadge);
            var stText = new StackPanel();
            statusTitle = Ui.T("", 13.5, Ui.ForeB, FontWeights.SemiBold);
            statusDetail = Ui.Para("", 12, Ui.DimB);
            stText.Children.Add(statusTitle);
            stText.Children.Add(statusDetail);
            stRow.Children.Add(stText);
            stCard.Children.Add(stRow);

            var ipRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            ipBtn = Ui.Ghost("", "Vérifier mon IP publique", DoCheckIp);
            DockPanel.SetDock(ipBtn, Dock.Right);
            ipBtn.VerticalAlignment = VerticalAlignment.Top;
            ipRow.Children.Add(ipBtn);
            var ipTiles = new StackPanel { Orientation = Orientation.Horizontal };
            ipTiles.Children.Add(IpTile("IP actuelle", "ce que voient vos apps", out ipCurrent));
            ipTiles.Children.Add(IpTile("IP native", "votre vraie IP, en direct", out ipNative));
            ipTiles.Children.Add(IpTile("IP du proxy", "sortie du serveur choisi", out ipProxy));
            ipRow.Children.Add(ipTiles);
            stCard.Children.Add(ipRow);

            // Choose a country + rotate server (the simple path; the full list is under WebShare).
            var cHead = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            changeBtn = Ui.Ghost("", "Changer de serveur", ChangeServer);
            DockPanel.SetDock(changeBtn, Dock.Right);
            cHead.Children.Add(changeBtn);
            TextBlock cLbl = Ui.T("Choisir le pays", 12.5, Ui.DimB);
            cLbl.VerticalAlignment = VerticalAlignment.Center;
            cHead.Children.Add(cLbl);
            stCard.Children.Add(cHead);
            countryHost = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            stCard.Children.Add(countryHost);
            keyInfo = Ui.T("", 12, Ui.FaintB);
            keyInfo.Margin = new Thickness(0, 12, 0, 0);
            stCard.Children.Add(keyInfo);

            body.Children.Add(Ui.Card(stCard));

            // WebShare key + proxy list.
            var wsCard = new StackPanel();
            wsCard.Children.Add(Ui.H2("WebShare — mes proxys"));
            wsCard.Children.Add(Ui.Para("Collez votre clé API WebShare pour récupérer la liste de vos proxys, puis choisissez le serveur à utiliser. "
                + "Seule votre clé est envoyée à WebShare, en HTTPS ; elle est chiffrée sur ce PC (DPAPI) et ne quitte jamais votre machine. "
                + "Clé disponible dans WebShare → Dashboard → API.", 12.5, Ui.DimB));

            wsCard.Children.Add(Ui.T("Fournisseur", 11.5, Ui.FaintB));
            providerHost = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) };
            wsCard.Children.Add(providerHost);

            // Once a key is saved it is shown masked (••••) with Modifier / Effacer; the input field is hidden.
            keyMaskedRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
            var kmBtns = new StackPanel { Orientation = Orientation.Horizontal };
            keyEditBtn = Ui.Ghost("", "Modifier", delegate { BeginEditKey(); });
            keyClearBtn = Ui.Ghost("", "Effacer", DoClearKey);
            keyClearBtn.Margin = new Thickness(8, 0, 0, 0);
            kmBtns.Children.Add(keyEditBtn);
            kmBtns.Children.Add(keyClearBtn);
            DockPanel.SetDock(kmBtns, Dock.Right);
            keyMaskedRow.Children.Add(kmBtns);
            keyMaskedLabel = Ui.T("", 12.5, Ui.ForeB);
            keyMaskedLabel.VerticalAlignment = VerticalAlignment.Center;
            keyMaskedRow.Children.Add(keyMaskedLabel);
            wsCard.Children.Add(keyMaskedRow);

            keyRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            saveKeyBtn = Ui.Primary("", "Enregistrer la clé", DoSaveKey);
            saveKeyBtn.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(saveKeyBtn, Dock.Right);
            keyRow.Children.Add(saveKeyBtn);
            keyBox = Field("Clé API WebShare");
            keyRow.Children.Add(keyBox);
            wsCard.Children.Add(keyRow);

            var actRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            fetchBtn = Ui.Ghost("", "Récupérer mes proxys", DoFetch);
            DockPanel.SetDock(fetchBtn, Dock.Left);
            actRow.Children.Add(fetchBtn);
            filterBox = Field("Filtrer (pays, ville, IP)");
            filterBox.Margin = new Thickness(10, 0, 0, 0);
            filterBox.TextChanged += delegate { RenderList(); };
            actRow.Children.Add(filterBox);
            wsCard.Children.Add(actRow);

            var portRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            portApply = Ui.Ghost("", "Appliquer le port", DoApplyPort);
            DockPanel.SetDock(portApply, Dock.Right);
            portRow.Children.Add(portApply);
            portBox = Field("Port local du relais (défaut 18080)");
            portRow.Children.Add(portBox);
            wsCard.Children.Add(portRow);

            listNote = Ui.T("Aucune liste chargée. Enregistrez votre clé puis « Récupérer mes proxys ».", 12, Ui.FaintB);
            listNote.Margin = new Thickness(0, 12, 0, 0);
            wsCard.Children.Add(listNote);

            // Full list — hidden by default (simplified view); expand to pick the exact server.
            var listToggle = new DockPanel { Cursor = Cursors.Hand, Margin = new Thickness(0, 8, 0, 0) };
            advArrow = Ui.T("▸", 13, Ui.DimB);
            advArrow.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(advArrow, Dock.Left);
            listToggle.Children.Add(advArrow);
            listToggle.Children.Add(Ui.T("Liste complète des serveurs (personnaliser)", 12.5, Ui.DimB));
            listToggle.MouseLeftButtonUp += delegate { ToggleList(); };
            wsCard.Children.Add(listToggle);
            listHost = new StackPanel { Margin = new Thickness(-12, 6, -12, -6), Visibility = Visibility.Collapsed };
            wsCard.Children.Add(listHost);

            Border wsc = Ui.Card(wsCard);
            wsc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(wsc);

            // Scope note (honest about what the system proxy covers).
            var scopeCard = new StackPanel();
            scopeCard.Children.Add(Ui.H2("Ce que couvre le proxy"));
            scopeCard.Children.Add(Ui.Para("Le proxy est posé comme proxy système Windows (par-utilisateur, sans droits administrateur, réversible), et un mini-relais local ajoute "
                + "l'authentification WebShare. Tous les logiciels qui respectent le proxy système — navigateurs et la grande majorité des applications — passent alors par le proxy. "
                + "Les rares applications qui ignorent le proxy système ne sont pas forcées : router littéralement 100 % des paquets demanderait un pilote VPN/TUN, hors de ce module. "
                + "Le proxy est actif tant que Desktop App tourne ; il se rétablit à l'ouverture de session et se coupe proprement si vous quittez l'app, pour ne jamais vous couper d'Internet.", 12.5, Ui.DimB));
            Border scc = Ui.Card(scopeCard);
            scc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(scc);

            // VPN section.
            var vpnCard = new StackPanel();
            var vpnHead = new DockPanel();
            vpnBtn = Ui.Ghost("", "Actualiser", DoDetectVpn);
            DockPanel.SetDock(vpnBtn, Dock.Right);
            vpnHead.Children.Add(vpnBtn);
            vpnHead.Children.Add(Ui.H2("VPN installés"));
            vpnCard.Children.Add(vpnHead);
            vpnCard.Children.Add(Ui.Para("Les clients VPN détectés sur ce PC. Vous pouvez les lancer d'ici ; le choix du serveur et la connexion se font ensuite dans "
                + "la fenêtre du VPN (les VPN propriétaires n'exposent pas d'API publique fiable pour piloter le serveur depuis l'extérieur). "
                + "Pour choisir le serveur directement dans cette interface, utilisez le proxy WebShare ci-dessus.", 12.5, Ui.DimB));
            vpnNote = Ui.T("", 12, Ui.FaintB);
            vpnNote.Margin = new Thickness(0, 10, 0, 0);
            vpnCard.Children.Add(vpnNote);
            vpnList = new StackPanel { Margin = new Thickness(-12, 6, -12, -6) };
            vpnCard.Children.Add(vpnList);
            Border vpc = Ui.Card(vpnCard);
            vpc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(vpc);

            RenderStatus();
            RenderProviders();
            RenderKey();
            RenderCountries();
            return Frame("Routez ce PC par un proxy WebShare, ou lancez un VPN installé.", out subtitle, null, Ui.Scroll(body));
        }

        /// <summary>A dark, rounded text field matching the hub's look.</summary>
        TextBox Field(string placeholder)
        {
            var tb = new TextBox
            {
                Height = 34, FontSize = 13, Padding = new Thickness(10, 6, 10, 6),
                Background = Ui.B(Color.FromArgb(0x60, 0x0A, 0x0B, 0x10)), Foreground = Ui.ForeB,
                BorderBrush = Ui.LineB, BorderThickness = new Thickness(1), CaretBrush = Ui.ForeB,
                VerticalContentAlignment = VerticalAlignment.Center, Tag = placeholder
            };
            return tb;
        }

        public override void Shown()
        {
            if (portBox != null && Services.Config != null && string.IsNullOrEmpty(portBox.Text))
                portBox.Text = Services.Config.ProxyLocalPort.ToString();
            if (Services.ReadOnly)
            {
                if (vpns.Count == 0) DetectVpnInline();
                return;
            }
            AppConfig c = Services.Config;
            if (c != null && !string.IsNullOrEmpty(c.ProxyApiKeyEnc) && !keySaved)
            {
                apiKey = Secret.Unprotect(c.ProxyApiKeyEnc);
                keySaved = !string.IsNullOrEmpty(apiKey);
                RenderKey();
                if (keySaved && endpoints.Count == 0 && !fetching) DoFetch();
            }
            if (vpns.Count == 0 && !detecting) DoDetectVpn();
            RenderStatus();
        }

        public override void Command(string name)
        {
            if (name == "vpn") DoDetectVpn();
            else if (name == "ip" && !Services.ReadOnly) DoCheckIp();
        }

        // ------------------------------------------------------------------ status

        void RenderStatus()
        {
            bool on = ProxyEngine.Active;
            statusBadge.Background = Ui.B(on ? Ui.Green : Ui.Gray, 0x33);
            Ui.SetLabel(toggleBtn, null, on ? "Désactiver le proxy" : "Activer le proxy");
            if (on)
            {
                statusTitle.Text = Loc.S("Proxy actif");
                statusDetail.Text = Loc.F("Tout le trafic des logiciels compatibles passe par {0}.", ProxyEngine.ActiveLabel ?? Loc.S("le proxy choisi"));
                LastSummary = Loc.S("Proxy actif");
            }
            else
            {
                statusTitle.Text = Loc.S("Proxy inactif");
                statusDetail.Text = selected != null ? Loc.F("Prêt : {0}. Cliquez « Activer le proxy ».", selected.Label)
                    : Loc.S("Choisissez un proxy dans la liste, puis activez-le.");
                LastSummary = Loc.S("Proxy inactif");
            }
        }

        void DoToggle()
        {
            if (Services.ReadOnly) return;
            if (ProxyEngine.Active) { ProxyEngine.Disable(); RenderStatus(); RenderList(); return; }
            if (selected == null)
            {
                Ui.Confirm(Hub, "Aucun proxy", "Choisissez d'abord un proxy dans la liste WebShare ci-dessous.", "OK", false);
                return;
            }
            if (!Ui.Confirm(Hub, "Activer le proxy",
                Loc.F("Toute la connexion Internet des logiciels compatibles va passer par :\n\n{0}\n\nLe proxy système Windows sera activé (réversible, sans droits administrateur). Continuer ?", selected.Label),
                "Activer", false))
                return;
            string err;
            if (!ProxyEngine.Enable(selected, out err))
                Ui.Confirm(Hub, "Proxy", "Activation impossible : " + (err ?? "erreur inconnue"), "OK", false);
            RenderStatus();
            RenderList();
            DoCheckIp();
        }

        void DoCheckIp()
        {
            if (togglingIp || Services.ReadOnly) return;
            togglingIp = true;
            ipBtn.IsEnabled = false;
            Ui.SetLabel(ipBtn, null, "…");
            ipCurrent.Text = "…"; ipNative.Text = "…"; ipProxy.Text = selected != null ? "…" : "—";
            ProxyEndpoint ep = selected;
            Ui.Run<string[]>(delegate
            {
                string e1, e2, e3;
                string cur = PublicIp.Current(out e1);
                string nat = PublicIp.Direct(out e2);
                string pxy = ep != null ? PublicIp.Via(ep.Host, ep.Port, ep.Username, ep.Password, out e3) : null;
                return new[] { cur, nat, pxy };
            }, delegate (string[] r)
            {
                togglingIp = false;
                ipBtn.IsEnabled = true;
                Ui.SetLabel(ipBtn, null, "Vérifier mon IP publique");
                ipCurrent.Text = r[0] ?? "indisponible";
                ipNative.Text = r[1] ?? "indisponible";
                ipProxy.Text = ep == null ? "—" : (r[2] ?? "injoignable");
            });
        }

        // ------------------------------------------------------------------ WebShare

        void DoSaveKey()
        {
            if (Services.ReadOnly) return;
            string key = (keyBox.Text ?? "").Trim();
            if (key.Length == 0) { if (listNote != null) listNote.Text = Loc.S("Entrez une clé."); return; }
            apiKey = key; keySaved = true;
            AppConfig c = Services.Config;
            if (c != null) { c.ProxyApiKeyEnc = Secret.Protect(key); c.ProxyProvider = "webshare"; Services.Save(); }
            if (keyBox != null) keyBox.Text = "";
            RenderKey();
            if (listNote != null) listNote.Text = Loc.S("Clé enregistrée (chiffrée). Chargement de vos proxys…");
            DoFetch();
        }

        void DoFetch()
        {
            if (fetching || Services.ReadOnly) return;
            string key = !string.IsNullOrEmpty(apiKey) ? apiKey : (keyBox != null ? (keyBox.Text ?? "").Trim() : "");
            if (key.Length == 0) { if (listNote != null) listNote.Text = Loc.S("Entrez votre clé API WebShare d'abord."); return; }
            fetching = true;
            fetchBtn.IsEnabled = false;
            Ui.SetLabel(fetchBtn, null, "Chargement…");
            listNote.Text = Loc.S("Récupération de vos proxys WebShare…");
            Ui.Run<object[]>(delegate
            {
                string err;
                List<ProxyEndpoint> list = WebShare.List(key, out err);
                return new object[] { list, err };
            }, delegate (object[] r)
            {
                fetching = false;
                fetchBtn.IsEnabled = true;
                Ui.SetLabel(fetchBtn, null, "Récupérer mes proxys");
                endpoints = (List<ProxyEndpoint>)r[0];
                string err = (string)r[1];
                if (!string.IsNullOrEmpty(err)) { listNote.Text = "Erreur : " + err; RenderList(); return; }
                // Restore the previously chosen endpoint if it is still in the list.
                AppConfig c = Services.Config;
                if (selected == null && c != null && !string.IsNullOrEmpty(c.ProxySelectedId))
                    foreach (ProxyEndpoint e in endpoints) if (e.Id == c.ProxySelectedId) { selected = e; break; }
                RenderCountries();
                RenderList();
                RenderStatus();
            });
        }

        void RenderList()
        {
            if (listHost == null) return;
            listHost.Children.Clear();
            var shown = FilteredEndpoints();
            if (endpoints.Count == 0) { if (listNote != null && string.IsNullOrEmpty(listNote.Text)) listNote.Text = Loc.S("Aucun proxy."); return; }
            listNote.Text = Loc.F("{0}{1}. Cliquez pour choisir le serveur.",
                Fr.Count(endpoints.Count, "proxy disponible", "proxys disponibles"),
                shown.Count != endpoints.Count ? Loc.F(" · {0} affiché(s)", shown.Count) : "");
            int cap = 0;
            foreach (ProxyEndpoint e in shown)
            {
                listHost.Children.Add(BuildEndpoint(e));
                if (++cap >= 300) break; // keep the list responsive
            }
        }

        List<ProxyEndpoint> FilteredEndpoints()
        {
            var outp = new List<ProxyEndpoint>();
            string q = TextUtil.Normalize(filterBox != null ? filterBox.Text : "");
            foreach (ProxyEndpoint e in endpoints)
            {
                if (!string.IsNullOrEmpty(countryFilter))
                {
                    string cc = string.IsNullOrEmpty(e.Country) ? "?" : e.Country.ToUpperInvariant();
                    if (!string.Equals(cc, countryFilter, StringComparison.OrdinalIgnoreCase)) continue;
                }
                if (q.Length > 0 && !TextUtil.Normalize(e.Country + " " + e.City + " " + e.Host).Contains(q)) continue;
                outp.Add(e);
            }
            return outp;
        }

        void ToggleList()
        {
            advOpen = !advOpen;
            if (listHost != null) listHost.Visibility = advOpen ? Visibility.Visible : Visibility.Collapsed;
            if (advArrow != null) advArrow.Text = advOpen ? "▾" : "▸";
        }

        FrameworkElement IpTile(string label, string sub, out TextBlock val)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 22, 0) };
            sp.Children.Add(Ui.T(label, 11, Ui.FaintB));
            val = Ui.T("—", 15, Ui.ForeB, FontWeights.SemiBold);
            sp.Children.Add(val);
            sp.Children.Add(Ui.T(sub, 10, Ui.FaintB));
            return sp;
        }

        Border Chip(string text, bool active, bool enabled, Action click)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(11, 4, 11, 5),
                Margin = new Thickness(0, 0, 8, 8),
                Background = Ui.B(active ? Ui.Cyan : Ui.Fore, active ? (byte)0x2A : (byte)0x10),
                BorderBrush = active ? Ui.B(Ui.Cyan, 0x88) : Ui.LineB,
                BorderThickness = new Thickness(1)
            };
            b.Child = Ui.T(text, 12, active ? Ui.B(Ui.Cyan) : (enabled ? Ui.ForeB : Ui.FaintB), active ? FontWeights.SemiBold : FontWeights.Normal);
            if (enabled && click != null) { b.Cursor = Cursors.Hand; b.MouseLeftButtonUp += delegate { click(); }; }
            return b;
        }

        void RenderProviders()
        {
            if (providerHost == null) return;
            providerHost.Children.Clear();
            providerHost.Children.Add(Chip("WebShare", true, true, null));
            providerHost.Children.Add(Chip("Bright Data (bientôt)", false, false, null));
            providerHost.Children.Add(Chip("Oxylabs (bientôt)", false, false, null));
            providerHost.Children.Add(Chip("IPRoyal (bientôt)", false, false, null));
        }

        void RenderCountries()
        {
            if (countryHost == null) return;
            countryHost.Children.Clear();
            if (endpoints.Count == 0) return;
            countryHost.Children.Add(CountryChip(null, "Tous"));
            var seen = new List<string>();
            foreach (ProxyEndpoint e in endpoints)
            {
                string cc = string.IsNullOrEmpty(e.Country) ? "?" : e.Country.ToUpperInvariant();
                if (seen.Contains(cc)) continue;
                seen.Add(cc);
                countryHost.Children.Add(CountryChip(cc, cc));
            }
        }

        Border CountryChip(string code, string label)
        {
            bool active = (string.IsNullOrEmpty(countryFilter) && code == null)
                || (code != null && string.Equals(code, countryFilter, StringComparison.OrdinalIgnoreCase));
            string cc = code;
            return Chip(label, active, true, delegate { PickCountry(cc); });
        }

        void PickCountry(string code)
        {
            countryFilter = code;
            ProxyEndpoint first = null;
            foreach (ProxyEndpoint e in endpoints)
            {
                string cc = string.IsNullOrEmpty(e.Country) ? "?" : e.Country.ToUpperInvariant();
                if (code == null || string.Equals(cc, code, StringComparison.OrdinalIgnoreCase)) { first = e; break; }
            }
            if (first != null)
            {
                string selCc = selected != null ? (string.IsNullOrEmpty(selected.Country) ? "?" : selected.Country.ToUpperInvariant()) : null;
                if (selected == null || (code != null && !string.Equals(selCc, code, StringComparison.OrdinalIgnoreCase))) selected = first;
            }
            RenderCountries();
            RenderList();
            RenderStatus();
        }

        void ChangeServer()
        {
            var pool = FilteredEndpoints();
            if (pool.Count == 0) { if (listNote != null) listNote.Text = Loc.S("Aucun serveur — récupérez d'abord vos proxys."); return; }
            int idx = -1;
            for (int i = 0; i < pool.Count; i++)
                if (selected != null && pool[i].Host == selected.Host && pool[i].Port == selected.Port) { idx = i; break; }
            selected = pool[(idx + 1) % pool.Count];
            RenderList();
            RenderStatus();
        }

        static string Mask(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            string tail = key.Length > 4 ? key.Substring(key.Length - 4) : key;
            return "••••••••" + tail;
        }

        void RenderKey()
        {
            if (keyInfo == null) return;
            if (keySaved && !string.IsNullOrEmpty(apiKey))
            {
                keyInfo.Text = Loc.F("Fournisseur : WebShare · clé enregistrée ({0})", Mask(apiKey));
                if (keyMaskedLabel != null) keyMaskedLabel.Text = Loc.F("Clé WebShare : {0}", Mask(apiKey));
                if (keyMaskedRow != null) keyMaskedRow.Visibility = Visibility.Visible;
                if (keyRow != null) keyRow.Visibility = Visibility.Collapsed;
            }
            else
            {
                keyInfo.Text = Loc.S("Fournisseur : WebShare · aucune clé enregistrée.");
                if (keyMaskedRow != null) keyMaskedRow.Visibility = Visibility.Collapsed;
                if (keyRow != null) keyRow.Visibility = Visibility.Visible;
            }
        }

        void BeginEditKey()
        {
            if (keyBox != null) keyBox.Text = "";
            if (keyMaskedRow != null) keyMaskedRow.Visibility = Visibility.Collapsed;
            if (keyRow != null) keyRow.Visibility = Visibility.Visible;
            if (keyBox != null) keyBox.Focus();
        }

        void CancelEditKey() { RenderKey(); }

        void DoClearKey()
        {
            if (Services.ReadOnly) return;
            apiKey = ""; keySaved = false;
            AppConfig c = Services.Config;
            if (c != null) { c.ProxyApiKeyEnc = ""; c.ProxySelectedId = ""; Services.Save(); }
            endpoints = new List<ProxyEndpoint>();
            selected = null;
            if (listNote != null) listNote.Text = Loc.S("Clé effacée.");
            RenderKey();
            RenderCountries();
            RenderList();
            RenderStatus();
        }

        void DoApplyPort()
        {
            if (Services.ReadOnly) return;
            string pt = portBox != null ? (portBox.Text ?? "") : "";
            int p;
            if (!int.TryParse(pt.Trim(), out p) || p < 1024 || p > 65535)
            { Ui.Confirm(Hub, "Port", "Entrez un port entre 1024 et 65535.", "OK", false); return; }
            AppConfig c = Services.Config;
            if (c != null) { c.ProxyLocalPort = p; Services.Save(); }
            if (listNote != null) listNote.Text = Loc.F("Port local réglé sur {0} (pris en compte à la prochaine activation).", p);
        }

        FrameworkElement BuildEndpoint(ProxyEndpoint e)
        {
            bool isSel = selected != null && selected.Host == e.Host && selected.Port == e.Port;
            bool isActive = ProxyEngine.Active && ProxyEngine.ActiveLabel == e.Label;

            var dock = new DockPanel();
            TextBlock right = Ui.T(isActive ? "actif" : (isSel ? "choisi" : ""), 12, Ui.B(isActive ? Ui.Green : Ui.Cyan), FontWeights.SemiBold);
            right.Margin = new Thickness(12, 0, 4, 0);
            right.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right);
            dock.Children.Add(right);

            Border badge = Ui.Badge("", Ui.Cyan, 30);
            badge.Child = Ui.T(string.IsNullOrEmpty(e.Flag) ? "·" : e.Flag, 10.5, Ui.B(Ui.Cyan), FontWeights.SemiBold);
            ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string head = (string.IsNullOrEmpty(e.City) ? (string.IsNullOrEmpty(e.Country) ? "Proxy" : e.Country.ToUpperInvariant()) : e.City);
            sp.Children.Add(Ui.T(head, 13.5, Ui.ForeB, FontWeights.SemiBold));
            sp.Children.Add(Ui.T(e.Host + ":" + e.Port + (e.Valid ? "" : "  · non vérifié"), 11.5, Ui.DimB));
            dock.Children.Add(sp);

            Border row = Ui.Row(dock);
            if (isSel || isActive)
            {
                row.Background = Ui.B(isActive ? Ui.Green : Ui.Cyan, 0x1E);
                row.BorderBrush = Ui.B(isActive ? Ui.Green : Ui.Cyan, 0x66);
                row.BorderThickness = new Thickness(1);
            }
            ProxyEndpoint ep = e;
            row.Cursor = Cursors.Hand;
            row.MouseLeftButtonUp += delegate
            {
                selected = ep;
                RenderList();
                RenderStatus();
            };
            return row;
        }

        // ------------------------------------------------------------------ VPN

        void DoDetectVpn()
        {
            if (detecting) return;
            detecting = true;
            if (vpnBtn != null) { vpnBtn.IsEnabled = false; Ui.SetLabel(vpnBtn, null, "Analyse…"); }
            vpnNote.Text = Loc.S("Recherche des VPN installés…");
            Ui.Run<object[]>(delegate
            {
                List<VpnApp> list = Vpn.Detect();
                List<string> tunnels = Vpn.ActiveTunnels();
                return new object[] { list, tunnels };
            }, delegate (object[] r)
            {
                detecting = false;
                if (vpnBtn != null) { vpnBtn.IsEnabled = true; Ui.SetLabel(vpnBtn, null, "Actualiser"); }
                vpns = (List<VpnApp>)r[0];
                RenderVpn((List<string>)r[1]);
            });
        }

        /// <summary>Synchronous detection for read-only captures (no background thread/dispatcher needed).</summary>
        void DetectVpnInline()
        {
            try { vpns = Vpn.Detect(); RenderVpn(Vpn.ActiveTunnels()); } catch { }
        }

        void RenderVpn(List<string> tunnels)
        {
            vpnList.Children.Clear();
            int running = 0;
            foreach (VpnApp v in vpns) if (v.Running) running++;
            string tun = (tunnels != null && tunnels.Count > 0) ? " · tunnel actif : " + string.Join(", ", tunnels.ToArray()) : "";
            if (vpns.Count == 0)
            {
                vpnNote.Text = Loc.S("Aucun client VPN détecté sur ce PC.") + tun;
                LastSummary = (LastSummary ?? "") + "";
                return;
            }
            vpnNote.Text = Fr.Count(vpns.Count, "VPN détecté", "VPN détectés")
                + (running > 0 ? Loc.F(" · {0} en cours d'exécution", running) : "") + tun + ".";
            foreach (VpnApp v in vpns) vpnList.Children.Add(BuildVpn(v));
        }

        FrameworkElement BuildVpn(VpnApp v)
        {
            var dock = new DockPanel();
            if (v.CanLaunch)
            {
                VpnApp vp = v;
                Button go = Ui.Mini("Lancer", delegate { LaunchVpn(vp); });
                go.Margin = new Thickness(12, 0, 0, 0);
                go.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(go, Dock.Right);
                dock.Children.Add(go);
            }
            Color tint = v.Running ? Ui.Green : Ui.Blue;
            Border badge = Ui.Badge("", tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(v.Name, 13.5, Ui.ForeB, FontWeights.SemiBold));
            if (v.Running) { Border pill = Ui.Pill("en cours", Ui.Green); pill.Margin = new Thickness(10, 0, 0, 0); line.Children.Add(pill); }
            sp.Children.Add(line);
            sp.Children.Add(Ui.T(string.IsNullOrEmpty(v.Publisher) ? (v.CanLaunch ? "Cliquez « Lancer »" : "Lancement depuis le menu Démarrer") : v.Publisher, 11.5, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void LaunchVpn(VpnApp v)
        {
            if (Services.ReadOnly) return;
            if (Vpn.Launch(v)) vpnNote.Text = Loc.F("{0} lancé — choisissez le serveur dans sa fenêtre.", v.Name);
            else Ui.Confirm(Hub, "VPN", Loc.F("Impossible de lancer {0}.", v.Name), "OK", false);
        }

        public override string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("proxy active=" + ProxyEngine.Active + " label=" + (ProxyEngine.ActiveLabel ?? "-")
                + " endpoints=" + endpoints.Count + " selected=" + (selected != null ? selected.Label : "-")
                + " sysproxy=" + (SystemProxy.Current() ?? "off"));
            foreach (ProxyEndpoint e in endpoints) sb.AppendLine("endpoint | " + e.Label + (e.Valid ? "" : " | non vérifié"));
            sb.AppendLine("vpn detected=" + vpns.Count);
            foreach (VpnApp v in vpns) sb.AppendLine("vpn | " + v.Name + " | running=" + v.Running + " | launch=" + v.CanLaunch + " | " + (v.Exe ?? "-"));
            foreach (string t in Vpn.ActiveTunnels()) sb.AppendLine("tunnel | " + t);
            return sb.ToString();
        }
    }
}
