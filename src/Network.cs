using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopApp
{
    /// <summary>A program that has connections open to other machines right now.</summary>
    internal class NetApp
    {
        public string Key;    // program path in lower case, or "nom:process" when Windows hides the path
        public string Path, Name;
        public SigInfo Sig = new SigInfo();
        public readonly List<int> Pids = new List<int>();
        public readonly List<string> Remotes = new List<string>(); // "address:port", one per connection

        public string RemoteSummary(int max)
        {
            var distinct = new List<string>();
            foreach (string r in Remotes) if (!distinct.Contains(r)) distinct.Add(r);
            if (distinct.Count <= max) return string.Join(", ", distinct.ToArray());
            return string.Join(", ", distinct.GetRange(0, max).ToArray()) + " et " + (distinct.Count - max) + " autres";
        }
    }

    /// <summary>
    /// Watches which programs talk to the network, by reading Windows' table of TCP connections every few seconds.
    /// Needs no driver and no administrator rights; the price is that a connection shorter than the interval can be missed.
    /// </summary>
    internal class NetMonitor
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);

        const int IntervalMs = 3000;

        readonly object gate = new object();
        readonly HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly ManualResetEvent wake = new ManualResetEvent(false);
        List<NetApp> current = new List<NetApp>();

        // Usage history (per-day machine totals + per-app presence)
        readonly object histGate = new object();
        readonly List<NetDay> history = new List<NetDay>();
        NetDay today;
        long lastRx = -1, lastTx = -1;
        int flushCounter;
        Thread thread;
        volatile bool stop;
        bool baseline;

        public volatile bool Running;
        public volatile int AppCount;
        public volatile int Version; // changes whenever the list of connected programs changes

        /// <summary>Programs seen on the network for the first time. Raised on a background thread; "silent" for the very first inventory.</summary>
        public event Action<List<NetApp>, bool> Discovered;

        public List<NetApp> Snapshot()
        {
            lock (gate) return new List<NetApp>(current);
        }

        public void Start()
        {
            if (Running) return;
            lock (gate)
            {
                known.Clear();
                AppConfig cfg = Services.Config;
                if (cfg != null && cfg.NetKnown != null) foreach (string k in cfg.NetKnown) known.Add(k);
                baseline = known.Count == 0;
            }
            lock (histGate)
            {
                history.Clear();
                AppConfig cfg = Services.Config;
                if (cfg != null && cfg.NetHistory != null) foreach (NetDay d in cfg.NetHistory) history.Add(d);
                today = null; lastRx = -1; lastTx = -1;
            }
            stop = false;
            wake.Reset();
            Running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "DesktopApp.Network";
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Start();
        }

        public void Stop()
        {
            if (!Running) return;
            stop = true;
            Running = false;
            wake.Set();
            lock (histGate) FlushLocked();
            lock (gate) current = new List<NetApp>();
            AppCount = 0;
            Version++;
        }

        void Loop()
        {
            while (!stop)
            {
                try { Poll(); }
                catch (Exception ex) { Log.Write("Surveillance réseau : " + ex.Message); }
                if (wake.WaitOne(IntervalMs)) break;
            }
        }

        void Poll()
        {
            var byPid = new Dictionary<int, List<string>>();
            ReadTable(2, byPid);   // IPv4
            ReadTable(23, byPid);  // IPv6

            var apps = new Dictionary<string, NetApp>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<int, List<string>> kv in byPid)
            {
                int pid = kv.Key;
                string path = ProcUtil.PathOf(pid);
                string name = null;
                if (path == null)
                {
                    if (pid <= 4) name = "Système Windows";
                    else
                    {
                        try { using (Process p = Process.GetProcessById(pid)) name = p.ProcessName; }
                        catch { continue; } // the process ended meanwhile
                        if (string.Equals(name, "svchost", StringComparison.OrdinalIgnoreCase)) name = "Services Windows";
                    }
                }
                string key = path != null ? path.ToLowerInvariant() : "nom:" + name.ToLowerInvariant();
                NetApp app;
                if (!apps.TryGetValue(key, out app))
                {
                    app = new NetApp { Key = key, Path = path, Name = path != null ? ProcUtil.Describe(path, null) : name };
                    if (path != null) app.Sig = Signature.Check(path);
                    apps[key] = app;
                }
                app.Pids.Add(pid);
                app.Remotes.AddRange(kv.Value);
            }

            var list = new List<NetApp>(apps.Values);
            list.Sort(delegate(NetApp a, NetApp b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });

            var fresh = new List<NetApp>();
            bool silent;
            string before, after;
            lock (gate)
            {
                before = Fingerprint(current);
                after = Fingerprint(list);
                current = list;
                silent = baseline;
                baseline = false;
                foreach (NetApp a in list) if (known.Add(a.Key)) fresh.Add(a);
            }
            AppCount = list.Count;
            if (before != after) Version++;
            AccumulateHistory(list);
            Action<List<NetApp>, bool> handler = Discovered;
            if (fresh.Count > 0 && handler != null) handler(fresh, silent);
        }

        /// <summary>A copy of the per-day usage history, newest first.</summary>
        public List<NetDay> History()
        {
            lock (histGate)
            {
                var copy = new List<NetDay>();
                foreach (NetDay d in history)
                {
                    var nd = new NetDay { Date = d.Date, Down = d.Down, Up = d.Up, Apps = new List<NetUsage>() };
                    if (d.Apps != null) foreach (NetUsage u in d.Apps) nd.Apps.Add(new NetUsage { Key = u.Key, Name = u.Name, Samples = u.Samples, PeakConns = u.PeakConns });
                    copy.Add(nd);
                }
                return copy;
            }
        }

        void AccumulateHistory(List<NetApp> list)
        {
            lock (histGate)
            {
                string date = DateTime.Now.ToString("yyyy-MM-dd");
                if (today == null || today.Date != date)
                {
                    today = new NetDay { Date = date, Apps = new List<NetUsage>() };
                    history.Insert(0, today);
                    while (history.Count > 7) history.RemoveAt(history.Count - 1);
                    lastRx = -1;
                }
                long rx, tx;
                AdapterTotals(out rx, out tx);
                if (lastRx >= 0) { today.Down += Math.Max(0, rx - lastRx); today.Up += Math.Max(0, tx - lastTx); }
                lastRx = rx; lastTx = tx;

                foreach (NetApp app in list)
                {
                    string key = app.Key;
                    if (string.IsNullOrEmpty(key)) continue;
                    NetUsage u = null;
                    foreach (NetUsage x in today.Apps) if (string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)) { u = x; break; }
                    if (u == null) { u = new NetUsage { Key = key, Name = app.Name }; today.Apps.Add(u); }
                    u.Samples++;
                    if (app.Remotes.Count > u.PeakConns) u.PeakConns = app.Remotes.Count;
                    if (!string.IsNullOrEmpty(app.Name)) u.Name = app.Name;
                }
                if (++flushCounter >= 20) { flushCounter = 0; FlushLocked(); }
            }
        }

        void FlushLocked()
        {
            AppConfig cfg = Services.Config;
            if (cfg == null || Services.ReadOnly) return;
            cfg.NetHistory = new List<NetDay>(history);
            try { cfg.Save(); } catch { }
        }

        static void AdapterTotals(out long rx, out long tx)
        {
            rx = 0; tx = 0;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPInterfaceStatistics st = ni.GetIPStatistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
            }
            catch { }
        }

        static string Fingerprint(List<NetApp> apps)
        {
            var sb = new StringBuilder();
            foreach (NetApp a in apps) sb.Append(a.Key).Append('#').Append(a.Remotes.Count).Append(';');
            return sb.ToString();
        }

        /// <summary>Established TCP connections to other machines, grouped by owning process.</summary>
        static void ReadTable(int family, Dictionary<int, List<string>> byPid)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 5, 0); // 5 = TCP_TABLE_OWNER_PID_ALL
            if (size <= 0) return;
            IntPtr buffer = Marshal.AllocHGlobal(size + 4096);
            try
            {
                size += 4096;
                if (GetExtendedTcpTable(buffer, ref size, false, family, 5, 0) != 0) return;
                int count = Marshal.ReadInt32(buffer);
                int rowSize = family == 2 ? 24 : 56;
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = IntPtr.Add(buffer, 4 + i * rowSize);
                    int state, pid, port;
                    IPAddress remote;
                    if (family == 2)
                    {
                        state = Marshal.ReadInt32(row, 0);
                        var addr = new byte[4];
                        Marshal.Copy(IntPtr.Add(row, 12), addr, 0, 4);
                        remote = new IPAddress(addr);
                        port = (Marshal.ReadByte(row, 16) << 8) | Marshal.ReadByte(row, 17);
                        pid = Marshal.ReadInt32(row, 20);
                    }
                    else
                    {
                        var addr = new byte[16];
                        Marshal.Copy(IntPtr.Add(row, 24), addr, 0, 16);
                        remote = new IPAddress(addr);
                        port = (Marshal.ReadByte(row, 44) << 8) | Marshal.ReadByte(row, 45);
                        state = Marshal.ReadInt32(row, 48);
                        pid = Marshal.ReadInt32(row, 52);
                    }
                    if (state != 5) continue; // 5 = connection established
                    if (IPAddress.IsLoopback(remote) || remote.Equals(IPAddress.Any) || remote.Equals(IPAddress.IPv6Any)) continue;
                    if (remote.IsIPv4MappedToIPv6)
                    {
                        remote = remote.MapToIPv4();
                        if (IPAddress.IsLoopback(remote)) continue;
                    }
                    List<string> list;
                    if (!byPid.TryGetValue(pid, out list)) { list = new List<string>(); byPid[pid] = list; }
                    list.Add((remote.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "[" + remote + "]" : remote.ToString()) + ":" + port);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    /// <summary>Reads the Windows firewall, and adds or removes this app's own blocking rules (each change asks for administrator approval).</summary>
    internal static class Firewall
    {
        public const string Prefix = "Desktop App - bloqué - ";

        static dynamic Policy()
        {
            Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            return t == null ? null : Activator.CreateInstance(t);
        }

        /// <summary>Is the Windows firewall on for the network in use? null when it cannot be read.</summary>
        public static bool? WindowsFirewallOn()
        {
            try
            {
                dynamic policy = Policy();
                if (policy == null) return null;
                int profiles = (int)policy.CurrentProfileTypes;
                bool any = false, on = true;
                foreach (int p in new[] { 1, 2, 4 }) // domain, private, public
                {
                    if ((profiles & p) == 0) continue;
                    any = true;
                    if (!(bool)policy.FirewallEnabled[p]) on = false;
                }
                return any ? on : (bool?)null;
            }
            catch { return null; }
        }

        /// <summary>Programs that one of this app's rules blocks (paths in lower case).</summary>
        public static HashSet<string> BlockedPaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                dynamic policy = Policy();
                if (policy == null) return set;
                foreach (dynamic rule in policy.Rules)
                {
                    string name = rule.Name as string;
                    if (name == null || !name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                    if (!(bool)rule.Enabled || (int)rule.Action != 0) continue; // 0 = block
                    string app = rule.ApplicationName as string;
                    if (!string.IsNullOrEmpty(app)) set.Add(app.ToLowerInvariant());
                }
            }
            catch (Exception ex) { Log.Write("Lecture du pare-feu : " + ex.Message); }
            return set;
        }

        static string RuleName(string path) { return Prefix + System.IO.Path.GetFileName(path); }

        public static string BlockArguments(string path)
        {
            return "advfirewall firewall add rule name=\"" + RuleName(path) + "\" dir=out action=block enable=yes profile=any program=\"" + path + "\"";
        }

        public static string UnblockArguments(string path)
        {
            return "advfirewall firewall delete rule name=\"" + RuleName(path) + "\" program=\"" + path + "\"";
        }

        /// <summary>Runs netsh with administrator rights (Windows asks the user). False when refused or failed.</summary>
        static bool Elevated(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "netsh.exe"), arguments);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    return p.WaitForExit(30000) && p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                Log.Write("Pare-feu : " + ex.Message); // typically: the administrator prompt was declined
                return false;
            }
        }

        public static bool Block(string path) { return path.IndexOf('"') < 0 && Elevated(BlockArguments(path)); }
        public static bool Unblock(string path) { return path.IndexOf('"') < 0 && Elevated(UnblockArguments(path)); }
    }

    /// <summary>Download and upload speed over the last minute and a half.</summary>
    internal class NetGraph : FrameworkElement
    {
        static readonly Pen GridPen = MakePen(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), 1);
        static readonly Pen DownPen = MakePen(Ui.Green, 2);
        static readonly Pen UpPen = MakePen(Ui.Blue, 2);
        static readonly Brush DownFill = MakeFill(Ui.Green);

        public double Peak;

        static Pen MakePen(Color c, double t)
        {
            var p = new Pen(new SolidColorBrush(c), t) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        static Brush MakeFill(Color c)
        {
            var b = new LinearGradientBrush(Color.FromArgb(0x50, c.R, c.G, c.B), Color.FromArgb(0x00, c.R, c.G, c.B), 90);
            b.Freeze();
            return b;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 10 || h < 10) return;
            for (int i = 0; i <= 3; i++)
            {
                double y = Math.Round(h * i / 3.0) + 0.5;
                if (y > h) y = h - 0.5;
                dc.DrawLine(GridPen, new Point(0, y), new Point(w, y));
            }
            double[] down = SysInfo.DownHistory, up = SysInfo.UpHistory;
            double peak = 20 * 1024; // the scale never drops below 20 Ko/s, so an idle line stays flat
            for (int i = 0; i < down.Length; i++) peak = Math.Max(peak, Math.Max(down[i], up[i]));
            Peak = peak;
            dc.DrawGeometry(DownFill, null, Shape(down, w, h, peak, true));
            dc.DrawGeometry(null, DownPen, Shape(down, w, h, peak, false));
            dc.DrawGeometry(null, UpPen, Shape(up, w, h, peak, false));
        }

        static Geometry Shape(double[] values, double w, double h, double peak, bool closed)
        {
            var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                int n = values.Length;
                double step = w / (n - 1);
                if (closed) c.BeginFigure(new Point(0, h), true, true);
                for (int i = 0; i < n; i++)
                {
                    var pt = new Point(i * step, h - 1 - (h - 6) * Math.Min(1, values[i] / peak));
                    if (i == 0 && !closed) c.BeginFigure(pt, false, false);
                    else c.LineTo(pt, true, true);
                }
                if (closed) c.LineTo(new Point(w, h), true, true);
            }
            g.Freeze();
            return g;
        }
    }

    internal class NetworkPage : HubPage
    {
        public override string Key { get { return "reseau"; } }
        public override string Title { get { return "Réseau"; } }
        public override string Glyph { get { return "\uE774"; } }
        public override Color Accent { get { return Ui.Blue; } }

        TextBlock subtitle, downText, upText, totalText, scaleText, fwText, appsNote, histNote;
        NetGraph graph;
        StackPanel appList, alertList, histDays, histApps;
        int histTick;
        Border alertCard;
        CheckBox watch, notify;
        HashSet<string> blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool? firewallOn;
        bool loadingFirewall, working;
        int shownVersion = -1, shownAlerts = -1;

        public override bool Busy { get { return loadingFirewall || working || (Services.Net != null && Services.Net.Running && Services.Net.Version == 0); } }

        public override FrameworkElement Build()
        {
            AppConfig cfg = Services.Config;
            var body = new StackPanel();

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Live traffic
            var traffic = new DockPanel();
            var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            legend.Children.Add(Dot(Ui.Green));
            downText = Ui.T("↓ 0 o/s", 14, Ui.ForeB, FontWeights.SemiBold);
            downText.Margin = new Thickness(7, 0, 20, 0);
            legend.Children.Add(downText);
            legend.Children.Add(Dot(Ui.Blue));
            upText = Ui.T("↑ 0 o/s", 14, Ui.ForeB, FontWeights.SemiBold);
            upText.Margin = new Thickness(7, 0, 20, 0);
            legend.Children.Add(upText);
            DockPanel.SetDock(legend, Dock.Top);
            traffic.Children.Add(legend);
            var foot = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            totalText = Ui.T("", 11, Ui.FaintB);
            DockPanel.SetDock(totalText, Dock.Right);
            foot.Children.Add(totalText);
            scaleText = Ui.T("", 11, Ui.FaintB);
            foot.Children.Add(scaleText);
            DockPanel.SetDock(foot, Dock.Bottom);
            traffic.Children.Add(foot);
            graph = new NetGraph { Height = 118 };
            traffic.Children.Add(graph);
            top.Children.Add(Ui.Card(traffic));

            // Watching options
            var opts = new StackPanel();
            opts.Children.Add(Ui.H2("Surveillance"));
            watch = Ui.Switch(cfg.NetMonitor);
            watch.Click += delegate
            {
                if (Services.ReadOnly) return;
                cfg.NetMonitor = watch.IsChecked == true;
                if (cfg.NetMonitor) Services.Net.Start(); else Services.Net.Stop();
                Services.Save();
                shownVersion = -1;
            };
            opts.Children.Add(Option("Surveiller les connexions", "Relève quelles applications utilisent le réseau.", watch));
            notify = Ui.Switch(cfg.NetNotify);
            notify.Click += delegate
            {
                if (Services.ReadOnly) return;
                cfg.NetNotify = notify.IsChecked == true;
                Services.Save();
            };
            opts.Children.Add(Option("Me prévenir", "Notification quand une application se connecte pour la première fois.", notify));
            fwText = Ui.Para("Pare-feu Windows : lecture…", 12, Ui.DimB);
            fwText.Margin = new Thickness(0, 14, 0, 0);
            opts.Children.Add(fwText);
            Border optCard = Ui.Card(opts);
            Grid.SetColumn(optCard, 2);
            top.Children.Add(optCard);
            body.Children.Add(top);

            // Connected applications
            var apps = new StackPanel();
            apps.Children.Add(Ui.H2("Applications connectées"));
            appsNote = Ui.T("", 12, Ui.DimB);
            apps.Children.Add(appsNote);
            appList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            apps.Children.Add(appList);
            Border appCard = Ui.Card(apps);
            appCard.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(appCard);

            // Alerts
            var alerts = new StackPanel();
            var alertHead = new DockPanel();
            Button clear = Ui.Mini("Effacer", delegate
            {
                if (Services.ReadOnly) return;
                cfg.NetAlerts.Clear();
                Services.Save();
                shownAlerts = -1;
                RenderAlerts();
            });
            DockPanel.SetDock(clear, Dock.Right);
            alertHead.Children.Add(clear);
            alertHead.Children.Add(Ui.H2("Premières connexions"));
            alerts.Children.Add(alertHead);
            alertList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            alerts.Children.Add(alertList);
            alertCard = Ui.Card(alerts);
            alertCard.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(alertCard);

            var hist = new StackPanel();
            hist.Children.Add(Ui.H2("Historique réseau (7 derniers jours)"));
            histNote = Ui.T("Données échangées par jour, et les applications les plus actives sur le réseau. L'activité est mesurée au temps de connexion (Windows ne donne pas le détail des octets par application).", 12, Ui.DimB);
            histNote.TextWrapping = TextWrapping.Wrap;
            hist.Children.Add(histNote);
            histDays = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            hist.Children.Add(histDays);
            histApps = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            hist.Children.Add(histApps);
            Border hc = Ui.Card(hist);
            hc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(hc);

            return Frame("Qui utilise votre connexion, en ce moment.", out subtitle, null, Ui.Scroll(body));
        }

        static FrameworkElement Dot(Color c)
        {
            return new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = Ui.B(c), VerticalAlignment = VerticalAlignment.Center };
        }

        static FrameworkElement Option(string text, string desc, CheckBox sw)
        {
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            sp.Children.Add(Ui.T(text, 13.5, Ui.ForeB));
            sp.Children.Add(Ui.Para(desc, 12, Ui.DimB));
            row.Children.Add(sp);
            return row;
        }

        public override void Shown()
        {
            shownVersion = -1;
            shownAlerts = -1;
            LoadFirewall();
            RenderHistory();
        }

        void RenderHistory()
        {
            NetMonitor net = Services.Net;
            if (net == null || histDays == null) return;
            List<NetDay> days = net.History();
            histDays.Children.Clear();
            histApps.Children.Clear();
            if (days.Count == 0)
            {
                histDays.Children.Add(Ui.T("L'historique se remplit au fil de l'eau ; revenez plus tard.", 12.5, Ui.DimB));
                return;
            }
            long peak = 1;
            foreach (NetDay d in days) peak = Math.Max(peak, d.Down + d.Up);
            foreach (NetDay d in days)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                TextBlock date = Ui.T(DayLabel(d.Date), 12.5, Ui.ForeB);
                date.Width = 86;
                row.Children.Add(date);
                TextBlock vol = Ui.T("↓ " + Fr.Size(d.Down) + "   ↑ " + Fr.Size(d.Up), 12, Ui.DimB);
                vol.Width = 220;
                DockPanel.SetDock(vol, Dock.Right);
                vol.TextAlignment = TextAlignment.Right;
                row.Children.Add(vol);
                var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.B(Ui.Fore, 0x16), Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.B(Ui.Green), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, 300.0 * (d.Down + d.Up) / peak) };
                track.Child = fill;
                row.Children.Add(track);
                histDays.Children.Add(row);
            }

            // Top apps by activity across the week.
            var totals = new Dictionary<string, NetUsage>(StringComparer.OrdinalIgnoreCase);
            foreach (NetDay d in days)
                if (d.Apps != null)
                    foreach (NetUsage u in d.Apps)
                    {
                        NetUsage t;
                        if (!totals.TryGetValue(u.Key, out t)) { t = new NetUsage { Key = u.Key, Name = u.Name }; totals[u.Key] = t; }
                        t.Samples += u.Samples;
                        if (u.PeakConns > t.PeakConns) t.PeakConns = u.PeakConns;
                        if (!string.IsNullOrEmpty(u.Name)) t.Name = u.Name;
                    }
            var top = new List<NetUsage>(totals.Values);
            top.Sort(delegate(NetUsage a, NetUsage b) { return b.Samples.CompareTo(a.Samples); });
            if (top.Count > 0)
            {
                TextBlock h = Ui.T("Applications les plus actives", 13, Ui.ForeB, FontWeights.SemiBold);
                h.Margin = new Thickness(12, 8, 0, 2);
                histApps.Children.Add(h);
                long maxS = 1;
                foreach (NetUsage u in top) maxS = Math.Max(maxS, u.Samples);
                int n = 0;
                foreach (NetUsage u in top)
                {
                    if (++n > 8) break;
                    var dock = new DockPanel();
                    TextBlock t = Ui.T(ActiveTime(u.Samples), 12, Ui.ForeB, FontWeights.SemiBold);
                    t.Width = 150; t.TextAlignment = TextAlignment.Right; t.Margin = new Thickness(12, 0, 0, 0);
                    DockPanel.SetDock(t, Dock.Right);
                    dock.Children.Add(t);
                    string path = u.Key != null && u.Key.StartsWith("nom:") ? null : u.Key;
                    FrameworkElement icon = path != null ? Ui.AppIcon(path, 22) : (FrameworkElement)Ui.Badge("", Ui.Gray, 22);
                    icon.Margin = new Thickness(0, 0, 10, 0);
                    dock.Children.Add(icon);
                    var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    sp.Children.Add(Ui.T(u.Name ?? "Application", 13, Ui.ForeB));
                    ProgressBar bar = Ui.Bar(Ui.Blue);
                    bar.Value = 100.0 * u.Samples / maxS;
                    bar.Margin = new Thickness(0, 3, 0, 0);
                    sp.Children.Add(bar);
                    dock.Children.Add(sp);
                    histApps.Children.Add(Ui.Row(dock));
                }
            }
        }

        static string DayLabel(string iso)
        {
            DateTime d;
            if (!DateTime.TryParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) return iso;
            if (d.Date == DateTime.Today) return "Aujourd'hui";
            if (d.Date == DateTime.Today.AddDays(-1)) return "Hier";
            return d.ToString("ddd d MMM", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        }

        static string ActiveTime(int samples)
        {
            int secs = samples * 3; // one sample per ~3 s poll
            if (secs < 90) return "actif " + secs + " s";
            int mins = secs / 60;
            if (mins < 90) return "actif " + mins + " min";
            return "actif " + (mins / 60) + " h " + (mins % 60) + " min";
        }

        void LoadFirewall()
        {
            if (loadingFirewall) return;
            loadingFirewall = true;
            bool? on = null;
            Ui.Run<HashSet<string>>(delegate { on = Firewall.WindowsFirewallOn(); return Firewall.BlockedPaths(); }, delegate(HashSet<string> set)
            {
                loadingFirewall = false;
                firewallOn = on;
                blocked = set ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                fwText.Text = on == true
                    ? "Pare-feu Windows actif : « Bloquer » y ajoute une règle, après votre accord d'administrateur."
                    : (on == false
                        ? "Le pare-feu Windows est désactivé (un autre pare-feu a pu le remplacer) : une règle « Bloquer » y serait ajoutée mais sans effet."
                        : "L'état du pare-feu Windows n'a pas pu être lu.");
                fwText.Foreground = on == false ? Ui.B(Ui.Yellow) : Ui.DimB;
                shownVersion = -1;
                RenderApps();
            });
        }

        public override void Tick(SysSample s)
        {
            if (graph == null || s == null) return;
            downText.Text = "↓ " + Fr.Speed(s.Down);
            upText.Text = "↑ " + Fr.Speed(s.Up);
            totalText.Text = Loc.F("Depuis l'ouverture : {0} reçus, {1} envoyés", Fr.Size(s.TotalDown), Fr.Size(s.TotalUp));
            graph.InvalidateVisual();
            scaleText.Text = Loc.F("90 dernières secondes · échelle {0}", Fr.Speed(graph.Peak));
            RenderApps();
            RenderAlerts();
            if (++histTick % 15 == 0) RenderHistory();
        }

        void RenderApps()
        {
            NetMonitor net = Services.Net;
            if (net == null || appList == null) return;
            if (net.Version == shownVersion) return;
            if (appList.IsMouseOver && shownVersion >= 0) return; // do not swap a row from under the pointer
            shownVersion = net.Version;
            appList.Children.Clear();
            if (!net.Running)
            {
                subtitle.Text = Loc.S("La surveillance est arrêtée.");
                appsNote.Text = Loc.S("Activez « Surveiller les connexions » pour voir les applications.");
                return;
            }
            List<NetApp> apps = net.Snapshot();
            int conns = 0;
            foreach (NetApp a in apps) conns += a.Remotes.Count;
            subtitle.Text = Loc.F("{0} le réseau en ce moment · {1}.", Fr.Count(apps.Count, "application utilise", "applications utilisent"), Fr.Count(conns, "connexion", "connexions"));
            appsNote.Text = Loc.S("Connexions TCP établies vers d'autres machines, relevées toutes les 3 secondes.");
            foreach (NetApp app in apps) appList.Children.Add(BuildRow(app));
        }

        FrameworkElement BuildRow(NetApp app)
        {
            var dock = new DockPanel();
            bool isBlocked = app.Path != null && blocked.Contains(app.Path);

            if (app.Path != null)
            {
                Button b = Ui.Mini(isBlocked ? "Débloquer" : "Bloquer", null);
                b.Margin = new Thickness(12, 0, 0, 0);
                b.ToolTip = isBlocked
                    ? "Retire la règle du pare-feu Windows qui empêche ce programme de se connecter."
                    : "Ajoute au pare-feu Windows une règle qui empêche ce programme d'ouvrir des connexions. Windows demandera votre accord.";
                b.Click += delegate { Toggle(app, !isBlocked); };
                DockPanel.SetDock(b, Dock.Right);
                dock.Children.Add(b);
            }

            TextBlock count = Ui.T(Fr.Count(app.Remotes.Count, "connexion", "connexions"), 12.5, Ui.ForeB, FontWeights.SemiBold);
            count.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            dock.Children.Add(count);

            FrameworkElement icon = app.Path != null ? Ui.AppIcon(app.Path, 24) : (FrameworkElement)Ui.Badge("\uE770", Ui.Gray, 24);
            icon.Margin = new Thickness(0, 0, 12, 0);
            dock.Children.Add(icon);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(app.Name, 13.5, Ui.ForeB));
            // Windows hides the program file of protected services (system services, antivirus) from ordinary programs.
            Border pill = app.Path == null ? Ui.Pill("Service protégé", Ui.Gray) : Ui.Pill(isBlocked ? "Bloqué" : app.Sig.Label, isBlocked ? Ui.Red : app.Sig.Tint);
            pill.Margin = new Thickness(10, 0, 0, 0);
            line.Children.Add(pill);
            sp.Children.Add(line);
            TextBlock remotes = Ui.T(Loc.F("vers {0}", app.RemoteSummary(3)), 11.5, Ui.DimB);
            remotes.ToolTip = (app.Path ?? app.Name) + "\n" + string.Join("\n", app.Remotes.ToArray());
            sp.Children.Add(remotes);
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void Toggle(NetApp app, bool block)
        {
            if (working || Services.ReadOnly) return;
            string title = block ? Loc.F("Bloquer « {0} » ?", app.Name) : Loc.F("Débloquer « {0} » ?", app.Name);
            string message = block
                ? "Une règle sera ajoutée au pare-feu Windows pour empêcher ce programme d'ouvrir des connexions :\n" + app.Path
                    + "\n\nWindows va vous demander l'autorisation d'administrateur. Vous pourrez débloquer le programme ici à tout moment."
                    + (firewallOn == false ? "\n\nAttention : le pare-feu Windows est désactivé, la règle n'aura pas d'effet tant qu'il le reste." : "")
                : "La règle du pare-feu Windows qui bloque ce programme sera retirée. Windows va vous demander l'autorisation d'administrateur.";
            if (!Ui.Confirm(Hub, title, message, block ? "Bloquer" : "Débloquer", block)) return;
            working = true;
            string path = app.Path;
            Ui.Run<bool>(delegate { return block ? Firewall.Block(path) : Firewall.Unblock(path); }, delegate(bool ok)
            {
                working = false;
                if (!ok) Ui.Tell(Hub, "Rien n'a été modifié", "Le pare-feu n'a pas été changé : l'autorisation a été refusée, ou Windows a rejeté la règle.");
                LoadFirewall();
            });
        }

        void RenderAlerts()
        {
            AppConfig cfg = Services.Config;
            if (cfg == null || alertList == null) return;
            if (cfg.NetAlerts.Count == shownAlerts) return;
            shownAlerts = cfg.NetAlerts.Count;
            alertList.Children.Clear();
            if (cfg.NetAlerts.Count == 0)
            {
                TextBlock none = Ui.T("Aucune nouvelle application depuis le premier relevé. Les prochaines apparaîtront ici.", 12.5, Ui.DimB);
                none.Margin = new Thickness(12, 6, 12, 8);
                alertList.Children.Add(none);
                return;
            }
            int n = 0;
            foreach (NetAlert a in cfg.NetAlerts)
            {
                if (++n > 30) break;
                var dock = new DockPanel();
                DateTime when;
                TextBlock time = Ui.T(DateTime.TryParse(a.Time, null, System.Globalization.DateTimeStyles.RoundtripKind, out when) ? Fr.When(when.ToLocalTime()) : "", 12, Ui.DimB);
                time.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(time, Dock.Right);
                dock.Children.Add(time);
                FrameworkElement icon = string.IsNullOrEmpty(a.Path) ? (FrameworkElement)Ui.Badge("\uE770", Ui.Gray, 24) : Ui.AppIcon(a.Path, 24);
                icon.Margin = new Thickness(0, 0, 12, 0);
                dock.Children.Add(icon);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(Ui.T(a.Name, 13.5, Ui.ForeB));
                if (!string.IsNullOrEmpty(a.Signature))
                {
                    Border pill = Ui.Pill(a.Signature, a.Signed ? Ui.Green : Ui.Yellow);
                    pill.Margin = new Thickness(10, 0, 0, 0);
                    line.Children.Add(pill);
                }
                sp.Children.Add(line);
                TextBlock detail = Ui.T(Loc.S("Première connexion") + (string.IsNullOrEmpty(a.Remote) ? "" : Loc.F(" vers {0}", a.Remote)), 11.5, Ui.DimB);
                detail.ToolTip = a.Path;
                sp.Children.Add(detail);
                dock.Children.Add(sp);
                alertList.Children.Add(Ui.Row(dock));
            }
        }

        public override string Report()
        {
            var sb = new StringBuilder();
            NetMonitor net = Services.Net;
            sb.AppendLine("running=" + (net != null && net.Running) + " apps=" + (net == null ? -1 : net.AppCount) + " firewall=" + firewallOn + " blocked=" + blocked.Count
                + " alerts=" + (Services.Config == null ? -1 : Services.Config.NetAlerts.Count));
            sb.AppendLine("subtitle=" + subtitle.Text);
            if (net != null)
                foreach (NetApp a in net.Snapshot())
                    sb.AppendLine("app | " + a.Name + " | " + a.Sig.State + " | " + a.Sig.Publisher + " | conns=" + a.Remotes.Count + " | " + a.RemoteSummary(3) + " | " + a.Path);
            sb.AppendLine("block-args: " + Firewall.BlockArguments(@"C:\Dossier test\appli.exe"));
            sb.AppendLine("unblock-args: " + Firewall.UnblockArguments(@"C:\Dossier test\appli.exe"));
            return sb.ToString();
        }
    }
}
