using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Threading;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DesktopApp
{
    internal class DiskHealth
    {
        public string Model, Interface, Media, Status, StatusDetail;
        public long Size;
        public bool Failing;
    }

    internal class BatteryInfo
    {
        public bool Present;
        public string Name;
        public int DesignmWh, FullmWh, ChargePercent;
        public int WearPercent { get { return DesignmWh > 0 && FullmWh > 0 ? Math.Max(0, (int)Math.Round(100.0 * (DesignmWh - FullmWh) / DesignmWh)) : 0; } }
        public bool HasCapacity { get { return DesignmWh > 0 && FullmWh > 0; } }
    }

    internal class HwDevice
    {
        public string Category, Name, Vendor, Detail;
        public Color Tint;
    }

    /// <summary>
    /// Reads the PC's hardware, read-only: disk SMART health, battery wear and an inventory of the connected
    /// devices (mice, keyboards, screens, GPU, audio, controllers…). It only looks — fine tuning (DPI, RGB, macros)
    /// belongs to each maker's own software; this is an overview, not a controller.
    /// </summary>
    internal static class Hardware
    {
        // ------------------------------------------------------------------ disks (SMART)

        public static List<DiskHealth> Disks()
        {
            var list = new List<DiskHealth>();
            var failing = new List<string>();
            try
            {
                using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus"))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        if (o["PredictFailure"] is bool && (bool)o["PredictFailure"]) failing.Add(Convert.ToString(o["InstanceName"]));
                        o.Dispose();
                    }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Model, Size, InterfaceType, Status, MediaType, PNPDeviceID FROM Win32_DiskDrive"))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        var d = new DiskHealth();
                        d.Model = (Convert.ToString(o["Model"]) ?? "Disque").Trim();
                        long size; long.TryParse(Convert.ToString(o["Size"]), out size); d.Size = size;
                        d.Interface = Convert.ToString(o["InterfaceType"]);
                        d.Media = Convert.ToString(o["MediaType"]);
                        string status = Convert.ToString(o["Status"]);
                        string pnp = Convert.ToString(o["PNPDeviceID"]);
                        bool pred = false;
                        if (!string.IsNullOrEmpty(pnp))
                        {
                            string tail = pnp.Substring(pnp.LastIndexOf('\\') + 1);
                            foreach (string inst in failing) if (!string.IsNullOrEmpty(inst) && inst.IndexOf(tail, StringComparison.OrdinalIgnoreCase) >= 0) pred = true;
                        }
                        d.Failing = pred;
                        if (pred) { d.Status = "Fail"; d.StatusDetail = "SMART prévoit une défaillance — sauvegardez vos données."; }
                        else if (string.IsNullOrEmpty(status) || string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase)) { d.Status = "OK"; d.StatusDetail = "SMART : sain"; }
                        else { d.Status = "Warn"; d.StatusDetail = Loc.F("État rapporté : {0}", status); }
                        list.Add(d);
                        o.Dispose();
                    }
            }
            catch { }
            // Predictive failure reported but no disk matched: surface it anyway.
            if (failing.Count > 0 && list.Count == 0)
                list.Add(new DiskHealth { Model = "Disque", Status = "Fail", Failing = true, StatusDetail = "SMART prévoit une défaillance — sauvegardez vos données." });
            return list;
        }

        public static bool AnyDiskFailing()
        {
            foreach (DiskHealth d in Disks()) if (d.Failing) return true;
            return false;
        }

        // ------------------------------------------------------------------ battery

        public static BatteryInfo Battery()
        {
            var b = new BatteryInfo();
            try
            {
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, EstimatedChargeRemaining FROM Win32_Battery"))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        b.Present = true;
                        b.Name = Convert.ToString(o["Name"]);
                        int pct; if (int.TryParse(Convert.ToString(o["EstimatedChargeRemaining"]), out pct)) b.ChargePercent = pct;
                        o.Dispose();
                        break;
                    }
            }
            catch { }
            if (!b.Present) return b;
            b.DesignmWh = ReadWmiInt("root\\WMI", "SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity");
            b.FullmWh = ReadWmiInt("root\\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity");
            return b;
        }

        static int ReadWmiInt(string scope, string query, string prop)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(scope, query))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        int v; bool ok = int.TryParse(Convert.ToString(o[prop]), out v);
                        o.Dispose();
                        if (ok) return v;
                    }
            }
            catch { }
            return 0;
        }

        // ------------------------------------------------------------------ device inventory

        public static List<HwDevice> Devices()
        {
            var list = new List<HwDevice>();
            Simple(list, "SELECT Name, Manufacturer FROM Win32_PointingDevice", "Souris et pointeurs", Ui.Blue);
            Simple(list, "SELECT Name, Description FROM Win32_Keyboard", "Claviers", Ui.Teal);
            Monitors(list);
            Gpu(list);
            Simple(list, "SELECT Name, Manufacturer FROM Win32_SoundDevice", "Audio", Ui.Violet);
            Hid(list);
            Net(list);
            // Drop duplicates (Windows lists several identical generic keyboards/receivers).
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dedup = new List<HwDevice>();
            foreach (HwDevice d in list) if (seen.Add(d.Category + "|" + d.Name)) dedup.Add(d);
            return dedup;
        }

        static readonly string[] GenericNames =
        {
            "conforme", "infrastructure", "fournisseur", "contrôleur système", "contrôle consommateur",
            "hid-compliant", "compatible", "entrée", "input device", "vendor-defined"
        };

        static bool GenericHid(string name)
        {
            string t = name.ToLowerInvariant();
            foreach (string g in GenericNames) if (t.IndexOf(g, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static void Simple(List<HwDevice> list, string query, string category, Color tint)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("root\\CIMV2", query))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        string name = Convert.ToString(o["Name"]);
                        o.Dispose();
                        if (string.IsNullOrEmpty(name)) continue;
                        string vendor = Vendor(name);
                        list.Add(new HwDevice { Category = category, Name = name, Vendor = vendor, Tint = tint });
                    }
            }
            catch { }
        }

        static void Monitors(List<HwDevice> list)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, MonitorManufacturer, ScreenWidth, ScreenHeight FROM Win32_DesktopMonitor"))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        string name = Convert.ToString(o["Name"]);
                        if (string.IsNullOrEmpty(name)) { o.Dispose(); continue; }
                        string w = Convert.ToString(o["ScreenWidth"]), h = Convert.ToString(o["ScreenHeight"]);
                        string det = (!string.IsNullOrEmpty(w) && !string.IsNullOrEmpty(h)) ? w + " × " + h : null;
                        list.Add(new HwDevice { Category = "Écrans", Name = name, Vendor = Convert.ToString(o["MonitorManufacturer"]), Detail = det, Tint = Ui.Pink });
                        o.Dispose();
                    }
            }
            catch { }
        }

        static void Gpu(List<HwDevice> list)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, AdapterRAM, DriverVersion FROM Win32_VideoController"))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        string name = Convert.ToString(o["Name"]);
                        if (string.IsNullOrEmpty(name)) { o.Dispose(); continue; }
                        long ram; long.TryParse(Convert.ToString(o["AdapterRAM"]), out ram);
                        // Win32_VideoController.AdapterRAM is a 32-bit field capped at 4 GB, so it is wrong for
                        // cards with more VRAM (e.g. a 12 GB RTX 4070 Super reads 4 GB). The accurate value is the
                        // 64-bit HardwareInformation.qwMemorySize in the display-adapter class registry key.
                        long reg = GpuVramFromRegistry(name);
                        if (reg > ram) ram = reg;
                        string det = ram > 0 ? Fr.Size(ram) + " · pilote " + Convert.ToString(o["DriverVersion"]) : "pilote " + Convert.ToString(o["DriverVersion"]);
                        list.Add(new HwDevice { Category = "Carte graphique", Name = name, Vendor = Vendor(name), Detail = det, Tint = Ui.Green });
                        o.Dispose();
                    }
            }
            catch { }
        }

        /// <summary>Reads a GPU's true VRAM (bytes) from the display-adapter class registry key, matched by name.
        /// Returns 0 when not found; 0 keeps the (capped) WMI value.</summary>
        static long GpuVramFromRegistry(string name)
        {
            try
            {
                using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return 0;
                    foreach (string sub in cls.GetSubKeyNames())
                    {
                        if (sub.Length != 4) continue; // adapter subkeys are 0000, 0001, …
                        using (RegistryKey k = cls.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string desc = Convert.ToString(k.GetValue("DriverDesc"));
                            if (string.IsNullOrEmpty(desc) || !GpuNameMatch(desc, name)) continue;
                            long mem = RegMem(k.GetValue("HardwareInformation.qwMemorySize"));
                            if (mem <= 0) mem = RegMem(k.GetValue("HardwareInformation.MemorySize"));
                            if (mem > 0) return mem;
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        static long RegMem(object v)
        {
            try
            {
                if (v == null) return 0;
                if (v is long) return (long)v;
                if (v is int) return (long)(uint)(int)v;
                byte[] b = v as byte[];
                if (b != null)
                {
                    long r = 0;
                    for (int i = 0; i < b.Length && i < 8; i++) r |= ((long)b[i]) << (8 * i);
                    return r;
                }
            }
            catch { }
            return 0;
        }

        static bool GpuNameMatch(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            a = a.Trim(); b = b.Trim();
            if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
            return a.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void Hid(List<HwDevice> list)
        {
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, Manufacturer FROM Win32_PnPEntity WHERE PNPClass='HIDClass'"))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        string name = Convert.ToString(o["Name"]);
                        o.Dispose();
                        if (string.IsNullOrEmpty(name)) continue;
                        if (GenericHid(name)) continue; // drop the unnamed infrastructure/compliant entries; keep real devices
                        if (!seen.Add(name)) continue;
                        list.Add(new HwDevice { Category = "Manettes et périphériques HID", Name = name, Vendor = Vendor(name), Tint = Ui.Orange });
                    }
            }
            catch { }
        }

        static void Net(List<HwDevice> list)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, Manufacturer FROM Win32_NetworkAdapter WHERE PhysicalAdapter=True AND NetEnabled=True"))
                using (var f = s.Get())
                    foreach (ManagementBaseObject o in f)
                    {
                        string name = Convert.ToString(o["Name"]);
                        o.Dispose();
                        if (string.IsNullOrEmpty(name)) continue;
                        list.Add(new HwDevice { Category = "Réseau", Name = name, Vendor = Vendor(name), Tint = Ui.Cyan });
                    }
            }
            catch { }
        }

        // ------------------------------------------------------------------ maker recognition (for the "open their app" link)

        static readonly string[,] Makers =
        {
            { "logitech", "Logitech G HUB / Options+", "https://www.logitechg.com/innovation/g-hub.html" },
            { "logi", "Logitech G HUB / Options+", "https://www.logitechg.com/innovation/g-hub.html" },
            { "razer", "Razer Synapse", "https://www.razer.com/synapse-new" },
            { "corsair", "Corsair iCUE", "https://www.corsair.com/icue" },
            { "steelseries", "SteelSeries GG", "https://steelseries.com/gg" },
            { "hyperx", "HyperX NGENUITY", "https://hyperx.com/ngenuity" },
            { "nvidia", "NVIDIA App", "https://www.nvidia.com/fr-fr/software/nvidia-app/" },
            { "elgato", "Elgato", "https://www.elgato.com/downloads" },
            { "asus", "Armoury Crate", "https://www.asus.com/campaign/armoury-crate/" },
            { "glorious", "Glorious CORE", "https://www.gloriousgaming.com/pages/software" },
        };

        /// <summary>Windows' own settings page for a device category — real options for every device, vendor app or not.</summary>
        public static string WinSettings(string category)
        {
            switch (category)
            {
                case "Souris et pointeurs": return "ms-settings:mousetouchpad";
                case "Claviers": return "ms-settings:typing";
                case "Écrans": return "ms-settings:display";
                case "Carte graphique": return "ms-settings:display-advancedgraphics";
                case "Audio": return "ms-settings:sound";
                case "Manettes et périphériques HID": return "joy.cpl";
                case "Réseau": return "ms-settings:network-status";
                default: return null;
            }
        }

        public static string[] Maker(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string t = text.ToLowerInvariant();
            for (int i = 0; i < Makers.GetLength(0); i++)
                if (t.IndexOf(Makers[i, 0], StringComparison.Ordinal) >= 0) return new[] { Makers[i, 1], Makers[i, 2] };
            return null;
        }

        static string Vendor(string name)
        {
            string[] m = Maker(name);
            return m != null ? m[0].Split('/')[0].Split(' ')[0] : null;
        }
    }

    // -------------------------------------------------------------------------------------------- the tab

    internal partial class HardwarePage : HubPage
    {
        public static string LastSummary;

        public override string Key { get { return "materiel"; } }
        public override string Title { get { return "Matériel"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Violet; } }

        StatCard diskCard, battCard, devCard;
        TextBlock subtitle;
        StackPanel diskList, battBox, devList;
        bool loading;
        List<DiskHealth> disks;
        BatteryInfo battery;
        List<HwDevice> devices;

        public override bool Busy { get { return loading; } }

        public override FrameworkElement Build()
        {
            var body = new StackPanel();

            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
            diskCard = new StatCard("", "Disques", Ui.Teal);
            battCard = new StatCard("", "Batterie", Ui.Green);
            devCard = new StatCard("", "Périphériques", Ui.Violet);
            diskCard.Set("…", "lecture", -1);
            battCard.Set("…", "lecture", -1);
            devCard.Set("…", "lecture", -1);
            foreach (StatCard c in new[] { diskCard, battCard, devCard })
            {
                c.Root.Margin = new Thickness(6, 0, 6, 0);
                stats.Children.Add(c.Root);
            }
            body.Children.Add(stats);
            body.Children.Add(LightingCard());

            var dCard = new StackPanel();
            dCard.Children.Add(Ui.H2("Disques et santé (SMART)"));
            dCard.Children.Add(Ui.Para("L'état que les disques rapportent eux-mêmes. « SMART prévoit une défaillance » est un avertissement sérieux : sauvegardez.", 12.5, Ui.DimB));
            diskList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            dCard.Children.Add(diskList);
            Border dc = Ui.Card(dCard);
            dc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(dc);

            battBox = new StackPanel();
            var bCard = new StackPanel();
            bCard.Children.Add(Ui.H2("Batterie"));
            bCard.Children.Add(battBox);
            Border bc = Ui.Card(bCard);
            bc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(bc);

            var pCard = new StackPanel();
            pCard.Children.Add(Ui.H2("Tout mon matériel"));
            pCard.Children.Add(Ui.Para("Ouvrez les réglages Windows ou le logiciel du constructeur pour personnaliser les DPI, les macros et les profils.", 12.5, Ui.DimB));
            devList = new StackPanel { Margin = new Thickness(-12, 10, -12, -6) };
            pCard.Children.Add(devList);
            Border pc = Ui.Card(pCard);
            pc.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(pc);

            return Frame("Tout votre matériel : disques, batterie, périphériques.", out subtitle, null, Ui.Scroll(body));
        }

        static FrameworkElement Pad(FrameworkElement e) { e.Margin = new Thickness(12, 6, 12, 8); return e; }

        public override void Shown() { UpdateLights(); if (devices == null && !loading) Load(); }
        public override void Tick(SysSample s) { UpdateLights(); }

        public override void Command(string name) { if (name == "scan") Load(); }

        void Load()
        {
            if (loading) return;
            loading = true;
            List<DiskHealth> dk = null; BatteryInfo bt = null; List<HwDevice> dv = null;
            Ui.Run<bool>(delegate
            {
                try { dk = Hardware.Disks(); } catch { }
                try { bt = Hardware.Battery(); } catch { }
                try { dv = Hardware.Devices(); } catch { }
                return true;
            }, delegate(bool ok)
            {
                loading = false;
                disks = dk ?? new List<DiskHealth>();
                battery = bt ?? new BatteryInfo();
                devices = dv ?? new List<HwDevice>();
                Render();
            });
        }

        void Render()
        {
            // Disks
            diskList.Children.Clear();
            int bad = 0;
            foreach (DiskHealth d in disks) if (d.Status != "OK") bad++;
            diskCard.Set(disks.Count.ToString(), bad > 0 ? Fr.Count(bad, "à surveiller", "à surveiller") : "tous sains", -1);
            diskCard.Warn(bad > 0);
            if (disks.Count == 0) diskList.Children.Add(Pad(Ui.T("Aucun disque lu.", 12.5, Ui.DimB)));
            foreach (DiskHealth d in disks) diskList.Children.Add(DiskRow(d));

            // Battery
            battBox.Children.Clear();
            if (!battery.Present)
            {
                battCard.Set("—", "sur secteur", -1);
                battBox.Children.Add(Ui.T("Pas de batterie détectée (PC de bureau ou alimentation secteur).", 12.5, Ui.DimB));
            }
            else
            {
                int wear = battery.WearPercent;
                battCard.Set(battery.HasCapacity ? wear + " %" : battery.ChargePercent + " %", battery.HasCapacity ? "d'usure" : "de charge", -1);
                battCard.Warn(battery.HasCapacity && wear >= 30);
                battBox.Children.Add(BattLine("Charge actuelle", battery.ChargePercent + " %"));
                if (battery.HasCapacity)
                {
                    battBox.Children.Add(BattLine("Capacité d'origine", (battery.DesignmWh / 1000.0).ToString("0.0") + " Wh"));
                    battBox.Children.Add(BattLine("Capacité actuelle", (battery.FullmWh / 1000.0).ToString("0.0") + " Wh"));
                    Color wt = wear >= 40 ? Ui.Orange : (wear >= 20 ? Ui.Yellow : Ui.Green);
                    var dock = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
                    Border pill = Ui.Pill(wear + " % d'usure", wt);
                    DockPanel.SetDock(pill, Dock.Right);
                    dock.Children.Add(pill);
                    dock.Children.Add(Ui.T("Usure de la batterie", 12.5, Ui.ForeB));
                    battBox.Children.Add(dock);
                }
                else battBox.Children.Add(Ui.T("Usure non exposée par cette batterie.", 12, Ui.FaintB));
            }

            // Devices
            devList.Children.Clear();
            devCard.Set(devices.Count.ToString(), "périphériques", -1);
            string cur = null;
            foreach (HwDevice d in devices)
            {
                if (d.Category != cur)
                {
                    cur = d.Category;
                    var hd = new DockPanel { Margin = new Thickness(12, 12, 12, 2) };
                    string st = Hardware.WinSettings(cur);
                    if (st != null)
                    {
                        Button sb = Ui.Mini("Réglages Windows", delegate { OpenUrl(st); });
                        DockPanel.SetDock(sb, Dock.Right);
                        hd.Children.Add(sb);
                    }
                    hd.Children.Add(Ui.T(cur, 12.5, Ui.FaintB, FontWeights.SemiBold));
                    devList.Children.Add(hd);
                }
                devList.Children.Add(DevRow(d));
            }
            if (devices.Count == 0) devList.Children.Add(Pad(Ui.T("Aucun périphérique lu.", 12.5, Ui.DimB)));

            LastSummary = (bad > 0 ? Fr.Count(bad, "disque à surveiller", "disques à surveiller") : Fr.Count(disks.Count, "disque sain", "disques sains"))
                + (battery.Present && battery.HasCapacity ? " · batterie " + battery.WearPercent + " % d'usure" : "");
            subtitle.Text = Fr.Count(devices.Count, "périphérique", "périphériques") + " · " + Fr.Count(disks.Count, "disque", "disques") + (battery.Present ? " · batterie" : "") + ".";
        }

        FrameworkElement DiskRow(DiskHealth d)
        {
            Color tint = d.Status == "Fail" ? Ui.Red : (d.Status == "Warn" ? Ui.Orange : Ui.Green);
            var dock = new DockPanel();
            Border pill = Ui.Pill(d.Status == "OK" ? "Sain" : (d.Status == "Fail" ? "Défaillance prévue" : "À surveiller"), tint);
            pill.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(pill, Dock.Right);
            dock.Children.Add(pill);
            Border badge = Ui.Badge("", tint, 30);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.T(d.Model, 13.5, Ui.ForeB, FontWeights.SemiBold));
            string meta = (d.Size > 0 ? Fr.Size(d.Size) : "") + (string.IsNullOrEmpty(d.Interface) ? "" : " · " + d.Interface) + (string.IsNullOrEmpty(d.Media) ? "" : " · " + d.Media);
            sp.Children.Add(Ui.T(Loc.F("{0}  —  {1}", meta.Trim(' ', '·'), Loc.S(d.StatusDetail)), 11.5, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        FrameworkElement BattLine(string label, string value)
        {
            var dock = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            TextBlock v = Ui.T(value, 12.5, Ui.ForeB);
            DockPanel.SetDock(v, Dock.Right);
            dock.Children.Add(v);
            dock.Children.Add(Ui.T(label, 12.5, Ui.DimB));
            return dock;
        }

        FrameworkElement DevRow(HwDevice d)
        {
            var dock = new DockPanel();
            string[] maker = Hardware.Maker(d.Name) ?? Hardware.Maker(d.Vendor);
            if (maker != null)
            {
                string url = maker[1];
                Button open = Ui.Mini("Logiciel", delegate { OpenUrl(url); });
                open.ToolTip = Loc.F("Ouvrir {0} (réglage DPI / RGB / macros).", maker[0]);
                open.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(open, Dock.Right);
                dock.Children.Add(open);
            }
            Border badge = Ui.Badge("", d.Tint, 28);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(badge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Ui.T(d.Name, 13, Ui.ForeB));
            if (!string.IsNullOrEmpty(d.Vendor))
            {
                Border vp = Ui.Pill(d.Vendor, Ui.Gray);
                vp.Margin = new Thickness(8, 0, 0, 0);
                line.Children.Add(vp);
            }
            sp.Children.Add(line);
            if (!string.IsNullOrEmpty(d.Detail)) sp.Children.Add(Ui.T(d.Detail, 11.5, Ui.DimB));
            dock.Children.Add(sp);
            return Ui.Row(dock);
        }

        void OpenUrl(string url)
        {
            if (Services.ReadOnly) return;
            var t = new Thread(delegate()
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write("Ouverture " + url + " : " + ex.Message); }
            });
            t.IsBackground = true;
            t.Start();
        }

        public override string Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("disks=" + (disks == null ? -1 : disks.Count) + " battery=" + (battery != null && battery.Present) + " devices=" + (devices == null ? -1 : devices.Count) + " summary=" + LastSummary);
            if (disks != null) foreach (DiskHealth d in disks) sb.AppendLine("disk | " + d.Status + " | " + d.Model + " | " + Fr.Size(d.Size) + " | " + d.StatusDetail);
            if (battery != null && battery.Present) sb.AppendLine("battery | charge=" + battery.ChargePercent + "% wear=" + battery.WearPercent + "% design=" + battery.DesignmWh + " full=" + battery.FullmWh);
            if (devices != null) foreach (HwDevice d in devices) sb.AppendLine("dev | " + d.Category + " | " + d.Name + (string.IsNullOrEmpty(d.Vendor) ? "" : " | " + d.Vendor));
            return sb.ToString();
        }
    }
}
