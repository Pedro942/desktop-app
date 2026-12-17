using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Desktop App")]
[assembly: System.Reflection.AssemblyProduct("Desktop App")]
[assembly: System.Reflection.AssemblyDescription("Bureau, vitesse et sécurité de Windows, en un seul outil")]
[assembly: System.Reflection.AssemblyVersion("3.6.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("3.6.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace DesktopApp
{
    internal static class Program
    {
        public const string QuitEventName = "DesktopApp.Quit.v1";
        public const string SearchEventName = "DesktopApp.Search.v1";
        public const string ToggleEventName = "DesktopApp.Toggle.v1";
        public const string MenuEventName = "DesktopApp.Menu.v1";
        public const string SettingsEventName = "DesktopApp.Settings.v1";
        public const string HubEventName = "DesktopApp.Hub.v1";

        static bool Signal(string name)
        {
            try
            {
                EventWaitHandle ev;
                if (!EventWaitHandle.TryOpenExisting(name, out ev)) return false;
                ev.Set();
                ev.Dispose();
                return true;
            }
            catch { return false; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Contains("--quit")) { Signal(QuitEventName); return 0; }
            if (args.Contains("--search")) { Signal(SearchEventName); return 0; }
            if (args.Contains("--toggle")) { Signal(ToggleEventName); return 0; }
            if (args.Contains("--menu")) { Signal(MenuEventName); return 0; }
            if (args.Contains("--settings")) { Signal(SettingsEventName); return 0; }
            if (args.Contains("--hub")) { Signal(HubEventName); return 0; }
            int li = Array.IndexOf(args, "--lang");
            if (li >= 0 && li + 1 < args.Length && Loc.IsLang(args[li + 1])) { Loc.Lang = args[li + 1]; Loc.Forced = true; }
            int si = Array.IndexOf(args, "--hub-shot");
            if (si >= 0 && si + 1 < args.Length) return HubShot.Run(args, args[si + 1]);
            int vsi = Array.IndexOf(args, "--voicebar-shot");
            if (vsi >= 0 && vsi + 1 < args.Length) return VoiceBar.Shot(args, args[vsi + 1]);
            int ri = Array.IndexOf(args, "--report");
            if (ri >= 0 && ri + 1 < args.Length)
            {
                // Headless security report (read-only): nothing is written but the report file.
                Services.ReadOnly = true;
                Services.Config = AppConfig.Load();
                Services.Net = new NetMonitor();
                Services.Net.Start();
                Thread.Sleep(3500);
                try { Reporting.Write(args[ri + 1], Reporting.Build(null)); }
                catch (Exception ex) { try { System.IO.File.WriteAllText(args[ri + 1] + ".err.txt", ex.ToString()); } catch { } return 1; }
                return 0;
            }
            int hi = Array.IndexOf(args, "--harden");
            if (hi >= 0 && hi + 1 < args.Length) return Harden.Apply(args[hi + 1]);
            int hai = Array.IndexOf(args, "--harden-all");
            if (hai >= 0 && hai + 1 < args.Length) return Harden.ApplyMany(args[hai + 1]);
            int bpi = Array.IndexOf(args, "--boot-perf");
            if (bpi >= 0 && bpi + 1 < args.Length)
            {
                // Reads the Windows boot-performance log (needs the admin rights this elevated launch provides).
                try { File.WriteAllText(args[bpi + 1], BootPerfReader.Read().ToText()); } catch { }
                return 0;
            }
            int ei = Array.IndexOf(args, "--eicar-test");
            if (ei >= 0 && ei + 1 < args.Length)
            {
                // Headless antivirus self-test (verification aid): drops the harmless EICAR file, reports the result.
                Services.ReadOnly = true;
                EicarResult r = DefenseTest.RunEicar();
                try { File.WriteAllText(args[ei + 1], "outcome=" + r.Outcome + " waited=" + r.WaitedMs + "ms avOn=" + r.AvOn + " av=" + r.AvName + " | " + r.AvDetail + (r.Error != null ? " err=" + r.Error : "")); } catch { }
                return r.Outcome == AvOutcome.Neutralized ? 0 : 1;
            }
            int ai = Array.IndexOf(args, "--deep-audit");
            if (ai >= 0 && ai + 1 < args.Length)
            {
                // Headless deep audit of the user's own devices (verification aid): read-only reconnaissance.
                Services.ReadOnly = true;
                var sb = new System.Text.StringBuilder();
                foreach (DeviceAudit a in DeepAudit.Run(null))
                {
                    sb.AppendLine("device " + a.Device.Ip + " | " + a.Device.Name + " | worst=" + a.Worst + " | ports=" + a.Ports.Count + " | weak=" + a.Weaknesses.Count);
                    foreach (Weakness w in a.Weaknesses) sb.AppendLine("   " + w.Sev + " | " + w.Title + " | " + w.Detail);
                }
                try { File.WriteAllText(args[ai + 1], sb.ToString()); } catch { }
                return 0;
            }
            int rti = Array.IndexOf(args, "--residue-test");
            if (rti >= 0 && rti + 2 < args.Length)
            {
                // Read-only residue finder for a program name (verification aid): lists leftover folders, deletes nothing.
                Services.ReadOnly = true;
                string want = args[rti + 1];
                var sb = new System.Text.StringBuilder();
                Storage.InstalledProgram found = null;
                foreach (Storage.InstalledProgram p in Storage.Programs.List())
                    if (p.Name != null && p.Name.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0) { found = p; break; }
                if (found == null) sb.AppendLine("program not found: " + want);
                else
                {
                    sb.AppendLine("program=" + found.Name + " | location=" + found.Location);
                    foreach (Storage.ResidueItem it in Storage.Residue.Find(found)) sb.AppendLine("residue | " + Fr.Size(it.Size) + " | " + it.Path);
                }
                try { File.WriteAllText(args[rti + 2], sb.ToString()); } catch { }
                return 0;
            }
            int nti = Array.IndexOf(args, "--net-audit-test");
            if (nti >= 0 && nti + 1 < args.Length)
            {
                // Read-only: runs the real deep audit and prints the exact alerts the weekly Veille check would emit
                // (baseline empty => every finding is "new", like the first pass). Same title/detail/key as Watchdog.CheckNetAudit.
                Services.ReadOnly = true;
                var sb = new System.Text.StringBuilder();
                int alerts = 0;
                foreach (DeviceAudit a in DeepAudit.Run(null))
                    foreach (Weakness w in a.Weaknesses)
                    {
                        sb.AppendLine("ALERT S" + (w.Sev == VulnSev.High ? 2 : 1) + " | Nouvelle faiblesse réseau : " + w.Title
                            + " | " + a.Device.Name + " (" + a.Device.Ip + ") — " + w.Detail + " | key=" + DeepAudit.Key(a, w));
                        alerts++;
                    }
                sb.Insert(0, "alerts=" + alerts + " (diff vs référence vide = tout est nouveau, comme au 1er passage)\n");
                try { File.WriteAllText(args[nti + 1], sb.ToString()); } catch { }
                return 0;
            }
            int bfi = Array.IndexOf(args, "--bigfiles-test");
            if (bfi >= 0 && bfi + 2 < args.Length)
            {
                // Read-only big-files scan + advice (verification aid): proves the scan completes quickly and shows the per-file verdict.
                Services.ReadOnly = true;
                var sb = new System.Text.StringBuilder();
                string root = args[bfi + 1];
                long walked = 0;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var progs = Storage.Advisor.ProgramRoots();
                var files = Storage.BigFiles.Find(root, 40, System.Threading.CancellationToken.None, delegate(long s) { walked = s; });
                sw.Stop();
                long total = 0, safe = 0;
                foreach (Storage.BigFile f in files) { total += f.Size; if (Storage.Advisor.For(f.Path, progs).Level == Storage.Keepness.Safe) safe += f.Size; }
                sb.AppendLine("root=" + root + " top=" + files.Count + " total=" + Fr.Size(total) + " safe=" + Fr.Size(safe) + " walked~=" + walked + " in " + sw.ElapsedMilliseconds + "ms");
                foreach (Storage.BigFile f in files)
                {
                    Storage.FileAdvice a = Storage.Advisor.For(f.Path, progs);
                    sb.AppendLine(a.Level + " [" + a.Tag + "] " + Fr.Size(f.Size) + " | " + f.Path + " | " + a.Note);
                }
                try { File.WriteAllText(args[bfi + 2], sb.ToString()); } catch { }
                return 0;
            }
            int gi = Array.IndexOf(args, "--guard");
            if (gi >= 0 && gi + 1 < args.Length) return Guard.Run(args[gi + 1]);
            if (args.Contains("--restore-icons"))
            {
                var m = new BoxManager(args);
                m.FindDesktop();
                m.RestoreNativeIcons();
                return 0;
            }

            bool created;
            using (var mutex = new Mutex(true, "DesktopApp.SingleInstance.v1", out created))
            {
                if (!created)
                {
                    // Already running (e.g. the desktop shortcut was opened again): show its main window.
                    if (!args.Contains("--background")) Signal(HubEventName);
                    return 0;
                }
                try { Native.SetPreferredAppMode(1); Native.FlushMenuThemes(); } catch { }
                WF.Application.EnableVisualStyles();

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                // Pick the hub palette before the Theme dictionary is built, so both match the saved choice.
                try { AppConfig cfg0 = AppConfig.Load(); if (cfg0 != null && Ui.IsAccent(cfg0.Accent)) Ui.AccentName = cfg0.Accent; Ui.ApplyTheme(cfg0 != null && cfg0.LightTheme); } catch { }
                try { app.Resources.MergedDictionaries.Add(Theme.Load()); }
                catch (Exception ex) { Log.Write("Thème : " + ex.Message); }

                var mgr = new BoxManager(args);
                app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    Log.Write("Erreur : " + e.Exception);
                    e.Handled = true;
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Log.Write("Erreur fatale : " + e.ExceptionObject);
                    mgr.RestoreNativeIcons();
                };
                // Safety net: never leave the Windows proxy pointing at a relay that is gone with the app.
                AppDomain.CurrentDomain.ProcessExit += delegate { ProxyEngine.OnAppExit(); };
                // Opened by hand (shortcut, Start menu): show the main window. Windows start-up and the guard pass --background.
                bool background = args.Contains("--background");
                app.Startup += delegate
                {
                    mgr.Start();
                    if (!background) mgr.ShowHub(null);
                };
                app.SessionEnding += delegate { mgr.SignalCleanExit(); }; // Windows is closing the session: nothing to rescue
                app.Run();
                mgr.Stop();
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }

    /// <summary>
    /// Safety net, run as a second tiny process ("DesktopApp.exe --guard pid"). If the main process is
    /// killed (task manager, "optimizer" tools...) it cannot give the Windows icons back itself, which
    /// would leave an empty desktop: the guard does it and starts the app again.
    /// </summary>
    internal static class Guard
    {
        public const string CleanEventPrefix = "DesktopApp.CleanExit.";

        public static int Run(string pidText)
        {
            int pid;
            if (!int.TryParse(pidText, out pid)) return 1;
            System.Diagnostics.Process main = null;
            DateTime started = DateTime.Now;
            try
            {
                main = System.Diagnostics.Process.GetProcessById(pid);
                started = main.StartTime;
            }
            catch { main = null; }

            var clean = new EventWaitHandle(false, EventResetMode.ManualReset, CleanEventPrefix + pid);
            if (main != null)
            {
                try
                {
                    var exited = new ManualResetEvent(false);
                    exited.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(main.Handle, false);
                    if (WaitHandle.WaitAny(new WaitHandle[] { clean, exited }) == 0) return 0; // normal quit
                }
                catch
                {
                    try { main.WaitForExit(); } catch { }
                }
            }
            Thread.Sleep(300);
            if (clean.WaitOne(0)) return 0;

            // The app vanished without its normal shutdown.
            var m = new BoxManager(new string[0]);
            m.FindDesktop();
            m.RestoreNativeIcons();
            bool restart = (DateTime.Now - started).TotalSeconds > 10; // not if it died right after starting (no restart loop)
            Log.Write("Arrêt forcé de l'application détecté : icônes Windows rétablies" + (restart ? ", relance." : "."));
            if (restart)
            {
                try { System.Diagnostics.Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location, "--background"); }
                catch (Exception ex) { Log.Write("Relance impossible : " + ex.Message); }
            }
            return 0;
        }
    }

    /// <summary>Owns the configuration, the box windows, the tray icon and the link with the Windows desktop.</summary>
    internal class BoxManager
    {
        public AppConfig Config;
        public readonly List<BoxWindow> Windows = new List<BoxWindow>();
        public bool ShuttingDown;
        public bool UseOwner = true;
        public int ZMode = 1;
        public bool BlurActive;
        public IntPtr DesktopTop, DesktopView, DesktopList;
        public double DpiScale = 1.0;

        public static readonly string UserDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public static readonly string PublicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        const int HotkeyId = 0xC451;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        List<BoxItem> deskItems = new List<BoxItem>();
        Dictionary<string, List<BoxItem>> assigned = new Dictionary<string, List<BoxItem>>();
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        HwndSource host;
        WF.NotifyIcon tray;
        SearchWindow search;
        SettingsWindow settings;
        DispatcherTimer saveTimer, rescanTimer, maintTimer;
        IntPtr mouseHook;
        HookProc mouseProc;
        uint lastClickTime;
        POINT lastClickPt;
        uint taskbarCreated;
        bool boxesVisible = true, rebuildPending;
        string activeHotkey = "";

        readonly bool startLighting;
        public BoxManager(string[] args)
        {
            startLighting = args.Contains("--screen-lighting");
            foreach (string a in args)
            {
                if (a.StartsWith("--zmode=")) int.TryParse(a.Substring(8), out ZMode);
                if (a == "--noowner") UseOwner = false;
                long h;
                if (a.StartsWith("--owner=") && long.TryParse(a.Substring(8), out h)) ownerOverride = new IntPtr(h); // test aid
            }
        }

        IntPtr ownerOverride;

        /// <summary>Shows the tray menu at the mouse position (also reachable with "DesktopApp.exe --menu").</summary>
        public void ShowMenuAtCursor()
        {
            Native.ForceForeground(host.Handle);
            ShowTrayMenu();
        }

        void FirstRunTip()
        {
            try
            {
                tray.ShowBalloonTip(8000, "Desktop App range votre bureau",
                    "Vos icônes sont regroupées dans des casiers (rien n'a été déplacé). Clic droit sur un casier ou sur cette icône pour les options ; double-clic sur le fond d'écran pour tout masquer.",
                    WF.ToolTipIcon.Info);
            }
            catch { }
        }

        // ------------------------------------------------------------------ lifecycle

        public void Start()
        {
            Config = AppConfig.Load();
            if (!Loc.Forced && Config != null) Loc.Lang = Config.Lang;
            IconLoader.Start();

            var p = new HwndSourceParameters("DesktopApp.Host");
            p.Width = 0;
            p.Height = 0;
            p.WindowStyle = unchecked((int)0x80000000); // WS_POPUP, never shown
            p.ExtendedWindowStyle = 0x80;               // tool window
            host = new HwndSource(p);
            host.AddHook(HostProc);
            try { DpiScale = host.CompositionTarget.TransformToDevice.M11; } catch { }
            if (DpiScale <= 0) DpiScale = 1.0;
            IconLoader.Scale = DpiScale;
            taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            saveTimer.Tick += delegate { saveTimer.Stop(); Config.Save(); };
            rescanTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            rescanTimer.Tick += delegate { rescanTimer.Stop(); Rescan(); };
            maintTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
            maintTimer.Tick += delegate { Maintain(); };

            FindDesktop();
            BlurActive = Config.Blur && Environment.OSVersion.Version.Build >= 22000;
            ScanDesktop();
            bool firstRun = !Config.FirstRunDone;
            if (firstRun)
            {
                FirstRun();
                Config.FirstRunDone = true;
                Config.Save();
            }
            ComputeAssignments();
            BuildWindows();
            ApplyNativeIcons();
            StartWatchers();
            CreateTray();
            search = new SearchWindow(this);
            search.Preload();
            RegisterHotkey();
            InstallMouseHook();
            StartQuitListener();
            EnsureGuard();
            Services.Config = Config;
            Services.Manager = this;
            VoiceEngine.StartupAttach();
            ShowVoiceBar();
            if (startLighting) { Config.ScreenLighting = true; SaveSoon(); }
            ScreenLighting.Configure();
            Services.Net = new NetMonitor();
            Services.Net.Discovered += OnNetDiscovered;
            if (Config.NetMonitor) Services.Net.Start();
            Services.Watchdog = new Watchdog(OnWatch);
            if (Config.WatchEnabled) Services.Watchdog.Start();
            ProxyEngine.RestoreOnStartup();
            WallpaperEngine.RestoreOnStartup();
            FixAutoStartCommand();
            maintTimer.Start();
            if (firstRun) FirstRunTip();
            Log.Write("Démarré : " + Config.Boxes.Count + " casiers, " + deskItems.Count + " éléments sur le bureau, zmode=" + ZMode + ", owner=" + UseOwner);
        }

        public void Quit()
        {
            ShuttingDown = true;
            Application.Current.Shutdown();
        }

        EventWaitHandle cleanExit;
        System.Diagnostics.Process guard;

        /// <summary>Starts (or restarts) the guard process that rescues the desktop if we get killed.</summary>
        void EnsureGuard()
        {
            try
            {
                if (guard != null && !guard.HasExited) return;
                int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
                if (cleanExit == null) cleanExit = new EventWaitHandle(false, EventResetMode.ManualReset, Guard.CleanEventPrefix + pid);
                var psi = new System.Diagnostics.ProcessStartInfo(ExePath, "--guard " + pid);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                guard = System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex) { Log.Write("Gardien : " + ex.Message); }
        }

        /// <summary>Tells the guard that we are leaving on purpose.</summary>
        public void SignalCleanExit()
        {
            try { if (cleanExit != null) cleanExit.Set(); } catch { }
        }

        public void Stop()
        {
            ShuttingDown = true;
            SignalCleanExit();
            ProxyEngine.OnAppExit();
            VoiceEngine.Disable();
            ScreenLighting.Stop();
            try
            {
                if (saveTimer != null) saveTimer.Stop();
                if (maintTimer != null) maintTimer.Stop();
                if (Services.Net != null) Services.Net.Stop();
                if (Services.Watchdog != null) Services.Watchdog.Stop();
                if (Config != null) Config.Save();
                if (mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
                if (host != null) Native.UnregisterHotKey(host.Handle, HotkeyId);
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
                foreach (var w in watchers) { try { w.Dispose(); } catch { } }
            }
            catch (Exception ex) { Log.Write("Arrêt : " + ex.Message); }
            RestoreNativeIcons();
        }

        /// <summary>Lets "DesktopApp.exe --quit / --search / --toggle" drive the running copy.</summary>
        void StartQuitListener()
        {
            var events = new WaitHandle[]
            {
                new EventWaitHandle(false, EventResetMode.AutoReset, Program.QuitEventName),
                new EventWaitHandle(false, EventResetMode.AutoReset, Program.SearchEventName),
                new EventWaitHandle(false, EventResetMode.AutoReset, Program.ToggleEventName),
                new EventWaitHandle(false, EventResetMode.AutoReset, Program.MenuEventName),
                new EventWaitHandle(false, EventResetMode.AutoReset, Program.SettingsEventName),
                new EventWaitHandle(false, EventResetMode.AutoReset, Program.HubEventName)
            };
            var t = new Thread(delegate()
            {
                while (true)
                {
                    int i = WaitHandle.WaitAny(events);
                    if (i == 0) { host.Dispatcher.BeginInvoke(new Action(Quit)); return; }
                    if (i == 1) host.Dispatcher.BeginInvoke(new Action(delegate { search.Toggle(); }));
                    else if (i == 2) host.Dispatcher.BeginInvoke(new Action(ToggleBoxes));
                    else if (i == 3) host.Dispatcher.BeginInvoke(new Action(ShowMenuAtCursor));
                    else if (i == 4) host.Dispatcher.BeginInvoke(new Action(ShowSettings));
                    else host.Dispatcher.BeginInvoke(new Action(delegate { ShowHub(null); }));
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        IntPtr HostProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                search.Toggle();
                handled = true;
            }
            else if (taskbarCreated != 0 && (uint)msg == taskbarCreated)
            {
                // Explorer restarted: the desktop windows are new ones.
                DesktopTop = IntPtr.Zero;
                rebuildPending = true;
            }
            return IntPtr.Zero;
        }

        void Maintain()
        {
            if (ShuttingDown) return;
            WallpaperEngine.Tick();
            EnsureGuard();
            if (DesktopTop == IntPtr.Zero || !Native.IsWindow(DesktopTop) || DesktopList == IntPtr.Zero || !Native.IsWindow(DesktopList))
            {
                FindDesktop();
                if (DesktopTop != IntPtr.Zero && DesktopList != IntPtr.Zero) rebuildPending = true;
                else return;
            }
            if (rebuildPending)
            {
                rebuildPending = false;
                RebuildWindows();
            }
            ApplyNativeIcons();
        }

        // ------------------------------------------------------------------ desktop link

        public void FindDesktop()
        {
            IntPtr progman = Native.FindWindow("Progman", null);
            IntPtr top = progman;
            IntPtr view = progman == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view == IntPtr.Zero)
            {
                IntPtr w = IntPtr.Zero;
                while ((w = Native.FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
                {
                    IntPtr v = Native.FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (v != IntPtr.Zero) { view = v; top = w; break; }
                }
            }
            if (ownerOverride != IntPtr.Zero && Native.IsWindow(ownerOverride)) top = ownerOverride;
            DesktopTop = top;
            DesktopView = view;
            DesktopList = view == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        }

        static bool UserWantsNativeIcons()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
                {
                    object v = k == null ? null : k.GetValue("HideIcons");
                    return v == null || Convert.ToInt32(v) == 0;
                }
            }
            catch { return true; }
        }

        /// <summary>Hides or shows Explorer's own icon view. Nothing is moved or deleted; it is undone when we exit.</summary>
        void ApplyNativeIcons()
        {
            if (DesktopList == IntPtr.Zero) return;
            bool visible = (Native.GetWindowLongPtr(DesktopList, -16).ToInt64() & 0x10000000L) != 0; // WS_VISIBLE
            if (Config.HideNativeIcons)
            {
                if (visible) Native.ShowWindow(DesktopList, Native.SW_HIDE);
            }
            else if (!visible && UserWantsNativeIcons()) Native.ShowWindow(DesktopList, Native.SW_SHOWNA);
        }

        public void RestoreNativeIcons()
        {
            try
            {
                if (DesktopList != IntPtr.Zero && Native.IsWindow(DesktopList) && UserWantsNativeIcons())
                    Native.ShowWindow(DesktopList, Native.SW_SHOWNA);
            }
            catch { }
        }

        /// <summary>Keeps boxes glued to the desktop: they never rise above application windows.</summary>
        public void OnPosChanging(BoxWindow w, IntPtr lParam)
        {
            if (ZMode == 0) return;
            var wp = (WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));
            if ((wp.flags & Native.SWP_NOZORDER) != 0) return; // plain move or resize: order untouched
            if (ZMode == 2)
            {
                // Refuse to be raised; changes that keep us at the bottom still go through.
                if (wp.hwndInsertAfter != Native.HWND_BOTTOM) wp.flags |= Native.SWP_NOZORDER;
            }
            else wp.hwndInsertAfter = Native.HWND_BOTTOM; // any attempt to raise the box sends it back to desktop level
            Marshal.StructureToPtr(wp, lParam, false);
        }

        const uint ZFlags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE;

        public void SendToBottom(BoxWindow w)
        {
            if (w.Handle != IntPtr.Zero) Native.SetWindowPos(w.Handle, Native.HWND_BOTTOM, 0, 0, 0, 0, ZFlags);
        }

        /// <summary>Puts one box above its siblings (all of them stay under application windows).</summary>
        public void RaiseAmongBoxes(BoxWindow w)
        {
            foreach (var o in Windows)
            {
                if (o != w && o.IsVisible) SendToBottom(o);
            }
        }

        public void ApplyBackdrop(BoxWindow w)
        {
            if (w.Handle == IntPtr.Zero) return;
            try
            {
                var accent = new ACCENT_POLICY();
                accent.AccentState = BlurActive ? 3 : 0; // ACCENT_ENABLE_BLURBEHIND
                int size = Marshal.SizeOf(typeof(ACCENT_POLICY));
                IntPtr mem = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, mem, false);
                    var data = new WINCOMPATTRDATA { Attribute = 19, Data = mem, SizeOfData = size };
                    Native.SetWindowCompositionAttribute(w.Handle, ref data);
                }
                finally { Marshal.FreeHGlobal(mem); }
                int corner = BlurActive ? 2 : 1; // DWMWCP_ROUND : DWMWCP_DONOTROUND
                Native.DwmSetWindowAttribute(w.Handle, 33, ref corner, 4);
            }
            catch (Exception ex) { Log.Write("Flou : " + ex.Message); }
        }

        // ------------------------------------------------------------------ desktop content

        static IEnumerable<string> SystemIcons()
        {
            string[] all =
            {
                "{645FF040-5081-101B-9F08-00AA002F954E}", // Recycle Bin (shown by default)
                "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", // This PC
                "{59031a47-3f72-44a7-89c5-5595fe6b30ee}", // User files
                "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", // Network
                "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"  // Control Panel
            };
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel"))
            {
                for (int i = 0; i < all.Length; i++)
                {
                    object v = k == null ? null : k.GetValue(all[i]);
                    bool shown = v == null ? i == 0 : Convert.ToInt32(v) == 0;
                    if (shown) yield return all[i];
                }
            }
        }

        public static BoxItem FromInfo(FileSystemInfo e)
        {
            try
            {
                if ((e.Attributes & FileAttributes.Hidden) != 0) return null;
                if (string.Equals(e.Name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return null;
                if (string.Equals(e.Name, "Thumbs.db", StringComparison.OrdinalIgnoreCase)) return null;
                bool dir = (e.Attributes & FileAttributes.Directory) != 0;
                var it = new BoxItem();
                it.Path = e.FullName;
                it.IsDir = dir;
                it.Name = ShellUtil.QuickName(e.FullName, dir);
                it.Ext = dir ? "" : e.Extension.ToLowerInvariant();
                it.Modified = e.LastWriteTime;
                return it;
            }
            catch { return null; }
        }

        void ScanDesktop()
        {
            var list = new List<BoxItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in new[] { UserDesktop, PublicDesktop })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                    {
                        var it = FromInfo(e);
                        if (it == null || !seen.Add(it.Path)) continue;
                        it.Category = Cat.Classify(it.Path, it.IsDir);
                        list.Add(it);
                    }
                }
                catch (Exception ex) { Log.Write("Lecture du bureau (" + dir + ") : " + ex.Message); }
            }
            try
            {
                foreach (string clsid in SystemIcons())
                {
                    string path = "::" + clsid;
                    string name = ShellUtil.DisplayNameOf(path);
                    if (name == null) continue;
                    list.Add(new BoxItem { Path = path, Name = name, Ext = "", Virtual = true, Category = "system", Modified = DateTime.MinValue });
                }
            }
            catch (Exception ex) { Log.Write("Icônes système : " + ex.Message); }
            deskItems = list;
        }

        BoxConfig FindBox(string id)
        {
            foreach (var b in Config.Boxes) { if (b.Id == id) return b; }
            return null;
        }

        public BoxWindow WindowOf(BoxConfig cfg)
        {
            foreach (var w in Windows) { if (w.Cfg == cfg) return w; }
            return null;
        }

        static bool AcceptsItems(BoxConfig b)
        {
            return b != null && (b.Kind == "category" || b.Kind == "free");
        }

        BoxConfig NaturalBox(string category)
        {
            BoxConfig other = null;
            foreach (var b in Config.Boxes)
            {
                if (b.Kind != "category") continue;
                if (b.Category == category) return b;
                if (b.Category == "other" && other == null) other = b;
            }
            return other;
        }

        /// <summary>Where a desktop item goes by itself: a free box whose rule matches, else its category box.</summary>
        BoxConfig NaturalTarget(BoxItem d)
        {
            foreach (var b in Config.Boxes)
            {
                if (b.Kind == "free" && b.Rule.Length > 0 && TextUtil.RuleMatches(b.Rule, d)) return b;
            }
            return NaturalBox(d.Category);
        }

        void ComputeAssignments()
        {
            var map = new Dictionary<string, List<BoxItem>>();
            foreach (var b in Config.Boxes) map[b.Id] = new List<BoxItem>();
            foreach (var d in deskItems)
            {
                BoxConfig target = null;
                string ov;
                if (Config.Overrides.TryGetValue(d.Path.ToLowerInvariant(), out ov))
                {
                    var b = FindBox(ov);
                    if (AcceptsItems(b)) target = b;
                }
                if (target == null) target = NaturalTarget(d);
                if (target != null) map[target.Id].Add(d);
            }
            assigned = map;
        }

        public List<BoxItem> GetItems(BoxConfig b)
        {
            var list = new List<BoxItem>();
            if (!b.IsItemBox) return list;
            if (b.Kind == "recent")
            {
                foreach (string path in ShellUtil.RecentFiles(24))
                {
                    try
                    {
                        var it = FromInfo(new FileInfo(path));
                        if (it != null) list.Add(it);
                    }
                    catch { }
                }
                return list;
            }
            if (b.Kind == "portal")
            {
                try
                {
                    if (!string.IsNullOrEmpty(b.Folder) && Directory.Exists(b.Folder))
                    {
                        foreach (var e in new DirectoryInfo(b.Folder).EnumerateFileSystemInfos())
                        {
                            var it = FromInfo(e);
                            if (it != null) list.Add(it);
                        }
                    }
                }
                catch (Exception ex) { Log.Write("Portail " + b.Folder + " : " + ex.Message); }
                return list;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<BoxItem> desk;
            if (assigned.TryGetValue(b.Id, out desk))
            {
                foreach (var d in desk) { if (seen.Add(d.Path)) list.Add(d); }
            }
            foreach (string path in b.Items)
            {
                if (!seen.Add(path)) continue;
                try
                {
                    FileSystemInfo info = null;
                    if (Directory.Exists(path)) info = new DirectoryInfo(path);
                    else if (File.Exists(path)) info = new FileInfo(path);
                    if (info == null) continue; // missing for now (unplugged drive...): keep the reference, show nothing
                    var it = FromInfo(info);
                    if (it == null) continue;
                    it.Pinned = true;
                    list.Add(it);
                }
                catch { }
            }
            return list;
        }

        public IEnumerable<KeyValuePair<BoxConfig, BoxItem>> AllItems()
        {
            foreach (var b in Config.Boxes)
            {
                if (!b.IsItemBox) continue;
                foreach (var it in GetItems(b)) yield return new KeyValuePair<BoxConfig, BoxItem>(b, it);
            }
        }

        public void RescanSoon()
        {
            rescanTimer.Stop();
            rescanTimer.Start();
        }

        public void Rescan()
        {
            ScanDesktop();
            ComputeAssignments();
            foreach (var w in Windows.ToArray()) w.RefreshItems();
        }

        void StartWatchers()
        {
            foreach (string dir in new[] { UserDesktop, PublicDesktop })
            {
                try
                {
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                    var w = new FileSystemWatcher(dir);
                    w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName;
                    FileSystemEventHandler h = delegate { host.Dispatcher.BeginInvoke(new Action(RescanSoon)); };
                    w.Created += h;
                    w.Deleted += h;
                    w.Renamed += delegate { host.Dispatcher.BeginInvoke(new Action(RescanSoon)); };
                    w.EnableRaisingEvents = true;
                    watchers.Add(w);
                }
                catch (Exception ex) { Log.Write("Surveillance du bureau : " + ex.Message); }
            }
        }

        public static bool IsDesktopPath(string path)
        {
            if (path.StartsWith("::")) return true;
            try
            {
                string dir = Path.GetDirectoryName(path);
                return string.Equals(dir, UserDesktop, StringComparison.OrdinalIgnoreCase) || string.Equals(dir, PublicDesktop, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ boxes

        void FirstRun()
        {
            var counts = new Dictionary<string, int>();
            foreach (var d in deskItems)
            {
                int n;
                counts.TryGetValue(d.Category, out n);
                counts[d.Category] = n + 1;
            }
            string[] order = { "system", "folders", "docs", "images", "media", "archives", "other", "scripts", "apps" };
            foreach (string key in order)
            {
                int n;
                counts.TryGetValue(key, out n);
                if (n == 0 && key != "other") continue;
                int cols = n > 40 ? 8 : 4;
                int maxRows = cols == 8 ? 11 : 4;
                int rows = Math.Max(1, Math.Min(maxRows, (n + cols - 1) / cols));
                var b = new BoxConfig { Kind = "category", Category = key, Title = Cat.Label(key), AutoHeight = true };
                b.Normalize();
                Size sz = BoxWindow.SizeFor(cols, rows, 32);
                b.W = sz.Width;
                b.H = sz.Height;
                Config.Boxes.Add(b);
            }
            AutoLayout();
        }

        /// <summary>Stacks boxes in columns from the top-right corner of the main screen.</summary>
        void AutoLayout()
        {
            Rect wa = SystemParameters.WorkArea;
            const double gap = 10, margin = 12; // same values as the snapping in BoxWindow
            double top = wa.Top + Math.Max(margin, Config.TopMargin);
            double right = wa.Right - margin, y = top, colW = 0;
            foreach (var b in Config.Boxes)
            {
                double h = b.Collapsed ? BoxWindow.HeaderH : b.H;
                if (colW > 0 && y + h > wa.Bottom - margin)
                {
                    right -= colW + gap;
                    y = top;
                    colW = 0;
                }
                b.X = Math.Max(wa.Left + margin, right - b.W);
                b.Y = y;
                y += h + gap;
                colW = Math.Max(colW, b.W);
            }
        }

        void EnsureOnScreen(BoxConfig b)
        {
            double s = DpiScale;
            var r = new System.Drawing.Rectangle((int)(b.X * s), (int)(b.Y * s), (int)(b.W * s), (int)(BoxWindow.HeaderH * s));
            foreach (var scr in WF.Screen.AllScreens)
            {
                var i = System.Drawing.Rectangle.Intersect(scr.WorkingArea, r);
                if (i.Width >= 60 && i.Height >= 16) return;
            }
            Rect wa = SystemParameters.WorkArea;
            b.X = wa.Left + 12;
            b.Y = wa.Top + 12;
        }

        void BuildWindows()
        {
            foreach (var cfg in Config.Boxes) CreateWindow(cfg);
        }

        BoxWindow CreateWindow(BoxConfig cfg)
        {
            EnsureOnScreen(cfg);
            var w = new BoxWindow(this, cfg);
            Windows.Add(w);
            new WindowInteropHelper(w).EnsureHandle();
            w.RefreshItems();
            if (boxesVisible)
            {
                w.Show();
                SendToBottom(w);
            }
            return w;
        }

        void RebuildWindows()
        {
            foreach (var w in Windows.ToArray())
            {
                w.AllowClose = true;
                try { w.Close(); } catch { }
            }
            Windows.Clear();
            BuildWindows();
        }

        public void OnBoxClosed(BoxWindow w)
        {
            Windows.Remove(w);
            if (!ShuttingDown && !w.AllowClose) rebuildPending = true; // Explorer took our owner away
        }

        public List<MenuEntry> NewBoxEntries()
        {
            var l = new List<MenuEntry>();
            l.Add(new MenuEntry("Casier libre", delegate { NewBox("free", null, null); }));
            l.Add(new MenuEntry("Portail vers un dossier…", delegate
            {
                string f = PickFolder();
                if (f != null) NewBox("portal", null, f);
            }));
            l.Add(MenuEntry.Sep());
            l.Add(new MenuEntry("Fichiers récents", delegate { NewBox("recent", null, null); }));
            l.Add(new MenuEntry("Liste de tâches", delegate { NewBox("todo", null, null); }));
            l.Add(new MenuEntry("Note", delegate { NewBox("note", null, null); }));
            l.Add(new MenuEntry("Horloge", delegate { NewBox("clock", null, null); }));
            l.Add(MenuEntry.Sep());
            var cats = new List<MenuEntry>();
            foreach (string k in Cat.Keys)
            {
                string key = k;
                bool exists = Config.Boxes.Any(delegate(BoxConfig b) { return b.Kind == "category" && b.Category == key; });
                cats.Add(new MenuEntry { Text = Cat.Label(key), Disabled = exists, Run = delegate { NewBox("category", key, null); } });
            }
            l.Add(new MenuEntry("Catégorie automatique", cats));
            return l;
        }

        static string PickFolder()
        {
            using (var d = new WF.FolderBrowserDialog())
            {
                d.Description = "Choisissez le dossier à afficher dans le casier";
                d.ShowNewFolderButton = true;
                return d.ShowDialog() == WF.DialogResult.OK ? d.SelectedPath : null;
            }
        }

        public void NewBox(string kind, string category, string folder)
        {
            var b = new BoxConfig { Kind = kind, Category = category, Folder = folder, AutoHeight = kind == "category" || kind == "free" || kind == "portal" || kind == "recent" };
            if (kind == "category") b.Title = Cat.Label(category);
            else if (kind == "portal")
            {
                string name = Path.GetFileName(folder.TrimEnd('\\', '/'));
                b.Title = string.IsNullOrEmpty(name) ? folder : name;
            }
            else if (kind == "note") b.Title = Loc.S("Note");
            else if (kind == "todo") b.Title = Loc.S("À faire");
            else if (kind == "clock") b.Title = Loc.S("Horloge");
            else if (kind == "recent") { b.Title = Loc.S("Récents"); b.View = "list"; b.Sort = "date"; }
            else b.Title = Loc.S("Nouveau casier");
            b.Normalize();
            Size sz = BoxWindow.SizeFor(4, kind == "note" ? 2 : 3, 32);
            b.W = sz.Width;
            b.H = sz.Height;
            if (kind == "clock") { b.W = 250; b.H = 138; }
            else if (kind == "todo") { b.W = 300; b.H = 260; }
            else if (kind == "recent") { b.H = BoxWindow.HeaderH + 8 * 28 + 10; }

            POINT p;
            Native.GetCursorPos(out p);
            var wa = WF.Screen.FromPoint(new System.Drawing.Point(p.X, p.Y)).WorkingArea;
            double s = DpiScale;
            b.X = Math.Max(wa.Left / s + 12, Math.Min(wa.Right / s - 12 - b.W, p.X / s - b.W / 2));
            b.Y = Math.Max(wa.Top / s + 12, Math.Min(wa.Bottom / s - 12 - b.H, p.Y / s - 16));

            Config.Boxes.Add(b);
            ComputeAssignments();
            var w = CreateWindow(b);
            RaiseAmongBoxes(w);
            foreach (var o in Windows.ToArray()) { if (o != w) o.RefreshItems(); }
            SaveSoon();
        }

        public void DeleteBox(BoxWindow w)
        {
            var r = MessageBox.Show(Loc.F("Supprimer le casier « {0} » ?\n\nAucun fichier ne sera supprimé : seul le casier disparaît.", w.Cfg.Title),
                "Desktop App", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;
            Config.Boxes.Remove(w.Cfg);
            foreach (string key in Config.Overrides.Where(delegate(KeyValuePair<string, string> kv) { return kv.Value == w.Cfg.Id; }).Select(delegate(KeyValuePair<string, string> kv) { return kv.Key; }).ToArray())
                Config.Overrides.Remove(key);
            w.AllowClose = true;
            w.Close();
            Rescan();
            SaveSoon();
        }

        public void Unpin(BoxConfig cfg, string path)
        {
            cfg.Items.RemoveAll(delegate(string x) { return string.Equals(x, path, StringComparison.OrdinalIgnoreCase); });
            var w = WindowOf(cfg);
            if (w != null) w.RefreshItems();
            SaveSoon();
        }

        /// <summary>Something was dropped on a box (from another box, or from Explorer).</summary>
        public void HandleDrop(BoxWindow target, string[] paths, string sourceBoxId)
        {
            if (target == null || paths == null) return;
            var t = target.Cfg;
            if (t.Kind != "category" && t.Kind != "free" && t.Kind != "portal") return;
            BoxConfig src = sourceBoxId == null ? null : FindBox(sourceBoxId);

            if (t.Kind == "portal")
            {
                // A portal is a real folder: dropping moves the file there, like in Explorer.
                var toMove = new List<string>();
                foreach (string p in paths)
                {
                    if (p.StartsWith("::")) continue;
                    try
                    {
                        if (string.Equals(Path.GetDirectoryName(p), t.Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                        if (t.Folder.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || string.Equals(t.Folder, p, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    catch { continue; }
                    toMove.Add(p);
                }
                if (toMove.Count == 0) return;
                ShellUtil.MoveTo(toMove, t.Folder, target.Handle);
                foreach (var b in Config.Boxes)
                    b.Items.RemoveAll(delegate(string x) { return toMove.Contains(x, StringComparer.OrdinalIgnoreCase); });
                target.RefreshSoon();
                RescanSoon();
                SaveSoon();
                return;
            }

            foreach (string p in paths)
            {
                if (IsDesktopPath(p))
                {
                    string key = p.ToLowerInvariant();
                    BoxItem item = null;
                    foreach (var d in deskItems) { if (string.Equals(d.Path, p, StringComparison.OrdinalIgnoreCase)) { item = d; break; } }
                    if (item != null && NaturalTarget(item) == t) Config.Overrides.Remove(key); // back where it goes by itself
                    else Config.Overrides[key] = t.Id;
                    if (src != null && src.Kind != "portal")
                        src.Items.RemoveAll(delegate(string x) { return string.Equals(x, p, StringComparison.OrdinalIgnoreCase); });
                }
                else
                {
                    if (src != null && src.Kind != "portal")
                        src.Items.RemoveAll(delegate(string x) { return string.Equals(x, p, StringComparison.OrdinalIgnoreCase); });
                    if (!t.Items.Contains(p, StringComparer.OrdinalIgnoreCase)) t.Items.Add(p);
                }
            }
            Rescan();
            SaveSoon();
        }

        public void RenamePath(string path, string newName)
        {
            try
            {
                if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    MessageBox.Show("Ce nom contient des caractères interdits ( \\ / : * ? \" < > | ).", "Desktop App", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string dest = Path.Combine(Path.GetDirectoryName(path), newName);
                if ((File.Exists(dest) || Directory.Exists(dest)) && !string.Equals(path, dest, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(Loc.F("Un élément nommé « {0} » existe déjà à cet emplacement.", newName), "Desktop App", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (Directory.Exists(path)) Directory.Move(path, dest);
                else File.Move(path, dest);

                string oldKey = path.ToLowerInvariant(), ov;
                if (Config.Overrides.TryGetValue(oldKey, out ov))
                {
                    Config.Overrides.Remove(oldKey);
                    Config.Overrides[dest.ToLowerInvariant()] = ov;
                }
                foreach (var b in Config.Boxes)
                {
                    for (int i = 0; i < b.Items.Count; i++)
                    {
                        if (string.Equals(b.Items[i], path, StringComparison.OrdinalIgnoreCase)) b.Items[i] = dest;
                    }
                }
                Rescan();
                SaveSoon();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Impossible de renommer :\n" + ex.Message, "Desktop App", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public void SaveSoon()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        public void ToggleBoxes()
        {
            boxesVisible = !boxesVisible;
            foreach (var w in Windows.ToArray())
            {
                if (boxesVisible) { w.Show(); SendToBottom(w); }
                else w.Hide();
            }
        }

        /// <summary>Creates a box for every category that has items but no box yet, then tidies the layout.</summary>
        public void AutoOrganize()
        {
            var have = new HashSet<string>();
            foreach (var b in Config.Boxes) { if (b.Kind == "category") have.Add(b.Category); }
            var needed = new List<string>();
            foreach (var d in deskItems) { if (!have.Contains(d.Category) && !needed.Contains(d.Category)) needed.Add(d.Category); }
            if (!have.Contains("other") && !needed.Contains("other")) needed.Add("other");
            foreach (string key in needed)
            {
                int n = deskItems.Count(delegate(BoxItem d) { return d.Category == key; });
                int cols = n > 40 ? 8 : 4;
                int rows = Math.Max(1, Math.Min(cols == 8 ? 11 : 4, (n + cols - 1) / cols));
                var b = new BoxConfig { Kind = "category", Category = key, Title = Cat.Label(key), AutoHeight = true };
                b.Normalize();
                Size sz = BoxWindow.SizeFor(cols, rows, 32);
                b.W = sz.Width;
                b.H = sz.Height;
                Config.Boxes.Add(b);
            }
            Realign();
        }

        public void Realign()
        {
            AutoLayout();
            ComputeAssignments();
            RebuildWindows();
            SaveSoon();
        }

        // ------------------------------------------------------------------ tray, hotkey, mouse

        void CreateTray()
        {
            tray = new WF.NotifyIcon();
            tray.Text = Loc.S("Desktop App – organisation du bureau");
            tray.Icon = LoadIcon();
            tray.Visible = true;
            tray.MouseUp += delegate(object s, WF.MouseEventArgs e)
            {
                if (e.Button == WF.MouseButtons.Right) ShowTrayMenu();
                else if (e.Button == WF.MouseButtons.Left) ToggleBoxes();
            };
            tray.BalloonTipClicked += delegate
            {
                // Only network notifications send to the Network tab; the first-run tip has nothing to open.
                if (balloonPage != null) ShowHub(balloonPage);
            };
        }

        string balloonPage;
        HubWindow hub;
        VoiceBar voiceBar;

        /// <summary>Opens the main window (all the tools in tabs), on a given tab when one is named.</summary>
        public void ShowHub(string page)
        {
            if (hub == null)
            {
                hub = new HubWindow();
                hub.Closed += delegate { hub = null; };
            }
            if (page != null) hub.Go(page);
            hub.BringToFront();
        }

        /// <summary>Switches the hub between the dark and light theme: saves the choice, repaints the palette,
        /// reloads the style dictionary and rebuilds the window so every control picks up the new colours.</summary>
        public void ToggleTheme(bool light, string page)
        {
            if (Services.ReadOnly || Config == null) return;
            Config.LightTheme = light;
            Services.Config = Config;
            SaveSoon();
            Ui.ApplyTheme(light);
            try
            {
                Application.Current.Resources.MergedDictionaries.Clear();
                Application.Current.Resources.MergedDictionaries.Add(Theme.Load());
            }
            catch { }
            // Rebuild on the next idle beat so the click that triggered this finishes first.
            Application.Current.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (hub != null) hub.Close();   // the Closed handler clears the field
                ShowHub(page);
            }));
        }

        /// <summary>Switches the whole UI to another language: saves the choice, points Loc at it and rebuilds
        /// the hub so every control re-reads its text through Loc. French is the base language.</summary>
        public void SetLanguage(string code, string page)
        {
            if (Services.ReadOnly || Config == null) return;
            if (!Loc.IsLang(code) || code == Loc.Lang) return;
            Config.Lang = code;
            Services.Config = Config;
            Loc.Lang = code;
            SaveSoon();
            Application.Current.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (hub != null) hub.Close();   // the Closed handler clears the field
                ShowHub(page);
            }));
        }

        /// <summary>Switches the hub accent palette: saves the choice, repaints the palette (Ui.Blue) and rebuilds
        /// the window so every control picks up the new accent. Theme (light/dark) is kept.</summary>
        public void SetAccent(string name, string page)
        {
            if (Services.ReadOnly || Config == null) return;
            if (!Ui.IsAccent(name) || name == Ui.AccentName) return;
            Config.Accent = name;
            Services.Config = Config;
            Ui.AccentName = name;
            SaveSoon();
            Ui.ApplyTheme(Ui.LightTheme);
            Application.Current.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (hub != null) hub.Close();   // the Closed handler clears the field
                ShowHub(page);
            }));
        }

        /// <summary>Shows the floating dictation bar when dictation is on, installed and the bar is enabled; hides it otherwise.</summary>
        public void ShowVoiceBar()
        {
            if (Services.ReadOnly) return;
            AppConfig c = Config;
            if (c == null || !c.VoiceEnabled || !c.VoiceBar || !VoiceEngine.Installed) { HideVoiceBar(); return; }
            if (voiceBar == null)
            {
                voiceBar = new VoiceBar();
                voiceBar.Closed += delegate { voiceBar = null; };
            }
            try { voiceBar.Show(); } catch { }
        }

        public void HideVoiceBar()
        {
            if (voiceBar != null) { try { voiceBar.Close(); } catch { } voiceBar = null; }
        }

        public void ShowSearch()
        {
            if (search != null) search.Toggle();
        }

        public int DesktopItemCount { get { return deskItems.Count; } }

        /// <summary>The background watch noticed a change (called on its own thread). Marshals to the UI thread.</summary>
        void OnWatch(WatchEvent ev, bool notify)
        {
            host.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (ShuttingDown) return;
                SaveSoon();
                if (ev == null || !notify || tray == null) return;
                try
                {
                    balloonPage = "veille";
                    tray.ShowBalloonTip(9000, ev.Title, ev.Detail, ev.Severity >= 2 ? WF.ToolTipIcon.Warning : WF.ToolTipIcon.Info);
                }
                catch { }
            }));
        }

        /// <summary>The network watch found programs it had never seen connected (called on its own thread).</summary>
        void OnNetDiscovered(List<NetApp> apps, bool silent)
        {
            host.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (ShuttingDown) return;
                var names = new List<string>();
                foreach (NetApp a in apps)
                {
                    if (!Config.NetKnown.Contains(a.Key)) Config.NetKnown.Add(a.Key);
                    if (silent) continue;
                    names.Add(a.Name);
                    Config.NetAlerts.Insert(0, new NetAlert
                    {
                        Time = DateTime.UtcNow.ToString("o"), Path = a.Path, Name = a.Name,
                        Signature = a.Path == null ? "" : a.Sig.Label, Signed = a.Sig.Trusted,
                        Remote = a.Remotes.Count > 0 ? a.Remotes[0] : ""
                    });
                }
                while (Config.NetAlerts.Count > 80) Config.NetAlerts.RemoveAt(Config.NetAlerts.Count - 1);
                SaveSoon();
                if (silent || names.Count == 0 || !Config.NetNotify || tray == null) return;
                try
                {
                    balloonPage = "reseau";
                    if (names.Count == 1)
                    {
                        NetApp a = apps[apps.Count - 1];
                        foreach (NetApp x in apps) if (x.Name == names[0]) a = x;
                        string who = a.Path == null ? "Composant de Windows." : (a.Sig.Trusted ? a.Sig.Label + "." : "Attention : " + a.Sig.Label.ToLowerInvariant() + ".");
                        tray.ShowBalloonTip(8000, Loc.S("Nouvelle application sur le réseau"), Loc.F("{0} se connecte pour la première fois.\n{1}", a.Name, who), a.Sig.Trusted || a.Path == null ? WF.ToolTipIcon.Info : WF.ToolTipIcon.Warning);
                    }
                    else
                    {
                        string list = string.Join(", ", names.GetRange(0, Math.Min(4, names.Count)).ToArray()) + (names.Count > 4 ? "…" : "");
                        tray.ShowBalloonTip(8000, Loc.F("{0} nouvelles applications sur le réseau", names.Count), list + Loc.S("\nElles se connectent pour la première fois."), WF.ToolTipIcon.Info);
                    }
                }
                catch { }
            }));
        }

        static System.Drawing.Icon LoadIcon()
        {
            try
            {
                using (var s = typeof(BoxManager).Assembly.GetManifestResourceStream("DesktopApp.app.ico"))
                {
                    if (s != null) return new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
                }
            }
            catch { }
            return System.Drawing.SystemIcons.Application;
        }

        public static string HotkeyLabel(string spec)
        {
            return spec.Replace("Space", "Espace").Replace("Shift", "Maj");
        }

        public string ActiveHotkey { get { return activeHotkey; } }

        public bool AutoStart
        {
            get { return AutoStartEnabled(); }
            set { SetAutoStart(value); }
        }

        void ShowTrayMenu()
        {
            POINT p;
            Native.GetCursorPos(out p);
            var m = new List<MenuEntry>();
            m.Add(new MenuEntry("Ouvrir Desktop App", delegate { ShowHub(null); }));
            m.Add(new MenuEntry("Éclairage de l’écran", delegate { ShowHub("materiel"); }));
            m.Add(new MenuEntry("Recherche rapide" + (activeHotkey != "" ? "\t" + HotkeyLabel(activeHotkey) : ""), delegate { search.Toggle(); }));
            m.Add(MenuEntry.Sep());
            m.Add(new MenuEntry("Nouveau casier", NewBoxEntries()));
            m.Add(new MenuEntry("Ranger le bureau par catégories", AutoOrganize));
            m.Add(new MenuEntry("Réaligner les casiers", Realign));

            var lay = new List<MenuEntry>();
            lay.Add(new MenuEntry("Enregistrer la disposition actuelle…", delegate
            {
                string name = Prompt.Ask("Enregistrer la disposition", "Nom de la disposition :", "Disposition " + (Config.Layouts.Count + 1));
                if (name != null && name.Trim().Length > 0) SaveLayout(name.Trim());
            }));
            if (Config.Layouts.Count > 0) lay.Add(MenuEntry.Sep());
            foreach (var layout in Config.Layouts)
            {
                var l = layout;
                lay.Add(new MenuEntry(Loc.F("Restaurer « {0} »", PopupMenu.Esc(l.Name)), delegate { RestoreLayout(l); }));
            }
            m.Add(new MenuEntry("Dispositions", lay));

            m.Add(new MenuEntry(boxesVisible ? "Masquer les casiers" : "Afficher les casiers", ToggleBoxes));
            m.Add(MenuEntry.Check("Verrouiller les casiers", Config.Locked, delegate { Config.Locked = !Config.Locked; ApplySettings(); }));
            m.Add(MenuEntry.Sep());
            m.Add(new MenuEntry("Paramètres…", ShowSettings));
            m.Add(new MenuEntry("Quitter Desktop App", Quit));
            PopupMenu.Show(host.Handle, p.X, p.Y, m);
        }

        // ------------------------------------------------------------------ settings and layouts

        /// <summary>Re-applies every setting after a change in the settings window or the menu.</summary>
        public void ApplySettings()
        {
            ApplyNativeIcons();
            RegisterHotkey();
            ApplyAppearance();
            if (search != null) search.Preload();
            SaveSoon();
        }

        public void ApplyAppearance()
        {
            BlurActive = Config.Blur && Environment.OSVersion.Version.Build >= 22000;
            foreach (var w in Windows.ToArray())
            {
                ApplyBackdrop(w);
                w.ApplyTheme();
                w.UpdateCollapseVisuals();
                w.RefreshItems();
            }
            SaveSoon();
        }

        public void ShowSettings()
        {
            if (settings == null)
            {
                settings = new SettingsWindow(this);
                settings.Closed += delegate { settings = null; };
            }
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Show();
            settings.Activate();
            Native.ForceForeground(new WindowInteropHelper(settings).Handle);
        }

        public void SaveLayout(string name)
        {
            var snap = new LayoutSnapshot { Name = name, Entries = new List<LayoutEntry>() };
            foreach (var b in Config.Boxes)
                snap.Entries.Add(new LayoutEntry { Id = b.Id, X = b.X, Y = b.Y, W = b.W, H = b.H, Collapsed = b.Collapsed });
            Config.Layouts.RemoveAll(delegate(LayoutSnapshot l) { return string.Equals(l.Name, name, StringComparison.CurrentCultureIgnoreCase); });
            Config.Layouts.Add(snap);
            while (Config.Layouts.Count > 12) Config.Layouts.RemoveAt(0);
            SaveSoon();
        }

        public void RestoreLayout(LayoutSnapshot snap)
        {
            foreach (var e in snap.Entries)
            {
                var b = FindBox(e.Id);
                if (b == null) continue; // that box was deleted since
                b.X = e.X;
                b.Y = e.Y;
                b.W = e.W;
                b.H = e.H;
                b.Collapsed = e.Collapsed;
            }
            RebuildWindows();
            SaveSoon();
        }

        public void DeleteLayout(LayoutSnapshot snap)
        {
            Config.Layouts.Remove(snap);
            SaveSoon();
        }

        static string ExePath { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }

        // Windows keeps an "approved" record next to every start-up entry (what the Task Manager's
        // Enable/Disable buttons write). Observed on this machine: an entry without that record is not launched.
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        static bool AutoStartEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null || k.GetValue("Desktop App") == null) return false;
                }
                using (var a = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                {
                    byte[] state = a == null ? null : a.GetValue("Desktop App") as byte[];
                    return state != null && state.Length > 0 && (state[0] & 1) == 0; // 02/06 = enabled, 03/07 = disabled
                }
            }
            catch { return false; }
        }

        // At Windows start-up the boxes come up alone; the main window only opens when the user launches the app.
        static string AutoStartCommand { get { return "\"" + ExePath + "\" --background"; } }

        /// <summary>Brings a start-up entry written by an earlier version (without --background) up to date.</summary>
        static void FixAutoStartCommand()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    string v = k.GetValue("Desktop App") as string;
                    if (v != null && v != AutoStartCommand) k.SetValue("Desktop App", AutoStartCommand);
                }
            }
            catch (Exception ex) { Log.Write("Démarrage automatique : " + ex.Message); }
        }

        static void SetAutoStart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue("Desktop App", AutoStartCommand);
                    else k.DeleteValue("Desktop App", false);
                }
                using (var a = Registry.CurrentUser.CreateSubKey(ApprovedKey))
                {
                    if (a == null) return;
                    if (on) a.SetValue("Desktop App", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                    else a.DeleteValue("Desktop App", false);
                }
            }
            catch (Exception ex) { Log.Write("Démarrage automatique : " + ex.Message); }
        }

        void RegisterHotkey()
        {
            Native.UnregisterHotKey(host.Handle, HotkeyId);
            activeHotkey = "";
            string want = Config.SearchHotkey ?? "";
            if (want == "") return;
            if (TryRegister(want)) { activeHotkey = want; return; }
            foreach (string alt in new[] { "Ctrl+Alt+Space", "Ctrl+Shift+Space" })
            {
                if (alt != want && TryRegister(alt))
                {
                    activeHotkey = alt;
                    Log.Write("Raccourci " + want + " déjà pris par une autre application, repli sur " + alt);
                    return;
                }
            }
            Log.Write("Aucun raccourci de recherche disponible");
        }

        bool TryRegister(string spec)
        {
            uint mods = 0x4000; // MOD_NOREPEAT
            foreach (string part in spec.Split('+'))
            {
                if (part == "Alt") mods |= 1;
                else if (part == "Ctrl") mods |= 2;
                else if (part == "Shift") mods |= 4;
                else if (part == "Win") mods |= 8;
            }
            return Native.RegisterHotKey(host.Handle, HotkeyId, mods, 0x20);
        }

        void InstallMouseHook()
        {
            mouseProc = MouseHookProc; // keep the delegate alive
            mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc, Native.GetModuleHandle(null), 0);
            if (mouseHook == IntPtr.Zero) Log.Write("Crochet souris indisponible : " + Marshal.GetLastWin32Error());
        }

        IntPtr MouseHookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && wParam.ToInt32() == Native.WM_LBUTTONDOWN && Config.DoubleClickToggle)
                {
                    var ms = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    bool dbl = lastClickTime != 0 && ms.time - lastClickTime <= Native.GetDoubleClickTime()
                               && Math.Abs(ms.pt.X - lastClickPt.X) <= 4 && Math.Abs(ms.pt.Y - lastClickPt.Y) <= 4;
                    if (dbl)
                    {
                        lastClickTime = 0;
                        if (IsDesktopAt(ms.pt)) host.Dispatcher.BeginInvoke(new Action(DesktopDoubleClick));
                    }
                    else
                    {
                        lastClickTime = ms.time;
                        lastClickPt = ms.pt;
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(mouseHook, code, wParam, lParam);
        }

        bool IsDesktopAt(POINT pt)
        {
            IntPtr h = Native.WindowFromPoint(pt);
            if (h == IntPtr.Zero) return false;
            string c = Native.ClassOf(h);
            if (c != "SysListView32" && c != "SHELLDLL_DefView" && c != "WorkerW" && c != "Progman") return false;
            return h == DesktopTop || Native.GetAncestor(h, 2 /* GA_ROOT */) == DesktopTop;
        }

        void DesktopDoubleClick()
        {
            if (DesktopList != IntPtr.Zero && Native.IsWindowVisible(DesktopList))
            {
                // Icons are showing: only react when the double-click hit empty wallpaper (nothing selected).
                IntPtr res;
                IntPtr ok = Native.SendMessageTimeout(DesktopList, 0x1032 /* LVM_GETSELECTEDCOUNT */, IntPtr.Zero, IntPtr.Zero, 2, 200, out res);
                if (ok == IntPtr.Zero || res.ToInt64() > 0) return;
            }
            ToggleBoxes();
        }
    }
}
