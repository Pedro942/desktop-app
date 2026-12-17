using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopApp
{
    /// <summary>What the hub pages share: the configuration, the running manager (absent in test captures), the network monitor.</summary>
    internal static class Services
    {
        /// <summary>Test captures: nothing is written (configuration, log, registry).</summary>
        public static bool ReadOnly;
        public static AppConfig Config;
        public static BoxManager Manager;
        public static NetMonitor Net;
        public static Watchdog Watchdog;

        public static void Save()
        {
            if (ReadOnly || Config == null) return;
            if (Manager != null) Manager.SaveSoon(); else Config.Save();
        }
    }

    /// <summary>One reading of the machine's load.</summary>
    internal class SysSample
    {
        public double Cpu;                 // percent
        public long MemTotal, MemUsed;     // bytes
        public long DiskTotal, DiskFree;   // system drive, bytes
        public string DiskName = "C:";
        public double Down, Up;            // bytes per second
        public long TotalDown, TotalUp;    // since the hub was opened
    }

    internal static class SysInfo
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        public const int HistoryLength = 90;
        public static readonly double[] DownHistory = new double[HistoryLength];
        public static readonly double[] UpHistory = new double[HistoryLength];
        public static SysSample Current = new SysSample();

        static readonly object gate = new object();
        static long lastIdle, lastKernel, lastUser, lastRx = -1, lastTx = -1, sumRx, sumTx;
        static DateTime lastNet;

        public static long AvailableMemory()
        {
            var m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            return GlobalMemoryStatusEx(ref m) ? (long)m.ullAvailPhys : 0;
        }

        /// <summary>Takes a new reading (call it about once a second, from any thread).</summary>
        public static SysSample Sample()
        {
            lock (gate)
            {
                var s = new SysSample();

                long idle, kernel, user;
                if (GetSystemTimes(out idle, out kernel, out user))
                {
                    long total = (kernel - lastKernel) + (user - lastUser); // kernel time includes idle time
                    if (lastKernel != 0 && total > 0) s.Cpu = Math.Max(0, Math.Min(100, 100.0 * (total - (idle - lastIdle)) / total));
                    lastIdle = idle; lastKernel = kernel; lastUser = user;
                }

                var m = new MEMORYSTATUSEX();
                m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref m))
                {
                    s.MemTotal = (long)m.ullTotalPhys;
                    s.MemUsed = (long)(m.ullTotalPhys - m.ullAvailPhys);
                }

                try
                {
                    string root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                    var d = new DriveInfo(root);
                    s.DiskName = root.TrimEnd('\\');
                    s.DiskTotal = d.TotalSize;
                    s.DiskFree = d.AvailableFreeSpace;
                }
                catch { }

                long rx = 0, tx = 0;
                ReadNetwork(out rx, out tx);
                DateTime now = DateTime.UtcNow;
                if (lastRx >= 0)
                {
                    double secs = Math.Max(0.2, (now - lastNet).TotalSeconds);
                    long dr = Math.Max(0, rx - lastRx), dt = Math.Max(0, tx - lastTx);
                    s.Down = dr / secs;
                    s.Up = dt / secs;
                    sumRx += dr;
                    sumTx += dt;
                    Array.Copy(DownHistory, 1, DownHistory, 0, HistoryLength - 1);
                    Array.Copy(UpHistory, 1, UpHistory, 0, HistoryLength - 1);
                    DownHistory[HistoryLength - 1] = s.Down;
                    UpHistory[HistoryLength - 1] = s.Up;
                }
                lastRx = rx; lastTx = tx; lastNet = now;
                s.TotalDown = sumRx;
                s.TotalUp = sumTx;
                Current = s;
                return s;
            }
        }

        /// <summary>Bytes received and sent by the adapters that lead somewhere (they have a gateway); all active ones otherwise.</summary>
        static void ReadNetwork(out long rx, out long tx)
        {
            rx = 0; tx = 0;
            long allRx = 0, allTx = 0;
            bool any = false;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPInterfaceStatistics st = ni.GetIPStatistics();
                    allRx += st.BytesReceived;
                    allTx += st.BytesSent;
                    bool gateway = false;
                    try { gateway = ni.GetIPProperties().GatewayAddresses.Count > 0; } catch { }
                    if (gateway) { rx += st.BytesReceived; tx += st.BytesSent; any = true; }
                }
            }
            catch { }
            if (!any) { rx = allRx; tx = allTx; }
        }
    }

    /// <summary>Facts about running processes that need no special rights.</summary>
    internal static class ProcUtil
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

        static readonly Dictionary<string, string> descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Full path of a process' program, or null when Windows does not tell (protected system processes).</summary>
        public static string PathOf(int pid)
        {
            if (pid <= 4) return null;
            IntPtr h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        /// <summary>The program's own description ("Google Chrome"), or its file name.</summary>
        public static string Describe(string path, string fallback)
        {
            if (string.IsNullOrEmpty(path)) return fallback;
            string d;
            lock (descriptions)
            {
                if (descriptions.TryGetValue(path, out d)) return d;
            }
            d = null;
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                d = v.FileDescription;
                if (d != null) d = d.Trim();
            }
            catch { }
            if (string.IsNullOrEmpty(d)) d = string.IsNullOrEmpty(fallback) ? Path.GetFileNameWithoutExtension(path) : fallback;
            lock (descriptions) { descriptions[path] = d; }
            return d;
        }
    }

    /// <summary>French number formats used across the hub.</summary>
    internal static class Fr
    {
        static readonly System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

        public static string Size(long bytes) { return Cleaning.Fmt.Size(bytes); }

        static System.Globalization.CultureInfo Cul { get { return Loc.Lang == "en" ? System.Globalization.CultureInfo.InvariantCulture : culture; } }

        static System.Globalization.CultureInfo DateCul
        {
            get
            {
                switch (Loc.Lang)
                {
                    case "en": return System.Globalization.CultureInfo.GetCultureInfo("en-US");
                    case "es": return System.Globalization.CultureInfo.GetCultureInfo("es-ES");
                    case "de": return System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                    case "it": return System.Globalization.CultureInfo.GetCultureInfo("it-IT");
                    case "pt": return System.Globalization.CultureInfo.GetCultureInfo("pt-PT");
                    default: return culture;
                }
            }
        }

        public static string Speed(double bytesPerSecond)
        {
            bool isFr = Loc.Lang == "fr";
            string bs = isFr ? "o/s" : "B/s", ks = isFr ? "Ko/s" : "KB/s", ms = isFr ? "Mo/s" : "MB/s";
            if (bytesPerSecond < 1) return "0 " + bs;
            if (bytesPerSecond < 1024) return Math.Round(bytesPerSecond).ToString("N0", Cul) + " " + bs;
            double v = bytesPerSecond / 1024;
            if (v < 1024) return v.ToString(v >= 100 ? "N0" : "N1", Cul) + " " + ks;
            v /= 1024;
            return v.ToString(v >= 100 ? "N0" : "N1", Cul) + " " + ms;
        }

        public static string Percent(double p) { return Math.Round(p).ToString("N0", Cul) + " %"; }

        public static string Count(long n, string one, string many) { return n.ToString("N0", Cul) + " " + Loc.S(n > 1 ? many : one); }

        public static string When(DateTime local)
        {
            DateTime today = DateTime.Today;
            if (local.Date == today) return local.ToString("HH:mm", DateCul);
            if (local.Date == today.AddDays(-1)) return Loc.S("hier ") + local.ToString("HH:mm", DateCul);
            return local.ToString("d MMM HH:mm", DateCul);
        }

        public static string Date(DateTime d) { return d.ToString("d MMM yyyy", DateCul); }
    }
}
