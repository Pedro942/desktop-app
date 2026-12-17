using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Microsoft.Win32;

namespace DesktopApp.Cleaning
{
    /// <summary>Un programme lancé à l'ouverture de session.</summary>
    public class StartupEntry : INotifyPropertyChanged
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public string Source { get; set; }
        public bool MachineWide { get; set; }
        public string ApprovedKey;   // « Run », « Run32 » ou « StartupFolder »
        public string ApprovedValue;

        bool _enabled;

        public bool Enabled
        {
            get { return _enabled; }
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                Raise("Enabled");
                Raise("StateText");
            }
        }

        public string StateText { get { return _enabled ? "Activé" : "Désactivé"; } }

        public event PropertyChangedEventHandler PropertyChanged;

        void Raise(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>
    /// Lit les programmes de démarrage et les active/désactive de la même façon que le
    /// Gestionnaire des tâches (clé StartupApproved) : l'entrée d'origine n'est jamais supprimée.
    /// </summary>
    public static class StartupManager
    {
        const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// <summary>Modifiable uniquement par les tests, pour ne pas toucher à la vraie clé.</summary>
        public static string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupEntry> Load()
        {
            var list = new List<StartupEntry>();
            ReadRun(list, RegistryHive.CurrentUser, RegistryView.Registry64, "Run", "Registre · votre compte", false);
            ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry64, "Run", "Registre · tous les comptes", true);
            if (Environment.Is64BitOperatingSystem)
                ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry32, "Run32", "Registre · tous les comptes (32 bits)", true);
            ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Dossier Démarrage · votre compte", false);
            ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Dossier Démarrage · tous les comptes", true);
            list.Sort(delegate(StartupEntry a, StartupEntry b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        static void ReadRun(List<StartupEntry> list, RegistryHive hive, RegistryView view, string approvedKey, string source, bool machine)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey run = baseKey.OpenSubKey(RunPath))
                {
                    if (run == null) return;
                    foreach (string name in run.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(name)) continue;
                        string command = run.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                        if (string.IsNullOrWhiteSpace(command)) continue;
                        var entry = new StartupEntry
                        {
                            Name = name, Command = command, Source = source, MachineWide = machine,
                            ApprovedKey = approvedKey, ApprovedValue = name
                        };
                        entry.Enabled = IsApproved(entry);
                        list.Add(entry);
                    }
                }
            }
            catch (Exception) { }
        }

        static void ReadFolder(List<StartupEntry> list, string folder, string source, bool machine)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
                foreach (string file in Directory.GetFiles(folder))
                {
                    string fileName = Path.GetFileName(file);
                    if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    var entry = new StartupEntry
                    {
                        Name = Path.GetFileNameWithoutExtension(file), Command = file, Source = source,
                        MachineWide = machine, ApprovedKey = "StartupFolder", ApprovedValue = fileName
                    };
                    entry.Enabled = IsApproved(entry);
                    list.Add(entry);
                }
            }
            catch (Exception) { }
        }

        public static bool IsApproved(StartupEntry entry)
        {
            try
            {
                RegistryHive hive = entry.MachineWide ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (RegistryKey key = baseKey.OpenSubKey(ApprovedBase + entry.ApprovedKey))
                {
                    if (key == null) return true;
                    byte[] data = key.GetValue(entry.ApprovedValue) as byte[];
                    if (data == null || data.Length == 0) return true;
                    return (data[0] & 1) == 0; // pair = activé, impair = désactivé
                }
            }
            catch (Exception) { return true; }
        }

        /// <summary>Lève une exception si l'écriture est refusée (entrée « tous les comptes » sans droits admin).</summary>
        public static void SetEnabled(StartupEntry entry, bool enabled)
        {
            RegistryHive hive = entry.MachineWide ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
            using (RegistryKey key = baseKey.CreateSubKey(ApprovedBase + entry.ApprovedKey))
            {
                if (key == null) throw new IOException("Clé de registre inaccessible.");
                byte[] data = new byte[12];
                data[0] = enabled ? (byte)2 : (byte)3;
                if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
                key.SetValue(entry.ApprovedValue, data, RegistryValueKind.Binary);
            }
            entry.Enabled = enabled;
        }
    }
}
