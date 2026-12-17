using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;

namespace DesktopApp.Cleaning
{
    /// <summary>Une catégorie nettoyable, affichée comme une ligne à cocher.</summary>
    public class CleanItem : INotifyPropertyChanged
    {
        public string Id { get; set; }
        public string Group { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public bool DefaultChecked { get; set; }
        public bool NeedsAdmin { get; set; }
        public bool IsAction { get; set; }
        public int MinAgeHours { get; set; }
        public string ProcessName { get; set; }
        public string AppLabel { get; set; }

        public readonly List<CleanTarget> Targets = new List<CleanTarget>();
        public Func<Stats> CustomScan;
        public Func<Stats> CustomClean;

        public bool Scanned;
        public long Bytes;
        public int Files;
        public bool Blocked; // action impossible sans droits administrateur

        bool _isChecked;
        string _primary = "—";
        string _secondary = "";

        public bool IsChecked
        {
            get { return _isChecked; }
            set { if (_isChecked == value) return; _isChecked = value; Raise("IsChecked"); }
        }

        public string Primary
        {
            get { return _primary; }
            set { if (_primary == value) return; _primary = value; Raise("Primary"); }
        }

        public string Secondary
        {
            get { return _secondary; }
            set { if (_secondary == value) return; _secondary = value; Raise("Secondary"); }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        void Raise(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }

        public void ResetScan()
        {
            Scanned = false;
            Bytes = 0;
            Files = 0;
            Blocked = false;
            Primary = "—";
            Secondary = "";
        }

        public void MarkScanning()
        {
            Primary = "Analyse…";
            Secondary = "";
        }

        public void MarkScanned(Stats s, bool elevated)
        {
            Scanned = true;
            Bytes = s.Bytes;
            Files = s.Files;
            Blocked = false;
            if (IsAction)
            {
                if (NeedsAdmin && !elevated)
                {
                    Blocked = true;
                    Primary = "Indisponible";
                    Secondary = "Droits administrateur requis";
                    return;
                }
                Primary = "Action";
                Secondary = "Exécutée au nettoyage";
                return;
            }
            Primary = s.Files == 0 ? "Rien à nettoyer" : Fmt.Size(s.Bytes);
            string detail = s.Files > 0 ? Fmt.Files(s.Files) : "";
            if (NeedsAdmin && !elevated && s.Files == 0)
                detail = "Droits administrateur requis";
            else if (s.Files > 0 && ProcessName != null && Sys.IsRunning(ProcessName))
                detail += Loc.F(" · fermez {0} pour tout nettoyer", AppLabel);
            Secondary = detail;
        }

        public void MarkCleaning()
        {
            Primary = "Nettoyage…";
            Secondary = "";
        }

        public void MarkCleaned(Stats s)
        {
            Scanned = false;
            Bytes = 0;
            Files = 0;
            if (IsAction)
            {
                Primary = s.Skipped > 0 ? "Non effectué" : "Effectué";
                Secondary = s.Bytes > 0 ? Loc.F("{0} libérés", Fmt.Size(s.Bytes)) : "";
                return;
            }
            Primary = s.Files > 0 ? Loc.F("{0} libérés", Fmt.Size(s.Bytes)) : Loc.S("Rien supprimé");
            if (s.Skipped > 0)
                Secondary = Fmt.Plural(s.Skipped, "fichier en cours d'utilisation, conservé", "fichiers en cours d'utilisation, conservés");
            else
                Secondary = s.Files > 0 ? Fmt.Plural(s.Files, "fichier supprimé", "fichiers supprimés") : "";
        }
    }

    /// <summary>Liste des catégories proposées. Chaque emplacement est connu et documenté.</summary>
    public static class Catalog
    {
        public const string GroupWindows = "Windows";
        public const string GroupBrowsers = "Navigateurs";
        public const string GroupApps = "Applications";

        public static List<CleanItem> Build()
        {
            var list = new List<CleanItem>();
            AddWindows(list);
            AddBrowsers(list);
            AddApps(list);
            return list;
        }

        /// <summary>Développe les variables d'environnement ; null si l'une d'elles est inconnue.</summary>
        static string X(string raw)
        {
            string expanded = Environment.ExpandEnvironmentVariables(raw);
            return expanded.IndexOf('%') >= 0 ? null : expanded;
        }

        static CleanItem Item(string id, string group, string name, string description, bool on)
        {
            return new CleanItem { Id = id, Group = group, Name = name, Description = description, DefaultChecked = on };
        }

        static void Folder(CleanItem item, string raw)
        {
            string path = X(raw);
            if (path != null) item.Targets.Add(CleanTarget.Folder(path));
        }

        static void Match(CleanItem item, string raw, string pattern, bool recursive)
        {
            string path = X(raw);
            if (path != null) item.Targets.Add(CleanTarget.Matching(path, pattern, recursive));
        }

        static void SingleFile(CleanItem item, string raw)
        {
            string path = X(raw);
            if (path != null) item.Targets.Add(CleanTarget.SingleFile(path));
        }

        static bool AnyExists(CleanItem item)
        {
            foreach (CleanTarget t in item.Targets)
            {
                try
                {
                    if (t.IsFile ? File.Exists(t.Location) : Directory.Exists(t.Location)) return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        // ---------------------------------------------------------------- Windows

        static void AddWindows(List<CleanItem> list)
        {
            CleanItem temp = Item("temp-user", GroupWindows, "Fichiers temporaires",
                "Dossier temporaire de votre session. Les fichiers de moins de 24 heures sont conservés.", true);
            temp.MinAgeHours = 24;
            try { temp.Targets.Add(CleanTarget.Folder(Path.GetTempPath())); } catch (Exception) { }
            list.Add(temp);

            CleanItem winTemp = Item("temp-windows", GroupWindows, "Fichiers temporaires de Windows",
                "Dossier temporaire du système. Les fichiers de moins de 24 heures sont conservés.", true);
            winTemp.MinAgeHours = 24;
            winTemp.NeedsAdmin = true;
            Folder(winTemp, @"%WINDIR%\Temp");
            list.Add(winTemp);

            CleanItem bin = Item("recycle", GroupWindows, "Corbeille",
                "Vide définitivement la Corbeille de tous les lecteurs.", false);
            bin.CustomScan = Sys.RecycleBinStats;
            bin.CustomClean = Sys.EmptyRecycleBin;
            list.Add(bin);

            CleanItem inet = Item("inet-cache", GroupWindows, "Cache Internet de Windows",
                "Fichiers web mis en cache par Windows et par les applications qui utilisent son moteur.", true);
            Folder(inet, @"%LocalAppData%\Microsoft\Windows\INetCache");
            list.Add(inet);

            CleanItem store = Item("store-temp", GroupWindows, "Fichiers temporaires des applications du Store",
                "Fichiers de travail des applications du Microsoft Store. Ceux de moins de 24 heures sont conservés.", true);
            store.MinAgeHours = 24;
            string packages = X(@"%LocalAppData%\Packages");
            if (packages != null && Directory.Exists(packages))
            {
                try
                {
                    foreach (string package in Directory.GetDirectories(packages))
                    {
                        store.Targets.Add(CleanTarget.Folder(Path.Combine(package, @"AC\Temp")));
                        store.Targets.Add(CleanTarget.Folder(Path.Combine(package, @"AC\INetCache")));
                    }
                }
                catch (Exception) { }
            }
            list.Add(store);

            CleanItem thumbs = Item("thumbs", GroupWindows, "Cache des miniatures",
                "Aperçus d'images et d'icônes de l'Explorateur. Ils sont recréés à la demande.", true);
            Match(thumbs, @"%LocalAppData%\Microsoft\Windows\Explorer", "thumbcache_*.db", false);
            Match(thumbs, @"%LocalAppData%\Microsoft\Windows\Explorer", "iconcache_*.db", false);
            list.Add(thumbs);

            CleanItem wer = Item("wer", GroupWindows, "Rapports d'erreurs",
                "Rapports de plantage conservés par Windows après leur envoi.", true);
            Folder(wer, @"%LocalAppData%\Microsoft\Windows\WER\ReportArchive");
            Folder(wer, @"%LocalAppData%\Microsoft\Windows\WER\ReportQueue");
            Folder(wer, @"%ProgramData%\Microsoft\Windows\WER\ReportArchive");
            Folder(wer, @"%ProgramData%\Microsoft\Windows\WER\ReportQueue");
            Folder(wer, @"%ProgramData%\Microsoft\Windows\WER\Temp");
            list.Add(wer);

            CleanItem dumps = Item("dumps", GroupWindows, "Vidages mémoire",
                "Images mémoire créées lors d'un plantage. Utiles seulement pour un diagnostic.", true);
            Folder(dumps, @"%LocalAppData%\CrashDumps");
            Folder(dumps, @"%WINDIR%\Minidump");
            SingleFile(dumps, @"%WINDIR%\MEMORY.DMP");
            Match(dumps, @"%WINDIR%\LiveKernelReports", "*.dmp", true);
            list.Add(dumps);

            CleanItem update = Item("winupdate", GroupWindows, "Téléchargements Windows Update",
                "Fichiers d'installation des mises à jour déjà téléchargés. Windows les retélécharge si besoin.", false);
            update.NeedsAdmin = true;
            Folder(update, @"%WINDIR%\SoftwareDistribution\Download");
            list.Add(update);

            CleanItem delivery = Item("delivery", GroupWindows, "Cache d'optimisation de la distribution",
                "Morceaux de mises à jour gardés pour être partagés avec d'autres PC.", true);
            delivery.NeedsAdmin = true;
            Folder(delivery, @"%WINDIR%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache");
            list.Add(delivery);

            CleanItem components = Item("components", GroupWindows, "Anciens composants de Windows",
                "Retire les versions remplacées par les mises à jour, avec l'outil DISM de Windows. Peut durer plusieurs minutes.", false);
            components.IsAction = true;
            components.NeedsAdmin = true;
            components.CustomScan = delegate { return new Stats(); };
            components.CustomClean = Sys.ComponentCleanup;
            list.Add(components);

            CleanItem logs = Item("logs", GroupWindows, "Journaux de Windows",
                "Journaux de maintenance et de mise à jour. Utiles seulement pour un diagnostic.", false);
            logs.NeedsAdmin = true;
            Match(logs, @"%WINDIR%\Logs\CBS", "*.log", false);
            Match(logs, @"%WINDIR%\Logs\CBS", "*.cab", false);
            Match(logs, @"%WINDIR%\Logs\DISM", "*.log", false);
            Match(logs, @"%WINDIR%\Logs\WindowsUpdate", "*.etl", false);
            list.Add(logs);

            CleanItem shaders = Item("shaders", GroupWindows, "Cache des shaders graphiques",
                "Recréé automatiquement. Les jeux peuvent saccader un instant au premier lancement.", false);
            Folder(shaders, @"%LocalAppData%\D3DSCache");
            Folder(shaders, @"%LocalAppData%\NVIDIA\DXCache");
            Folder(shaders, @"%LocalAppData%\NVIDIA\GLCache");
            Folder(shaders, @"%LocalAppData%\AMD\DxCache");
            Folder(shaders, @"%LocalAppData%\AMD\DxcCache");
            Folder(shaders, @"%LocalAppData%\AMD\GLCache");
            list.Add(shaders);

            CleanItem recent = Item("recent", GroupWindows, "Documents récents",
                "Raccourcis de la liste des fichiers ouverts récemment. Vos fichiers ne sont pas touchés.", false);
            Match(recent, @"%AppData%\Microsoft\Windows\Recent", "*.lnk", false);
            list.Add(recent);

            CleanItem dns = Item("dns", GroupWindows, "Cache DNS",
                "Oublie les adresses de sites mémorisées. Peut résoudre des problèmes de connexion.", false);
            dns.IsAction = true;
            dns.CustomScan = delegate { return new Stats(); };
            dns.CustomClean = Sys.FlushDns;
            list.Add(dns);
        }

        // ------------------------------------------------------------ Navigateurs

        static void AddBrowsers(List<CleanItem> list)
        {
            AddChromium(list, "chrome", "Chrome", "chrome", @"%LocalAppData%\Google\Chrome\User Data");
            AddChromium(list, "edge", "Edge", "msedge", @"%LocalAppData%\Microsoft\Edge\User Data");
            AddChromium(list, "brave", "Brave", "brave", @"%LocalAppData%\BraveSoftware\Brave-Browser\User Data");
            AddChromium(list, "vivaldi", "Vivaldi", "vivaldi", @"%LocalAppData%\Vivaldi\User Data");
            AddChromium(list, "opera", "Opera", "opera",
                @"%AppData%\Opera Software\Opera Stable", @"%LocalAppData%\Opera Software\Opera Stable");
            AddChromium(list, "operagx", "Opera GX", "opera",
                @"%AppData%\Opera Software\Opera GX Stable", @"%LocalAppData%\Opera Software\Opera GX Stable");
            AddFirefox(list);
        }

        static bool LooksLikeProfile(string dir)
        {
            return File.Exists(Path.Combine(dir, "Preferences")) || Directory.Exists(Path.Combine(dir, "Cache"));
        }

        static void AddChromium(List<CleanItem> list, string id, string label, string process, params string[] rawRoots)
        {
            var roots = new List<string>();
            var profiles = new List<string>();
            foreach (string raw in rawRoots)
            {
                string root = X(raw);
                if (root == null || !Directory.Exists(root)) continue;
                roots.Add(root);
                if (LooksLikeProfile(root)) profiles.Add(root);
                try
                {
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        string name = Path.GetFileName(dir);
                        if (name.Equals("Default", StringComparison.OrdinalIgnoreCase)
                            || name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase))
                            profiles.Add(dir);
                    }
                }
                catch (Exception) { }
            }
            if (roots.Count == 0) return;

            CleanItem cache = Item(id + "-cache", GroupBrowsers, label + " · cache",
                "Copies locales des pages et des images. Mots de passe, favoris et sessions sont conservés.", true);
            cache.ProcessName = process;
            cache.AppLabel = label;
            string[] cacheDirs =
            {
                "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
                @"Service Worker\CacheStorage", @"Service Worker\ScriptCache"
            };
            foreach (string profile in profiles)
                foreach (string dir in cacheDirs)
                    cache.Targets.Add(CleanTarget.Folder(Path.Combine(profile, dir)));
            string[] sharedDirs = { "ShaderCache", "GrShaderCache", "GraphiteDawnCache" };
            foreach (string root in roots)
                foreach (string dir in sharedDirs)
                    cache.Targets.Add(CleanTarget.Folder(Path.Combine(root, dir)));
            list.Add(cache);

            CleanItem history = Item(id + "-history", GroupBrowsers, label + " · historique",
                Loc.F("Sites visités et liste des téléchargements. {0} doit être fermé.", label), false);
            history.ProcessName = process;
            history.AppLabel = label;
            string[] historyFiles = { "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal" };
            foreach (string profile in profiles)
                foreach (string file in historyFiles)
                    history.Targets.Add(CleanTarget.SingleFile(Path.Combine(profile, file)));
            list.Add(history);

            CleanItem cookies = Item(id + "-cookies", GroupBrowsers, label + " · cookies",
                Loc.F("Vous déconnecte de tous les sites web. {0} doit être fermé.", label), false);
            cookies.ProcessName = process;
            cookies.AppLabel = label;
            string[] cookieFiles = { @"Network\Cookies", @"Network\Cookies-journal", "Cookies", "Cookies-journal" };
            foreach (string profile in profiles)
                foreach (string file in cookieFiles)
                    cookies.Targets.Add(CleanTarget.SingleFile(Path.Combine(profile, file)));
            list.Add(cookies);
        }

        static void AddFirefox(List<CleanItem> list)
        {
            string local = X(@"%LocalAppData%\Mozilla\Firefox\Profiles");
            string roaming = X(@"%AppData%\Mozilla\Firefox\Profiles");

            if (local != null && Directory.Exists(local))
            {
                CleanItem cache = Item("firefox-cache", GroupBrowsers, "Firefox · cache",
                    "Copies locales des pages et des images. Mots de passe, favoris et sessions sont conservés.", true);
                cache.ProcessName = "firefox";
                cache.AppLabel = "Firefox";
                try
                {
                    foreach (string profile in Directory.GetDirectories(local))
                        cache.Targets.Add(CleanTarget.Folder(Path.Combine(profile, "cache2")));
                }
                catch (Exception) { }
                list.Add(cache);
            }

            if (roaming != null && Directory.Exists(roaming))
            {
                CleanItem cookies = Item("firefox-cookies", GroupBrowsers, "Firefox · cookies",
                    "Vous déconnecte de tous les sites web. Firefox doit être fermé.", false);
                cookies.ProcessName = "firefox";
                cookies.AppLabel = "Firefox";
                try
                {
                    foreach (string profile in Directory.GetDirectories(roaming))
                    {
                        cookies.Targets.Add(CleanTarget.SingleFile(Path.Combine(profile, "cookies.sqlite")));
                        cookies.Targets.Add(CleanTarget.SingleFile(Path.Combine(profile, "cookies.sqlite-wal")));
                        cookies.Targets.Add(CleanTarget.SingleFile(Path.Combine(profile, "cookies.sqlite-shm")));
                    }
                }
                catch (Exception) { }
                list.Add(cookies);
            }
        }

        // ----------------------------------------------------------- Applications

        static void AddApps(List<CleanItem> list)
        {
            CleanItem discord = Item("discord", GroupApps, "Discord · cache",
                "Images et médias mis en cache. Vos messages et votre compte ne sont pas touchés.", true);
            discord.ProcessName = "Discord";
            discord.AppLabel = "Discord";
            Folder(discord, @"%AppData%\discord\Cache");
            Folder(discord, @"%AppData%\discord\Code Cache");
            Folder(discord, @"%AppData%\discord\GPUCache");
            if (AnyExists(discord)) list.Add(discord);

            CleanItem steam = Item("steam", GroupApps, "Steam · cache web",
                "Cache du navigateur intégré à Steam. Vos jeux et sauvegardes ne sont pas touchés.", true);
            steam.ProcessName = "steam";
            steam.AppLabel = "Steam";
            Folder(steam, @"%LocalAppData%\Steam\htmlcache");
            if (AnyExists(steam)) list.Add(steam);

            CleanItem code = Item("vscode", GroupApps, "Visual Studio Code · cache",
                "Cache et journaux de l'éditeur. Réglages, extensions et projets sont conservés.", true);
            code.ProcessName = "Code";
            code.AppLabel = "Visual Studio Code";
            Folder(code, @"%AppData%\Code\Cache");
            Folder(code, @"%AppData%\Code\CachedData");
            Folder(code, @"%AppData%\Code\Code Cache");
            Folder(code, @"%AppData%\Code\GPUCache");
            Folder(code, @"%AppData%\Code\logs");
            if (AnyExists(code)) list.Add(code);

            CleanItem slack = Item("slack", GroupApps, "Slack · cache",
                "Images et fichiers mis en cache. Vos messages et espaces de travail ne sont pas touchés.", true);
            slack.ProcessName = "slack";
            slack.AppLabel = "Slack";
            Folder(slack, @"%AppData%\Slack\Cache");
            Folder(slack, @"%AppData%\Slack\Code Cache");
            Folder(slack, @"%AppData%\Slack\GPUCache");
            Folder(slack, @"%AppData%\Slack\Service Worker\CacheStorage");
            if (AnyExists(slack)) list.Add(slack);

            CleanItem teams = Item("teams", GroupApps, "Teams · cache",
                "Cache de l'application. Vos conversations et fichiers ne sont pas touchés.", true);
            teams.ProcessName = "ms-teams";
            teams.AppLabel = "Teams";
            string teamsView = @"%LocalAppData%\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\Default\";
            Folder(teams, teamsView + "Cache");
            Folder(teams, teamsView + "Code Cache");
            Folder(teams, teamsView + "GPUCache");
            Folder(teams, @"%AppData%\Microsoft\Teams\Cache");
            Folder(teams, @"%AppData%\Microsoft\Teams\Code Cache");
            Folder(teams, @"%AppData%\Microsoft\Teams\GPUCache");
            if (AnyExists(teams)) list.Add(teams);

            CleanItem battle = Item("battlenet", GroupApps, "Battle.net · cache",
                "Cache du lanceur, recréé au démarrage suivant. Vos jeux ne sont pas touchés.", true);
            battle.ProcessName = "Battle.net";
            battle.AppLabel = "Battle.net";
            Folder(battle, @"%ProgramData%\Blizzard Entertainment\Battle.net\Cache");
            if (AnyExists(battle)) list.Add(battle);

            CleanItem epic = Item("epic", GroupApps, "Epic Games · cache web",
                "Cache du navigateur intégré au lanceur. Vos jeux ne sont pas touchés.", true);
            epic.ProcessName = "EpicGamesLauncher";
            epic.AppLabel = "Epic Games";
            string epicSaved = X(@"%LocalAppData%\EpicGamesLauncher\Saved");
            if (epicSaved != null && Directory.Exists(epicSaved))
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(epicSaved, "webcache*"))
                        epic.Targets.Add(CleanTarget.Folder(dir));
                }
                catch (Exception) { }
            }
            if (AnyExists(epic)) list.Add(epic);

            CleanItem gradle = Item("gradle", GroupApps, "Gradle · cache",
                "Dépendances et résultats de compilation (Android Studio…). Retéléchargés au prochain build.", false);
            Folder(gradle, @"%UserProfile%\.gradle\caches");
            if (AnyExists(gradle)) list.Add(gradle);

            CleanItem yarn = Item("yarn", GroupApps, "Yarn · cache",
                "Paquets Node.js déjà téléchargés. Ils sont retéléchargés à la prochaine installation.", false);
            Folder(yarn, @"%LocalAppData%\Yarn\Cache");
            if (AnyExists(yarn)) list.Add(yarn);

            CleanItem nuget = Item("nuget", GroupApps, "NuGet · cache",
                "Index et paquets .NET mis en cache. Ils sont retéléchargés si besoin.", false);
            Folder(nuget, @"%LocalAppData%\NuGet\v3-cache");
            Folder(nuget, @"%LocalAppData%\NuGet\plugins-cache");
            if (AnyExists(nuget)) list.Add(nuget);

            CleanItem npm = Item("npm", GroupApps, "npm · cache",
                "Paquets Node.js déjà téléchargés. Ils sont retéléchargés à la prochaine installation.", false);
            Folder(npm, @"%LocalAppData%\npm-cache\_cacache");
            if (AnyExists(npm)) list.Add(npm);

            CleanItem pip = Item("pip", GroupApps, "pip · cache",
                "Paquets Python déjà téléchargés. Ils sont retéléchargés à la prochaine installation.", false);
            Folder(pip, @"%LocalAppData%\pip\cache");
            if (AnyExists(pip)) list.Add(pip);
        }
    }

    /// <summary>Mémorise les cases cochées d'une session à l'autre.</summary>
    public static class Selection
    {
        /// <summary>Vide en mode lecture seule (captures de test) : rien n'est alors écrit.</summary>
        public static bool ReadOnly;

        static string FilePath
        {
            get
            {
                return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desktop App"), "nettoyage.txt");
            }
        }

        public static void Apply(List<CleanItem> items)
        {
            foreach (CleanItem item in items) item.IsChecked = item.DefaultChecked;
            try
            {
                if (!File.Exists(FilePath)) return;
                var saved = new Dictionary<string, bool>();
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    saved[line.Substring(0, i)] = line.Substring(i + 1).Trim() == "1";
                }
                foreach (CleanItem item in items)
                {
                    bool value;
                    if (saved.TryGetValue(item.Id, out value)) item.IsChecked = value;
                }
            }
            catch (Exception) { }
        }

        public static void Save(List<CleanItem> items)
        {
            if (ReadOnly) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var lines = new List<string>();
                foreach (CleanItem item in items) lines.Add(item.Id + "=" + (item.IsChecked ? "1" : "0"));
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch (Exception) { }
        }
    }
}
