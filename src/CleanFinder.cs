using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DesktopApp.Cleaning
{
    /// <summary>Une entrée de dossier telle que renvoyée par Windows (aucun accès disque supplémentaire).</summary>
    public struct FoundEntry
    {
        public string Name;
        public uint Attributes;
        public long Size;
        public long LastWriteUtc; // FILETIME

        public bool IsDirectory { get { return (Attributes & 0x10) != 0; } }
        public bool IsLink { get { return (Attributes & 0x400) != 0; } }     // jonction, lien symbolique…
        public bool IsReadOnly { get { return (Attributes & 0x1) != 0; } }
        public bool IsSystem { get { return (Attributes & 0x4) != 0; } }

        /// <summary>Fichier « en ligne uniquement » (OneDrive…) : il n'occupe pas le disque et l'ouvrir le téléchargerait.</summary>
        public bool IsCloudOnly { get { return (Attributes & (0x1000 | 0x40000 | 0x400000)) != 0; } }
    }

    /// <summary>
    /// Parcours rapide des dossiers par l'API Windows : une seule lecture par dossier,
    /// sans noms courts, avec de gros tampons. Gère aussi les chemins de plus de 260 caractères.
    /// </summary>
    public static class Finder
    {
        [StructLayout(LayoutKind.Sequential)]
        struct FileTime { public uint Low; public uint High; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attributes;
            public FileTime Creation;
            public FileTime LastAccess;
            public FileTime LastWrite;
            public uint SizeHigh;
            public uint SizeLow;
            public uint Reserved0;
            public uint Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateName;
        }

        static readonly IntPtr Invalid = new IntPtr(-1);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindFirstFileExW")]
        static extern IntPtr FindFirstFileEx(string query, int infoLevel, out FindData data, int searchOp, IntPtr filter, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "FindNextFileW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool FindNextFile(IntPtr handle, out FindData data);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool FindClose(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "DeleteFileW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DeleteFileNative(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RemoveDirectoryW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool RemoveDirectoryNative(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetFileAttributesW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetFileAttributesNative(string path, uint attributes);

        /// <summary>Forme étendue « \\?\C:\… » : pas de limite à 260 caractères.</summary>
        static string Extended(string path)
        {
            return path.StartsWith(@"\\?\") ? path : @"\\?\" + path;
        }

        static FoundEntry Convert(ref FindData data)
        {
            FoundEntry entry;
            entry.Name = data.FileName;
            entry.Attributes = data.Attributes;
            entry.Size = ((long)data.SizeHigh << 32) | data.SizeLow;
            entry.LastWriteUtc = ((long)data.LastWrite.High << 32) | data.LastWrite.Low;
            return entry;
        }

        /// <summary>Ajoute le contenu direct du dossier à la liste. Renvoie false si le dossier est illisible.</summary>
        public static bool List(string directory, List<FoundEntry> into)
        {
            FindData data;
            string query = Extended(directory.TrimEnd('\\')) + @"\*";
            // 1 = FindExInfoBasic (sans noms courts), 2 = FIND_FIRST_EX_LARGE_FETCH
            IntPtr handle = FindFirstFileEx(query, 1, out data, 0, IntPtr.Zero, 2);
            if (handle == Invalid)
            {
                int error = Marshal.GetLastWin32Error();
                return error == 2 || error == 18; // dossier vide : pas une erreur
            }
            try
            {
                do
                {
                    string name = data.FileName;
                    if (name == "." || name == "..") continue;
                    into.Add(Convert(ref data));
                }
                while (FindNextFile(handle, out data));
            }
            finally
            {
                FindClose(handle);
            }
            return true;
        }

        /// <summary>Informations sur un fichier ou dossier précis. Renvoie false s'il n'existe pas.</summary>
        public static bool Stat(string path, out FoundEntry entry)
        {
            entry = new FoundEntry();
            if (path.IndexOf('*') >= 0 || path.IndexOf('?') >= 0) return false;
            FindData data;
            IntPtr handle = FindFirstFileEx(Extended(path.TrimEnd('\\')), 1, out data, 0, IntPtr.Zero, 0);
            if (handle == Invalid) return false;
            FindClose(handle);
            entry = Convert(ref data);
            return true;
        }

        /// <summary>Supprime un fichier (jamais un dossier). Renvoie false s'il est verrouillé ou protégé.</summary>
        public static bool DeleteFile(string path, uint attributes)
        {
            string extended = Extended(path);
            if ((attributes & 0x1) != 0)
            {
                uint writable = attributes & ~0x1u;
                SetFileAttributesNative(extended, writable == 0 ? 0x80u : writable);
            }
            return DeleteFileNative(extended);
        }

        /// <summary>Retire un dossier seulement s'il est vide (Windows refuse sinon).</summary>
        public static bool RemoveEmptyDirectory(string path)
        {
            return RemoveDirectoryNative(Extended(path));
        }

        /// <summary>Correspondance stricte avec un motif contenant * et ?, sans tenir compte de la casse.</summary>
        public static bool Matches(string name, string pattern)
        {
            int n = 0, p = 0, star = -1, mark = 0;
            while (n < name.Length)
            {
                if (p < pattern.Length && (pattern[p] == '?'
                    || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(name[n])))
                {
                    n++;
                    p++;
                }
                else if (p < pattern.Length && pattern[p] == '*')
                {
                    star = p++;
                    mark = n;
                }
                else if (star >= 0)
                {
                    p = star + 1;
                    n = ++mark;
                }
                else return false;
            }
            while (p < pattern.Length && pattern[p] == '*') p++;
            return p == pattern.Length;
        }
    }
}
