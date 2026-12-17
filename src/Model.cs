using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Media;

namespace DesktopApp
{
    /// <summary>One box ("casier") on the desktop.</summary>
    [DataContract]
    public class BoxConfig
    {
        [DataMember] public string Id;
        [DataMember] public string Title;
        [DataMember] public string Kind;      // category | free | portal | note
        [DataMember] public string Category;  // for Kind == category
        [DataMember] public string Folder;    // for Kind == portal
        [DataMember] public List<string> Items; // pinned references (paths), files are never moved
        [DataMember] public string Note;
        [DataMember] public double X;
        [DataMember] public double Y;
        [DataMember] public double W;
        [DataMember] public double H;
        [DataMember] public bool Collapsed;
        [DataMember] public string Color;
        [DataMember] public int IconSize;
        [DataMember] public string Sort;      // name | type | date
        [DataMember] public string View;      // icons | list
        [DataMember] public string Rule;      // free boxes: extensions / words that send desktop items here automatically
        [DataMember] public List<TodoItem> Tasks; // for Kind == todo
        [DataMember] public bool AutoHeight;      // file boxes: the height follows the content

        /// <summary>Boxes that show files (as opposed to widgets such as notes, tasks or the clock).</summary>
        public bool IsItemBox { get { return Kind == "category" || Kind == "free" || Kind == "portal" || Kind == "recent"; } }

        public void Normalize()
        {
            if (string.IsNullOrEmpty(Id)) Id = Guid.NewGuid().ToString("N").Substring(0, 10);
            if (Title == null) Title = "Casier";
            if (string.IsNullOrEmpty(Kind)) Kind = "free";
            if (Items == null) Items = new List<string>();
            if (Note == null) Note = "";
            if (View != "list") View = "icons";
            if (Rule == null) Rule = "";
            if (Tasks == null) Tasks = new List<TodoItem>();
            if (string.IsNullOrEmpty(Color)) Color = "graphite";
            if (IconSize != 48) IconSize = 32;
            if (string.IsNullOrEmpty(Sort)) Sort = "name";
            if (W < 140) W = 328;
            if (H < 80) H = 240;
        }
    }

    [DataContract]
    public class TodoItem
    {
        [DataMember] public string Text;
        [DataMember] public bool Done;
    }

    /// <summary>The first time a program was seen using the network.</summary>
    [DataContract]
    public class NetAlert
    {
        [DataMember] public string Time;      // ISO 8601, UTC
        [DataMember] public string Path;
        [DataMember] public string Name;
        [DataMember] public string Signature; // "Signé · Éditeur", "Non signé"...
        [DataMember] public bool Signed;
        [DataMember] public string Remote;
    }

    /// <summary>A device the background watch has already seen on the network.</summary>
    [DataContract]
    public class KnownDevice
    {
        [DataMember] public string Mac;
        [DataMember] public string Name;
        [DataMember] public string Ip;
        [DataMember] public string FirstSeen; // ISO 8601
        [DataMember] public string LastSeen;
    }

    /// <summary>One entry of the watch log (a change the background watch noticed).</summary>
    [DataContract]
    public class WatchEvent
    {
        [DataMember] public string Time;     // ISO 8601, UTC
        [DataMember] public string Kind;     // device | security | port
        [DataMember] public string Title;
        [DataMember] public string Detail;
        [DataMember] public int Severity;    // 0 info, 1 warn, 2 alert
    }

    /// <summary>One program's network activity on a given day (presence-based, not exact bytes).</summary>
    [DataContract]
    public class NetUsage
    {
        [DataMember] public string Key;   // program path (lower) or "nom:process"
        [DataMember] public string Name;
        [DataMember] public int Samples;  // 3-second polls where it had a connection
        [DataMember] public int PeakConns;
    }

    /// <summary>Network usage for one calendar day: accurate machine totals + per-app activity.</summary>
    [DataContract]
    public class NetDay
    {
        [DataMember] public string Date;  // yyyy-MM-dd
        [DataMember] public long Down;     // bytes received that day (machine-wide)
        [DataMember] public long Up;
        [DataMember] public List<NetUsage> Apps;
    }

