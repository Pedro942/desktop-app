using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DesktopApp
{
    /// <summary>One machine found on the local network.</summary>
    internal class NetDevice
    {
        public uint Value;              // IPv4 as a number, for sorting
        public string Ip, Mac, Vendor, Host, Netbios;
        public bool IsSelf, IsGateway;
        public readonly List<int> OpenPorts = new List<int>();

        public string Name
        {
            get
            {
                if (IsSelf) return Environment.MachineName + " (ce PC)";
                if (!string.IsNullOrEmpty(Netbios)) return Netbios;
                if (!string.IsNullOrEmpty(Host)) return Host;
                if (IsGateway) return "Box / routeur";
                if (!string.IsNullOrEmpty(Vendor)) return Loc.F("Appareil {0}", Vendor);
                return "Appareil";
            }
        }

        public string Kind
        {
            get
            {
                if (IsGateway) return "routeur";
                if (IsSelf) return "pc";
                if (OpenPorts.Contains(9100) || OpenPorts.Contains(515) || OpenPorts.Contains(631)) return "imprimante";
                if (OpenPorts.Contains(554) || OpenPorts.Contains(8554) || OpenPorts.Contains(1935)) return "camera";
                return "appareil";
            }
        }
    }

    /// <summary>A Wi-Fi network in range.</summary>
    internal class WifiNet
    {
        public string Ssid, Auth, Encryption;
        public int Signal;
        public bool Connected;

        public bool Open { get { return Auth != null && (Auth.IndexOf("Ouvert", StringComparison.OrdinalIgnoreCase) >= 0 || Auth.IndexOf("Open", StringComparison.OrdinalIgnoreCase) >= 0 || Auth.Equals("", StringComparison.Ordinal)); } }
        public bool Wep { get { return (Auth != null && Auth.IndexOf("WEP", StringComparison.OrdinalIgnoreCase) >= 0) || (Encryption != null && Encryption.IndexOf("WEP", StringComparison.OrdinalIgnoreCase) >= 0); } }
        public bool OldWpa { get { return Auth != null && Auth.IndexOf("WPA", StringComparison.OrdinalIgnoreCase) >= 0 && Auth.IndexOf("WPA2", StringComparison.OrdinalIgnoreCase) < 0 && Auth.IndexOf("WPA3", StringComparison.OrdinalIgnoreCase) < 0; }}

        public int Rank
        {
            get { return Open ? 3 : (Wep ? 3 : (OldWpa ? 2 : 0)); } // higher = more concerning
        }
    }

    /// <summary>
    /// Inventory of the local network: which devices are connected, what services each exposes, and the Wi-Fi
    /// around you. It only looks — it discovers hosts (ARP) and tries to open a few common ports (a normal
    /// connection, as any program does). It never attacks, cracks or spoofs anything.
    /// </summary>
    internal static class LanAudit
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref int macAddrLen);

        /// <summary>Common ports looked at on every device during the sweep, to show what it exposes.</summary>
        static readonly int[] Ports =
        {
            21, 22, 23, 25, 53, 80, 110, 135, 139, 143, 443, 445, 515, 548, 554, 587, 631, 993, 1025, 1883,
            2049, 3000, 3306, 3389, 5000, 5357, 5432, 5900, 6379, 7547, 8000, 8008, 8080, 8443, 8888, 9000, 9100, 32400, 49152
        };

        /// <summary>A wider "top ports" list for the per-device deep scan (TCP services most often found).</summary>
        static readonly int[] TopPorts = BuildTopPorts();

        /// <summary>How many ports the deep scan tries.</summary>
        public static int TopCount { get { return TopPorts.Length; } }

        static int[] BuildTopPorts()
        {
            var set = new SortedSet<int>();
            int[] common =
            {
                1, 7, 9, 13, 17, 19, 21, 22, 23, 25, 37, 42, 43, 49, 53, 69, 70, 79, 80, 81, 82, 83, 88, 102, 110, 111,
                113, 119, 123, 135, 137, 138, 139, 143, 161, 179, 199, 389, 427, 443, 445, 465, 497, 500, 512, 513, 514,
                515, 520, 523, 540, 548, 554, 587, 593, 623, 626, 631, 636, 646, 666, 777, 787, 800, 801, 808, 843, 873,
                880, 888, 902, 990, 993, 995, 1000, 1024, 1025, 1026, 1027, 1080, 1099, 1194, 1234, 1433, 1521, 1701, 1723,
                1755, 1801, 1883, 1900, 1935, 2000, 2001, 2002, 2049, 2082, 2083, 2086, 2087, 2095, 2096, 2121, 2181, 2222,
                2323, 2375, 2376, 2869, 3000, 3074, 3128, 3268, 3283, 3306, 3389, 3478, 3689, 3690, 3702, 4000, 4040, 4443,
                4444, 4500, 4567, 4662, 4786, 4840, 5000, 5001, 5004, 5005, 5009, 5050, 5060, 5222, 5269, 5280, 5353, 5357,
                5432, 5555, 5601, 5672, 5683, 5800, 5900, 5984, 6000, 6001, 6379, 6667, 7000, 7070, 7080, 7443, 7474, 7547,
                7676, 8000, 8001, 8008, 8009, 8060, 8080, 8081, 8082, 8086, 8088, 8089, 8096, 8123, 8181, 8200, 8291, 8333,
                8443, 8500, 8554, 8728, 8729, 8765, 8800, 8880, 8888, 8889, 9000, 9001, 9009, 9090, 9091, 9100, 9200, 9443,
                9999, 10000, 10001, 11211, 12345, 20000, 23023, 25565, 27017, 32400, 37777, 49152, 49153, 49154, 51413, 62078
            };
            foreach (int p in common) set.Add(p);
            foreach (int p in Ports) set.Add(p);
            var list = new int[set.Count];
            set.CopyTo(list);
            return list;
        }

        /// <summary>Ports whose exposure deserves a second look on a home network.</summary>
        static readonly HashSet<int> Risky = new HashSet<int>(new[] { 21, 23, 135, 139, 445, 1433, 1521, 3306, 3389, 5432, 5900, 6379, 23023, 2323, 27017, 37777 });

        public static bool IsRisky(int port) { return Risky.Contains(port); }

        public class NetworkScope
        {
            public IPAddress Local, Mask, Gateway;
            public string Adapter;
            public uint Network, Broadcast, Count;

            /// <summary>The network in CIDR form, e.g. "192.168.1.0/24".</summary>
            public string Network0()
            {
                uint m = LanAudit.ToNumber(Mask);
                int bits = 0;
                for (uint b = m; b != 0; b <<= 1) bits++;
                return LanAudit.ToAddress(Network) + "/" + bits;
            }
        }

        /// <summary>The network the PC is actually on (the interface that has the default gateway).</summary>
        public static NetworkScope Scope()
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                IPInterfaceProperties p = ni.GetIPProperties();
                IPAddress gw = null;
                foreach (GatewayIPAddressInformation g in p.GatewayAddresses)
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) { gw = g.Address; break; }
                if (gw == null) continue;
                foreach (UnicastIPAddressInformation u in p.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    IPAddress mask = u.IPv4Mask;
                    if (mask == null || mask.Equals(IPAddress.Any)) continue;
                    uint ip = ToNumber(u.Address), m = ToNumber(mask);
                    var s = new NetworkScope { Local = u.Address, Mask = mask, Gateway = gw, Adapter = ni.Name };
                    s.Network = ip & m;
                    s.Broadcast = s.Network | ~m;
                    s.Count = s.Broadcast - s.Network - 1;
                    return s;
                }
            }
            return null;
        }

        internal static uint ToNumber(IPAddress a)
        {
            byte[] b = a.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        internal static IPAddress ToAddress(uint v)
        {
            return new IPAddress(new byte[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });
        }

        /// <summary>Finds the devices on the network and the services they expose. "progress" is called as it goes.</summary>
        public static List<NetDevice> Discover(NetworkScope s, Action<int, int> progress)
        {
            if (s == null) return new List<NetDevice>();
            // SendARP blocks while a host does not answer; give the pool enough threads so the sweep stays quick.
            try { int w, c; ThreadPool.GetMinThreads(out w, out c); ThreadPool.SetMinThreads(Math.Max(w, 200), c); } catch { }
            // Cap very large subnets so a misconfigured /16 does not launch 65 000 probes.
            uint count = Math.Min(s.Count, 2048u);
            var targets = new List<uint>();
            for (uint h = s.Network + 1; h <= s.Network + count && h < s.Broadcast; h++) targets.Add(h);

            var found = new System.Collections.Concurrent.ConcurrentBag<NetDevice>();
            uint selfVal = ToNumber(s.Local), gwVal = ToNumber(s.Gateway);
            int done = 0, total = targets.Count;
            var opts = new ParallelOptions { MaxDegreeOfParallelism = 192 };
            Parallel.ForEach(targets, opts, delegate(uint h)
            {
                IPAddress ip = ToAddress(h);
                string mac = Arp(ip);
                bool self = h == selfVal;
                if (mac != null || self)
                {
                    var d = new NetDevice { Value = h, Ip = ip.ToString(), Mac = mac, IsSelf = self, IsGateway = h == gwVal };
                    d.Vendor = Oui.Vendor(mac);
                    found.Add(d);
                }
                int n = Interlocked.Increment(ref done);
                if (progress != null && (n % 16 == 0 || n == total)) progress(n, total);
            });

            var list = new List<NetDevice>(found);
            // A light look at what each device exposes: a normal TCP connection to a few common ports.
            var jobs = new List<KeyValuePair<NetDevice, int>>();
            foreach (NetDevice d in list) foreach (int port in Ports) jobs.Add(new KeyValuePair<NetDevice, int>(d, port));
            Parallel.ForEach(jobs, opts, delegate(KeyValuePair<NetDevice, int> job)
            {
                if (TryConnect(IPAddress.Parse(job.Key.Ip), job.Value, 500))
                    lock (job.Key.OpenPorts) job.Key.OpenPorts.Add(job.Value);
            });

            foreach (NetDevice d in list) d.OpenPorts.Sort();
            // Names: NetBIOS (Windows PCs, NAS, printers) and reverse DNS, in parallel.
            Parallel.ForEach(list, opts, delegate(NetDevice d)
            {
                if (d.IsSelf) { d.Netbios = Environment.MachineName; return; }
                d.Netbios = NetBiosName(IPAddress.Parse(d.Ip));
                d.Host = ReverseName(d.Ip);
            });
            list.Sort(delegate(NetDevice a, NetDevice b) { return a.Value.CompareTo(b.Value); });
            return list;
        }

        /// <summary>A quick ARP-only sweep (no port scan, no names): MAC -> IP, for the background watch.</summary>
        public static Dictionary<string, string> DiscoverMacs(NetworkScope s)
        {
            var map = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (s == null) return new Dictionary<string, string>();
            try { int w, c; ThreadPool.GetMinThreads(out w, out c); ThreadPool.SetMinThreads(Math.Max(w, 200), c); } catch { }
            uint count = Math.Min(s.Count, 2048u);
            var targets = new List<uint>();
            for (uint h = s.Network + 1; h <= s.Network + count && h < s.Broadcast; h++) targets.Add(h);
            uint selfVal = ToNumber(s.Local);
            var opts = new ParallelOptions { MaxDegreeOfParallelism = 192 };
            Parallel.ForEach(targets, opts, delegate(uint h)
            {
                IPAddress ip = ToAddress(h);
                string mac = h == selfVal ? SelfMac(s.Local) : Arp(ip);
                if (mac != null) map[mac] = ip.ToString();
            });
            return new Dictionary<string, string>(map);
        }

        static string SelfMac(IPAddress local)
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    foreach (UnicastIPAddressInformation u in ni.GetIPProperties().UnicastAddresses)
                        if (u.Address.Equals(local))
                        {
                            byte[] b = ni.GetPhysicalAddress().GetAddressBytes();
                            if (b.Length == 6) { var sb = new StringBuilder(); for (int i = 0; i < 6; i++) { if (i > 0) sb.Append(':'); sb.Append(b[i].ToString("X2")); } return sb.ToString(); }
                        }
            }
            catch { }
            return null;
        }

        static string Arp(IPAddress ip)
        {
            try
            {
                var mac = new byte[6];
                int len = 6;
                int dest = BitConverter.ToInt32(ip.GetAddressBytes(), 0);
                if (SendARP(dest, 0, mac, ref len) != 0 || len == 0) return null;
                var sb = new StringBuilder(17);
                for (int i = 0; i < len && i < 6; i++) { if (i > 0) sb.Append(':'); sb.Append(mac[i].ToString("X2")); }
                string s = sb.ToString();
                return s == "00:00:00:00:00:00" ? null : s;
            }
            catch { return null; }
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

        // ------------------------------------------------------------------ NetBIOS name (UDP 137)

        /// <summary>The computer name a device answers to a NetBIOS node-status request, or null.</summary>
        public static string NetBiosName(IPAddress ip)
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = 700;
                    udp.Client.SendTimeout = 700;
                    byte[] req = Nbstat();
                    udp.Send(req, req.Length, new IPEndPoint(ip, 137));
                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] resp = udp.Receive(ref ep);
                    return ParseNbstat(resp);
                }
            }
            catch { return null; }
        }

        static byte[] Nbstat()
        {
            var b = new List<byte>();
            b.AddRange(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }); // header, 1 question
            b.Add(0x20); // encoded-name length
            // The wildcard name "*" (0x2A then 15 nulls), first-level encoded two bytes per source byte.
            b.AddRange(Encoding.ASCII.GetBytes("CK")); // 0x2A
            for (int i = 0; i < 15; i++) b.AddRange(Encoding.ASCII.GetBytes("AA")); // 0x00
            b.Add(0x00); // name terminator
            b.AddRange(new byte[] { 0x00, 0x21, 0x00, 0x01 }); // type NBSTAT, class IN
            return b.ToArray();
        }

        static string ParseNbstat(byte[] r)
        {
            try
            {
                int off = 12;                 // header
                off += 1 + 32 + 1;            // echoed question name (0x20 + 32 + 0x00)
                off += 4;                     // question type + class
                if (off >= r.Length) return null;
                if ((r[off] & 0xC0) == 0xC0) off += 2;                          // compressed answer name
                else { while (off < r.Length && r[off] != 0) off += r[off] + 1; off += 1; }
                off += 2 + 2 + 4 + 2;         // type + class + ttl + rdlength
                if (off >= r.Length) return null;
                int count = r[off++];
                string unique = null, group = null;
                for (int i = 0; i < count && off + 18 <= r.Length; i++)
                {
                    string name = Encoding.ASCII.GetString(r, off, 15).TrimEnd(' ', '\0');
                    byte suffix = r[off + 15];
                    bool isGroup = (r[off + 16] & 0x80) != 0;
                    off += 18;
                    if (!Readable(name) || name == "__MSBROWSE__") continue;
                    if (suffix == 0x00) { if (!isGroup && unique == null) unique = name; else if (isGroup && group == null) group = name; }
                }
                return unique ?? group;
            }
            catch { return null; }
        }

        /// <summary>A NetBIOS name worth showing: at least one letter or digit, no replacement/control characters.</summary>
        static bool Readable(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            bool alnum = false;
            foreach (char c in name)
            {
                if (c == '?' || c < 32) return false;
                if (char.IsLetterOrDigit(c)) alnum = true;
            }
            return alnum;
        }

        // ------------------------------------------------------------------ deep per-device scan

        public class PortInfo
        {
            public int Port;
            public string Service;
            public string Banner;
            public bool Risky;
        }

        /// <summary>A thorough look at one device: wider port scan, plus a short banner where a service answers.</summary>
        public static List<PortInfo> Examine(string ip)
        {
            IPAddress addr = IPAddress.Parse(ip);
            var open = new System.Collections.Concurrent.ConcurrentBag<int>();
            var opts = new ParallelOptions { MaxDegreeOfParallelism = 192 };
            try { int w, c; ThreadPool.GetMinThreads(out w, out c); ThreadPool.SetMinThreads(Math.Max(w, 200), c); } catch { }
            Parallel.ForEach(TopPorts, opts, delegate(int port)
            {
                if (TryConnect(addr, port, 500)) open.Add(port);
            });
            var ports = new List<int>(open);
            ports.Sort();
            var result = new List<PortInfo>();
            foreach (int port in ports)
            {
                var pi = new PortInfo { Port = port, Service = Audit.PortName("TCP", port), Risky = IsRisky(port) };
                pi.Banner = Banner(addr, port, 900);
                result.Add(pi);
            }
            return result;
        }

        static readonly HashSet<int> HttpPorts = new HashSet<int>(new[] { 80, 81, 591, 631, 2082, 2095, 5000, 7080, 8000, 8008, 8060, 8080, 8081, 8086, 8088, 8096, 8123, 8181, 8200, 8880, 8888, 9000, 9090, 32400 });
        static readonly HashSet<int> TlsPorts = new HashSet<int>(new[] { 443, 4443, 7443, 8443, 9443, 2083, 2087, 2096, 8333 });

        /// <summary>A short line identifying what answers on a port (HTTP server, SSH/FTP banner, or TLS certificate name).</summary>
        static string Banner(IPAddress ip, int port, int timeoutMs)
        {
            if (TlsPorts.Contains(port)) return TlsName(ip, port, timeoutMs);
            try
            {
                using (var tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return null;
                    tcp.EndConnect(ar);
                    NetworkStream ns = tcp.GetStream();
                    ns.ReadTimeout = timeoutMs;
                    ns.WriteTimeout = timeoutMs;
                    if (HttpPorts.Contains(port))
                    {
                        byte[] req = Encoding.ASCII.GetBytes("HEAD / HTTP/1.0\r\nHost: " + ip + "\r\nUser-Agent: DesktopApp\r\n\r\n");
                        ns.Write(req, 0, req.Length);
                    }
                    var buf = new byte[1024];
                    int n = ns.Read(buf, 0, buf.Length);
                    if (n <= 0) return null;
                    string text = Encoding.ASCII.GetString(buf, 0, n);
                    if (HttpPorts.Contains(port))
                    {
                        string server = HeaderValue(text, "Server");
                        string status = FirstLine(text);
                        return server != null ? "HTTP · " + server : (status != null ? "HTTP · " + status : null);
                    }
                    string line = FirstLine(text);
                    return string.IsNullOrEmpty(line) ? null : Clean(line);
                }
            }
            catch { return null; }
        }

        static string TlsName(IPAddress ip, int port, int timeoutMs)
        {
            try
            {
                using (var tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return null;
                    tcp.EndConnect(ar);
                    tcp.ReceiveTimeout = timeoutMs;
                    tcp.SendTimeout = timeoutMs;
                    using (var ssl = new SslStream(tcp.GetStream(), false, delegate { return true; }))
                    {
                        ssl.AuthenticateAsClient(ip.ToString());
                        if (ssl.RemoteCertificate == null) return "TLS";
                        var cert = new X509Certificate2(ssl.RemoteCertificate);
                        string cn = cert.GetNameInfo(X509NameType.SimpleName, false);
                        string issuer = cert.GetNameInfo(X509NameType.SimpleName, true);
                        if (string.IsNullOrEmpty(cn)) return "TLS";
                        return "TLS · " + cn + (string.IsNullOrEmpty(issuer) || issuer == cn ? "" : Loc.F(" (émis par {0})", issuer));
                    }
                }
            }
            catch { return "TLS (certificat non lu)"; }
        }

        static string HeaderValue(string response, string header)
        {
            foreach (string raw in response.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith(header + ":", StringComparison.OrdinalIgnoreCase))
                {
                    string v = line.Substring(header.Length + 1).Trim();
                    return v.Length == 0 ? null : Clean(v);
                }
            }
            return null;
        }

        static string FirstLine(string text)
        {
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim('\r', ' ', '\0');
                if (line.Length > 0) return line;
            }
            return null;
        }

        static string Clean(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) if (c >= 32 && c < 127) sb.Append(c);
            string r = sb.ToString().Trim();
            return r.Length > 80 ? r.Substring(0, 80) + "…" : r;
        }

        static string ReverseName(string ip)
        {
            string host = null;
            var t = new Thread(delegate()
            {
                try
                {
                    string h = Dns.GetHostEntry(ip).HostName;
                    if (!string.IsNullOrEmpty(h) && !string.Equals(h, ip, StringComparison.Ordinal))
                    {
                        int dot = h.IndexOf('.');
                        host = dot > 0 && !h.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? h.Substring(0, dot) : h;
                    }
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
            t.Join(500);
            return host;
        }

        // ------------------------------------------------------------------ Wi-Fi (netsh, read-only)

        public static List<WifiNet> Wifi(out string error)
        {
            error = null;
            string ifOut = Netsh("wlan show interfaces");
            if (ifOut == null) { error = "no-service"; return null; }
            // Windows 11 blocks every WLAN query when Location is off.
            if (ifOut.IndexOf("localisation", StringComparison.OrdinalIgnoreCase) >= 0
                || ifOut.IndexOf("location permission", StringComparison.OrdinalIgnoreCase) >= 0
                || ifOut.IndexOf("requires location", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "location-off";
                return null;
            }
            if (ifOut.IndexOf("aucune interface", StringComparison.OrdinalIgnoreCase) >= 0
                || ifOut.IndexOf("no wireless interface", StringComparison.OrdinalIgnoreCase) >= 0
                || ifOut.IndexOf("n'est pas en cours", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "no-adapter";
                return null;
            }
            // The network the PC is on right now (always available, even without Location).
            WifiNet connected = null;
            foreach (string line in ifOut.Split('\n'))
            {
                string key, val;
                if (!Split(line, out key, out val)) continue;
                if (key.Equals("SSID", StringComparison.OrdinalIgnoreCase) && val.Length > 0) { connected = new WifiNet { Ssid = val, Connected = true }; }
                else if (connected != null && (key.IndexOf("Authentification", StringComparison.OrdinalIgnoreCase) >= 0 || key.Equals("Authentication", StringComparison.OrdinalIgnoreCase)) && connected.Auth == null) connected.Auth = val;
                else if (connected != null && (key.IndexOf("Chiffrement", StringComparison.OrdinalIgnoreCase) >= 0 || key.Equals("Cipher", StringComparison.OrdinalIgnoreCase)) && connected.Encryption == null) connected.Encryption = val;
                else if (connected != null && key.Equals("Signal", StringComparison.OrdinalIgnoreCase))
                {
                    int pct;
                    if (int.TryParse(val.Replace("%", "").Trim(), out pct)) connected.Signal = pct;
                }
            }

            string netOut = Netsh("wlan show networks mode=bssid");
            var list = new List<WifiNet>();
            if (netOut != null)
            {
                WifiNet cur = null;
                foreach (string raw in netOut.Split('\n'))
                {
                    string line = raw.TrimEnd('\r');
                    string key, val;
                    if (!Split(line, out key, out val)) continue;
                    if (key.StartsWith("SSID", StringComparison.OrdinalIgnoreCase) && key.Length > 4)
                    {
                        cur = new WifiNet { Ssid = val.Length > 0 ? val : "(réseau masqué)" };
                        cur.Connected = connected != null && val == connected.Ssid;
                        list.Add(cur);
                    }
                    else if (cur != null && (key.IndexOf("Authentification", StringComparison.OrdinalIgnoreCase) >= 0 || key.Equals("Authentication", StringComparison.OrdinalIgnoreCase)))
                        cur.Auth = val;
                    else if (cur != null && (key.IndexOf("Chiffrement", StringComparison.OrdinalIgnoreCase) >= 0 || key.Equals("Encryption", StringComparison.OrdinalIgnoreCase)))
                        cur.Encryption = val;
                    else if (cur != null && key.Equals("Signal", StringComparison.OrdinalIgnoreCase))
                    {
                        int pct;
                        if (int.TryParse(val.Replace("%", "").Trim(), out pct) && pct > cur.Signal) cur.Signal = pct;
                    }
                }
            }
            // Windows 11 only lists nearby networks when Location is on; make sure the connected one is always shown.
            if (connected != null)
            {
                bool present = false;
                foreach (WifiNet w in list) if (w.Connected || w.Ssid == connected.Ssid) { present = true; if (w.Auth == null) w.Auth = connected.Auth; w.Connected = true; break; }
                if (!present) list.Insert(0, connected);
            }
            if (list.Count <= 1 && connected != null) error = "location"; // nearby scan returned nothing useful
            list.Sort(delegate(WifiNet a, WifiNet b)
            {
                if (a.Connected != b.Connected) return a.Connected ? -1 : 1;
                if (a.Rank != b.Rank) return b.Rank.CompareTo(a.Rank);
                return b.Signal.CompareTo(a.Signal);
            });
            return list;
        }

        static bool Split(string line, out string key, out string val)
        {
            key = null; val = null;
            int i = line.IndexOf(':');
            if (i <= 0) return false;
            key = line.Substring(0, i).Trim();
            val = line.Substring(i + 1).Trim();
            return key.Length > 0;
        }

        static string Netsh(string args)
        {
            try
            {
                var psi = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "netsh.exe"), args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { }
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                    return output;
                }
            }
            catch (Exception ex) { Log.Write("netsh wlan : " + ex.Message); return null; }
        }
    }

    /// <summary>A small table of well-known MAC prefixes, enough to name most home devices.</summary>
    internal static class Oui
    {
        static readonly Dictionary<string, string> table = Build();

        public static string Vendor(string mac)
        {
            if (string.IsNullOrEmpty(mac) || mac.Length < 8) return null;
            string prefix = mac.Substring(0, 8).Replace(":", "");
            string v;
            return table.TryGetValue(prefix, out v) ? v : null;
        }

        /// <summary>A locally-administered (randomised) MAC — what phones use for privacy, so no real vendor.</summary>
        public static bool IsRandom(string mac)
        {
            if (string.IsNullOrEmpty(mac) || mac.Length < 2) return false;
            int first;
            return int.TryParse(mac.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out first) && (first & 0x02) != 0;
        }

        static Dictionary<string, string> Build()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> a = delegate(string pfx, string name) { foreach (string p in pfx.Split(' ')) d[p] = name; };
            a("001451 002500 0026BB 3C0754 7CD1C3 8863DF A4D1D2 ACBC32 F0B479 F4F15A", "Apple");
            a("002241 3CD92B 5C0947 1C1AC0", "Apple");
            a("FCFBFB 001D0F D85D4C AC220B", "TP-Link");
            a("0018E7 000C43 1C3BF3", "Netgear");
            a("002401 00195B 50465D C83A35 EC086B", "D-Link / Tenda");
            a("001788 185936  B827EB DCA632 E45F01 2CCF67", "Raspberry Pi");
            a("F4F26D 001E58 54E6FC 9C5C8E", "ASUS");
            a("5C963A D46E0E A0F3C1 6466B3", "TP-Link");
            a("000E8F 001632 24DBAD 8CF5A3 D0176A F8A9D0", "Samsung");
            a("0017C8 0024E9 5CF8A1 8425DB", "Samsung");
            a("001A11 3CD9CE 54604F F8E079", "Google / Nest");
            a("B0A737 1833DA 6C2990", "Google / Nest");
            a("0C47C9 18B430 68C63A 50DCE7 68372F 74C246 FC65DE AC63BE", "Amazon");
            a("F0272D 44650D", "Amazon");
            a("00F76F 7483C2 D0C5D3 60F18A", "Intel");
            a("001B21 3CFDFE A0369F 94C691", "Intel");
            a("008701 00BB3A 2C6FC9 4C110C 7C2EBD 9CB6D0 C46699 E8DE27", "Xiaomi");
            a("3480B3 64B473 F8A2D6", "Xiaomi");
            a("D83ADD B07FB9 E0286D", "Sonos");
            a("000255 B4FBE3 C0742B", "Microsoft");
            a("E4E749 6045CB 0017FA", "Microsoft / Xbox");
            a("0024D7 00037F 7085C2", "Honeywell / divers");
            a("E89F80 9CA2F4 AC9E17", "Sagemcom / box FAI");
            a("4C5262 68A3C4 F49FF3 884AEA", "Freebox / box FAI");
            a("002290 5410EC 788A20", "Ubiquiti");
            a("DC7144 4855CE E063DA", "Ubiquiti");
            a("6038E0 9803D8 04D4C4", "Belkin");
            a("00095B 20E52A 30469A", "Netgear");
            a("001132 0011D8 24A43C", "Synology / NAS");
            a("0019B9 001E67 44A842", "Dell");
            a("3CA82A 0CC47A 94DE80", "Dell / divers");
            a("D0037F 60A4B7 C025A5", "Realtek");
            a("001E2A 002719 586D8F", "Netgear");
            a("64167F 70A741 B4E842", "Polycom / VoIP");
            a("001AA0 F8DB88 B09FBA", "Logitech / divers");
            a("DCA904 48BF6B E8B2AC", "Wyze / caméra");
            a("50D45C 1C872C AC9E17 F832E4 2C56DC", "ASUS");
            a("00247B 185933 404A03 A0AB1B", "divers / Chine");
            a("B4FBE4 D8EB97 FCF528", "Sagemcom / box FAI");
            a("F43E61 E0B9E5 C8D083", "Shenzhen / objet connecté");
            a("E4956E 44D878 7CB94C", "ESP / objet connecté (Espressif)");
            a("6C21A2 D0D94F 24FD52", "objet connecté");
            a("0CEFAF 3C8375 5CE931", "caméra IP");
            return d;
        }
    }

    internal class ExposureItem
    {
        public string Device, Ip, Service, Why;
        public VulnSev Sev = VulnSev.Low;
        public Color Tint { get { return Sev == VulnSev.High ? Ui.Red : (Sev == VulnSev.Medium ? Ui.Orange : Ui.Yellow); } }
        public string SevLabel { get { return Sev == VulnSev.High ? "Élevé" : (Sev == VulnSev.Medium ? "Moyen" : "Faible"); } }
    }

    /// <summary>Turns the open ports the LAN scan already found into a short exposure report: risky services and
    /// interfaces that commonly ship with default credentials. It only classifies — it never attacks or tests a password.</summary>
    internal static class LanExposure
    {
        public static List<ExposureItem> Assess(List<NetDevice> devices)
        {
            var list = new List<ExposureItem>();
            if (devices == null) return list;
            foreach (NetDevice d in devices)
            {
                if (d.IsSelf) continue;
                foreach (int p in d.OpenPorts) { ExposureItem it = Service(d, p); if (it != null) list.Add(it); }
                DefaultCred(d, list);
            }
            list.Sort(delegate(ExposureItem a, ExposureItem b) { return ((int)b.Sev).CompareTo((int)a.Sev); });
            return list;
        }

        static ExposureItem Make(NetDevice d, int port, VulnSev sev, string why)
        {
            string svc = Audit.PortName("TCP", port);
            return new ExposureItem { Device = d.Name, Ip = d.Ip, Sev = sev, Service = svc ?? ("port " + port), Why = why };
        }

        static ExposureItem Service(NetDevice d, int port)
        {
            switch (port)
            {
                case 23: case 2323: case 23023:
                    return Make(d, port, VulnSev.High, "Accès Telnet en clair : identifiants et commandes circulent sans chiffrement, et c'est souvent laissé avec le mot de passe d'usine.");
                case 5800: case 5900: case 5901:
                    return Make(d, port, VulnSev.High, "Bureau à distance VNC exposé — souvent sans mot de passe solide. À restreindre.");
                case 21:
                    return Make(d, port, VulnSev.Medium, "Transfert de fichiers FTP non chiffré ; vérifiez qu'il n'autorise pas l'accès anonyme.");
                case 3389:
                    return Make(d, port, VulnSev.Medium, "Bureau à distance (RDP) joignable sur le réseau — cible classique. À restreindre si inutile.");
                case 139: case 445:
                    return Make(d, port, VulnSev.Medium, "Partage de fichiers Windows exposé sur le réseau.");
                case 1433: case 1521: case 3306: case 5432: case 27017: case 6379:
                    return Make(d, port, VulnSev.Medium, "Base de données accessible depuis le réseau — elle ne devrait pas être exposée. Vérifiez l'accès.");
                case 37777:
                    return Make(d, port, VulnSev.Medium, "Interface de caméra (Dahua) — souvent livrée avec des identifiants par défaut.");
                case 135:
                    return Make(d, port, VulnSev.Low, "Appels de procédure Windows (RPC) exposés sur le réseau.");
                default:
                    return null;
            }
        }

        static void DefaultCred(NetDevice d, List<ExposureItem> list)
        {
            bool http = d.OpenPorts.Contains(80) || d.OpenPorts.Contains(443) || d.OpenPorts.Contains(8080) || d.OpenPorts.Contains(8443);
            if (d.IsGateway && http)
                list.Add(new ExposureItem { Device = d.Name, Ip = d.Ip, Sev = VulnSev.Low, Service = "Administration de la box / routeur", Why = "Page d'administration accessible. Changez le mot de passe par défaut s'il est encore en place et désactivez l'administration à distance." });
            else if (d.Kind == "camera")
                list.Add(new ExposureItem { Device = d.Name, Ip = d.Ip, Sev = VulnSev.Medium, Service = "Caméra IP", Why = "Les caméras sont souvent livrées avec des identifiants par défaut. Changez-les et coupez l'accès Internet si inutile." });
            else if (d.Kind == "imprimante" && http)
                list.Add(new ExposureItem { Device = d.Name, Ip = d.Ip, Sev = VulnSev.Low, Service = "Imprimante réseau", Why = "L'interface d'administration des imprimantes est rarement protégée. Mettez-y un mot de passe." });
        }
    }

    internal class NetHealthReport
    {
        public int Score;
        public string Grade;
        public readonly List<string> Issues = new List<string>();
    }

    /// <summary>A 0–100 security score for the local network, from the exposure already found and the connected Wi-Fi.</summary>
    internal static class NetHealth
    {
        public static NetHealthReport Compute(List<NetDevice> devices, List<WifiNet> wifi)
        {
            var r = new NetHealthReport();
            int score = 100;
            foreach (ExposureItem it in LanExposure.Assess(devices))
            {
                score -= it.Sev == VulnSev.High ? 15 : (it.Sev == VulnSev.Medium ? 8 : 3);
                r.Issues.Add(it.Device + " — " + it.Service);
            }
            if (wifi != null)
                foreach (WifiNet w in wifi)
                    if (w.Connected && (w.Open || w.Wep || w.OldWpa))
                    {
                        score -= 20;
                        r.Issues.Add(Loc.F("Wi-Fi « {0} » : {1}", w.Ssid, w.Open ? Loc.S("ouvert, sans mot de passe") : (w.Wep ? Loc.S("WEP (cassé)") : Loc.S("vieux WPA"))));
                    }
            r.Score = Math.Max(0, Math.Min(100, score));
            r.Grade = r.Score >= 85 ? "Excellent" : (r.Score >= 70 ? "Bon" : (r.Score >= 50 ? "À améliorer" : "Faible"));
            return r;
        }
    }

    internal class LanPage : HubPage
    {
        /// <summary>One line for the overview; null before the first scan.</summary>
        public static string LastSummary;

        public override string Key { get { return "lan"; } }
        public override string Title { get { return "Réseau local"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Pink; } }

        StatCard devicesCard, exposedCard, wifiCard;
        TextBlock subtitle, wifiNote, deviceNote, exposureNote;
        StackPanel deviceList, wifiList, exposureList;
        Border wifiSection, exposureSection, scoreHost;
        Button scanBtn;
        List<NetDevice> devices;
        List<WifiNet> wifi;
        string wifiError;
        LanAudit.NetworkScope scope;
        bool scanning, detailLoading, demo;
        Action demoExpand;
        int progDone, progTotal;

        public override bool Busy { get { return scanning || detailLoading; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            scoreHost = new Border { Margin = new Thickness(0, 0, 0, 16), Visibility = Visibility.Collapsed };
            body.Children.Add(scoreHost);

            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
            devicesCard = new StatCard("", "Appareils connectés", Ui.Pink);
            exposedCard = new StatCard("", "Appareils exposés", Ui.Orange);
            wifiCard = new StatCard("", "Wi-Fi à portée", Ui.Blue);
            devicesCard.Set("—", "Pas encore analysé", -1);
            exposedCard.Set("—", "services ouverts", -1);
            wifiCard.Set("—", "réseaux visibles", -1);
            foreach (StatCard c in new[] { devicesCard, exposedCard, wifiCard })
            {
                c.Root.Margin = new Thickness(6, 0, 6, 0);
                stats.Children.Add(c.Root);
            }
            body.Children.Add(stats);

            var exCard = new StackPanel();
            exCard.Children.Add(Ui.H2("Exposition réseau"));
            exposureNote = Ui.Para("Les services à risque trouvés sur vos appareils et les interfaces à protéger (identifiants par défaut).", 12.5, Ui.DimB);
            exCard.Children.Add(exposureNote);
            exposureList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            exCard.Children.Add(exposureList);
            exposureSection = Ui.Card(exCard);
            exposureSection.Margin = new Thickness(0, 12, 0, 0);
            exposureSection.Visibility = Visibility.Collapsed;
            body.Children.Add(exposureSection);

            var devCard = new StackPanel();
            devCard.Children.Add(Ui.H2("Appareils sur votre réseau"));
            deviceNote = Ui.Para("Chaque appareil joignable sur votre réseau, et les services qu'il laisse ouverts. Un service ouvert n'est pas forcément "
                + "un problème, mais un Telnet, un partage de fichiers ou un bureau à distance ouvert sur un objet connecté mérite attention.", 12.5, Ui.DimB);
            devCard.Children.Add(deviceNote);
            deviceList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            deviceList.Children.Add(Pad(Ui.T("Lancez l'analyse pour faire l'inventaire du réseau.", 12.5, Ui.DimB)));
            devCard.Children.Add(deviceList);
            Border dc = Ui.Card(devCard);
            dc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(dc);

            var wc = new StackPanel();
            wc.Children.Add(Ui.H2("Réseaux Wi-Fi à portée"));
            wifiNote = Ui.Para("", 12.5, Ui.DimB);
            wc.Children.Add(wifiNote);
            wifiList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            wc.Children.Add(wifiList);
            wifiSection = Ui.Card(wc);
            wifiSection.Margin = new Thickness(0, 12, 0, 0);
            wifiSection.Visibility = Visibility.Collapsed;
            body.Children.Add(wifiSection);

            scanBtn = Ui.Primary("", "Analyser le réseau", Scan);
            return Frame("Inventaire de votre réseau : appareils, services exposés, Wi-Fi.", out subtitle, scanBtn, Ui.Scroll(body));
        }

        static FrameworkElement Pad(FrameworkElement e)
        {
            e.Margin = new Thickness(12, 6, 12, 8);
            return e;
        }

        public override void Command(string name)
        {
            if (name == "scan") Scan();
            else if (name == "demo") { demo = true; Scan(); } // capture aid: scans, then opens one device's detail
        }

        void Scan()
        {
            if (scanning) return;
            scanning = true;
            scanBtn.IsEnabled = false;
            Ui.SetLabel(scanBtn, null, "Analyse…");
            progDone = 0; progTotal = 0;
            subtitle.Text = Loc.S("Recherche des appareils…");

            List<WifiNet> foundWifi = null;
            string wErr = null;
            LanAudit.NetworkScope sc = LanAudit.Scope();
            scope = sc;
            Ui.Run<List<NetDevice>>(delegate
            {
                List<NetDevice> d = LanAudit.Discover(sc, delegate(int n, int t) { progDone = n; progTotal = t; });
                try { foundWifi = LanAudit.Wifi(out wErr); } catch { }
                return d;
            }, delegate(List<NetDevice> d)
            {
                scanning = false;
                scanBtn.IsEnabled = true;
                Ui.SetLabel(scanBtn, null, "Analyser à nouveau");
                devices = d ?? new List<NetDevice>();
                wifi = foundWifi;
                wifiError = wErr;
                demoExpand = null;
                RenderDevices();
                RenderExposure();
                RenderWifi();
                RenderScore();
                if (demo && demoExpand != null) Hub.Dispatcher.BeginInvoke(new Action(delegate { demoExpand(); }));
            });
        }

        public override void Tick(SysSample s)
        {
            if (scanning && progTotal > 0) subtitle.Text = Loc.F("Recherche des appareils… {0} / {1} adresses", progDone, progTotal);
        }

        void RenderDevices()
        {
            deviceList.Children.Clear();
            if (scope == null)
            {
                subtitle.Text = Loc.S("Aucun réseau détecté.");
                deviceList.Children.Add(Pad(Ui.T("Ce PC ne semble connecté à aucun réseau.", 12.5, Ui.DimB)));
                devicesCard.Set("0", "aucun réseau", -1);
                return;
            }
            int exposed = 0;
            foreach (NetDevice d in devices) if (!d.IsSelf && HasRisky(d)) exposed++;
            LastSummary = Fr.Count(devices.Count, "appareil", "appareils") + (exposed > 0 ? Loc.F(" · {0} exposé(s)", exposed) : "");
            subtitle.Text = Loc.F("{0} sur {1} ({2}).", Fr.Count(devices.Count, "appareil trouvé", "appareils trouvés"), scope.Network0(), scope.Adapter);
            devicesCard.Set(devices.Count.ToString(), Loc.F("sur {0}", scope.Network0()), -1);
            int services = 0;
            foreach (NetDevice d in devices) services += d.OpenPorts.Count;
            exposedCard.Set(exposed.ToString(), Fr.Count(services, "service ouvert au total", "services ouverts au total"), -1);
            exposedCard.Warn(exposed > 0);

            foreach (NetDevice d in devices) deviceList.Children.Add(BuildDevice(d));
        }

        static bool HasRisky(NetDevice d)
        {
            foreach (int p in d.OpenPorts) if (LanAudit.IsRisky(p)) return true;
            return false;
        }

        void RenderExposure()
        {
            if (exposureList == null) return;
            exposureList.Children.Clear();
            List<ExposureItem> items = LanExposure.Assess(devices);
            if (items.Count == 0)
            {
                exposureSection.Visibility = Visibility.Collapsed;
                return;
            }
            exposureSection.Visibility = Visibility.Visible;
            int high = 0, med = 0;
            foreach (ExposureItem it in items) { if (it.Sev == VulnSev.High) high++; else if (it.Sev == VulnSev.Medium) med++; }
            exposureNote.Text = Fr.Count(items.Count, "point d'exposition", "points d'exposition")
                + (high + med > 0 ? Loc.F(" · {0} à regarder en priorité", high + med) : "")
                + Loc.S(". Services à risque et interfaces à protéger sur votre réseau.");
            foreach (ExposureItem it in items) exposureList.Children.Add(BuildExposure(it));
        }

        void RenderScore()
        {
            if (scoreHost == null) return;
            if (devices == null || scope == null) { scoreHost.Visibility = Visibility.Collapsed; return; }
            NetHealthReport r = NetHealth.Compute(devices, wifi);
            Color c = r.Score >= 85 ? Ui.Green : (r.Score >= 70 ? Ui.Teal : (r.Score >= 50 ? Ui.Yellow : Ui.Orange));

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            FrameworkElement ring = Ui.ScoreRing(r.Score, c, 104);
            ring.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(ring);

            var mid = new StackPanel { Margin = new Thickness(22, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock t = Ui.T("Sécurité du réseau", 19, Ui.ForeB, FontWeights.SemiBold);
            t.FontFamily = Ui.Display;
            titleRow.Children.Add(t);
            Border pill = Ui.Pill(r.Grade, c);
            pill.Margin = new Thickness(12, 0, 0, 0);
            titleRow.Children.Add(pill);
            mid.Children.Add(titleRow);
            TextBlock sub = Ui.T(r.Issues.Count == 0 ? Loc.S("Rien à signaler sur votre réseau.") : Loc.F("{0} · {1} points à regagner.", Fr.Count(r.Issues.Count, "point d'exposition", "points d'exposition"), (100 - r.Score)), 13, Ui.DimB);
            sub.Margin = new Thickness(0, 3, 0, 0);
            mid.Children.Add(sub);
            int n = 0;
            foreach (string iss in r.Issues)
            {
                if (++n > 3) break;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
                row.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.B(Ui.Orange), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                row.Children.Add(Ui.T(iss, 12.5, Ui.ForeB));
                mid.Children.Add(row);
            }
            Grid.SetColumn(mid, 1);
            grid.Children.Add(mid);

            Border card = Ui.Card(grid);
            card.BorderBrush = Ui.B(c, 0x5A);
            scoreHost.Child = card;
            scoreHost.Visibility = Visibility.Visible;
        }

        FrameworkElement BuildExposure(ExposureItem it)
        {
            var dock = new DockPanel();
            TextBlock ip = Ui.T(it.Ip, 12.5, Ui.DimB, FontWeights.SemiBold);
            ip.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(ip, Dock.Right);
            dock.Children.Add(ip);
            Border badge = Ui.Badge("", it.Tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(it.Device + " — " + it.Service, 13.5, Ui.ForeB, FontWeights.SemiBold));
            Border pill = Ui.Pill(it.SevLabel, it.Tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            sp.Children.Add(Ui.Para(it.Why, 12, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        FrameworkElement BuildDevice(NetDevice d)
        {
            var container = new StackPanel();
            var dock = new DockPanel();

            var idright = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            TextBlock ipText = Ui.T(d.Ip, 13, Ui.ForeB, FontWeights.SemiBold);
            ipText.HorizontalAlignment = HorizontalAlignment.Right;
            idright.Children.Add(ipText);
            var chevron = Ui.T("Détails ", 11, Ui.FaintB);
            chevron.HorizontalAlignment = HorizontalAlignment.Right;
            idright.Children.Add(chevron);
            DockPanel.SetDock(idright, Dock.Right);
            dock.Children.Add(idright);

            Color tint = d.IsGateway ? Ui.Yellow : (d.IsSelf ? Ui.Blue : Ui.Pink);
            Border badge = Ui.Badge(KindGlyph(d.Kind), tint, 32);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(d.Name, 13.5, Ui.ForeB));
            if (d.IsGateway) line.Children.Add(Tag("Passerelle", Ui.Yellow));
            if (d.IsSelf) { }
            else if (!string.IsNullOrEmpty(d.Vendor)) line.Children.Add(Tag(d.Vendor, Ui.Gray));
            else if (Oui.IsRandom(d.Mac)) line.Children.Add(Tag("MAC privée", Ui.Gray));
            sp.Children.Add(line);

            TextBlock second = Ui.T(d.Mac ?? "", 11.5, Ui.DimB);
            if (!string.IsNullOrEmpty(d.Host) && d.Host != d.Netbios) second.Text = d.Mac + "  ·  " + d.Host;
            sp.Children.Add(second);

            if (d.OpenPorts.Count == 0) sp.Children.Add(Ui.T("Aucun service courant ouvert.", 11.5, Ui.FaintB));
            else
            {
                var ports = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                foreach (int port in d.OpenPorts) ports.Children.Add(PortPill(port));
                sp.Children.Add(ports);
            }
            dock.Children.Add(sp);

            Border row = Ui.Row(dock);
            row.Cursor = System.Windows.Input.Cursors.Hand;
            container.Children.Add(row);

            var detail = new Border
            {
                Margin = new Thickness(44, 0, 12, 10), Padding = new Thickness(16, 12, 16, 14),
                CornerRadius = new CornerRadius(10), Background = Ui.B(Color.FromArgb(0x60, 0x0A, 0x0B, 0x10)),
                BorderBrush = Ui.LineB, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed
            };
            var detailBody = new StackPanel();
            detail.Child = detailBody;
            container.Children.Add(detail);

            bool loaded = false;
            Action expand = delegate
            {
                detail.Visibility = Visibility.Visible;
                chevron.Text = Loc.S("Replier ");
                if (!loaded) { loaded = true; LoadDetail(d, detailBody); }
            };
            row.MouseLeftButtonUp += delegate
            {
                if (detail.Visibility == Visibility.Visible) { detail.Visibility = Visibility.Collapsed; chevron.Text = Loc.S("Détails "); }
                else expand();
            };
            // The capture mode opens one real device (prefer the gateway) so the detail panel can be seen.
            if (demoExpand == null && (d.IsGateway || d.OpenPorts.Count > 0)) demoExpand = expand;
            return container;
        }

        Border PortPill(int port)
        {
            bool risky = LanAudit.IsRisky(port);
            string name = Audit.PortName("TCP", port);
            Border pill = Ui.Pill(port + (name != null ? " · " + Short(name) : ""), risky ? Ui.Orange : Ui.Teal);
            pill.Margin = new Thickness(0, 0, 6, 4);
            return pill;
        }

        void LoadDetail(NetDevice d, StackPanel into)
        {
            into.Children.Clear();

            // Identities we already know.
            var ids = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            ids.Children.Add(IdLine("Adresse IP", d.Ip));
            string macLine = d.Mac ?? "inconnue";
            if (!string.IsNullOrEmpty(d.Vendor)) macLine += "  —  " + d.Vendor;
            else if (Oui.IsRandom(d.Mac)) macLine += "  —  adresse aléatoire (vie privée, souvent un téléphone)";
            ids.Children.Add(IdLine("Adresse MAC", macLine));
            if (!string.IsNullOrEmpty(d.Netbios)) ids.Children.Add(IdLine("Nom NetBIOS", d.Netbios));
            if (!string.IsNullOrEmpty(d.Host)) ids.Children.Add(IdLine("Nom DNS", d.Host));
            into.Children.Add(ids);

            var head = Ui.T("Analyse approfondie des ports…", 12.5, Ui.DimB);
            into.Children.Add(head);

            detailLoading = true;
            Ui.Run<List<LanAudit.PortInfo>>(delegate { return LanAudit.Examine(d.Ip); }, delegate(List<LanAudit.PortInfo> ports)
            {
                detailLoading = false;
                head.Text = ports.Count == 0
                    ? Loc.F("Aucun port ouvert parmi les {0} ports courants testés.", LanAudit.TopCount)
                    : Loc.F("{0} (sur {1} ports courants testés) :", Fr.Count(ports.Count, "port ouvert", "ports ouverts"), LanAudit.TopCount);
                foreach (LanAudit.PortInfo p in ports) into.Children.Add(PortRow(p));
            });
        }

        static FrameworkElement IdLine(string label, string value)
        {
            var dock = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            TextBlock l = Ui.T(label, 12, Ui.FaintB);
            l.Width = 110;
            dock.Children.Add(l);
            TextBlock v = Ui.T(value, 12.5, Ui.ForeB);
            v.TextTrimming = TextTrimming.CharacterEllipsis;
            dock.Children.Add(v);
            return dock;
        }

        FrameworkElement PortRow(LanAudit.PortInfo p)
        {
            var dock = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            Border num = Ui.Pill("TCP " + p.Port, p.Risky ? Ui.Orange : Ui.Teal);
            num.VerticalAlignment = VerticalAlignment.Top;
            num.Margin = new Thickness(0, 1, 12, 0);
            dock.Children.Add(num);
            var sp = new StackPanel();
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(p.Service ?? "Service inconnu", 12.5, Ui.ForeB));
            if (p.Risky) line.Children.Add(Tag("sensible", Ui.Orange));
            sp.Children.Add(line);
            if (!string.IsNullOrEmpty(p.Banner)) sp.Children.Add(Ui.T(p.Banner, 11.5, Ui.DimB));
            dock.Children.Add(sp);
            return dock;
        }

        static string Short(string name)
        {
            int par = name.IndexOf('(');
            if (par > 0) return name.Substring(par).Trim('(', ')', ' ');
            return name;
        }

        static Border Tag(string text, Color c)
        {
            Border b = Ui.Pill(text, c);
            b.Margin = new Thickness(8, 0, 0, 0);
            return b;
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

        static string KindGlyph(string kind)
        {
            switch (kind)
            {
                case "routeur": return "";
                case "pc": return "";
                case "imprimante": return "";
                case "camera": return "";
                default: return "";
            }
        }

        void RenderWifi()
        {
            wifiList.Children.Clear();
            if (wifi == null)
            {
                if (wifiError == "location-off")
                {
                    wifiSection.Visibility = Visibility.Visible;
                    wifiCard.Set("—", "localisation à activer", -1);
                    wifiCard.Warn(true);
                    wifiNote.Text = Loc.S("L'audit Wi-Fi est bloqué par Windows tant que la localisation est désactivée (c'est elle qui autorise la "
                        + "lecture des réseaux sans fil). Activez-la le temps de l'audit, puis relancez l'analyse.");
                    var dock = new DockPanel();
                    Button open = Ui.Mini("Activer la localisation", delegate { OpenSetting("ms-settings:privacy-location"); });
                    open.Margin = new Thickness(12, 0, 0, 0);
                    DockPanel.SetDock(open, Dock.Right);
                    dock.Children.Add(open);
                    Border badge = Ui.Badge("", Ui.Orange, 28);
                    badge.Margin = new Thickness(0, 0, 12, 0);
                    dock.Children.Add(badge);
                    var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    sp.Children.Add(Ui.T("Localisation désactivée", 13.5, Ui.ForeB));
                    sp.Children.Add(Ui.T("Nécessaire à la lecture des réseaux Wi-Fi.", 12, Ui.DimB));
                    dock.Children.Add(sp);
                    wifiList.Children.Add(Ui.Row(dock));
                    return;
                }
                wifiSection.Visibility = wifiError == "no-adapter" || wifiError == "no-service" ? Visibility.Collapsed : Visibility.Visible;
                if (wifiSection.Visibility == Visibility.Visible)
                {
                    wifiNote.Text = Loc.S("Les réseaux Wi-Fi n'ont pas pu être lus.");
                    wifiCard.Set("—", "indisponible", -1);
                }
                else wifiCard.Set("—", "pas de Wi-Fi", -1);
                return;
            }
            wifiSection.Visibility = Visibility.Visible;
            int weak = 0;
            foreach (WifiNet w in wifi) if (w.Open || w.Wep || w.OldWpa) weak++;
            wifiCard.Set(wifi.Count.ToString(), Fr.Count(wifi.Count, "réseau visible", "réseaux visibles"), -1);
            wifiCard.Warn(weak > 0);
            if (wifiError == "location")
                wifiNote.Text = Loc.S("Réseau Wi-Fi actuel ci-dessous. Pour lister aussi les réseaux voisins, Windows 11 demande d'activer la "
                    + "localisation (Paramètres › Confidentialité › Localisation).");
            else
                wifiNote.Text = weak > 0
                    ? Loc.F("{0} à portée (ouvert, WEP ou vieux WPA). Le vôtre devrait être en WPA2 ou WPA3.", Fr.Count(weak, "réseau à la sécurité faible", "réseaux à la sécurité faible"))
                    : "Sécurité des réseaux sans fil autour de vous. Un réseau ouvert ou en WEP ne protège pas ce qui y transite.";
            if (wifi.Count == 0) wifiList.Children.Add(Pad(Ui.T("Aucun réseau Wi-Fi détecté.", 12.5, Ui.DimB)));
            foreach (WifiNet w in wifi) wifiList.Children.Add(BuildWifi(w));
        }

        FrameworkElement BuildWifi(WifiNet w)
        {
            var dock = new DockPanel();
            TextBlock signal = Ui.T(w.Signal > 0 ? w.Signal + " %" : "", 12, Ui.DimB);
            signal.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(signal, Dock.Right);
            dock.Children.Add(signal);

            bool weak = w.Open || w.Wep || w.OldWpa;
            Border badge = Ui.Badge(w.Open || w.Wep ? "" : "", weak ? Ui.Orange : Ui.Green, 28);
            badge.Margin = new Thickness(0, 0, 12, 0);
            dock.Children.Add(badge);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(w.Ssid, 13.5, Ui.ForeB));
            if (w.Connected) line.Children.Add(Tag("Connecté", Ui.Green));
            string tag = w.Open ? "Ouvert, sans mot de passe" : (w.Wep ? "WEP (cassé)" : (w.OldWpa ? "WPA (ancien)" : (w.Auth ?? "Sécurisé")));
            line.Children.Add(Tag(tag, weak ? Ui.Orange : Ui.Green));
            sp.Children.Add(line);
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        public override string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("scope=" + (scope == null ? "aucun" : scope.Network0() + " adapter=" + scope.Adapter + " count=" + scope.Count)
                + " devices=" + (devices == null ? -1 : devices.Count) + " wifi=" + (wifi == null ? -1 : wifi.Count) + " wifiErr=" + wifiError + " summary=" + LastSummary);
            if (devices != null)
                foreach (NetDevice d in devices)
                    sb.AppendLine("device | " + d.Ip + " | " + d.Mac + " | " + d.Vendor + " | " + d.Name + " | " + d.Kind + " | ports=" + string.Join(",", d.OpenPorts.ConvertAll(delegate(int x) { return x.ToString(); }).ToArray()));
            if (wifi != null)
                foreach (WifiNet w in wifi) sb.AppendLine("wifi | " + w.Ssid + " | " + w.Auth + " | " + w.Encryption + " | " + w.Signal + "% | connecté=" + w.Connected + " | faible=" + (w.Open || w.Wep || w.OldWpa));
            return sb.ToString();
        }
    }
}
