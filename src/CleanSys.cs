using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace DesktopApp.Cleaning
{
    /// <summary>Appels système : Corbeille, cache DNS, droits administrateur, processus.</summary>
    public static class Sys
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RecycleInfo64 { public int Size; public long Bytes; public long Items; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct RecycleInfo32 { public int Size; public long Bytes; public long Items; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")]
        static extern int SHQueryRecycleBin64(string root, ref RecycleInfo64 info);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")]
        static extern int SHQueryRecycleBin32(string root, ref RecycleInfo32 info);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHEmptyRecycleBinW")]
        static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        [DllImport("dnsapi.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DnsFlushResolverCache();

        static bool Query(string root, out long bytes, out long items)
        {
            bytes = 0;
            items = 0;
            if (IntPtr.Size == 8)
            {
                var info = new RecycleInfo64();
                info.Size = Marshal.SizeOf(typeof(RecycleInfo64));
                if (SHQueryRecycleBin64(root, ref info) != 0) return false;
                bytes = info.Bytes;
                items = info.Items;
                return true;
            }
            else
            {
                var info = new RecycleInfo32();
                info.Size = Marshal.SizeOf(typeof(RecycleInfo32));
                if (SHQueryRecycleBin32(root, ref info) != 0) return false;
                bytes = info.Bytes;
                items = info.Items;
                return true;
            }
        }

        static int Clamp(long n)
        {
            return n > int.MaxValue ? int.MaxValue : (n < 0 ? 0 : (int)n);
        }

        public static Stats RecycleBinStats()
        {
            var stats = new Stats();
            long bytes, items;
            if (Query(null, out bytes, out items))
            {
                stats.Bytes = bytes;
                stats.Files = Clamp(items);
                return stats;
            }
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    if (Query(drive.Name, out bytes, out items))
                    {
                        stats.Bytes += bytes;
                        stats.Files += Clamp(items);
                    }
                }
                catch (Exception) { }
            }
            return stats;
        }

        public static Stats EmptyRecycleBin()
        {
            Stats before = RecycleBinStats();
            if (before.Files == 0) return new Stats();
            // 0x1 sans confirmation, 0x2 sans fenêtre de progression, 0x4 sans son
            SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
            Stats after = RecycleBinStats();
            var done = new Stats();
            done.Bytes = Math.Max(0, before.Bytes - after.Bytes);
            done.Files = Math.Max(0, before.Files - after.Files);
            done.Skipped = after.Files;
            return done;
        }

        public static Stats FlushDns()
        {
            try { DnsFlushResolverCache(); } catch (Exception) { }
            return new Stats();
        }

        /// <summary>
        /// Lance l'outil DISM de Windows pour retirer les anciennes versions des composants.
        /// Nécessite les droits administrateur. L'espace libéré est mesuré sur le disque système.
        /// </summary>
        public static Stats ComponentCleanup()
        {
            var stats = new Stats();
            try
            {
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                var drive = new DriveInfo(Path.GetPathRoot(windows));
                long before = drive.AvailableFreeSpace;
                var psi = new ProcessStartInfo(Path.Combine(windows, "System32", "Dism.exe"),
                    "/Online /Cleanup-Image /StartComponentCleanup /NoRestart");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process process = Process.Start(psi))
                {
                    process.WaitForExit();
                    // 0 = réussi, 3010 = réussi, redémarrage conseillé
                    if (process.ExitCode != 0 && process.ExitCode != 3010)
                    {
                        stats.Skipped = 1;
                        return stats;
                    }
                }
                stats.Bytes = Math.Max(0, drive.AvailableFreeSpace - before);
            }
            catch (Exception) { stats.Skipped = 1; }
            return stats;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct FileOp64
        {
            public IntPtr Hwnd; public uint Func; public IntPtr From; public IntPtr To;
            public ushort Flags; public int Aborted; public IntPtr Mappings; public IntPtr Title;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct FileOp32
        {
            public IntPtr Hwnd; public uint Func; public IntPtr From; public IntPtr To;
            public ushort Flags; public int Aborted; public IntPtr Mappings; public IntPtr Title;
        }

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW")]
        static extern int SHFileOperation64(ref FileOp64 op);

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW")]
        static extern int SHFileOperation32(ref FileOp32 op);

        /// <summary>
        /// Envoie des fichiers à la Corbeille en une seule opération (annulable depuis l'Explorateur).
        /// Si un fichier est trop volumineux pour la Corbeille, Windows demande lui-même confirmation
        /// avant toute suppression définitive. Renvoie false si l'opération a été interrompue.
        /// </summary>
        public static bool Recycle(IList<string> paths, IntPtr owner)
        {
            var joined = new StringBuilder();
            if (paths != null)
            {
                foreach (string path in paths)
                {
                    // Uniquement des fichiers désignés par un chemin complet, jamais un dossier.
                    if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) continue;
                    if (path.IndexOf('*') >= 0 || path.IndexOf('?') >= 0 || Directory.Exists(path)) continue;
                    joined.Append(path).Append('\0');
                }
            }
            if (joined.Length == 0) return true;
            joined.Append('\0'); // la liste se termine par deux caractères nuls

            // 0x40 vers la Corbeille, 0x10 sans confirmation, 0x4000 avertir si suppression définitive, 0x400 sans boîte d'erreur
            const ushort flags = 0x40 | 0x10 | 0x4000 | 0x400;
            IntPtr from = Marshal.StringToHGlobalUni(joined.ToString());
            try
            {
                if (IntPtr.Size == 8)
                {
                    var op = new FileOp64();
                    op.Hwnd = owner;
                    op.Func = 3; // FO_DELETE
                    op.From = from;
                    op.Flags = flags;
                    return SHFileOperation64(ref op) == 0 && op.Aborted == 0;
                }
                else
                {
                    var op = new FileOp32();
                    op.Hwnd = owner;
                    op.Func = 3;
                    op.From = from;
                    op.Flags = flags;
                    return SHFileOperation32(ref op) == 0 && op.Aborted == 0;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(from);
            }
        }

        public static bool IsElevated
        {
            get
            {
                try
                {
                    using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch (Exception) { return false; }
            }
        }

        public static bool IsRunning(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return false;
            try
            {
                Process[] found = Process.GetProcessesByName(processName);
                foreach (Process p in found) p.Dispose();
                return found.Length > 0;
            }
            catch (Exception) { return false; }
        }

        public static bool RelaunchElevated()
        {
            try
            {
                var psi = new ProcessStartInfo(Assembly.GetEntryAssembly().Location);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch (Exception) { return false; } // refus de l'invite UAC
        }
    }
}