    /// <summary>A saved arrangement of the boxes (position, size, folded state).</summary>
    [DataContract]
    public class LayoutSnapshot
    {
        [DataMember] public string Name;
        [DataMember] public List<LayoutEntry> Entries;
    }

    [DataContract]
    public class LayoutEntry
    {
        [DataMember] public string Id;
        [DataMember] public double X;
        [DataMember] public double Y;
        [DataMember] public double W;
        [DataMember] public double H;
        [DataMember] public bool Collapsed;
    }

    [DataContract]
    public class AppConfig
    {
        [DataMember] public int Version;
        [DataMember] public bool Locked;          // boxes cannot be moved or resized
        [DataMember] public bool SearchFolders;   // quick search also indexes Documents and Downloads
        [DataMember] public bool SearchWeb;       // quick search offers a web search as last result
        [DataMember] public List<LayoutSnapshot> Layouts;
        [DataMember] public List<BoxConfig> Boxes;
        [DataMember] public Dictionary<string, string> Overrides; // desktop path (lower case) -> box id
        [DataMember] public bool HideNativeIcons;
        [DataMember] public bool DoubleClickToggle;
        [DataMember] public bool PeekOnHover;
        [DataMember] public bool Blur;
        [DataMember] public string SearchHotkey;
        [DataMember] public double Opacity;
        [DataMember] public double TopMargin; // free space kept above the automatic layout (e.g. under an on-screen overlay)
        [DataMember] public bool FirstRunDone;
        [DataMember] public bool ScreenLighting;
        [DataMember] public string LightingDisplay;
        [DataMember] public bool NetMonitor;            // watch which programs use the network
        [DataMember] public bool NetNotify;             // notify when a program connects for the first time
        [DataMember] public List<string> NetKnown;      // programs already seen on the network (paths in lower case)
        [DataMember] public List<NetAlert> NetAlerts;   // first connections, newest first
        [DataMember] public List<string> SecTrusted;    // unsigned programs the user said to trust
        // Background watch ("Veille")
        [DataMember] public bool WatchEnabled;
        [DataMember] public bool WatchNet;              // alert on a new unknown device joining the network
        [DataMember] public bool WatchSecurity;         // alert when antivirus/firewall goes off
        [DataMember] public bool WatchPorts;            // alert on a new network-facing listening port
        [DataMember] public bool WatchNotify;           // raise a tray notification for alerts
        [DataMember] public int WatchDeviceMinutes;     // how often to sweep the network
        [DataMember] public List<KnownDevice> KnownDevices;
        [DataMember] public List<int> PortBaseline;     // network-facing listening ports already known
        [DataMember] public int LastAv;                 // 0 unknown, 1 on, 2 off
        [DataMember] public int LastFw;
        [DataMember] public List<WatchEvent> WatchEvents; // the alert log, newest first
        // Automation (off by default; the user turns these on)
        [DataMember] public bool AutoClean;
        [DataMember] public int AutoCleanDays;
        [DataMember] public string LastAutoClean;       // ISO 8601
        [DataMember] public bool AutoReport;
        [DataMember] public int AutoReportDays;
        [DataMember] public string LastAutoReport;
        [DataMember] public List<NetDay> NetHistory;     // per-day network usage, newest first
        // Intrusion watch (persistence + local administrators)
        [DataMember] public bool WatchPersist;            // alert on a new persistence entry or a new admin account
        [DataMember] public List<string> PersistBaseline; // known persistence entries (run keys, tasks, services, startup)
        [DataMember] public List<string> AdminBaseline;   // known local administrator account names
        // Weekly deep network audit (reconnaissance of the user's own devices, read-only)
        [DataMember] public bool WatchNetAudit;           // run the deep device audit weekly and alert on a new weakness
        [DataMember] public List<string> NetAuditBaseline; // known weakness keys (device + title)
        [DataMember] public string LastNetAudit;          // ISO 8601 of the last automatic deep audit
        // Proxy / VPN (off by default; the user turns it on). Secrets are DPAPI-encrypted, never stored in clear.
        [DataMember] public string ProxyProvider;    // "webshare"
        [DataMember] public string ProxyApiKeyEnc;   // provider API key (DPAPI, current user)
        [DataMember] public bool ProxyEnabled;       // route this PC through the selected proxy
        [DataMember] public int ProxyLocalPort;      // loopback port of the local auth forwarder
        [DataMember] public string ProxySelectedId;  // chosen endpoint id (to restore the selection)
        [DataMember] public string ProxyHost;        // chosen endpoint, kept so the proxy re-applies at start-up
        [DataMember] public int ProxyPort;
        [DataMember] public string ProxyUserEnc;     // endpoint credentials (DPAPI)
        [DataMember] public string ProxyPassEnc;
        [DataMember] public string ProxyLabel;
        // Dynamic wallpaper (off by default; the user turns it on). Per-user, no admin, reversible.
        [DataMember] public bool WallpaperAuto;        // change the wallpaper by time of day
        [DataMember] public string WallpaperFolder;    // where the wallpapers live (scanned; "Add" copies here)
        [DataMember] public string WallpaperDawn;      // image assigned to each slot (full path; empty = unused)
        [DataMember] public string WallpaperDay;
        [DataMember] public string WallpaperDusk;
        [DataMember] public string WallpaperNight;
        [DataMember] public int WallpaperDawnHour;     // slot start hours (0-23)
        [DataMember] public int WallpaperDayHour;
        [DataMember] public int WallpaperDuskHour;
        [DataMember] public int WallpaperNightHour;
        [DataMember] public string WallpaperStyle;     // fill | fit | stretch | center | tile | span
        [DataMember] public string WallpaperOriginal;  // the wallpaper before we first touched it (to restore)
        [DataMember] public string WallpaperApplied;   // the last path we set (so we only re-apply on change)
        // Local voice dictation (Whisper, off by default). Replaces Wispr Flow; engine downloaded into %AppData%.
        [DataMember] public bool VoiceEnabled;         // push-to-talk dictation active (Ctrl+Alt held)
        [DataMember] public string VoiceModel;         // "base" | "small" | "medium" | "tiny"
        [DataMember] public string VoiceLanguage;      // "auto" | "fr" | "en"
        [DataMember] public string VoiceCliPath;       // cached path to whisper-cli.exe once installed
        [DataMember] public bool LightTheme;           // hub appearance: false = dark (default), true = light
        [DataMember] public bool VoiceBar;             // show the floating dictation bar while dictation is active
        [DataMember] public string Lang;               // UI language: "fr" (base) | "en" | "es" | "de" | "it" | "pt"
        [DataMember] public string Accent;             // hub accent palette: bleu|cyan|emeraude|ambre|amethyste|rose

