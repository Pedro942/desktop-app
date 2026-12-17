using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DesktopApp
{
    /// <summary>Dynamic desktop wallpaper, Win Dynamic Desktop style but lighter: the app sets the
    /// Windows wallpaper by time of day. Per-user, no admin, fully reversible — it remembers the
    /// wallpaper that was there before and can put it back.</summary>
    internal static class WallpaperEngine
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);
        const int SPI_SETDESKWALLPAPER = 0x0014;
        const int SPIF_UPDATEINIFILE = 0x01;
        const int SPIF_SENDWININICHANGE = 0x02;

        internal enum Slot { Dawn = 0, Day = 1, Dusk = 2, Night = 3 }

        static readonly string[] Exts = { ".jpg", ".jpeg", ".png", ".bmp", ".jfif", ".gif" };
        static readonly Slot[] Order = { Slot.Dawn, Slot.Day, Slot.Dusk, Slot.Night };
        static DateTime lastTick;

        static AppConfig C { get { return Services.Config; } }

        public static string Folder
        {
            get
            {
                AppConfig c = C;
                string f = (c != null) ? c.WallpaperFolder : null;
                if (string.IsNullOrEmpty(f)) f = Path.Combine(AppConfig.Dir, "Fonds d'écran");
                return f;
            }
        }

        // ---------------------------------------------------------------- the wallpaper library

        public static List<string> Scan()
        {
            var list = new List<string>();
            try
            {
                string f = Folder;
                if (!Directory.Exists(f)) return list;
                foreach (string p in Directory.GetFiles(f))
                {
                    string e = Path.GetExtension(p).ToLowerInvariant();
                    if (Array.IndexOf(Exts, e) >= 0) list.Add(p);
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch { }
            return list;
        }

        public static void EnsureFolder()
        {
            if (Services.ReadOnly) return;
            try { Directory.CreateDirectory(Folder); } catch { }
        }

        /// <summary>Copies an image into the library folder (unless it is already there). Returns its path.</summary>
        public static string Add(string source)
        {
            if (Services.ReadOnly) return null;
            try
            {
                if (string.IsNullOrEmpty(source) || !File.Exists(source)) return null;
                string e = Path.GetExtension(source).ToLowerInvariant();
                if (Array.IndexOf(Exts, e) < 0) return null;
                string f = Folder;
                Directory.CreateDirectory(f);
                if (string.Equals(Path.GetDirectoryName(source), f.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return source;
                string dest = Path.Combine(f, Path.GetFileName(source));
                string baseName = Path.GetFileNameWithoutExtension(source);
                string ext = Path.GetExtension(source);
                int n = 1;
                while (File.Exists(dest)) { dest = Path.Combine(f, baseName + " (" + n + ")" + ext); n++; }
                File.Copy(source, dest);
                return dest;
            }
            catch (Exception ex) { try { Log.Write("Fond d'écran (ajout) : " + ex.Message); } catch { } return null; }
        }

        // ---------------------------------------------------------------- slots & schedule

        public static string LabelFor(Slot s)
        {
            switch (s) { case Slot.Dawn: return "Aurore"; case Slot.Day: return "Jour"; case Slot.Dusk: return "Crépuscule"; default: return "Nuit"; }
        }

        public static string PathFor(Slot s)
        {
            AppConfig c = C; if (c == null) return null;
            switch (s) { case Slot.Dawn: return c.WallpaperDawn; case Slot.Day: return c.WallpaperDay; case Slot.Dusk: return c.WallpaperDusk; default: return c.WallpaperNight; }
        }

        public static void SetPathFor(Slot s, string path)
        {
            AppConfig c = C; if (c == null) return;
            switch (s)
            {
                case Slot.Dawn: c.WallpaperDawn = path; break;
                case Slot.Day: c.WallpaperDay = path; break;
                case Slot.Dusk: c.WallpaperDusk = path; break;
                default: c.WallpaperNight = path; break;
            }
        }

        public static int HourFor(Slot s)
        {
            AppConfig c = C; if (c == null) return 0;
            switch (s) { case Slot.Dawn: return c.WallpaperDawnHour; case Slot.Day: return c.WallpaperDayHour; case Slot.Dusk: return c.WallpaperDuskHour; default: return c.WallpaperNightHour; }
        }

        public static void SetHourFor(Slot s, int hour)
        {
            AppConfig c = C; if (c == null) return;
            if (hour < 0) hour = 0; if (hour > 23) hour = 23;
            switch (s)
            {
                case Slot.Dawn: c.WallpaperDawnHour = hour; break;
                case Slot.Day: c.WallpaperDayHour = hour; break;
                case Slot.Dusk: c.WallpaperDuskHour = hour; break;
                default: c.WallpaperNightHour = hour; break;
            }
        }

        /// <summary>The slot the current time of day falls into.</summary>
        public static Slot CurrentSlot()
        {
            double now = DateTime.Now.Hour + DateTime.Now.Minute / 60.0;
            Slot best = Slot.Night; double bestH = -1; bool any = false;
            for (int i = 0; i < Order.Length; i++)
            {
                double h = HourFor(Order[i]);
                if (h <= now && h >= bestH) { bestH = h; best = Order[i]; any = true; }
            }
            if (!any)
            {
                // before the first boundary of the day: we are still in the slot with the latest start (wraps around midnight)
                double latest = -1;
                for (int i = 0; i < Order.Length; i++) { double h = HourFor(Order[i]); if (h >= latest) { latest = h; best = Order[i]; } }
            }
            return best;
        }

        /// <summary>Image to show right now: the current slot's image, or the nearest one that is set.</summary>
        public static string CurrentImage()
        {
            string p = PathFor(CurrentSlot());
            if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
            foreach (Slot q in Order) { string pp = PathFor(q); if (!string.IsNullOrEmpty(pp) && File.Exists(pp)) return pp; }
            return null;
        }

        // ---------------------------------------------------------------- apply / restore

        static void StyleValues(string style, out string wallpaperStyle, out string tile)
        {
            switch (string.IsNullOrEmpty(style) ? "fill" : style.ToLowerInvariant())
            {
                case "fit": wallpaperStyle = "6"; tile = "0"; break;
                case "stretch": wallpaperStyle = "2"; tile = "0"; break;
                case "center": wallpaperStyle = "0"; tile = "0"; break;
                case "tile": wallpaperStyle = "0"; tile = "1"; break;
                case "span": wallpaperStyle = "22"; tile = "0"; break;
                default: wallpaperStyle = "10"; tile = "0"; break; // fill
            }
        }

        public static string SystemWallpaper()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    if (k != null) { object v = k.GetValue("WallPaper"); if (v != null) return v.ToString(); }
                }
            }
            catch { }
            return "";
        }

        public static bool Apply(string path, string style)
        {
            if (Services.ReadOnly) return false;
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                AppConfig c = C;
                if (c != null && string.IsNullOrEmpty(c.WallpaperOriginal))
                    c.WallpaperOriginal = SystemWallpaper();
                string ws, tile; StyleValues(style, out ws, out tile);
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
                {
                    if (k != null) { k.SetValue("WallpaperStyle", ws); k.SetValue("TileWallpaper", tile); }
                }
                bool ok = SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE | SPIF_SENDWININICHANGE);
                if (ok && c != null) { c.WallpaperApplied = path; Services.Save(); }
                return ok;
            }
            catch (Exception ex) { try { Log.Write("Fond d'écran : " + ex.Message); } catch { } return false; }
        }

        /// <summary>Sets the wallpaper that matches the current time, if auto-rotation is on (or forced).</summary>
        public static void ApplyForNow(bool force)
        {
            AppConfig c = C; if (c == null) return;
            if (!c.WallpaperAuto && !force) return;
            string img = CurrentImage();
            if (string.IsNullOrEmpty(img)) return;
            if (!force && string.Equals(img, c.WallpaperApplied, StringComparison.OrdinalIgnoreCase)) return;
            Apply(img, c.WallpaperStyle);
        }

        /// <summary>Called once at start-up: re-apply the right wallpaper for the time, if auto is on.</summary>
        public static void RestoreOnStartup()
        {
            try { AppConfig c = C; if (c != null && c.WallpaperAuto) ApplyForNow(true); }
            catch { }
        }

        /// <summary>Called from the maintenance loop (throttled): switch the wallpaper when the slot changes.</summary>
        public static void Tick()
        {
            try
            {
                AppConfig c = C; if (c == null || !c.WallpaperAuto) return;
                DateTime now = DateTime.Now;
                if ((now - lastTick).TotalSeconds < 45) return;
                lastTick = now;
                ApplyForNow(false);
            }
            catch { }
        }

        /// <summary>Turns auto off and puts back the wallpaper that was there before we started.</summary>
        public static void RestoreOriginal()
        {
            if (Services.ReadOnly) return;
            AppConfig c = C; if (c == null) return;
            c.WallpaperAuto = false;
            string orig = c.WallpaperOriginal;
            try
            {
                if (!string.IsNullOrEmpty(orig) && File.Exists(orig)) Apply(orig, c.WallpaperStyle);
                else SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, "", SPIF_UPDATEINIFILE | SPIF_SENDWININICHANGE);
            }
            catch (Exception ex) { try { Log.Write("Fond d'écran (restauration) : " + ex.Message); } catch { } }
            c.WallpaperApplied = "";
            Services.Save();
        }
    }
}
