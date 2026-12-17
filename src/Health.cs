using System;
using System.Collections.Generic;

namespace DesktopApp
{
    /// <summary>One contribution to the health score, and how to improve it.</summary>
    internal class HealthItem
    {
        public string Category;   // Sécurité, Démarrage…
        public string Label;      // the finding
        public int Status;        // 0 good, 1 warn, 2 weak
        public int Penalty;       // points subtracted from 100
        public string Action;     // a hub tab key, or a "ms-settings:" / app URI to open
        public string ActionText; // button label
    }

    internal class HealthReport
    {
        public int Score;
        public string Grade;
        public readonly List<HealthItem> Items = new List<HealthItem>();

        public List<HealthItem> Issues()
        {
            var list = new List<HealthItem>();
            foreach (HealthItem i in Items) if (i.Status > 0) list.Add(i);
            list.Sort(delegate(HealthItem a, HealthItem b) { return b.Penalty.CompareTo(a.Penalty); });
            return list;
        }
    }

    /// <summary>
    /// A single "PC health" score from the read-only checks the tabs already run: security posture, Windows
    /// updates, start-up load and network exposure. Fast (no deep scans); purely advisory.
    /// </summary>
    internal static class Health
    {
        public static HealthReport Compute()
        {
            var r = new HealthReport();

            // Security posture (antivirus, firewall, UAC, RDP, SMBv1, Guest, updates, encryption).
            foreach (AuditCheck c in Audit.Checklist())
            {
                int pen = 0, status = 0;
                if (c.State == CheckState.Weak) { status = 2; pen = Weight(c.Title, true); }
                else if (c.State == CheckState.Warn) { status = 1; pen = Weight(c.Title, false); }
                if (status == 0) continue;
                r.Items.Add(new HealthItem
                {
                    Category = c.Title.IndexOf("jour", StringComparison.OrdinalIgnoreCase) >= 0 ? "Mises à jour" : "Sécurité",
                    Label = c.Title + " — " + First(c.Detail),
                    Status = status, Penalty = pen,
                    Action = c.Title.IndexOf("Antivirus", StringComparison.OrdinalIgnoreCase) >= 0 || c.Title.IndexOf("Pare-feu", StringComparison.OrdinalIgnoreCase) >= 0 ? "audit" : (c.Setting ?? "audit"),
                    ActionText = c.Setting != null && c.Setting.StartsWith("ms-settings") ? "Ouvrir" : "Voir l'audit"
                });
            }

            // Start-up load.
            try
            {
                int enabled = 0;
                foreach (Cleaning.StartupEntry e in Cleaning.StartupManager.Load()) if (e.Enabled) enabled++;
                if (enabled >= 10)
                    r.Items.Add(new HealthItem
                    {
                        Category = "Démarrage", Status = enabled >= 16 ? 2 : 1, Penalty = enabled >= 16 ? 8 : 4,
                        Label = Loc.F("{0} au démarrage de Windows", Fr.Count(enabled, "programme se lance", "programmes se lancent")),
                        Action = "accelerateur", ActionText = "Alléger"
                    });
            }
            catch { }

            // Network exposure: risky ports reachable from the network.
            try
            {
                int risky = 0;
                foreach (Listener l in Audit.Listeners())
                    if (l.AllInterfaces && (l.Port == 23 || l.Port == 21 || l.Port == 3389 || l.Port == 5900 || l.Port == 445 && l.Path != null)) risky++;
                if (risky > 0)
                    r.Items.Add(new HealthItem
                    {
                        Category = "Exposition", Status = 2, Penalty = 8,
                        Label = Loc.F("{0} au réseau (Telnet, bureau à distance…)", Fr.Count(risky, "service sensible exposé", "services sensibles exposés")),
                        Action = "audit", ActionText = "Voir les ports"
                    });
            }
            catch { }

            // Cleanliness, only if the cleaner has been run this session.
            if (CleanerPage.LastTotal > 5L * 1024 * 1024 * 1024)
                r.Items.Add(new HealthItem
                {
                    Category = "Propreté", Status = 1, Penalty = 5,
                    Label = Loc.F("{0} de fichiers inutiles à nettoyer", Fr.Size(CleanerPage.LastTotal)),
                    Action = "nettoyeur", ActionText = "Nettoyer"
                });

            // Hardware: a failing disk is urgent; a worn battery is minor.
            try
            {
                if (Hardware.AnyDiskFailing())
                    r.Items.Add(new HealthItem
                    {
                        Category = "Matériel", Status = 2, Penalty = 30,
                        Label = "Un disque signale une défaillance imminente (SMART) — sauvegardez vos données",
                        Action = "materiel", ActionText = "Voir le matériel"
                    });
                BatteryInfo b = Hardware.Battery();
                if (b.Present && b.HasCapacity && b.WearPercent >= 40)
                    r.Items.Add(new HealthItem
                    {
                        Category = "Matériel", Status = 1, Penalty = 4,
                        Label = Loc.F("Batterie usée à {0} %", b.WearPercent),
                        Action = "materiel", ActionText = "Voir le matériel"
                    });
            }
            catch { }

            int score = 100;
            foreach (HealthItem i in r.Items) score -= i.Penalty;
            r.Score = Math.Max(0, Math.Min(100, score));
            r.Grade = r.Score >= 85 ? "Excellent" : (r.Score >= 70 ? "Bon" : (r.Score >= 50 ? "À améliorer" : "Faible"));
            return r;
        }

        static int Weight(string title, bool weak)
        {
            string t = title.ToLowerInvariant();
            if (t.IndexOf("antivirus") >= 0) return weak ? 25 : 10;
            if (t.IndexOf("pare-feu") >= 0) return weak ? 18 : 8;
            if (t.IndexOf("jour") >= 0) return weak ? 12 : 6;
            if (t.IndexOf("uac") >= 0 || t.IndexOf("compte d'utilisateur") >= 0) return weak ? 12 : 6;
            if (t.IndexOf("distance") >= 0) return weak ? 10 : 5;
            if (t.IndexOf("smb") >= 0) return weak ? 10 : 5;
            if (t.IndexOf("invité") >= 0) return weak ? 10 : 5;
            if (t.IndexOf("chiffrement") >= 0) return weak ? 6 : 3;
            return weak ? 8 : 4;
        }

        static string First(string detail)
        {
            if (string.IsNullOrEmpty(detail)) return "";
            int dot = detail.IndexOf(" · ");
            string s = dot > 0 ? detail.Substring(0, dot) : detail;
            int stop = s.IndexOf(" : ");
            if (stop > 0) s = s.Substring(0, stop);
            return s.Length > 70 ? s.Substring(0, 70) : s;
        }
    }
}