        public static AppConfig Defaults()
        {
            var c = new AppConfig();
            c.HideNativeIcons = true;
            c.DoubleClickToggle = true;
            c.PeekOnHover = true;
            c.Blur = true;
            c.SearchHotkey = "Alt+Space";
            c.Opacity = 0.72;
            c.Normalize();
            return c;
        }

        public void Normalize()
        {
            if (Version < 2)
            {
                // Settings introduced in version 2 start enabled, also for a configuration written by version 1.
                SearchFolders = true;
                SearchWeb = true;
                Version = 2;
            }
            if (Layouts == null) Layouts = new List<LayoutSnapshot>();
            foreach (var l in Layouts) { if (l.Entries == null) l.Entries = new List<LayoutEntry>(); if (l.Name == null) l.Name = "Disposition"; }
            if (Boxes == null) Boxes = new List<BoxConfig>();
            if (Overrides == null) Overrides = new Dictionary<string, string>();
            if (SearchHotkey == null) SearchHotkey = "Alt+Space";
            if (Opacity < 0.2 || Opacity > 1) Opacity = 0.72;
            if (TopMargin < 12 || TopMargin > 400) TopMargin = 12;
            foreach (var b in Boxes) b.Normalize();
            if (Version < 3)
            {
                // Version 3: file boxes size themselves to their content unless the user sets a height by hand.
                foreach (var b in Boxes) { if (b.IsItemBox) b.AutoHeight = true; }
                Version = 3;
            }
            if (Version < 4)
            {
                // Version 4: the network watch and its notifications start enabled.
                NetMonitor = true;
                NetNotify = true;
                Version = 4;
            }
            if (Version < 5)
            {
                // Version 5: the background watch ("Veille") starts enabled.
                WatchEnabled = true;
                WatchNet = true;
                WatchSecurity = true;
                WatchPorts = true;
                WatchNotify = true;
                Version = 5;
            }
            if (Version < 8)
            {
                // Version 8: the intrusion watch (persistence + admin accounts) starts enabled.
                WatchPersist = true;
                Version = 8;
            }
            if (Version < 9)
            {
                // Version 9: the weekly deep network audit starts enabled.
                WatchNetAudit = true;
                Version = 9;
            }
            if (Version < 10)
            {
                // Version 10: the proxy/VPN tab. The proxy stays OFF until the user turns it on.
                ProxyLocalPort = 18080;
                ProxyProvider = "webshare";
                Version = 10;
            }
            if (Version < 11)
            {
                // Version 11: the dynamic wallpaper tab. Off until the user turns it on.
                WallpaperDawnHour = 6; WallpaperDayHour = 9; WallpaperDuskHour = 18; WallpaperNightHour = 21;
                WallpaperStyle = "fill";
                Version = 11;
            }
            if (Version < 12)
            {
                // Version 12: the local voice dictation tab. Off until the user installs + turns it on.
                VoiceModel = "base";
                VoiceLanguage = "auto";
                Version = 12;
            }
            if (Version < 13)
            {
                // Version 13: the light theme for the hub. Stays dark (the default) until the user switches.
                Version = 13;
            }
            if (Version < 14)
            {
                // Version 14: the floating dictation bar (Wispr-Flow-style). Shown by default while dictation is active.
                VoiceBar = true;
                Version = 14;
            }
            if (Version < 15)
            {
                // Version 15: multi-language UI. Base language stays French.
                Lang = "fr";
                Version = 15;
            }
            if (Version < 16)
            {
                // Version 16: choosable accent colour for the hub. Default stays blue.
                Accent = "bleu";
                Version = 16;
            }
            if (ProxyLocalPort < 1024 || ProxyLocalPort > 65535) ProxyLocalPort = 18080;
            if (string.IsNullOrEmpty(ProxyProvider)) ProxyProvider = "webshare";
            if (string.IsNullOrEmpty(WallpaperStyle)) WallpaperStyle = "fill";
            if (string.IsNullOrEmpty(WallpaperFolder)) WallpaperFolder = Path.Combine(Dir, "Fonds d'écran");
            if (WallpaperDawnHour < 0 || WallpaperDawnHour > 23) WallpaperDawnHour = 6;
            if (WallpaperDayHour < 0 || WallpaperDayHour > 23) WallpaperDayHour = 9;
            if (WallpaperDuskHour < 0 || WallpaperDuskHour > 23) WallpaperDuskHour = 18;
            if (WallpaperNightHour < 0 || WallpaperNightHour > 23) WallpaperNightHour = 21;
            if (string.IsNullOrEmpty(VoiceModel)) VoiceModel = "base";
            if (string.IsNullOrEmpty(VoiceLanguage)) VoiceLanguage = "auto";
            if (!Loc.IsLang(Lang)) Lang = "fr";
            if (!Ui.IsAccent(Accent)) Accent = "bleu";
            if (WatchDeviceMinutes < 2 || WatchDeviceMinutes > 240) WatchDeviceMinutes = 5;
            if (AutoCleanDays < 1 || AutoCleanDays > 90) AutoCleanDays = 7;
            if (AutoReportDays < 1 || AutoReportDays > 90) AutoReportDays = 7;
            if (NetKnown == null) NetKnown = new List<string>();
            if (NetAlerts == null) NetAlerts = new List<NetAlert>();
            if (SecTrusted == null) SecTrusted = new List<string>();
            if (KnownDevices == null) KnownDevices = new List<KnownDevice>();
            if (PortBaseline == null) PortBaseline = new List<int>();
            if (WatchEvents == null) WatchEvents = new List<WatchEvent>();
            if (NetHistory == null) NetHistory = new List<NetDay>();
            if (PersistBaseline == null) PersistBaseline = new List<string>();
            if (AdminBaseline == null) AdminBaseline = new List<string>();
            if (NetAuditBaseline == null) NetAuditBaseline = new List<string>();
        }

