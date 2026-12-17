using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopApp
{
    internal static class ShellUtil
    {
        static Guid IID_IShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        static readonly Dictionary<string, string> linkCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Target of a .lnk shortcut, or null.</summary>
        public static string ResolveLink(string lnk)
        {
            string key;
            try { key = lnk + "|" + File.GetLastWriteTimeUtc(lnk).Ticks; }
            catch { return null; }
            string cached;
            lock (linkCache) { if (linkCache.TryGetValue(key, out cached)) return cached; }

            string target = null;
            try
            {
                var link = new ShellLinkObject();
                try
                {
                    ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(lnk, 0);
                    var sb = new StringBuilder(520);
                    if (((IShellLinkW)link).GetPath(sb, sb.Capacity, IntPtr.Zero, 0) == 0) target = sb.ToString();
                }
                finally { Marshal.FinalReleaseComObject(link); }
            }
            catch { }
            lock (linkCache) { linkCache[key] = target; }
            return target;
        }

        public static object CreateItem(string path)
        {
            object o;
            Guid iid = IID_IShellItem;
            int hr = Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out o);
            return hr == 0 ? o : null;
        }

        public static string DisplayName(object shellItem)
        {
            IntPtr p;
            if (((IShellItem)shellItem).GetDisplayName(0, out p) != 0 || p == IntPtr.Zero) return null;
            string s = Marshal.PtrToStringUni(p);
            Marshal.FreeCoTaskMem(p);
            return s;
        }

        public static string DisplayNameOf(string path)
        {
            object o = null;
            try
            {
                o = CreateItem(path);
                return o == null ? null : DisplayName(o);
            }
            catch { return null; }
            finally { if (o != null) Marshal.ReleaseComObject(o); }
        }

        /// <summary>Icon or thumbnail for a shell item, plus its display name.</summary>
        public static BitmapSource LoadImage(string path, int pixels, out string display)
        {
            display = null;
            object o = CreateItem(path);
            if (o == null) return null;
            try
            {
                display = DisplayName(o);
                var fac = (IShellItemImageFactory)o;
                IntPtr hbm;
                int hr = fac.GetImage(new SIZE(pixels, pixels), 0, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero) hr = fac.GetImage(new SIZE(pixels, pixels), 4, out hbm); // icon only
                if (hr != 0 || hbm == IntPtr.Zero) return null;
                try { return FromHBitmap(hbm); }
                finally { Native.DeleteObject(hbm); }
            }
            finally { Marshal.ReleaseComObject(o); }
        }

        static BitmapSource FromHBitmap(IntPtr hbm)
        {
            BITMAP bm;
            Native.GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), out bm);
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            if (w <= 0 || h <= 0) return null;

            var bi = new BITMAPINFOHEADER();
            bi.biSize = 40;
            bi.biWidth = w;
            bi.biHeight = -h; // top-down
            bi.biPlanes = 1;
            bi.biBitCount = 32;
            byte[] px = new byte[w * h * 4];
            IntPtr dc = Native.GetDC(IntPtr.Zero);
            try { Native.GetDIBits(dc, hbm, 0, (uint)h, px, ref bi, 0); }
            finally { Native.ReleaseDC(IntPtr.Zero, dc); }

            bool alpha = false;
            for (int i = 3; i < px.Length; i += 4) { if (px[i] != 0) { alpha = true; break; } }
            // The shell hands these pictures over with straight (not premultiplied) alpha: measured on real icons,
            // edge pixels carry colours brighter than their alpha. Declaring them premultiplied drew a white fringe.
            var bs = BitmapSource.Create(w, h, 96, 96, alpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, px, w * 4);
            bs.Freeze();
            return bs;
        }

        /// <summary>
        /// Opens an item without ever blocking the boxes. Starting a program can take a long time or never
        /// return (antivirus scan, elevation prompt, unreachable drive, a launcher that hangs): doing it on
        /// the interface thread froze every box once, so each launch gets its own background thread.
        /// </summary>
        public static void Open(string path)
        {
            InBackground(delegate { OpenNow(path); });
        }

        static void InBackground(ThreadStart work)
        {
            var t = new Thread(work);
            t.IsBackground = true;
            t.Name = "DesktopApp.Launch";
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        static void OpenNow(string path)
        {
            try
            {
                if (path.StartsWith("::")) { Process.Start("explorer.exe", "shell:" + path); return; }
                var psi = new ProcessStartInfo(path);
                psi.UseShellExecute = true;
                try { psi.WorkingDirectory = Path.GetDirectoryName(path); } catch { }
                Process.Start(psi);
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return; // cancelled by the user (UAC)
                MessageBox.Show(Loc.F("Impossible d'ouvrir :\n{0}\n\n{1}", path, ex.Message), "Desktop App", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Loc.F("Impossible d'ouvrir :\n{0}\n\n{1}", path, ex.Message), "Desktop App", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public static void Reveal(string path)
        {
            InBackground(delegate
            {
                try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
            });
        }

        /// <summary>Moves files with the shell (progress UI, conflict prompts, undo with Ctrl+Z in Explorer).</summary>
        public static bool MoveTo(IEnumerable<string> paths, string destFolder, IntPtr owner)
        {
            var op = new SHFILEOPSTRUCT();
            op.hwnd = owner;
            op.wFunc = Native.FO_MOVE;
            op.pFrom = string.Join("\0", paths) + "\0\0";
            op.pTo = destFolder + "\0\0";
            op.fFlags = Native.FOF_ALLOWUNDO;
            return Native.SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        /// <summary>Sends files to the Recycle Bin (the caller has already asked for confirmation).</summary>
        public static bool Recycle(IEnumerable<string> paths, IntPtr owner)
        {
            var op = new SHFILEOPSTRUCT();
            op.hwnd = owner;
            op.wFunc = Native.FO_DELETE;
            op.pFrom = string.Join("\0", paths) + "\0\0";
            op.fFlags = (ushort)(Native.FOF_ALLOWUNDO | Native.FOF_NOCONFIRMATION);
            return Native.SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        /// <summary>Files opened recently, newest first (read from Windows' own "Recent" shortcuts).</summary>
        public static List<string> RecentFiles(int max)
        {
            var res = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var dir = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent));
                FileInfo[] links = dir.GetFiles("*.lnk");
                Array.Sort(links, delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                int looked = 0;
                foreach (var l in links)
                {
                    if (looked++ >= 90 || res.Count >= max) break;
                    string t = ResolveLink(l.FullName);
                    if (string.IsNullOrEmpty(t) || t.StartsWith("\\\\") || !seen.Add(t)) continue; // network paths can hang: skipped
                    try { if (File.Exists(t)) res.Add(t); } catch { }
                }
            }
            catch (Exception ex) { Log.Write("Fichiers récents : " + ex.Message); }
            return res;
        }

        public static string QuickName(string path, bool isDir)
        {
            string n = Path.GetFileName(path);
            if (isDir) return n;
            string e = Path.GetExtension(n).ToLowerInvariant();
            if (e == ".lnk" || e == ".url" || e == ".appref-ms" || e == ".website") return Path.GetFileNameWithoutExtension(n);
            return n;
        }
    }

    /// <summary>Loads shell icons on a dedicated STA thread and hands them back to the UI thread.</summary>
    internal static class IconLoader
    {
        class Job
        {
            public string Path;
            public int Size;
            public Action<BitmapSource, string> Done;
        }

        class Entry
        {
            public BitmapSource Image;
            public string Name;
        }

        static readonly BlockingCollection<Job> queue = new BlockingCollection<Job>();
        static readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        public static double Scale = 1.0;

        public static void Start()
        {
            var t = new Thread(Loop);
            t.IsBackground = true;
            t.Name = "DesktopApp.Icons";
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public static void ClearCache()
        {
            lock (cache) cache.Clear();
        }

        public static void Request(string path, int size, Action<BitmapSource, string> done)
        {
            Entry e;
            string key = path + "|" + size;
            lock (cache) { cache.TryGetValue(key, out e); }
            if (e != null) { done(e.Image, e.Name); return; }
            queue.Add(new Job { Path = path, Size = size, Done = done });
        }

        static void Loop()
        {
            foreach (var job in queue.GetConsumingEnumerable())
            {
                Entry e = null;
                string key = job.Path + "|" + job.Size;
                lock (cache) { cache.TryGetValue(key, out e); }
                if (e == null)
                {
                    e = new Entry();
                    try
                    {
                        string name;
                        e.Image = ShellUtil.LoadImage(job.Path, (int)Math.Round(job.Size * Scale), out name);
                        e.Name = name;
                    }
                    catch { }
                    if (e.Image != null) { lock (cache) { cache[key] = e; } }
                }
                var app = Application.Current;
                if (app == null) return;
                var done = job.Done;
                var res = e;
                app.Dispatcher.BeginInvoke(new Action(delegate { done(res.Image, res.Name); }));
            }
        }
    }

    internal class MenuEntry
    {
        public string Text;
        public Action Run;
        public bool Checked, Disabled, Separator;
        public List<MenuEntry> Sub;

        public MenuEntry() { }
        public MenuEntry(string text, Action run) { Text = text; Run = run; }
        public MenuEntry(string text, List<MenuEntry> sub) { Text = text; Sub = sub; }
        public static MenuEntry Sep() { return new MenuEntry { Separator = true }; }
        public static MenuEntry Check(string text, bool on, Action run) { return new MenuEntry { Text = text, Checked = on, Run = run }; }
    }

    /// <summary>Native popup menus (they follow the Windows light/dark theme).</summary>
    internal static class PopupMenu
    {
        public static string Esc(string s) { return s == null ? "" : s.Replace("&", "&&"); }

        public static void Fill(IntPtr h, List<MenuEntry> entries, Dictionary<int, Action> map, ref int nextId)
        {
            foreach (var e in entries)
            {
                if (e.Separator) { Native.AppendMenu(h, Native.MF_SEPARATOR, UIntPtr.Zero, null); continue; }
                uint fl = Native.MF_STRING;
                if (e.Checked) fl |= Native.MF_CHECKED;
                if (e.Disabled) fl |= Native.MF_GRAYED;
                if (e.Sub != null)
                {
                    IntPtr sub = Native.CreatePopupMenu();
                    Fill(sub, e.Sub, map, ref nextId);
                    Native.AppendMenu(h, fl | Native.MF_POPUP, new UIntPtr((ulong)sub.ToInt64()), e.Text);
                }
                else
                {
                    int id = nextId++;
                    map[id] = e.Run;
                    Native.AppendMenu(h, fl, new UIntPtr((uint)id), e.Text);
                }
            }
        }

        public static void Show(IntPtr owner, int x, int y, List<MenuEntry> entries)
        {
            var map = new Dictionary<int, Action>();
            int next = 1;
            IntPtr h = Native.CreatePopupMenu();
            Fill(h, entries, map, ref next);
            Native.SetForegroundWindow(owner);
            int cmd = Native.TrackPopupMenuEx(h, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON, x, y, owner, IntPtr.Zero);
            Native.PostMessage(owner, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            Native.DestroyMenu(h);
            Action a;
            if (cmd != 0 && map.TryGetValue(cmd, out a) && a != null) a();
        }
    }

    /// <summary>The real Explorer context menu for a file, with our own entries appended.</summary>
    internal static class ShellMenu
    {
        const int FirstShell = 1, LastShell = 0x6FFF, FirstOwn = 0x7000;
        static Guid BHID_SFUIObject = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5");
        static Guid IID_IContextMenu = new Guid("000214e4-0000-0000-c000-000000000046");
        static IContextMenu2 cm2;
        static IContextMenu3 cm3;

        public static bool Active { get { return cm2 != null || cm3 != null; } }

        /// <summary>Forwards owner-draw menu messages to the shell (needed by "Ouvrir avec", "Envoyer vers"...).</summary>
        public static bool HandleMsg(int msg, IntPtr w, IntPtr l, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (msg != Native.WM_INITMENUPOPUP && msg != Native.WM_DRAWITEM && msg != Native.WM_MEASUREITEM && msg != Native.WM_MENUCHAR) return false;
            try
            {
                if (cm3 != null) return cm3.HandleMenuMsgEx((uint)msg, w, l, out result) == 0;
                if (cm2 != null && msg != Native.WM_MENUCHAR) return cm2.HandleMenuMsg((uint)msg, w, l) == 0;
            }
            catch { }
            return false;
        }

        /// <returns>false when the shell menu could not be built (caller should fall back).</returns>
        public static bool Show(IntPtr owner, int x, int y, string path, List<MenuEntry> extras, Action rename)
        {
            object item = ShellUtil.CreateItem(path);
            if (item == null) return false;
            object cmObj = null;
            IntPtr hMenu = IntPtr.Zero;
            try
            {
                Guid bhid = BHID_SFUIObject, iid = IID_IContextMenu;
                int hr = ((IShellItem)item).BindToHandler(IntPtr.Zero, ref bhid, ref iid, out cmObj);
                if (hr != 0 || cmObj == null) return false;
                var cm = (IContextMenu)cmObj;

                hMenu = Native.CreatePopupMenu();
                uint flags = 0x10; // CMF_CANRENAME
                if (Native.IsKeyDown(0x10)) flags |= 0x100; // Shift: extended verbs
                hr = cm.QueryContextMenu(hMenu, 0, FirstShell, LastShell, flags);
                if (hr < 0) return false;

                var map = new Dictionary<int, Action>();
                int next = FirstOwn;
                if (extras != null && extras.Count > 0)
                {
                    if (Native.GetMenuItemCount(hMenu) > 0) Native.AppendMenu(hMenu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
                    PopupMenu.Fill(hMenu, extras, map, ref next);
                }

                cm3 = cmObj as IContextMenu3;
                if (cm3 == null) cm2 = cmObj as IContextMenu2;

                Native.SetForegroundWindow(owner);
                int cmd = Native.TrackPopupMenuEx(hMenu, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON, x, y, owner, IntPtr.Zero);
                Native.PostMessage(owner, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero);
                cm2 = null; cm3 = null;

                if (cmd >= FirstOwn)
                {
                    Action a;
                    if (map.TryGetValue(cmd, out a) && a != null) a();
                }
                else if (cmd >= FirstShell)
                {
                    string verb = VerbOf(cm, cmd - FirstShell);
                    if (string.Equals(verb, "rename", StringComparison.OrdinalIgnoreCase))
                    {
                        if (rename != null) rename();
                    }
                    else if (string.Equals(verb, "open", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("::"))
                    {
                        ShellUtil.Open(path); // same non-blocking path as a double-click
                    }
                    else Invoke(cm, cmd - FirstShell, owner, x, y, path);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("Menu contextuel : " + ex.Message);
                return false;
            }
            finally
            {
                cm2 = null; cm3 = null;
                if (hMenu != IntPtr.Zero) Native.DestroyMenu(hMenu);
                if (cmObj != null) Marshal.ReleaseComObject(cmObj);
                Marshal.ReleaseComObject(item);
            }
        }

        static string VerbOf(IContextMenu cm, int offset)
        {
            try
            {
                byte[] buf = new byte[520];
                if (cm.GetCommandString(new UIntPtr((uint)offset), 4 /* GCS_VERBW */, IntPtr.Zero, buf, 259) != 0) return null;
                string s = Encoding.Unicode.GetString(buf);
                int z = s.IndexOf('\0');
                return z >= 0 ? s.Substring(0, z) : s;
            }
            catch { return null; }
        }

        static void Invoke(IContextMenu cm, int offset, IntPtr owner, int x, int y, string path)
        {
            IntPtr dirA = IntPtr.Zero, dirW = IntPtr.Zero;
            try
            {
                var ici = new CMINVOKECOMMANDINFOEX();
                ici.cbSize = Marshal.SizeOf(typeof(CMINVOKECOMMANDINFOEX));
                ici.fMask = 0x00004000 | 0x20000000 | 0x00100000; // UNICODE | PTINVOKE | ASYNCOK (do not make us wait)
                if (Native.IsKeyDown(0x11)) ici.fMask |= 0x40000000; // CONTROL_DOWN
                if (Native.IsKeyDown(0x10)) ici.fMask |= 0x10000000; // SHIFT_DOWN
                ici.hwnd = owner;
                ici.lpVerb = new IntPtr(offset);
                ici.lpVerbW = new IntPtr(offset);
                ici.nShow = 1;
                ici.ptInvoke.X = x;
                ici.ptInvoke.Y = y;
                if (!path.StartsWith("::"))
                {
                    string dir = null;
                    try { dir = Path.GetDirectoryName(path); } catch { }
                    if (!string.IsNullOrEmpty(dir))
                    {
                        dirA = Marshal.StringToHGlobalAnsi(dir);
                        dirW = Marshal.StringToHGlobalUni(dir);
                        ici.lpDirectory = dirA;
                        ici.lpDirectoryW = dirW;
                    }
                }
                cm.InvokeCommand(ref ici);
            }
            catch (Exception ex) { Log.Write("InvokeCommand : " + ex.Message); }
            finally
            {
                if (dirA != IntPtr.Zero) Marshal.FreeHGlobal(dirA);
                if (dirW != IntPtr.Zero) Marshal.FreeHGlobal(dirW);
            }
        }
    }
}
