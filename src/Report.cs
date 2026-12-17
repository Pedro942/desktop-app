using System;
using System.Collections.Generic;
using System.Text;

namespace DesktopApp
{
    /// <summary>
    /// Builds a standalone HTML security report of this PC and its network, from the same read-only engines as the
    /// tabs. It only reads; it writes nothing but the report file the user chooses.
    /// </summary>
    internal static class Reporting
    {
        public static string Build(Action<string> step)
        {
            var sb = new StringBuilder();
            Head(sb);

            if (step != null) step(Loc.S("Système"));
            SysSample s = SysInfo.Sample();
            Section(sb, Loc.S("Système"), "");
            sb.Append("<table>");
            Row(sb, Loc.S("Ordinateur"), Environment.MachineName);
            Row(sb, "Windows", Loc.F("build {0}", Environment.OSVersion.Version.Build) + (Environment.Is64BitOperatingSystem ? Loc.S(", 64 bits") : ""));
            Row(sb, Loc.S("Processeur"), Loc.F("{0} cœurs logiques, charge {1}", Environment.ProcessorCount, Fr.Percent(s.Cpu)));
            Row(sb, Loc.S("Mémoire"), Loc.F("{0} utilisés sur {1}", Fr.Size(s.MemUsed), Fr.Size(s.MemTotal)));
            Row(sb, Loc.S("Disque système"), Loc.F("{0} libres sur {1} ({2})", Fr.Size(s.DiskFree), Fr.Size(s.DiskTotal), s.DiskName));
            sb.Append("</table></section>");

            if (step != null) step(Loc.S("Sécurité"));
            Section(sb, Loc.S("Configuration de sécurité"), "");
            List<AuditCheck> checks = Audit.Checklist();
            sb.Append("<table>");
            foreach (AuditCheck c in checks)
                sb.Append("<tr><td>").Append(Tag(StateLabel(c.State), StateColor(c.State))).Append("</td><td><b>").Append(Esc(Loc.S(c.Title)))
                  .Append("</b><br><span class='dim'>").Append(Esc(Loc.S(c.Detail))).Append("</span></td></tr>");
            sb.Append("</table></section>");

            if (step != null) step(Loc.S("Vulnérabilités"));
            Section(sb, Loc.S("Vulnérabilités"), "");
            List<VulnFinding> vulns = VulnScan.Run();
            int vh = 0, vm = 0, vl = 0;
            foreach (VulnFinding f in vulns) { if (f.Severity == VulnSev.High) vh++; else if (f.Severity == VulnSev.Medium) vm++; else if (f.Severity == VulnSev.Low) vl++; }
            sb.Append("<p>");
            if (vh > 0) sb.Append(Tag(Fr.Count(vh, "élevé", "élevés"), Red)).Append(' ');
            if (vm > 0) sb.Append(Tag(Fr.Count(vm, "moyen", "moyens"), Orange)).Append(' ');
            if (vl > 0) sb.Append(Tag(Fr.Count(vl, "faible", "faibles"), Yellow));
            if (vulns.Count == 0) sb.Append(Tag(Loc.S("rien à corriger"), Green));
            sb.Append("</p>");
            if (vulns.Count > 0)
            {
                sb.Append("<table>");
                foreach (VulnFinding f in vulns)
                    sb.Append("<tr><td>").Append(Tag(Loc.S(f.SevLabel), VulnColor(f.Severity))).Append("</td><td><b>").Append(Esc(Loc.S(f.Title)))
                      .Append("</b><br><span class='dim'>").Append(Esc(Loc.S(f.Detail))).Append("</span></td></tr>");
                sb.Append("</table>");
            }
            sb.Append("</section>");

            if (step != null) step(Loc.S("Ports à l'écoute"));
            Section(sb, Loc.S("Ports à l'écoute de ce PC"), "");
            List<Listener> listeners = Audit.Listeners();
            var facing = new List<Listener>();
            foreach (Listener l in listeners) if (l.AllInterfaces && !l.Ephemeral) facing.Add(l);
            facing.Sort(delegate(Listener a, Listener b) { return a.Port.CompareTo(b.Port); });
            sb.Append("<p class='dim'>").Append(Esc(Loc.F("{0} port(s) ouverts au réseau.", facing.Count))).Append("</p><table>");
            foreach (Listener l in facing)
            {
                string svc = Audit.PortName(l.Proto, l.Port);
                sb.Append("<tr><td><code>").Append(l.Proto).Append(' ').Append(l.Port).Append("</code></td><td>")
                  .Append(Esc(Loc.S(svc ?? ""))).Append("</td><td>").Append(Esc(l.Path == null ? (l.Name ?? Loc.S("service protégé")) : l.Name)).Append("</td></tr>");
            }
            sb.Append("</table></section>");

            if (step != null) step(Loc.S("Signatures"));
            Section(sb, Loc.S("Signatures des programmes"), "");
            List<SecItem> items = SecurityScan.Run();
            int signed = 0, check = 0, refused = 0, unsigned = 0;
            var concern = new List<SecItem>();
            foreach (SecItem i in items)
            {
                if (i.Level == 0) signed++;
                else if (i.Level == 1) unsigned++;
                else if (i.Level == 2) { check++; concern.Add(i); }
                else if (i.Level == 3) { refused++; concern.Add(i); }
            }
            sb.Append("<p>").Append(Tag(Loc.F("{0} signés", signed), Green)).Append(' ');
            if (refused > 0) sb.Append(Tag(Loc.F("{0} signature refusée", refused), Red)).Append(' ');
            if (check > 0) sb.Append(Tag(Loc.F("{0} à vérifier", check), Orange)).Append(' ');
            if (unsigned > 0) sb.Append(Tag(Loc.F("{0} non signés", unsigned), Yellow));
            sb.Append("</p>");
            if (concern.Count > 0)
            {
                sb.Append("<table>");
                foreach (SecItem i in concern)
                    sb.Append("<tr><td><b>").Append(Esc(i.Name)).Append("</b><br><span class='dim'>").Append(Esc(i.Path)).Append("</span></td><td>").Append(Esc(Loc.S(i.Why))).Append("</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("</section>");

            if (step != null) step(Loc.S("Réseau local"));
            Section(sb, Loc.S("Appareils sur le réseau"), "");
            LanAudit.NetworkScope scope = LanAudit.Scope();
            List<NetDevice> devices = null;
            if (scope == null) sb.Append("<p class='dim'>").Append(Esc(Loc.S("Aucun réseau détecté."))).Append("</p>");
            else
            {
                devices = LanAudit.Discover(scope, null);
                sb.Append("<p class='dim'>").Append(Esc(Loc.F("{0} appareil(s) sur {1}", devices.Count, scope.Network0()))).Append(".</p><table>");
                foreach (NetDevice d in devices)
                {
                    var ports = new StringBuilder();
                    foreach (int p in d.OpenPorts) { if (ports.Length > 0) ports.Append(", "); ports.Append(p); }
                    sb.Append("<tr><td><b>").Append(Esc(d.Name)).Append("</b></td><td><code>").Append(Esc(d.Ip)).Append("</code><br><span class='dim'>")
                      .Append(Esc(d.Mac ?? "")).Append(string.IsNullOrEmpty(d.Vendor) ? "" : " · " + Esc(d.Vendor)).Append("</span></td><td>")
                      .Append(ports.Length == 0 ? "<span class='dim'>" + Esc(Loc.S("aucun service ouvert")) + "</span>" : Esc(ports.ToString())).Append("</td></tr>");
                }
                sb.Append("</table>");
            }
            sb.Append("</section>");

            if (devices != null)
            {
                List<ExposureItem> exposure = LanExposure.Assess(devices);
                if (exposure.Count > 0)
                {
                    if (step != null) step(Loc.S("Exposition réseau"));
                    Section(sb, Loc.S("Exposition réseau"), "");
                    sb.Append("<p class='dim'>").Append(Esc(Loc.S("Services à risque et interfaces souvent livrées avec des identifiants par défaut — signalés, jamais testés."))).Append("</p><table>");
                    foreach (ExposureItem it in exposure)
                        sb.Append("<tr><td>").Append(Tag(Loc.S(it.SevLabel), VulnColor(it.Sev))).Append("</td><td><b>").Append(Esc(it.Device)).Append(" — ").Append(Esc(Loc.S(it.Service)))
                          .Append("</b> <code>").Append(Esc(it.Ip)).Append("</code><br><span class='dim'>").Append(Esc(Loc.S(it.Why))).Append("</span></td></tr>");
                    sb.Append("</table></section>");
                }
            }

            if (devices != null)
            {
                if (step != null) step(Loc.S("Audit réseau approfondi"));
                List<DeviceAudit> audits = DeepAudit.AuditDevices(devices, null);
                int weak = 0;
                foreach (DeviceAudit a in audits) weak += a.Weaknesses.Count;
                if (weak > 0)
                {
                    Section(sb, Loc.S("Audit réseau approfondi"), "");
                    sb.Append("<p class='dim'>").Append(Esc(Loc.S("Faiblesses trouvées sur vos appareils (scan de ports, services, certificats TLS) — reconnaissance en lecture seule, rien n'est attaqué."))).Append("</p><table>");
                    foreach (DeviceAudit a in audits)
                    {
                        if (a.Weaknesses.Count == 0) continue;
                        foreach (Weakness w in a.Weaknesses)
                            sb.Append("<tr><td>").Append(Tag(Loc.S(w.SevLabel), VulnColor(w.Sev))).Append("</td><td><b>").Append(Esc(a.Device.Name)).Append(" — ").Append(Esc(Loc.S(w.Title)))
                              .Append("</b> <code>").Append(Esc(a.Device.Ip)).Append("</code><br><span class='dim'>").Append(Esc(Loc.S(w.Detail))).Append(" → ").Append(Esc(Loc.S(w.Advice))).Append("</span></td></tr>");
                    }
                    sb.Append("</table></section>");
                }
            }

            AppConfig cfg = Services.Config;
            if (cfg != null && cfg.WatchEvents != null && cfg.WatchEvents.Count > 0)
            {
                Section(sb, Loc.S("Journal de veille (récent)"), "");
                sb.Append("<table>");
                int n = 0;
                foreach (WatchEvent e in cfg.WatchEvents)
                {
                    if (++n > 25) break;
                    DateTime when;
                    string time = DateTime.TryParse(e.Time, null, System.Globalization.DateTimeStyles.RoundtripKind, out when) ? Fr.When(when.ToLocalTime()) : "";
                    sb.Append("<tr><td class='dim'>").Append(Esc(time)).Append("</td><td><b>").Append(Esc(Loc.S(e.Title))).Append("</b><br><span class='dim'>").Append(Esc(Loc.S(e.Detail))).Append("</span></td></tr>");
                }
                sb.Append("</table></section>");
            }

            sb.Append("<footer>").Append(Esc(Loc.F("Rapport produit par Desktop App le {0} à {1}. Audit défensif, en lecture seule.", DateTime.Now.ToString("d MMMM yyyy", RepCulture()), DateTime.Now.ToString("HH:mm")))).Append("</footer></body></html>");
            return sb.ToString();
        }

        const string Green = "#5fbf79", Orange = "#e0923a", Red = "#e06464", Yellow = "#d8b24a", Blue = "#6f93d9";

        static string StateLabel(CheckState s) { return s == CheckState.Good ? "OK" : (s == CheckState.Warn ? Loc.S("À regarder") : (s == CheckState.Weak ? Loc.S("À corriger") : Loc.S("Inconnu"))); }
        static string StateColor(CheckState s) { return s == CheckState.Good ? Green : (s == CheckState.Warn ? Yellow : (s == CheckState.Weak ? Orange : "#8b8f9c")); }
        static string VulnColor(VulnSev s) { return s == VulnSev.High ? Red : (s == VulnSev.Medium ? Orange : (s == VulnSev.Low ? Yellow : Green)); }

        static void Section(StringBuilder sb, string title, string glyph)
        {
            sb.Append("<section><h2>").Append(Esc(title)).Append("</h2>");
        }

        static void Row(StringBuilder sb, string k, string v)
        {
            sb.Append("<tr><td class='dim'>").Append(Esc(k)).Append("</td><td>").Append(Esc(v)).Append("</td></tr>");
        }

        static string Tag(string text, string color)
        {
            return "<span class='tag' style='background:" + color + "22;color:" + color + "'>" + Esc(text) + "</span>";
        }

        static void Head(StringBuilder sb)
        {
            sb.Append("<!doctype html><html lang='" + Loc.Lang + "'><head>").Append("<meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1'>");
            sb.Append("<title>").Append(Esc(Loc.S("Rapport de sécurité"))).Append(" — ").Append(Esc(Environment.MachineName)).Append("</title><style>");
            sb.Append("*{box-sizing:border-box}body{margin:0;background:#14151a;color:#e9eaef;font:15px/1.5 'Segoe UI',system-ui,sans-serif;padding:32px}");
            sb.Append("h1{font-size:26px;margin:0 0 4px}.sub{color:#9a9eab;margin:0 0 28px}");
            sb.Append("section{background:#21232c;border:1px solid #ffffff14;border-radius:14px;padding:20px 22px;margin:0 0 18px;max-width:900px}");
            sb.Append("h2{font-size:17px;margin:0 0 14px;color:#fff}table{width:100%;border-collapse:collapse}td{padding:7px 8px;border-top:1px solid #ffffff10;vertical-align:top}");
            sb.Append("tr:first-child td{border-top:none}.dim{color:#9a9eab}code{background:#ffffff14;padding:1px 6px;border-radius:5px;font-size:13px}");
            sb.Append(".tag{display:inline-block;padding:2px 9px;border-radius:9px;font-size:12px;font-weight:600;margin:0 4px 4px 0}");
            sb.Append("footer{color:#70727d;max-width:900px;font-size:13px;margin-top:8px}</style></head><body>");
            sb.Append("<h1>").Append(Esc(Loc.S("Rapport de sécurité"))).Append("</h1><p class='sub'>").Append(Esc(Environment.MachineName)).Append(" — ")
              .Append(Esc(DateTime.Now.ToString("d MMMM yyyy", RepCulture()))).Append("</p>");
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static System.Globalization.CultureInfo RepCulture()
        {
            switch (Loc.Lang)
            {
                case "en": return System.Globalization.CultureInfo.GetCultureInfo("en-US");
                case "es": return System.Globalization.CultureInfo.GetCultureInfo("es-ES");
                case "de": return System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                case "it": return System.Globalization.CultureInfo.GetCultureInfo("it-IT");
                case "pt": return System.Globalization.CultureInfo.GetCultureInfo("pt-PT");
                default: return System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            }
        }

        public static string DefaultName()
        {
            return Loc.F("Rapport Desktop App {0}.html", DateTime.Now.ToString("yyyy-MM-dd"));
        }

        public static void Write(string path, string html)
        {
            System.IO.File.WriteAllText(path, html, new UTF8Encoding(false));
        }

        public static void Open(string path)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("Ouverture du rapport : " + ex.Message); }
        }
    }
}
