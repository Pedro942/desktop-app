using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopApp.Cleaning
{
    /// <summary>Mise en forme des tailles, nombres et dates en français.</summary>
    public static class Fmt
    {
        static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

        public static string Size(long bytes)
        {
            bool isFr = Loc.Lang == "fr";
            CultureInfo c = Loc.Lang == "en" ? CultureInfo.InvariantCulture : Fr;
            if (bytes <= 0) return isFr ? "0 octet" : "0 B";
            if (bytes < 1024) return isFr ? (bytes + (bytes > 1 ? " octets" : " octet")) : (bytes + " B");
            string[] units = isFr ? new string[] { "Ko", "Mo", "Go", "To" } : new string[] { "KB", "MB", "GB", "TB" };
            double value = bytes / 1024.0;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
            string format = value >= 100 ? "N0" : (value >= 10 ? "N1" : "N2");
            return value.ToString(format, c) + " " + units[unit];
        }

        public static string Number(long n) { return n.ToString("N0", Fr); }

        public static string Plural(long n, string singular, string plural)
        {
            return Number(n) + " " + (n > 1 ? plural : singular);
        }

        public static string Files(long n) { return Plural(n, "fichier", "fichiers"); }

        public static string Date(DateTime d) { return d.ToString("d MMM yyyy", Fr); }
    }

    /// <summary>
    /// Garde-fou : refuse de traiter un dossier trop proche de la racine ou un dossier
    /// système/personnel entier, même si une variable d'environnement est mal résolue.
    /// </summary>
    public static class Guard
    {
        static HashSet<string> _forbidden;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int GetLongPathName(string shortPath, StringBuilder longPath, int bufferSize);

        public static string Normalize(string path)
        {
            string full = Path.GetFullPath(path).TrimEnd('\\', '/');
            try
            {
                var sb = new StringBuilder(2048);
                int n = GetLongPathName(full, sb, sb.Capacity);
                if (n > 0 && n < sb.Capacity) full = sb.ToString().TrimEnd('\\', '/');
            }
            catch (Exception) { }
            return full.ToUpperInvariant();
        }

        static void Add(HashSet<string> set, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try { set.Add(Normalize(path)); } catch (Exception) { }
        }

        static HashSet<string> Forbidden()
        {
            if (_forbidden != null) return _forbidden;
            var set = new HashSet<string>(StringComparer.Ordinal);
            Environment.SpecialFolder[] folders =
            {
                Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86,
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
                Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
                Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.StartMenu,
                Environment.SpecialFolder.Programs, Environment.SpecialFolder.Startup,
                Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.CommonPrograms,
                Environment.SpecialFolder.CommonStartup, Environment.SpecialFolder.Favorites,
                Environment.SpecialFolder.Fonts, Environment.SpecialFolder.CommonDocuments,
                Environment.SpecialFolder.CommonDesktopDirectory
            };
            foreach (Environment.SpecialFolder f in folders) Add(set, Environment.GetFolderPath(f));

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile))
            {
                Add(set, Path.Combine(profile, "Downloads"));
                Add(set, Path.Combine(profile, "AppData"));
                Add(set, Path.Combine(profile, "AppData\\LocalLow"));
                Add(set, Path.Combine(profile, "OneDrive"));
                Add(set, Path.GetDirectoryName(profile));
            }
            _forbidden = set;
            return set;
        }

        public static bool IsSafeRoot(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.IndexOf('%') >= 0) return false;
            // Exige un chemin local complet du type X:\dossier\sous-dossier
            if (path.Length < 4 || path[1] != ':' || (path[2] != '\\' && path[2] != '/')) return false;
            string full;
            try { full = Normalize(path); } catch (Exception) { return false; }
            if (full.Length < 4 || full[1] != ':' || full[2] != '\\') return false;
            if (Forbidden().Contains(full)) return false;
            string[] parts = full.Substring(3).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2;
        }
    }

    /// <summary>Un emplacement à nettoyer : un dossier (avec filtre éventuel) ou un fichier précis.</summary>
    public class CleanTarget
    {
        public string Location;
        public string Pattern = "*";
        public bool Recursive = true;
        public bool IsFile;

        public static CleanTarget Folder(string path)
        {
            return new CleanTarget { Location = path };
        }

        public static CleanTarget Matching(string folder, string pattern, bool recursive)
        {
            return new CleanTarget { Location = folder, Pattern = pattern, Recursive = recursive };
        }

        public static CleanTarget SingleFile(string path)
        {
            return new CleanTarget { Location = path, IsFile = true };
        }
    }

    public class Stats
    {
        public long Bytes;
        public int Files;
        public int Skipped;
    }

    /// <summary>Analyse et suppression. Ne suit jamais les jonctions ni les liens symboliques.</summary>
    public static class CleanEngine
    {
        public static Stats Scan(CleanItem item, CancellationToken ct)
        {
            if (item.CustomScan != null) return item.CustomScan();
            return Run(item, false, ct);
        }

        public static Stats Clean(CleanItem item, CancellationToken ct)
        {
            if (item.CustomClean != null) return item.CustomClean();
            return Run(item, true, ct);
        }

        static Stats Run(CleanItem item, bool delete, CancellationToken ct)
        {
            var stats = new Stats();
            // Date limite au format FILETIME : les fichiers modifiés après sont conservés.
            long cutoff = item.MinAgeHours > 0 ? DateTime.UtcNow.AddHours(-item.MinAgeHours).ToFileTimeUtc() : long.MaxValue;
            foreach (CleanTarget target in item.Targets) Visit(target, cutoff, delete, stats, ct);
            return stats;
        }

        static void Visit(CleanTarget t, long cutoff, bool delete, Stats stats, CancellationToken ct)
        {
            if (t == null || string.IsNullOrWhiteSpace(t.Location) || t.Location.IndexOf('%') >= 0) return;

            string full;
            FoundEntry entry;
            try
            {
                if (!Path.IsPathRooted(t.Location)) return;
                full = Path.GetFullPath(t.Location).TrimEnd('\\');
            }
            catch (Exception) { return; }

            if (t.IsFile)
            {
                if (!Finder.Stat(full, out entry) || entry.IsDirectory) return;
                if (entry.LastWriteUtc > cutoff) return;
                Handle(full, entry, delete, stats);
                return;
            }

            if (!Guard.IsSafeRoot(t.Location)) return;
            // Le dossier doit exister et ne pas être lui-même une jonction ou un lien.
            if (!Finder.Stat(full, out entry) || !entry.IsDirectory || entry.IsLink) return;
            try
            {
                Walk(full, t, cutoff, delete, stats, ct, 0);
            }
            catch (AggregateException)
            {
                // Seule cause possible dans les branches parallèles : une annulation.
                throw new OperationCanceledException(ct);
            }
        }

        // Les premiers niveaux de sous-dossiers sont parcourus en parallèle.
        const int ParallelDepth = 4;
        static readonly ParallelOptions Workers = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Min(8, Math.Max(2, Environment.ProcessorCount))
        };

        static void Walk(string directory, CleanTarget t, long cutoff, bool delete, Stats stats, CancellationToken ct, int depth)
        {
            ct.ThrowIfCancellationRequested();

            var entries = new List<FoundEntry>();
            if (!Finder.List(directory, entries)) return;
            bool everything = t.Pattern == "*";
            List<FoundEntry> folders = null;

            foreach (FoundEntry entry in entries)
            {
                if (entry.IsDirectory)
                {
                    // Jonction ou lien : on n'y entre pas et on n'y touche pas.
                    if (!t.Recursive || entry.IsLink) continue;
                    if (folders == null) folders = new List<FoundEntry>();
                    folders.Add(entry);
                    continue;
                }

                if (!everything && !Finder.Matches(entry.Name, t.Pattern)) continue;
                if (entry.LastWriteUtc > cutoff) continue;
                Handle(directory + "\\" + entry.Name, entry, delete, stats);
            }

            if (folders == null) return;

            Action<FoundEntry> visit = delegate(FoundEntry folder)
            {
                string path = directory + "\\" + folder.Name;
                Walk(path, t, cutoff, delete, stats, ct, depth + 1);
                // Retire le sous-dossier seulement s'il est vide et assez ancien.
                if (delete && everything && folder.LastWriteUtc <= cutoff) Finder.RemoveEmptyDirectory(path);
            };

            if (depth < ParallelDepth && folders.Count > 1)
                Parallel.ForEach(folders, Workers, visit);
            else
                foreach (FoundEntry folder in folders) visit(folder);
        }

        static void Handle(string path, FoundEntry entry, bool delete, Stats stats)
        {
            long length = entry.IsLink ? 0 : entry.Size;

            if (delete && !Finder.DeleteFile(path, entry.Attributes))
            {
                Interlocked.Increment(ref stats.Skipped); // verrouillé ou protégé : conservé
                return;
            }
            Interlocked.Increment(ref stats.Files);
            Interlocked.Add(ref stats.Bytes, length);
        }
    }
}
