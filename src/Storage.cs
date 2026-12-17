using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DesktopApp.Storage
{
    internal class BigFile
    {
        public string Path, Name;
        public long Size;
        public DateTime Modified;
    }

    /// <summary>A set of files with identical content (same size and SHA-256).</summary>
    internal class DupeGroup
    {
        public long Size;
        public readonly List<string> Paths = new List<string>();
        public long Wasted { get { return Size * (Paths.Count - 1); } } // what removing the extra copies would free
    }

    internal class InstalledProgram
    {
        public string Name, Publisher, Version, Location, Uninstall, QuietUninstall;
        public long SizeBytes;
        public DateTime Installed;
    }

    /// <summary>Walks folders safely: never follows a junction or symbolic link, and skips what it cannot read.</summary>
    internal static class Walker
    {
        public static bool IsReparse(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return true; } // unreadable: treat as off-limits
        }

        /// <summary>
        /// Visits every file under root (depth-first, no recursion into links). "onFile" gets path, size, mtime.
        /// Uses the directory enumeration's own metadata (one query per entry, no extra stat per file) so even a
        /// whole-drive walk advances quickly, and it never blocks on a folder it cannot read or on a link loop.
        /// </summary>
        public static void Walk(string root, CancellationToken ct, Action<string, long, DateTime> onFile)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            int tick = 0;
            while (stack.Count > 0)
            {
                if ((++tick & 0x3F) == 0) ct.ThrowIfCancellationRequested();
                string dir = stack.Pop();
                DirectoryInfo di;
                try { di = new DirectoryInfo(dir); } catch { continue; }
                IEnumerator<FileSystemInfo> en;
                try { en = di.EnumerateFileSystemInfos().GetEnumerator(); } catch { continue; }
                try
                {
                    while (true)
                    {
                        FileSystemInfo fsi;
                        try { if (!en.MoveNext()) break; fsi = en.Current; }
                        catch { break; }                                              // a folder that errors mid-listing
                        FileAttributes attr;
                        try { attr = fsi.Attributes; } catch { continue; }
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;      // junction / symlink
                        if ((attr & (FileAttributes)0x400000) != 0) continue;         // cloud-only (OneDrive): would download it
                        if ((attr & FileAttributes.Directory) != 0) { stack.Push(fsi.FullName); continue; }
                        long size; DateTime mtime;
                        try { var fi = (FileInfo)fsi; size = fi.Length; mtime = fi.LastWriteTime; }
                        catch { continue; }
                        onFile(fsi.FullName, size, mtime);
                    }
                }
                finally { try { en.Dispose(); } catch { } }
            }
        }
    }

    internal static class BigFiles
    {
        /// <summary>The largest files under a folder, capped to "top" with bounded memory.</summary>
        public static List<BigFile> Find(string root, int top, CancellationToken ct, Action<long> progress)
        {
            var kept = new List<BigFile>();
            long floor = 0, seen = 0;
            Walker.Walk(root, ct, delegate(string path, long size, DateTime mtime)
            {
                seen++;
                if ((seen & 0x3FF) == 0 && progress != null) progress(seen);
                if (size < floor) return;
                kept.Add(new BigFile { Path = path, Name = System.IO.Path.GetFileName(path), Size = size, Modified = mtime });
                if (kept.Count >= top * 4)
                {
                    kept.Sort(delegate(BigFile a, BigFile b) { return b.Size.CompareTo(a.Size); });
                    kept.RemoveRange(top, kept.Count - top);
                    floor = kept[kept.Count - 1].Size; // ignore anything smaller from now on
                }
            });
            kept.Sort(delegate(BigFile a, BigFile b) { return b.Size.CompareTo(a.Size); });
            if (kept.Count > top) kept.RemoveRange(top, kept.Count - top);
            return kept;
        }
    }

    /// <summary>How safe a file is to delete: Safe = no program depends on it, Keep = something needs it.</summary>
    internal enum Keepness { Safe = 0, Caution = 1, Keep = 2 }

    internal class FileAdvice
    {
        public Keepness Level;
        public string Tag;   // short label: "Cache", "Vidéo", "Programme", "Système"…
        public string Note;  // one line: what it is, what needs it, and whether it is safe to remove
    }

    /// <summary>
    /// Judges, for each big file, whether it is safe to delete and what depends on it — so the UI can propose the
    /// largest files intelligently (impact = space freed) while flagging the ones a program or the system needs.
    /// </summary>
    internal static class Advisor
    {
        /// <summary>Install folders of the programs Windows knows about, lowercased, each with its program name.</summary>
        public static List<KeyValuePair<string, string>> ProgramRoots()
        {
            var roots = new List<KeyValuePair<string, string>>();
            try
            {
                foreach (InstalledProgram p in Programs.List())
                {
                    if (string.IsNullOrEmpty(p.Location)) continue;
                    string loc;
                    try { loc = System.IO.Path.GetFullPath(p.Location).TrimEnd('\\').ToLowerInvariant(); }
                    catch { continue; }
                    if (loc.Length > 3) roots.Add(new KeyValuePair<string, string>(loc, p.Name));
                }
            }
            catch { }
            return roots;
        }

        static readonly string[] CacheMarks =
        {
            "\\temp\\", "\\tmp\\", "\\cache\\", "\\caches\\", "\\cache2\\", "\\code cache\\", "\\gpucache\\",
            "\\inetcache\\", "\\temporary internet files\\", "\\crashdumps\\", "\\minidump", "\\dumps\\", "\\windows\\temp\\"
        };

        public static FileAdvice For(string path, List<KeyValuePair<string, string>> progs)
        {
            string p = (path ?? "").ToLowerInvariant();
            string name = System.IO.Path.GetFileName(p);
            string ext = System.IO.Path.GetExtension(p);

            // 1) Windows itself — never delete here.
            if (name == "pagefile.sys" || name == "hiberfil.sys" || name == "swapfile.sys")
                return new FileAdvice { Level = Keepness.Keep, Tag = "Système", Note = "Mémoire virtuelle de Windows — gérée par le système, ne pas supprimer." };
            if (p.IndexOf("\\windows\\", StringComparison.Ordinal) >= 0 && p.IndexOf("\\windows\\temp\\", StringComparison.Ordinal) < 0)
                return new FileAdvice { Level = Keepness.Keep, Tag = "Système", Note = "Fichier de Windows — nécessaire au système." };

            // 2) Virtual-machine disks.
            if (ext == ".vhd" || ext == ".vhdx" || ext == ".vmdk" || ext == ".vdi" || ext == ".avhdx")
                return new FileAdvice { Level = Keepness.Keep, Tag = "Machine virtuelle", Note = "Disque d'une machine virtuelle — une VM en dépend." };

            // 3) Belongs to an installed program → point the user at its uninstaller instead.
            if (progs != null)
                foreach (KeyValuePair<string, string> kv in progs)
                    if (p.StartsWith(kv.Key + "\\", StringComparison.Ordinal))
                        return new FileAdvice { Level = Keepness.Keep, Tag = "Programme", Note = Loc.F("Fait partie de « {0} » — désinstallez le programme (onglet Programmes) plutôt que ce fichier.", kv.Value) };
            if (p.IndexOf("\\program files\\", StringComparison.Ordinal) >= 0 || p.IndexOf("\\program files (x86)\\", StringComparison.Ordinal) >= 0)
                return new FileAdvice { Level = Keepness.Keep, Tag = "Programme", Note = "Fait partie d'un logiciel installé — passez par sa désinstallation." };

            // 4) Caches / temp / dumps / recycle bin — safe, nothing depends on them durably.
            if (p.IndexOf("\\$recycle.bin\\", StringComparison.Ordinal) >= 0)
                return new FileAdvice { Level = Keepness.Safe, Tag = "Corbeille", Note = "Déjà dans la corbeille — videz-la pour récupérer la place." };
            foreach (string m in CacheMarks)
                if (p.IndexOf(m, StringComparison.Ordinal) >= 0)
                    return new FileAdvice { Level = Keepness.Safe, Tag = "Cache", Note = "Cache ou fichier temporaire — recréé si besoin, aucun programme n'en dépend durablement." };
            if (ext == ".log" || ext == ".tmp" || ext == ".dmp" || ext == ".old" || ext == ".bak")
                return new FileAdvice { Level = Keepness.Safe, Tag = "Temporaire", Note = "Journal / fichier temporaire — supprimable sans risque." };

            // 5) Downloaded installers / archives — safe once installed or extracted.
            bool inDownloads = p.IndexOf("\\downloads\\", StringComparison.Ordinal) >= 0;
            if (inDownloads && (ext == ".exe" || ext == ".msi" || ext == ".iso" || ext == ".zip" || ext == ".7z" || ext == ".rar" || ext == ".dmg"))
                return new FileAdvice { Level = Keepness.Safe, Tag = "Téléchargement", Note = "Installeur ou archive téléchargé — supprimable une fois installé ou extrait." };

            // 6) Executable components elsewhere — a program may need them.
            if (ext == ".dll" || ext == ".sys" || ext == ".exe" || ext == ".msi")
                return new FileAdvice { Level = Keepness.Caution, Tag = "Composant", Note = "Composant exécutable — un logiciel peut en avoir besoin ; vérifiez avant de supprimer." };

            // 7) Your own content — your call.
            if (ext == ".mp4" || ext == ".mkv" || ext == ".avi" || ext == ".mov" || ext == ".wmv" || ext == ".flv" || ext == ".webm")
                return new FileAdvice { Level = Keepness.Caution, Tag = "Vidéo", Note = "Votre vidéo — à supprimer seulement si vous ne la voulez plus." };
            if (ext == ".mp3" || ext == ".flac" || ext == ".wav" || ext == ".m4a" || ext == ".aac" || ext == ".ogg")
                return new FileAdvice { Level = Keepness.Caution, Tag = "Audio", Note = "Votre fichier audio — à supprimer selon votre choix." };
            if (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".gif" || ext == ".bmp" || ext == ".tif" || ext == ".tiff" || ext == ".psd" || ext == ".raw" || ext == ".cr2" || ext == ".nef")
                return new FileAdvice { Level = Keepness.Caution, Tag = "Image", Note = "Votre image — à supprimer selon votre choix." };
            if (ext == ".zip" || ext == ".7z" || ext == ".rar" || ext == ".tar" || ext == ".gz" || ext == ".iso")
                return new FileAdvice { Level = Keepness.Caution, Tag = "Archive", Note = "Archive — vérifiez son contenu avant de la supprimer." };
            if (ext == ".pdf" || ext == ".docx" || ext == ".doc" || ext == ".pptx" || ext == ".ppt" || ext == ".xlsx" || ext == ".xls")
                return new FileAdvice { Level = Keepness.Caution, Tag = "Document", Note = "Votre document — à supprimer selon votre choix." };

            return new FileAdvice { Level = Keepness.Caution, Tag = "Fichier", Note = "Votre fichier — vérifiez à quoi il sert avant de le supprimer." };
        }
    }

    internal static class Duplicates
    {
        static readonly string[] SkipParts = { "\\windows\\", "\\program files\\", "\\program files (x86)\\", "\\$recycle.bin\\",
            "\\node_modules\\", "\\.git\\", "\\appdata\\local\\packages\\", "\\steamapps\\", "\\.gradle\\", "\\.nuget\\" };

        static bool Skip(string path)
        {
            string p = path.ToLowerInvariant();
            foreach (string s in SkipParts) if (p.IndexOf(s, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>Finds identical files (same size, then same SHA-256) at or above minSize. Always leaves one copy per set.</summary>
        public static List<DupeGroup> Find(string root, long minSize, CancellationToken ct, Action<long> progress)
        {
            var bySize = new Dictionary<long, List<string>>();
            long seen = 0;
            Walker.Walk(root, ct, delegate(string path, long size, DateTime mtime)
            {
                if (size < minSize || Skip(path)) return;
                seen++;
                if ((seen & 0xFF) == 0 && progress != null) progress(seen);
                List<string> list;
                if (!bySize.TryGetValue(size, out list)) { list = new List<string>(); bySize[size] = list; }
                list.Add(path);
            });

            var groups = new List<DupeGroup>();
            foreach (KeyValuePair<long, List<string>> kv in bySize)
            {
                if (kv.Value.Count < 2) continue;
                ct.ThrowIfCancellationRequested();
                var byHash = new Dictionary<string, DupeGroup>();
                foreach (string path in kv.Value)
                {
                    string hash = Hash(path);
                    if (hash == null) continue;
                    DupeGroup g;
                    if (!byHash.TryGetValue(hash, out g)) { g = new DupeGroup { Size = kv.Key }; byHash[hash] = g; }
                    g.Paths.Add(path);
                }
                foreach (DupeGroup g in byHash.Values)
                    if (g.Paths.Count > 1) { g.Paths.Sort(StringComparer.OrdinalIgnoreCase); groups.Add(g); }
            }
            groups.Sort(delegate(DupeGroup a, DupeGroup b) { return b.Wasted.CompareTo(a.Wasted); });
            return groups;
        }

        static string Hash(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
                using (SHA256 sha = SHA256.Create())
                {
                    var sb = new StringBuilder(64);
                    foreach (byte b in sha.ComputeHash(fs)) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return null; }
        }
    }

    internal static class Programs
    {
        const string Path64 = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        const string Path32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

        public static List<InstalledProgram> List()
        {
            var byName = new Dictionary<string, InstalledProgram>(StringComparer.OrdinalIgnoreCase);
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, Path64, byName);
            Read(RegistryHive.LocalMachine, RegistryView.Registry32, Path32, byName);
            Read(RegistryHive.CurrentUser, RegistryView.Registry64, Path64, byName);
            var list = new List<InstalledProgram>(byName.Values);
            list.Sort(delegate(InstalledProgram a, InstalledProgram b)
            {
                int c = b.SizeBytes.CompareTo(a.SizeBytes);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        static void Read(RegistryHive hive, RegistryView view, string path, Dictionary<string, InstalledProgram> into)
        {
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
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            if (Convert.ToInt32(k.GetValue("SystemComponent", 0)) == 1) continue;
                            if (k.GetValue("ParentKeyName") != null || k.GetValue("ParentDisplayName") != null) continue; // an update of something else
                            string release = k.GetValue("ReleaseType") as string;
                            if (release != null && (release.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 || release.IndexOf("Hotfix", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                            string uninstall = k.GetValue("UninstallString") as string;
                            string quiet = k.GetValue("QuietUninstallString") as string;
                            if (string.IsNullOrEmpty(uninstall) && string.IsNullOrEmpty(quiet)) continue;

                            var p = new InstalledProgram
                            {
                                Name = name.Trim(),
                                Publisher = (k.GetValue("Publisher") as string ?? "").Trim(),
                                Version = (k.GetValue("DisplayVersion") as string ?? "").Trim(),
                                Location = (k.GetValue("InstallLocation") as string ?? "").Trim(),
                                Uninstall = uninstall, QuietUninstall = quiet
                            };
                            try { p.SizeBytes = (long)Convert.ToInt64(k.GetValue("EstimatedSize", 0)) * 1024; } catch { }
                            p.Installed = ParseDate(k.GetValue("InstallDate") as string);
                            InstalledProgram existing;
                            if (!into.TryGetValue(p.Name, out existing) || existing.SizeBytes < p.SizeBytes) into[p.Name] = p;
                        }
                    }
                }
            }
            catch { }
        }

        static DateTime ParseDate(string raw)
        {
            if (raw != null && raw.Length == 8)
            {
                DateTime d;
                if (DateTime.TryParseExact(raw, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) return d;
            }
            return DateTime.MinValue;
        }
    }

    internal class ResidueItem { public string Path; public long Size; }

    /// <summary>
    /// Finds the folders a program often leaves behind after its own uninstaller has run (its install folder, and
    /// data folders under AppData / ProgramData / Program Files whose name matches the program). It is deliberately
    /// conservative — the folder name must contain the whole program name, shared folders are never touched, and
    /// everything it removes goes to the Recycle Bin.
    /// </summary>
    internal static class Residue
    {
        static readonly HashSet<string> Shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "microsoft", "commonfiles", "windows", "windowsapps", "temp", "tmp", "packages", "google", "mozilla",
            "internetexplorer", "windowsdefender", "windowsnt", "windowskits", "intel", "nvidia", "amd", "realtek", "cache"
        };

        static readonly string Win = (Environment.GetFolderPath(Environment.SpecialFolder.Windows) ?? "").TrimEnd('\\');
        static readonly string Prof = (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? "").TrimEnd('\\');

        public static List<ResidueItem> Find(InstalledProgram p)
        {
            var items = new List<ResidueItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string name = Norm(p.Name);
            string pub = Norm(p.Publisher);
            if (name.Length < 4) return items;

            AddIf(items, seen, p.Location, name);
            foreach (string b in Bases())
            {
                if (string.IsNullOrEmpty(b) || !Directory.Exists(b)) continue;
                string[] dirs;
                try { dirs = Directory.GetDirectories(b); } catch { continue; }
                foreach (string dir in dirs)
                {
                    string leaf = Norm(Path.GetFileName(dir));
                    if (Match(leaf, name)) { AddIf(items, seen, dir, name); continue; }
                    // One level inside the publisher's own folder (e.g. AppData\Local\<Publisher>\<App>).
                    if (pub.Length >= 4 && leaf == pub && !Shared.Contains(leaf))
                    {
                        string[] subs;
                        try { subs = Directory.GetDirectories(dir); } catch { continue; }
                        foreach (string sub in subs) if (Match(Norm(Path.GetFileName(sub)), name)) AddIf(items, seen, sub, name);
                    }
                }
            }
            foreach (ResidueItem it in items) it.Size = DirSize(it.Path);
            return items;
        }

        static string[] Bases()
        {
            return new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };
        }

        static bool Match(string leaf, string name)
        {
            return name.Length >= 4 && !Shared.Contains(leaf) && leaf.IndexOf(name, StringComparison.Ordinal) >= 0;
        }

        static void AddIf(List<ResidueItem> items, HashSet<string> seen, string dir, string name)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (full.Length <= 3) return;                          // a drive root
                if (!string.IsNullOrEmpty(Win) && (full.Equals(Win, StringComparison.OrdinalIgnoreCase) || full.StartsWith(Win + "\\", StringComparison.OrdinalIgnoreCase))) return;
                if (full.Equals(Prof, StringComparison.OrdinalIgnoreCase)) return;
                if (Shared.Contains(Norm(Path.GetFileName(full)))) return;
                if (seen.Add(full)) items.Add(new ResidueItem { Path = full });
            }
            catch { }
        }

        static long DirSize(string dir)
        {
            long total = 0; int files = 0;
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                    if (++files > 30000) break;
                }
            }
            catch { }
            return total;
        }

        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }
    }
}
