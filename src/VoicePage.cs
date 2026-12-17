using System;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopApp
{
    /// <summary>"Dictée vocale": a local Wispr Flow replacement. Hold Ctrl + Alt to talk; whisper.cpp
    /// transcribes on this PC (FR/EN) and types the text into the focused field.</summary>
    internal class VoicePage : HubPage
    {
        public override string Key { get { return "voix"; } }
        public override string Title { get { return "Dictée vocale"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Teal; } }

        StackPanel statusHost, installHost, langHost;
        TextBlock voiceStatus, installStatus;
        bool installing;
        string pendingModel;

        public override FrameworkElement Build()
        {
            var col = new StackPanel();

            statusHost = new StackPanel();
            col.Children.Add(Ui.Card(statusHost));

            installHost = new StackPanel();
            col.Children.Add(Ui.Card(installHost));

            langHost = new StackPanel();
            col.Children.Add(Ui.Card(langHost));

            col.Children.Add(TestCard());

            TextBlock st;
            var frame = Frame("Dictée locale FR/EN pour remplacer Wispr Flow — maintiens Ctrl + Alt et parle.", out st, null, Ui.Scroll(col));
            View = frame;
            return frame;
        }

        public override void Shown()
        {
            VoiceEngine.OnStatus = delegate(string s)
            {
                var disp = Application.Current != null ? Application.Current.Dispatcher : null;
                if (disp != null) disp.BeginInvoke(new Action(delegate { if (voiceStatus != null) voiceStatus.Text = s; }));
            };
            if (string.IsNullOrEmpty(pendingModel)) pendingModel = VoiceEngine.Model;
            RenderAll();
        }

        public override void Hidden() { VoiceEngine.OnStatus = null; }

        public override string Report()
        {
            AppConfig c = Services.Config;
            var sb = new StringBuilder();
            sb.Append("Dictée vocale — ").Append(VoiceEngine.Installed ? "moteur installé" : "moteur non installé");
            sb.Append(c != null && c.VoiceEnabled ? ", activée" : ", désactivée");
            sb.Append(". Raccourci Ctrl+Alt maintenu. Modèle ").Append(VoiceEngine.Model).Append(", langue ").Append(VoiceEngine.Language).Append(".");
            return sb.ToString();
        }

        void RenderAll() { RenderStatus(); RenderInstall(); RenderLang(); }

        // ---------------------------------------------------------------- status

        void RenderStatus()
        {
            if (statusHost == null) return;
            statusHost.Children.Clear();
            AppConfig c = Services.Config; if (c == null) return;
            bool installed = VoiceEngine.Installed;
            bool on = c.VoiceEnabled && installed;

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(Ui.Badge("", on ? Ui.Green : (installed ? Ui.Yellow : Ui.Gray), 30));
            var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            string state = !installed ? "Moteur à installer" : (on ? "Dictée active" : "Dictée désactivée");
            titles.Children.Add(Ui.T(state, 15, Ui.ForeB, FontWeights.SemiBold));
            titles.Children.Add(Ui.T(Loc.F("Raccourci : Ctrl + Alt (gauche) maintenu  ·  Modèle : {0}  ·  Langue : {1}", VoiceEngine.Model, LangLabel(VoiceEngine.Language)), 12, Ui.DimB));
            left.Children.Add(titles);
            row.Children.Add(left);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (installed)
            {
                if (on) btns.Children.Add(Ui.Ghost("", "Désactiver", delegate { ToggleEnable(false); }));
                else btns.Children.Add(Ui.Primary("", "Activer la dictée", delegate { ToggleEnable(true); }));
                if (on)
                {
                    var bar = Ui.Ghost("", c.VoiceBar ? "Masquer la barre" : "Afficher la barre", delegate { ToggleBar(); });
                    bar.Margin = new Thickness(8, 0, 0, 0);
                    btns.Children.Add(bar);
                }
            }
            Grid.SetColumn(btns, 1);
            row.Children.Add(btns);
            statusHost.Children.Add(row);

            voiceStatus = Ui.T("", 13, Ui.B(Ui.Teal), FontWeights.SemiBold);
            voiceStatus.Margin = new Thickness(42, 10, 0, 0);
            statusHost.Children.Add(voiceStatus);
        }

        // ---------------------------------------------------------------- install

        void RenderInstall()
        {
            if (installHost == null) return;
            installHost.Children.Clear();
            bool installed = VoiceEngine.Installed;

            installHost.Children.Add(Ui.H2(installed ? "Moteur" : "Installer le moteur vocal"));
            installHost.Children.Add(Ui.T("Moteur open-source whisper.cpp + un modèle (Hugging Face), téléchargés une fois et exécutés 100 % sur ton PC — rien ne part en ligne.", 12, Ui.DimB));

            // model choice
            var models = new WrapPanel { Margin = new Thickness(0, 12, 0, 4) };
            AddModel(models, "base", "Base — ~142 Mo · rapide");
            AddModel(models, "small", "Small — ~466 Mo · plus précis");
            installHost.Children.Add(models);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            string label = installing ? "Installation en cours…" : (installed && pendingModel == VoiceEngine.Model ? "Réinstaller le moteur" : "Installer le moteur");
            var inst = Ui.Primary("", label, delegate { DoInstall(); });
            inst.IsEnabled = !installing;
            actions.Children.Add(inst);
            if (installed && !installing)
            {
                var rm = Ui.Ghost("", "Supprimer le moteur", delegate { DoRemove(); }); rm.Margin = new Thickness(8, 0, 0, 0);
                actions.Children.Add(rm);
            }
            installHost.Children.Add(actions);

            installStatus = Ui.T(installed ? Loc.F("✓ Moteur installé (modèle {0}).", VoiceEngine.Model) : "", 12.5, installed ? Ui.B(Ui.Green) : Ui.DimB);
            installStatus.Margin = new Thickness(0, 10, 0, 0);
            installHost.Children.Add(installStatus);
        }

        void AddModel(WrapPanel host, string key, string label)
        {
            string kk = key;
            bool sel = string.Equals(pendingModel, key, StringComparison.OrdinalIgnoreCase);
            var b = Ui.Mini(label, delegate { pendingModel = kk; RenderInstall(); });
            b.Margin = new Thickness(0, 0, 8, 0);
            if (sel) { b.FontWeight = FontWeights.SemiBold; b.BorderBrush = Ui.B(Ui.Teal); }
            host.Children.Add(b);
        }

        void DoInstall()
        {
            if (Services.ReadOnly || installing) return;
            if (string.IsNullOrEmpty(pendingModel)) pendingModel = "base";
            installing = true;
            RenderInstall();
            SetProgress(0, Loc.S("Préparation…"));
            string m = pendingModel;
            var box = new string[1];
            Ui.Run<bool>(delegate
            {
                string err;
                bool ok = VoiceEngine.Install(m, delegate(double f, string msg)
                {
                    var disp = Application.Current != null ? Application.Current.Dispatcher : null;
                    if (disp != null) disp.BeginInvoke(new Action(delegate { SetProgress(f, msg); }));
                }, out err);
                box[0] = err;
                return ok;
            },
            delegate(bool ok)
            {
                installing = false;
                if (ok) SetProgress(1, Loc.S("Installé."));
                else SetProgress(0, Loc.S("Échec : ") + (box[0] == null ? Loc.S("inconnu") : box[0]));
                RenderAll();
            });
        }

        void SetProgress(double frac, string msg)
        {
            if (installStatus == null) return;
            int pct = (int)Math.Round(frac * 100);
            installStatus.Text = (frac > 0 && frac < 1 ? pct + " %  —  " : "") + msg;
            installStatus.Foreground = Ui.B(Ui.Teal);
        }

        void DoRemove()
        {
            if (Services.ReadOnly) return;
            VoiceEngine.Remove();
            pendingModel = VoiceEngine.Model;
            RenderAll();
        }

        // ---------------------------------------------------------------- language

        void RenderLang()
        {
            if (langHost == null) return;
            langHost.Children.Clear();
            langHost.Children.Add(Ui.H2("Langue"));
            langHost.Children.Add(Ui.T("« Auto » détecte le français ou l'anglais tout seul. Fixe la langue si tu dictes toujours dans la même.", 12, Ui.DimB));
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            AddLang(row, "auto", "Auto (FR/EN)");
            AddLang(row, "fr", "Français");
            AddLang(row, "en", "English");
            langHost.Children.Add(row);
        }

        void AddLang(WrapPanel host, string key, string label)
        {
            string kk = key;
            bool sel = string.Equals(VoiceEngine.Language, key, StringComparison.OrdinalIgnoreCase);
            var b = Ui.Mini(label, delegate { SetLang(kk); });
            b.Margin = new Thickness(0, 0, 8, 0);
            if (sel) { b.FontWeight = FontWeights.SemiBold; b.BorderBrush = Ui.B(Ui.Teal); }
            host.Children.Add(b);
        }

        void SetLang(string l)
        {
            if (Services.ReadOnly) return;
            AppConfig c = Services.Config; if (c == null) return;
            c.VoiceLanguage = l;
            Services.Save();
            RenderStatus();
            RenderLang();
        }

        // ---------------------------------------------------------------- test zone

        Border TestCard()
        {
            var col = new StackPanel();
            col.Children.Add(Ui.H2("Tester"));
            col.Children.Add(Ui.T("Clique dans la zone ci-dessous, maintiens Ctrl + Alt et parle : le texte s'écrit ici.", 12, Ui.DimB));
            var tb = new TextBox
            {
                Margin = new Thickness(0, 10, 0, 0),
                MinHeight = 90,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Ui.B(Color.FromArgb(0x50, 0x0A, 0x0B, 0x10)),
                Foreground = Ui.ForeB,
                CaretBrush = Ui.ForeB,
                BorderBrush = Ui.LineB,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                FontSize = 13
            };
            col.Children.Add(tb);
            return Ui.Card(col);
        }

        // ---------------------------------------------------------------- actions / helpers

        void ToggleEnable(bool on)
        {
            if (Services.ReadOnly) return;
            AppConfig c = Services.Config; if (c == null) return;
            if (on && !VoiceEngine.Installed) return;
            c.VoiceEnabled = on;
            if (on) c.VoiceBar = true; // bring the floating bar back when dictation is switched on
            Services.Save();
            if (on) VoiceEngine.Enable(); else VoiceEngine.Disable();
            if (Services.Manager != null) { if (on) Services.Manager.ShowVoiceBar(); else Services.Manager.HideVoiceBar(); }
            RenderStatus();
        }

        void ToggleBar()
        {
            if (Services.ReadOnly) return;
            AppConfig c = Services.Config; if (c == null) return;
            c.VoiceBar = !c.VoiceBar;
            Services.Save();
            if (Services.Manager != null) { if (c.VoiceBar) Services.Manager.ShowVoiceBar(); else Services.Manager.HideVoiceBar(); }
            RenderStatus();
        }

        static string LangLabel(string l)
        {
            if (string.Equals(l, "fr", StringComparison.OrdinalIgnoreCase)) return Loc.S("Français");
            if (string.Equals(l, "en", StringComparison.OrdinalIgnoreCase)) return Loc.S("English");
            return "Auto";
        }
    }
}
