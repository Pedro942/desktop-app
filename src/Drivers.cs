using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopApp
{
    /// <summary>One driver package and the devices that use it.</summary>
    internal class DriverInfo
    {
        public string Device, Class, Provider, Version, Inf;
        public DateTime Date;
        public bool Signed;
        public int Devices = 1;
        public bool FromWindows { get { return string.IsNullOrEmpty(Provider) || Provider.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase); } }
    }

    internal class DeviceProblem
    {
        public string Name;
        public int Code;
    }

    /// <summary>A driver that Windows Update offers and that is not installed.</summary>
    internal class DriverUpdate
    {
        public string Title, Provider, Class, Model;
        public DateTime Date;
        public long Size;
    }

    internal static class Drivers
    {
        static DateTime ParseDate(object cim)
        {
            string s = cim as string;
            if (string.IsNullOrEmpty(s) || s.Length < 8) return DateTime.MinValue;
            DateTime d;
            return DateTime.TryParseExact(s.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.MinValue;
        }

        static string Str(ManagementBaseObject o, string name)
        {
            try { object v = o[name]; return v == null ? "" : v.ToString().Trim(); }
            catch { return ""; }
        }

        /// <summary>Installed drivers, one line per driver package (devices sharing it are counted).</summary>
        public static List<DriverInfo> Installed()
        {
            var byKey = new Dictionary<string, DriverInfo>(StringComparer.OrdinalIgnoreCase);
            using (var searcher = new ManagementObjectSearcher("root\\CIMV2",
                "SELECT DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate, IsSigned, InfName FROM Win32_PnPSignedDriver"))
            using (ManagementObjectCollection found = searcher.Get())
            {
                foreach (ManagementBaseObject o in found)
                {
                    string name = Str(o, "DeviceName");
                    string version = Str(o, "DriverVersion");
                    if (name.Length == 0 || version.Length == 0) continue;
                    var d = new DriverInfo
                    {
                        Device = name, Class = Str(o, "DeviceClass"), Provider = Str(o, "DriverProviderName"),
                        Version = version, Inf = Str(o, "InfName")
                    };
                    try { d.Date = ParseDate(o["DriverDate"]); } catch { }
                    try { d.Signed = o["IsSigned"] is bool && (bool)o["IsSigned"]; } catch { }
                    string key = d.Provider + "|" + d.Inf + "|" + d.Version + "|" + d.Class;
                    DriverInfo existing;
                    if (byKey.TryGetValue(key, out existing)) existing.Devices++;
                    else byKey[key] = d;
                    o.Dispose();
                }
            }
            var list = new List<DriverInfo>(byKey.Values);
            list.Sort(delegate(DriverInfo a, DriverInfo b)
            {
                int c = string.Compare(ClassLabel(a.Class), ClassLabel(b.Class), StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : string.Compare(a.Device, b.Device, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        /// <summary>Devices that Windows reports as not working.</summary>
        public static List<DeviceProblem> Problems()
        {
            var list = new List<DeviceProblem>();
            using (var searcher = new ManagementObjectSearcher("root\\CIMV2",
                "SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
            using (ManagementObjectCollection found = searcher.Get())
            {
                foreach (ManagementBaseObject o in found)
                {
                    int code = 0;
                    try { code = Convert.ToInt32(o["ConfigManagerErrorCode"]); } catch { }
                    string name = Str(o, "Name");
                    if (code != 0 && name.Length > 0) list.Add(new DeviceProblem { Name = name, Code = code });
                    o.Dispose();
                }
            }
            return list;
        }

        public static string ProblemText(int code)
        {
            switch (code)
            {
                case 1: return "mal configuré";
                case 3: return "pilote endommagé ou mémoire insuffisante";
                case 10: return "ne peut pas démarrer";
                case 12: return "ressources insuffisantes";
                case 14: return "redémarrage nécessaire";
                case 18: return "pilote à réinstaller";
                case 19: return "configuration endommagée";
                case 21: return "en cours de suppression";
                case 22: return "désactivé";
                case 24: return "absent ou mal installé";
                case 28: return "aucun pilote installé";
                case 29: return "désactivé par le micrologiciel";
                case 31: return "ne fonctionne pas correctement";
                case 32: case 33: return "pilote désactivé";
                case 37: case 39: case 40: case 41: return "pilote impossible à charger";
                case 43: return "arrêté après avoir signalé un problème";
                case 45: return "non connecté";
                case 52: return "signature du pilote non vérifiée";
                default: return "en défaut (code " + code + ")";
            }
        }

        public static string ClassLabel(string cls)
        {
            switch ((cls ?? "").ToUpperInvariant())
            {
                case "DISPLAY": return "Carte graphique";
                case "MEDIA": return "Audio";
                case "AUDIOENDPOINT": return "Sortie audio";
                case "NET": return "Réseau";
                case "BLUETOOTH": return "Bluetooth";
                case "USB": return "USB";
                case "HIDCLASS": return "Périphérique d'entrée";
                case "KEYBOARD": return "Clavier";
                case "MOUSE": return "Souris";
                case "MONITOR": return "Écran";
                case "SYSTEM": return "Carte mère";
                case "PROCESSOR": return "Processeur";
                case "IMAGE": case "CAMERA": return "Caméra";
                case "PRINTER": case "PRINTQUEUE": return "Impression";
                case "DISKDRIVE": return "Disque";
                case "SCSIADAPTER": case "HDC": return "Contrôleur de stockage";
                case "SOFTWAREDEVICE": return "Périphérique logiciel";
                case "SOFTWARECOMPONENT": return "Composant logiciel";
                case "FIRMWARE": return "Micrologiciel";
                case "SECURITYDEVICES": return "Sécurité";
                case "EXTENSION": return "Extension de pilote";
                case "VOLUME": case "VOLUMESNAPSHOT": return "Volume";
                case "COMPUTER": return "Ordinateur";
                case "PORTS": return "Port";
                case "AUDIOPROCESSINGOBJECT": return "Effet audio";
                case "ANDROIDUSBDEVICECLASS": return "Appareil Android";
                case "OTHERHARDWARE": return "Matériel";
                case "NETWORKING": return "Réseau";
                case "VIDEO": return "Carte graphique";
                case "SOUND": return "Audio";
                case "": return "Autre";
                default: return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(cls.ToLowerInvariant());
            }
        }

        public static string ClassGlyph(string cls)
        {
            switch ((cls ?? "").ToUpperInvariant())
            {
                case "DISPLAY": case "MONITOR": return "";
                case "MEDIA": case "AUDIOENDPOINT": return "";
                case "NET": return "";
                case "BLUETOOTH": return "";
                case "USB": return "";
                case "HIDCLASS": case "MOUSE": return "";
                case "KEYBOARD": return "";
                case "IMAGE": case "CAMERA": return "";
                case "PRINTER": case "PRINTQUEUE": return "";
                case "DISKDRIVE": case "SCSIADAPTER": case "HDC": case "VOLUME": return "";
                default: return "";
            }
        }

        /// <summary>Asks Windows Update (online) which drivers it offers for this PC. Nothing is downloaded or installed.</summary>
        public static List<DriverUpdate> SearchUpdates(out string error)
        {
            error = null;
            var list = new List<DriverUpdate>();
            try
            {
                Type t = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (t == null) { error = "Le service Windows Update n'est pas disponible."; return list; }
                dynamic session = Activator.CreateInstance(t);
                session.ClientApplicationID = "Desktop App";
                dynamic searcher = session.CreateUpdateSearcher();
                dynamic result = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
                dynamic updates = result.Updates;
                int n = (int)updates.Count;
                for (int i = 0; i < n; i++)
                {
                    dynamic u = updates[i];
                    var d = new DriverUpdate();
                    d.Title = (string)u.Title;
                    try { d.Provider = (string)u.DriverProviderName; } catch { }
                    try { d.Class = (string)u.DriverClass; } catch { }
                    try { d.Model = (string)u.DriverModel; } catch { }
                    try { d.Date = (DateTime)u.DriverVerDate; } catch { }
                    try { d.Size = Convert.ToInt64((object)u.MaxDownloadSize); } catch { }
                    list.Add(d);
                }
            }
            catch (Exception ex) { error = ex.Message; }
            return list;
        }
    }

    internal class DriversPage : HubPage
    {
        /// <summary>One line for the overview; null before the first load.</summary>
        public static string LastSummary;

        public override string Key { get { return "pilotes"; } }
        public override string Title { get { return "Pilotes"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Orange; } }

        TextBlock subtitle, updNote;
        StackPanel updList, problemList, driverList;
        Border updCard, problemCard;
        Button searchBtn;
        CheckBox showAll;
        List<DriverInfo> drivers;
        List<DeviceProblem> problems = new List<DeviceProblem>();
        List<DriverUpdate> updates;
        string updError;
        bool loading, searching;

        public override bool Busy { get { return loading || searching; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            var upd = new StackPanel();
            upd.Children.Add(Ui.H2("Mises à jour proposées par Windows Update"));
            updNote = Ui.Para("", 12.5, Ui.DimB);
            updNote.Margin = new Thickness(0, 3, 0, 0);
            upd.Children.Add(updNote);
            updList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            upd.Children.Add(updList);
            updCard = Ui.Card(upd);
            updCard.Margin = new Thickness(0, 0, 0, 12);
            updCard.Visibility = Visibility.Collapsed;
            body.Children.Add(updCard);

            var prob = new StackPanel();
            prob.Children.Add(Ui.H2("Périphériques en défaut"));
            problemList = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
            prob.Children.Add(problemList);
            problemCard = Ui.Card(prob);
            problemCard.Margin = new Thickness(0, 0, 0, 12);
            problemCard.Visibility = Visibility.Collapsed;
            body.Children.Add(problemCard);

            var inst = new StackPanel();
            var head = new DockPanel();
            var toggle = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock tl = Ui.T("Inclure les pilotes fournis par Windows", 12.5, Ui.DimB);
            tl.Margin = new Thickness(0, 0, 10, 0);
            toggle.Children.Add(tl);
            showAll = Ui.Switch(false);
            showAll.Click += delegate { RenderDrivers(); };
            toggle.Children.Add(showAll);
            DockPanel.SetDock(toggle, Dock.Right);
            head.Children.Add(toggle);
            head.Children.Add(Ui.H2("Pilotes installés"));
            inst.Children.Add(head);
            driverList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            driverList.Children.Add(Pad(Ui.T("Lecture des pilotes…", 12.5, Ui.DimB)));
            inst.Children.Add(driverList);
            body.Children.Add(Ui.Card(inst));

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            Button wu = Ui.Ghost("", "Ouvrir Windows Update", delegate { Open("ms-settings:windowsupdate-optionalupdates"); });
            searchBtn = Ui.Primary("", "Rechercher des mises à jour", Search);
            searchBtn.Margin = new Thickness(10, 0, 0, 0);
            actions.Children.Add(wu);
            actions.Children.Add(searchBtn);

            return Frame("Lecture des pilotes…", out subtitle, actions, Ui.Scroll(body));
        }

        static FrameworkElement Pad(FrameworkElement e)
        {
            e.Margin = new Thickness(12, 6, 12, 8);
            return e;
        }

        static void Open(string target)
        {
            if (Services.ReadOnly) return;
            var t = new Thread(delegate()
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write("Ouverture de " + target + " : " + ex.Message); }
            });
            t.IsBackground = true;
            t.Start();
        }

        public override void Shown()
        {
            if (drivers == null && !loading) Load();
        }

        public override void Command(string name)
        {
            if (name == "search") Search();
            else if (name == "all") { showAll.IsChecked = true; if (drivers != null) RenderDrivers(); }
        }

        void Load()
        {
            loading = true;
            List<DeviceProblem> probs = null;
            Ui.Run<List<DriverInfo>>(delegate
            {
                List<DriverInfo> list = Drivers.Installed();
                try { probs = Drivers.Problems(); } catch { probs = new List<DeviceProblem>(); }
                return list;
            }, delegate(List<DriverInfo> list)
            {
                loading = false;
                drivers = list ?? new List<DriverInfo>();
                problems = probs ?? new List<DeviceProblem>();
                RenderProblems();
                RenderDrivers();
            });
        }

        void RenderProblems()
        {
            problemList.Children.Clear();
            problemCard.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (DeviceProblem p in problems)
            {
                var dock = new DockPanel();
                Border badge = Ui.Badge("", Ui.Yellow, 28);
                badge.Margin = new Thickness(0, 0, 12, 0);
                dock.Children.Add(badge);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.T(p.Name, 13.5, Ui.ForeB));
                sp.Children.Add(Ui.T(Loc.F("Windows indique : {0}", Loc.S(Drivers.ProblemText(p.Code))), 12, Ui.DimB));
                dock.Children.Add(sp);
                problemList.Children.Add(Ui.Row(dock));
            }
        }

        void RenderDrivers()
        {
            driverList.Children.Clear();
            bool all = showAll.IsChecked == true;
            int third = 0, shown = 0;
            foreach (DriverInfo d in drivers)
            {
                if (!d.FromWindows) third++;
                if (d.FromWindows && !all) continue;
                shown++;
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });

                Border badge = Ui.Badge(Drivers.ClassGlyph(d.Class), d.FromWindows ? Ui.Gray : Ui.Orange, 28);
                badge.Margin = new Thickness(0, 0, 12, 0);
                grid.Children.Add(badge);

                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                TextBlock name = Ui.T(d.Device + (d.Devices > 1 ? "  (+" + (d.Devices - 1) + ")" : ""), 13.5, Ui.ForeB);
                name.ToolTip = d.Devices > 1 ? d.Device + " et " + Fr.Count(d.Devices - 1, "autre périphérique utilisent", "autres périphériques utilisent") + " ce pilote (" + d.Inf + ")." : d.Inf;
                sp.Children.Add(name);
                sp.Children.Add(Ui.T(Drivers.ClassLabel(d.Class) + " · " + (string.IsNullOrEmpty(d.Provider) ? "Fournisseur inconnu" : d.Provider) + (d.Signed ? "" : " · non signé"), 12, Ui.DimB));
                Grid.SetColumn(sp, 1);
                grid.Children.Add(sp);

                var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                TextBlock ver = Ui.T(d.Version, 12.5, Ui.ForeB);
                ver.HorizontalAlignment = HorizontalAlignment.Right;
                right.Children.Add(ver);
                TextBlock date = Ui.T(d.Date > DateTime.MinValue ? Fr.Date(d.Date) : "date inconnue", 11.5, Ui.DimB);
                date.HorizontalAlignment = HorizontalAlignment.Right;
                right.Children.Add(date);
                Grid.SetColumn(right, 2);
                grid.Children.Add(right);

                driverList.Children.Add(Ui.Row(grid));
            }
            if (shown == 0) driverList.Children.Add(Pad(Ui.T("Aucun pilote de fabricant : tous viennent de Windows.", 12.5, Ui.DimB)));

            LastSummary = Fr.Count(third, "pilote de fabricant", "pilotes de fabricants")
                + (problems.Count > 0 ? " · " + Fr.Count(problems.Count, "périphérique en défaut", "périphériques en défaut") : "");
            subtitle.Text = Fr.Count(third, "pilote de fabricant", "pilotes de fabricants") + " · "
                + (problems.Count > 0 ? Fr.Count(problems.Count, "périphérique en défaut", "périphériques en défaut") : "aucun périphérique en défaut") + ".";
        }

        void Search()
        {
            if (searching) return;
            searching = true;
            searchBtn.IsEnabled = false;
            Ui.SetLabel(searchBtn, null, "Recherche…");
            updCard.Visibility = Visibility.Visible;
            updList.Children.Clear();
            updNote.Text = Loc.S("Interrogation de Windows Update… Cela peut prendre une minute.");
            string error = null;
            Ui.Run<List<DriverUpdate>>(delegate { return Drivers.SearchUpdates(out error); }, delegate(List<DriverUpdate> list)
            {
                searching = false;
                searchBtn.IsEnabled = true;
                Ui.SetLabel(searchBtn, null, "Rechercher à nouveau");
                updates = list ?? new List<DriverUpdate>();
                updError = error;
                RenderUpdates();
            });
        }

        void RenderUpdates()
        {
            updList.Children.Clear();
            if (updError != null)
            {
                updNote.Text = Loc.F("Windows Update n'a pas répondu : {0}", updError);
                return;
            }
            if (updates.Count == 0)
            {
                updNote.Text = "Windows Update ne propose aucun pilote plus récent pour ce PC. Les pilotes de carte graphique les plus récents "
                    + "viennent de l'application du fabricant (NVIDIA, AMD, Intel).";
                return;
            }
            updNote.Text = Fr.Count(updates.Count, "pilote proposé", "pilotes proposés") + ". Windows les installe depuis Paramètres › Windows Update › "
                + "Options avancées › Mises à jour facultatives : le bouton « Ouvrir Windows Update » y mène.";
            foreach (DriverUpdate u in updates)
            {
                var dock = new DockPanel();
                Border badge = Ui.Badge("", Ui.Green, 28);
                badge.Margin = new Thickness(0, 0, 12, 0);
                dock.Children.Add(badge);
                TextBlock size = Ui.T(u.Size > 0 ? Fr.Size(u.Size) : "", 12.5, Ui.DimB);
                size.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(size, Dock.Right);
                dock.Children.Add(size);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.T(u.Title, 13.5, Ui.ForeB));
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(u.Class)) parts.Add(Drivers.ClassLabel(u.Class));
                if (!string.IsNullOrEmpty(u.Provider)) parts.Add(u.Provider);
                if (u.Date > new DateTime(1990, 1, 1)) parts.Add("pilote du " + Fr.Date(u.Date));
                sp.Children.Add(Ui.T(string.Join(" · ", parts.ToArray()), 12, Ui.DimB));
                dock.Children.Add(sp);
                updList.Children.Add(Ui.Row(dock));
            }
        }

        public override string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("drivers=" + (drivers == null ? -1 : drivers.Count) + " problems=" + problems.Count + " updates=" + (updates == null ? -1 : updates.Count) + " error=" + updError);
            sb.AppendLine("subtitle=" + subtitle.Text);
            foreach (DeviceProblem p in problems) sb.AppendLine("problem | " + p.Name + " | " + p.Code);
            if (updates != null) foreach (DriverUpdate u in updates) sb.AppendLine("update | " + u.Title + " | " + u.Provider + " | " + u.Class + " | " + u.Size);
            if (drivers != null) foreach (DriverInfo d in drivers) sb.AppendLine("driver | " + d.Device + " | " + d.Class + " | " + d.Provider + " | " + d.Version + " | " + d.Date.ToString("yyyy-MM-dd") + " | x" + d.Devices + " | signed=" + d.Signed);
            return sb.ToString();
        }
    }
}
