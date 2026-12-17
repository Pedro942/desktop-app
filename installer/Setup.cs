// Desktop App - programme d'installation autonome (per-user, sans droits admin).
// Compilé avec csc.exe (.NET Framework 4.x), même chaîne d'outils que l'app.
// L'exécutable DesktopApp.exe (déjà signé) est embarqué comme ressource "payload.exe".
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace DesktopAppSetup
{
    static class Info
    {
        public const string AppName = "Desktop App";
        public const string Version = "3.5.0";
        public const string Publisher = "Desktop App";
        public const string ExeName = "DesktopApp.exe";
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        public const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Desktop App"); }
        }
    }

    static class Palette
    {
        public static readonly Brush Bg = Frz("#FF0F1319");
        public static readonly Brush Panel = Frz("#FF161B22");
        public static readonly Brush PanelHi = Frz("#FF1C2431");
        public static readonly Brush Stroke = Frz("#26FFFFFF");
        public static readonly Brush Text = Frz("#FFE6EDF3");
        public static readonly Brush Muted = Frz("#FF8B949E");
        public static readonly Brush Accent = Frz("#FF35C7E0");
        public static readonly Brush AccentHi = Frz("#FF5AD7EC");
        public static readonly Brush OnAccent = Frz("#FF04222B");
        static Brush Frz(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b; }
    }

    // ------------------------------------------------------------- moteur (sans UI)
    static class Engine
    {
        public static bool Test = false;
        static string RunValue { get { return Test ? "Desktop App (test)" : "Desktop App"; } }
        static string LnkName { get { return Test ? "Desktop App (test)" : "Desktop App"; } }
        static string UninstKey { get { return Info.UninstallRoot + (Test ? "DesktopApp_Test" : "DesktopApp"); } }

        public static void FileLog(string dir, string msg)
        {
            try { Directory.CreateDirectory(dir); File.AppendAllText(Path.Combine(dir, "install.log"), DateTime.Now.ToString("s") + "  " + msg + Environment.NewLine); }
            catch { }
        }

        static void WritePayload(string destExe)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream("payload.exe"))
            {
                if (s == null) throw new Exception("Charge utile (payload.exe) introuvable dans le programme d'installation.");
                using (var f = File.Create(destExe)) { s.CopyTo(f); }
            }
        }

        static void CreateShortcut(string lnkPath, string target, string workdir, string desc)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic sc = shell.CreateShortcut(lnkPath);
            sc.TargetPath = target;
            sc.WorkingDirectory = workdir;
            sc.IconLocation = target + ",0";
            sc.Description = desc;
            sc.Save();
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        static void TryQuit(string exePath)
        {
            try
            {
                if (!AnyRunning(exePath)) return;
                try { var psi = new ProcessStartInfo(exePath, "--quit"); psi.UseShellExecute = false; psi.CreateNoWindow = true; Process.Start(psi); }
                catch { }
                var deadline = DateTime.Now.AddSeconds(6);
                while (DateTime.Now < deadline) { if (!AnyRunning(exePath)) break; Thread.Sleep(200); }
            }
            catch { }
        }

        static bool AnyRunning(string exePath)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("DesktopApp"))
                {
                    string mp = null;
                    try { mp = p.MainModule != null ? p.MainModule.FileName : null; }
                    catch { }
                    if (mp != null && string.Equals(mp, exePath, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        static void SetAutostart(string exePath, bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Info.RunKey))
            {
                if (k != null)
                {
                    if (on) k.SetValue(RunValue, "\"" + exePath + "\" --background");
                    else { try { k.DeleteValue(RunValue, false); } catch { } }
                }
            }
            // Windows n'exécute une entrée de démarrage que si StartupApproved la marque "activée".
            using (var a = Registry.CurrentUser.CreateSubKey(Info.ApprovedKey))
            {
                if (a != null)
                {
                    if (on) a.SetValue(RunValue, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                    else { try { a.DeleteValue(RunValue, false); } catch { } }
                }
            }
        }

        static void WriteUninstallInfo(string dir, string exePath, string uninstExe)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(UninstKey))
            {
                if (k == null) return;
                k.SetValue("DisplayName", Info.AppName + (Test ? " (test)" : ""));
                k.SetValue("DisplayVersion", Info.Version);
                k.SetValue("Publisher", Info.Publisher);
                k.SetValue("DisplayIcon", exePath);
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + uninstExe + "\" --uninstall" + (Test ? " /test" : ""));
                k.SetValue("QuietUninstallString", "\"" + uninstExe + "\" --uninstall /silent" + (Test ? " /test" : ""));
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                try { k.SetValue("EstimatedSize", (int)(new FileInfo(exePath).Length / 1024), RegistryValueKind.DWord); }
                catch { }
            }
        }

        public static void Install(string dir, bool desktop, bool autostart, bool launch, bool writeReg, bool writeLnk, Action<string> log)
        {
            log("Préparation…");
            Directory.CreateDirectory(dir);
            string exePath = Path.Combine(dir, Info.ExeName);
            if (File.Exists(exePath)) { log("Fermeture de l'ancienne version…"); TryQuit(exePath); }

            log("Copie des fichiers…");
            WritePayload(exePath);
            string uninst = Path.Combine(dir, "uninstall.exe");
            try { File.Copy(Assembly.GetExecutingAssembly().Location, uninst, true); } catch (Exception ex) { log("Désinstalleur : " + ex.Message); }

            if (writeLnk)
            {
                log("Création des raccourcis…");
                try { CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LnkName + ".lnk"), exePath, dir, Info.AppName); }
                catch (Exception ex) { log("Raccourci menu Démarrer : " + ex.Message); }
                if (desktop)
                {
                    try { CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LnkName + ".lnk"), exePath, dir, Info.AppName); }
                    catch (Exception ex) { log("Raccourci bureau : " + ex.Message); }
                }
            }

            if (writeReg)
            {
                log("Enregistrement…");
                SetAutostart(exePath, autostart);
                WriteUninstallInfo(dir, exePath, uninst);
            }

            FileLog(dir, "Installé  autostart=" + autostart + " desktop=" + desktop + " reg=" + writeReg + " lnk=" + writeLnk + " test=" + Test);
            log("Terminé.");

            if (launch)
            {
                try { var psi = new ProcessStartInfo(exePath); psi.UseShellExecute = true; psi.WorkingDirectory = dir; Process.Start(psi); }
                catch (Exception ex) { log("Lancement : " + ex.Message); }
            }
        }

        public static void Uninstall(Action<string> log)
        {
            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string exePath = Path.Combine(dir, Info.ExeName);

            log("Fermeture de Desktop App…");
            TryQuit(exePath);

            log("Suppression des raccourcis…");
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LnkName + ".lnk"));
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LnkName + ".lnk"));

            log("Nettoyage du registre…");
            using (var k = Registry.CurrentUser.OpenSubKey(Info.RunKey, true)) { if (k != null) { try { k.DeleteValue(RunValue, false); } catch { } } }
            using (var a = Registry.CurrentUser.OpenSubKey(Info.ApprovedKey, true)) { if (a != null) { try { a.DeleteValue(RunValue, false); } catch { } } }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstKey, false); } catch { }

            log("Finalisation…");
            SelfDeleteDir(dir);
        }

        static void SelfDeleteDir(string dir)
        {
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + dir + "\"");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------- fenêtre
    enum Mode { Install, Uninstall }

    class CheckRow : Border
    {
        public bool IsChecked;
        readonly Border box; readonly TextBlock glyph;
        public CheckRow(string label, string sub, bool init)
        {
            IsChecked = init;
            Background = Palette.Panel; CornerRadius = new CornerRadius(10);
            BorderBrush = Palette.Stroke; BorderThickness = new Thickness(1);
            Padding = new Thickness(13, 11, 13, 11); Margin = new Thickness(0, 0, 0, 9);
            Cursor = Cursors.Hand;
            var dp = new DockPanel();
            box = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1.4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 13, 0) };
            glyph = new TextBlock { Text = "✓", FontSize = 14, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            box.Child = glyph;
            DockPanel.SetDock(box, Dock.Left);
            dp.Children.Add(box);
            var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tx.Children.Add(new TextBlock { Text = label, Foreground = Palette.Text, FontSize = 13.5 });
            if (!string.IsNullOrEmpty(sub)) tx.Children.Add(new TextBlock { Text = sub, Foreground = Palette.Muted, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
            dp.Children.Add(tx);
            Child = dp;
            MouseEnter += delegate { if (!IsChecked) box.BorderBrush = Palette.Text; };
            MouseLeave += delegate { if (!IsChecked) box.BorderBrush = Palette.Muted; };
            MouseLeftButtonUp += delegate { IsChecked = !IsChecked; Paint(); };
            Paint();
        }
        void Paint()
        {
            if (IsChecked) { box.Background = Palette.Accent; box.BorderBrush = Palette.Accent; glyph.Foreground = Palette.OnAccent; glyph.Visibility = Visibility.Visible; }
            else { box.Background = Brushes.Transparent; box.BorderBrush = Palette.Muted; glyph.Visibility = Visibility.Hidden; }
        }
    }

    class SetupWindow : Window
    {
        readonly Mode mode;
        Grid content;
        TextBlock status;
        CheckRow rDesktop, rAuto, rLaunch;
        string installDir;

        public SetupWindow(Mode m)
        {
            mode = m;
            installDir = Info.DefaultDir;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = 580; SizeToContent = SizeToContent.Height; Title = "Installation de Desktop App";
            ShowInTaskbar = true;
            TryIcon();

            var shadow = new Border
            {
                Margin = new Thickness(18),
                CornerRadius = new CornerRadius(14),
                Background = Palette.Bg,
                BorderBrush = Palette.Stroke,
                BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black }
            };
            var root = new Grid { Margin = new Thickness(0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // titlebar
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // body
            shadow.Child = root;

            root.Children.Add(BuildTitleBar());
            content = new Grid { Margin = new Thickness(26, 6, 26, 24) };
            Grid.SetRow(content, 1);
            root.Children.Add(content);

            if (mode == Mode.Install) BuildInstallPane();
            else BuildUninstallConfirmPane();

            Content = shadow;
            KeyDown += delegate (object s, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); };
        }

        void TryIcon()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                {
                    if (s != null) Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                }
            }
            catch { }
        }

        UIElement BuildTitleBar()
        {
            var bar = new Grid { Margin = new Thickness(18, 16, 14, 0) };
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new TextBlock { Text = "Desktop App", Foreground = Palette.Muted, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(left);
            var close = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            close.Child = new TextBlock { Text = "✕", Foreground = Palette.Muted, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            close.MouseEnter += delegate { close.Background = Palette.PanelHi; };
            close.MouseLeave += delegate { close.Background = Brushes.Transparent; };
            close.MouseLeftButtonUp += delegate { Close(); };
            Grid.SetColumn(close, 1);
            bar.Children.Add(close);
            bar.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };
            return bar;
        }

        TextBlock Head(string t) { return new TextBlock { Text = t, Foreground = Palette.Text, FontSize = 21, FontWeight = FontWeights.Bold }; }
        TextBlock Sub(string t) { return new TextBlock { Text = t, Foreground = Palette.Muted, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap }; }

        void BuildInstallPane()
        {
            content.Children.Clear();
            var sp = new StackPanel();
            sp.Children.Add(Head("Installer Desktop App"));
            sp.Children.Add(Sub("Version " + Info.Version + "  ·  installation personnelle, sans droits administrateur."));

            // chemin
            var pathBox = new Border { Background = Palette.Panel, CornerRadius = new CornerRadius(10), BorderBrush = Palette.Stroke, BorderThickness = new Thickness(1), Padding = new Thickness(13, 10, 13, 10), Margin = new Thickness(0, 18, 0, 16) };
            var pg = new StackPanel();
            pg.Children.Add(new TextBlock { Text = "DOSSIER D'INSTALLATION", Foreground = Palette.Muted, FontSize = 10.5, FontWeight = FontWeights.SemiBold });
            pg.Children.Add(new TextBlock { Text = installDir, Foreground = Palette.Text, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            pathBox.Child = pg;
            sp.Children.Add(pathBox);

            rDesktop = new CheckRow("Créer un raccourci sur le bureau", null, true);
            rAuto = new CheckRow("Lancer au démarrage de Windows", "Les casiers s'affichent automatiquement à l'ouverture de session.", true);
            rLaunch = new CheckRow("Lancer Desktop App après l'installation", null, true);
            sp.Children.Add(rDesktop);
            sp.Children.Add(rAuto);
            sp.Children.Add(rLaunch);

            var footer = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition());
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            status = new TextBlock { Text = "", Foreground = Palette.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            footer.Children.Add(status);
            var btn = MakeButton("Installer", true, delegate { RunInstall(); });
            Grid.SetColumn(btn, 1);
            footer.Children.Add(btn);
            sp.Children.Add(footer);

            content.Children.Add(sp);
        }

        void BuildUninstallConfirmPane()
        {
            content.Children.Clear();
            var sp = new StackPanel();
            sp.Children.Add(Head("Désinstaller Desktop App"));
            sp.Children.Add(Sub("Les casiers, la fenêtre de gestion et le démarrage automatique seront retirés. Votre configuration (%AppData%\\Desktop App) n'est pas supprimée."));
            var footer = new Grid { Margin = new Thickness(0, 22, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition());
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            status = new TextBlock { Text = "", Foreground = Palette.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            footer.Children.Add(status);
            var cancel = MakeButton("Annuler", false, delegate { Close(); });
            cancel.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(cancel, 1);
            footer.Children.Add(cancel);
            var btn = MakeButton("Désinstaller", true, delegate { RunUninstall(); });
            Grid.SetColumn(btn, 2);
            footer.Children.Add(btn);
            sp.Children.Add(footer);
            content.Children.Add(sp);
        }

        void RunInstall()
        {
            bool desktop = rDesktop.IsChecked, auto = rAuto.IsChecked, launch = rLaunch.IsChecked;
            SetBusy("Installation en cours…");
            var t = new Thread(delegate ()
            {
                string err = null;
                try { Engine.Install(installDir, desktop, auto, launch, true, true, delegate (string m) { Say(m); }); }
                catch (Exception ex) { err = ex.Message; }
                Dispatcher.Invoke((Action)delegate { if (err == null) Done("Installation terminée", "Desktop App est installé dans " + installDir + "."); else Fail(err); });
            });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        void RunUninstall()
        {
            SetBusy("Désinstallation…");
            var t = new Thread(delegate ()
            {
                string err = null;
                try { Engine.Uninstall(delegate (string m) { Say(m); }); }
                catch (Exception ex) { err = ex.Message; }
                Dispatcher.Invoke((Action)delegate { if (err == null) Done("Désinstallé", "Desktop App a été retiré de cet ordinateur."); else Fail(err); });
            });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        void SetBusy(string s) { content.IsEnabled = false; if (status != null) status.Text = s; }
        void Say(string s) { try { Dispatcher.Invoke((Action)delegate { if (status != null) status.Text = s; }); } catch { } }
        void Fail(string s) { content.IsEnabled = true; if (status != null) { status.Text = "Échec : " + s; status.Foreground = Palette.AccentHi; } }

        void Done(string title, string detail)
        {
            content.Children.Clear();
            content.IsEnabled = true;
            var sp = new StackPanel();
            var badge = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = Palette.Accent, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
            badge.Child = new TextBlock { Text = "✓", FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Palette.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(badge);
            sp.Children.Add(Head(title));
            sp.Children.Add(Sub(detail));
            var footer = new Grid { Margin = new Thickness(0, 22, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition());
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var btn = MakeButton("Fermer", true, delegate { Close(); });
            Grid.SetColumn(btn, 1);
            footer.Children.Add(btn);
            sp.Children.Add(footer);
            content.Children.Add(sp);
        }

        static Border MakeButton(string text, bool primary, Action onClick)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(22, 10, 22, 10),
                Cursor = Cursors.Hand,
                Background = primary ? Palette.Accent : Palette.Panel,
                BorderBrush = Palette.Stroke,
                BorderThickness = new Thickness(primary ? 0 : 1)
            };
            b.Child = new TextBlock { Text = text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = primary ? Palette.OnAccent : Palette.Text, HorizontalAlignment = HorizontalAlignment.Center };
            b.MouseEnter += delegate { b.Background = primary ? Palette.AccentHi : Palette.PanelHi; };
            b.MouseLeave += delegate { b.Background = primary ? Palette.Accent : Palette.Panel; };
            b.MouseLeftButtonUp += delegate { onClick(); };
            return b;
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] argv)
        {
            bool silent = false, uninstall = false, test = false;
            bool noAuto = false, noDesktop = false, noLaunch = false, noReg = false, noLnk = false;
            string dir = Info.DefaultDir;

            foreach (var raw in argv)
            {
                string a = raw.TrimStart('-', '/').ToLowerInvariant();
                if (a == "silent" || a == "verysilent" || a == "s") silent = true;
                else if (a == "uninstall") uninstall = true;
                else if (a == "test") test = true;
                else if (a == "noautostart") noAuto = true;
                else if (a == "nodesktop") noDesktop = true;
                else if (a == "nolaunch") noLaunch = true;
                else if (a == "noreg") noReg = true;
                else if (a == "nolnk") noLnk = true;
                else if (a.StartsWith("dir=")) dir = raw.Substring(raw.IndexOf('=') + 1).Trim('"');
            }

            Engine.Test = test;

            if (silent)
            {
                try
                {
                    if (uninstall) Engine.Uninstall(delegate { });
                    else Engine.Install(dir, !noDesktop, !noAuto, !noLaunch, !noReg, !noLnk, delegate { });
                    return 0;
                }
                catch (Exception ex) { Engine.FileLog(dir, "ERREUR " + ex.Message); return 1; }
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Run(new SetupWindow(uninstall ? Mode.Uninstall : Mode.Install));
            return 0;
        }
    }
}