        public static string Dir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desktop App");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        static DataContractJsonSerializer Serializer()
        {
            var s = new DataContractJsonSerializerSettings();
            s.UseSimpleDictionaryFormat = true;
            return new DataContractJsonSerializer(typeof(AppConfig), s);
        }

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    using (var fs = File.OpenRead(FilePath))
                    {
                        var c = (AppConfig)Serializer().ReadObject(fs);
                        if (c != null) { c.Normalize(); return c; }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("Config illisible, sauvegarde en .bak : " + ex.Message);
                try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
            }
            return Defaults();
        }

        public void Save()
        {
            try
            {
                string tmp = FilePath + ".tmp";
                using (var fs = File.Create(tmp))
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, Encoding.UTF8, false, true))
                {
                    Serializer().WriteObject(w, this);
                    w.Flush();
                }
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Write("Sauvegarde impossible : " + ex.Message); }
        }
    }

    /// <summary>An entry shown inside a box.</summary>
    internal class BoxItem
    {
        public string Path;
        public string Name;
        public string Ext;
        public string Category;
        public bool IsDir;
        public bool Virtual;   // shell namespace item such as the Recycle Bin
        public bool Pinned;    // explicit reference stored in the box
        public DateTime Modified;
    }

    internal static class Cat
    {
        public static readonly string[] Keys = { "system", "apps", "folders", "docs", "images", "media", "scripts", "archives", "other" };

        static readonly Dictionary<string, string> ext = Build();

        static Dictionary<string, string> Build()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Add(d, "apps", ".url .exe .appref-ms .website .scr");
            Add(d, "docs", ".pdf .doc .docx .docm .xls .xlsx .xlsm .csv .ppt .pptx .pps .txt .md .rtf .odt .ods .odp .epub .one .tex .xps");
            Add(d, "images", ".png .jpg .jpeg .jfif .gif .bmp .webp .svg .ico .tif .tiff .heic .avif .psd .ai .xcf .cr2 .nef .dng");
            Add(d, "media", ".mp4 .mkv .avi .mov .wmv .webm .flv .m4v .mpg .mpeg .mp3 .wav .flac .aac .ogg .m4a .wma .opus .mid");
            Add(d, "scripts", ".cmd .bat .ps1 .psm1 .vbs .js .py .pyw .sh .ahk .reg");
            Add(d, "archives", ".zip .rar .7z .tar .gz .tgz .bz2 .xz .iso .img .msi .msix .appx .cab .apk");
            return d;
        }

        static void Add(Dictionary<string, string> d, string cat, string list)
        {
            foreach (var e in list.Split(' ')) d[e] = cat;
        }

        public static string Label(string key)
        {
            switch (key)
            {
                case "system": return "Système";
                case "apps": return "Applications";
                case "folders": return "Dossiers";
                case "docs": return "Documents";
                case "images": return "Images";
                case "media": return "Audio et vidéo";
                case "scripts": return "Scripts";
                case "archives": return "Archives et installeurs";
                default: return "Divers";
            }
        }

        public static string Classify(string path, bool isDir)
        {
            if (path.StartsWith("::")) return "system";
            if (isDir) return "folders";
            string e = Path.GetExtension(path);
            if (string.Equals(e, ".lnk", StringComparison.OrdinalIgnoreCase))
            {
                string target = ShellUtil.ResolveLink(path);
                if (!string.IsNullOrEmpty(target))
                {
                    try { if (Directory.Exists(target)) return "folders"; } catch { }
                }
                return "apps";
            }
            string c;
            return ext.TryGetValue(e, out c) ? c : "other";
        }
    }

    internal static class Palette
    {
        public static readonly string[] Keys = { "graphite", "nuit", "ocean", "foret", "prune", "brique", "clair" };

        public static string Label(string key)
        {
            switch (key)
            {
                case "nuit": return "Bleu nuit";
                case "ocean": return "Océan";
                case "foret": return "Forêt";
                case "prune": return "Prune";
                case "brique": return "Brique";
                case "clair": return "Clair";
                default: return "Graphite";
            }
        }

        public static Color Back(string key)
        {
            switch (key)
            {
                case "nuit": return Color.FromRgb(0x13, 0x1C, 0x36);
                case "ocean": return Color.FromRgb(0x0E, 0x2F, 0x3D);
                case "foret": return Color.FromRgb(0x13, 0x2E, 0x26);
                case "prune": return Color.FromRgb(0x2C, 0x1A, 0x3A);
                case "brique": return Color.FromRgb(0x3D, 0x1E, 0x1A);
                case "clair": return Color.FromRgb(0xF3, 0xF3, 0xF6);
                default: return Color.FromRgb(0x1B, 0x1C, 0x21);
            }
        }

        public static Color Fore(string key)
        {
            return key == "clair" ? Color.FromRgb(0x1A, 0x1A, 0x1F) : Color.FromRgb(0xF4, 0xF4, 0xF7);
        }

        /// <summary>
        /// The small touch of colour of a box (header icon, counter, selection). A box left in the default
        /// colour takes the accent of what it holds, so boxes stay calm but are told apart at a glance.
        /// </summary>
        public static Color AccentFor(BoxConfig b)
        {
            switch (b.Color)
            {
                case "nuit": return Color.FromRgb(0x8A, 0xB4, 0xFF);
                case "ocean": return Color.FromRgb(0x5A, 0xD1, 0xD8);
                case "foret": return Color.FromRgb(0x6F, 0xDC, 0x9C);
                case "prune": return Color.FromRgb(0xC9, 0xA4, 0xFF);
                case "brique": return Color.FromRgb(0xFF, 0x9F, 0x7A);
                case "clair": return Color.FromRgb(0x2F, 0x6B, 0xE0);
            }
            string what = b.Kind == "category" ? b.Category : b.Kind;
            switch (what)
            {
                case "apps": return Color.FromRgb(0x7F, 0xB0, 0xFF);
                case "folders": case "portal": return Color.FromRgb(0xFF, 0xC8, 0x57);
                case "docs": case "recent": return Color.FromRgb(0x63, 0xD2, 0xC6);
                case "images": return Color.FromRgb(0xFF, 0x8F, 0xB8);
                case "media": return Color.FromRgb(0xC3, 0x9B, 0xFF);
                case "scripts": case "todo": return Color.FromRgb(0x7E, 0xE0, 0xA1);
                case "archives": return Color.FromRgb(0xFF, 0xA2, 0x6B);
                case "system": case "clock": return Color.FromRgb(0xA9, 0xB4, 0xFF);
                case "note": return Color.FromRgb(0xFF, 0xD8, 0x6B);
                case "other": return Color.FromRgb(0xB8, 0xBD, 0xC9);
                default: return Color.FromRgb(0x8F, 0xB2, 0xFF);
            }
        }

        /// <summary>Header icon (Segoe Fluent Icons / MDL2) for a box.</summary>
        public static string Glyph(BoxConfig b)
        {
            string what = b.Kind == "category" ? b.Category : b.Kind;
            switch (what)
            {
                case "apps": return "";
                case "folders": return "";
                case "docs": return "";
                case "images": return "";
                case "media": return "";
                case "scripts": return "";
                case "archives": return "";
                case "system": return "";
                case "other": return "";
                case "portal": return "";
                case "recent": return "";
                case "todo": return "";
                case "note": return "";
                case "clock": return "";
                default: return "";
            }
        }
    }

    internal static class TextUtil
    {
        /// <summary>Lower case without accents, for forgiving comparisons.</summary>
        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (char c in d)
            {
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>Does a box rule ("extensions and words") match this desktop item?</summary>
        public static bool RuleMatches(string rule, BoxItem item)
        {
            if (string.IsNullOrEmpty(rule)) return false;
            string name = null;
            foreach (string raw in rule.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string tok = Normalize(raw);
                if (tok.StartsWith("."))
                {
                    if (!item.IsDir && string.Equals(item.Ext, tok, StringComparison.OrdinalIgnoreCase)) return true;
                }
                else
                {
                    if (name == null) name = Normalize(item.Name);
                    if (name.Contains(tok)) return true;
                }
            }
            return false;
        }
    }

    internal static class Log
    {
        static readonly object gate = new object();

        public static void Write(string msg)
        {
            if (Services.ReadOnly) return; // test captures leave no trace
            try
            {
                lock (gate)
                {
                    string f = Path.Combine(AppConfig.Dir, "log.txt");
                    if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
                }
            }
            catch { }
        }
    }
}
