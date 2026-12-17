using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DesktopApp
{
    /// <summary>A small Wispr-Flow-style floating bar at the bottom-centre of the screen: it shows the dictation
    /// state (ready / listening / transcribing / paused), lets you pause-resume, and opens the history of what
    /// was dictated. It is a top-most tool window that never takes focus, so it cannot steal the caret from the
    /// field you are dictating into.</summary>
    internal class VoiceBar : Window
    {
        const long WS_EX_NOACTIVATE = 0x08000000L;

        Border root, histHost;
        Ellipse dot;
        TextBlock statusText, pauseIcon;
        StackPanel histList;
        Action stateHandler, histHandler;
        bool pulsing, shot;

        public VoiceBar() : this(false) { }

        public VoiceBar(bool shotMode)
        {
            shot = shotMode;
            Title = "Dictée vocale";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = Ui.Text;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            Build();

            if (!shot)
            {
                stateHandler = delegate { try { Dispatcher.BeginInvoke(new Action(Refresh)); } catch { } };
                histHandler = delegate { try { Dispatcher.BeginInvoke(new Action(OnHistoryChanged)); } catch { } };
                VoiceEngine.OnState += stateHandler;
                VoiceEngine.OnHistory += histHandler;
                Closed += delegate
                {
                    VoiceEngine.OnState -= stateHandler;
                    VoiceEngine.OnHistory -= histHandler;
                };
                Loaded += delegate { Reposition(); Refresh(); };
                SizeChanged += delegate { Reposition(); };
            }
        }

        void Build()
        {
            histList = new StackPanel();
            var histScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 210,
                Content = histList
            };
            var histHead = new Grid { Margin = new Thickness(2, 0, 2, 8) };
            histHead.ColumnDefinitions.Add(new ColumnDefinition());
            histHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock ht = Ui.T("Historique de la dictée", 12.5, Ui.DimB, FontWeights.SemiBold);
            histHead.Children.Add(ht);
            FrameworkElement clear = IconBtn("", "Vider l'historique", delegate { VoiceEngine.ClearHistory(); });
            Grid.SetColumn(clear, 1);
            histHead.Children.Add(clear);
            var histInner = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
            histInner.Children.Add(histHead);
            histInner.Children.Add(histScroll);
            histHost = new Border
            {
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(6, 8, 6, 8),
                CornerRadius = new CornerRadius(12),
                Background = Ui.B(Ui.LightTheme ? Color.FromArgb(0x60, 0x00, 0x00, 0x00) : Color.FromArgb(0x30, 0x00, 0x00, 0x00)),
                Child = histInner,
                Visibility = Visibility.Collapsed,
                Width = 360
            };

            dot = new Ellipse { Width = 11, Height = 11, Fill = Ui.B(Ui.Teal), VerticalAlignment = VerticalAlignment.Center };
            statusText = Ui.T("Prêt · Ctrl + Alt", 13, Ui.ForeB, FontWeights.SemiBold);
            statusText.VerticalAlignment = VerticalAlignment.Center;
            statusText.Margin = new Thickness(10, 0, 0, 0);

            pauseIcon = new TextBlock { Text = "", FontFamily = Ui.Icons, FontSize = 15, Foreground = Ui.DimB, HorizontalAlignment = HorizontalAlignment.Center };
            FrameworkElement pauseBtn = WrapBtn(pauseIcon, "Pause / Reprendre", delegate
            {
                if (!VoiceEngine.Running) return;
                VoiceEngine.Paused = !VoiceEngine.Paused;
            });

            FrameworkElement histBtn = IconBtn("", "Historique", delegate { ToggleHistory(); });
            FrameworkElement hideBtn = IconBtn("", "Masquer la barre", delegate { HideRequested(); });

            var mic = new TextBlock { Text = "", FontFamily = Ui.Icons, FontSize = 15, Foreground = Ui.B(Ui.Teal), VerticalAlignment = VerticalAlignment.Center };

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(mic);
            var dotWrap = new Border { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = dot };
            row.Children.Add(dotWrap);
            row.Children.Add(statusText);
            var spacer = new Border { Width = 18 };
            row.Children.Add(spacer);
            row.Children.Add(pauseBtn);
            row.Children.Add(histBtn);
            row.Children.Add(hideBtn);

            var stack = new StackPanel();
            stack.Children.Add(histHost);
            stack.Children.Add(row);

            root = new Border
            {
                CornerRadius = new CornerRadius(20),
                Background = Ui.CardB,
                BorderBrush = Ui.CardEdgeB,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 9, 10, 9),
                Child = stack,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 24,
                    ShadowDepth = 3,
                    Opacity = 0.42,
                    Color = Colors.Black
                },
                Margin = new Thickness(18)
            };
            Content = root;
        }

        // A clickable icon "button" (no resource-style dependency, works on a no-activate window).
        FrameworkElement IconBtn(string glyph, string tip, Action onClick)
        {
            var t = new TextBlock { Text = glyph, FontFamily = Ui.Icons, FontSize = 15, Foreground = Ui.DimB, HorizontalAlignment = HorizontalAlignment.Center };
            return WrapBtn(t, tip, onClick);
        }

        FrameworkElement WrapBtn(TextBlock glyph, string tip, Action onClick)
        {
            var b = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(2, 0, 0, 0),
                Cursor = Cursors.Hand,
                ToolTip = Loc.S(tip),
                VerticalAlignment = VerticalAlignment.Center,
                Child = glyph
            };
            Action click = onClick;
            b.MouseEnter += delegate { b.Background = Ui.HoverB; glyph.Foreground = Ui.ForeB; };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; if (glyph != pauseIcon || !VoiceEngine.Paused) glyph.Foreground = Ui.DimB; };
            b.MouseLeftButtonUp += delegate { if (click != null) try { click(); } catch { } };
            return b;
        }

        void HideRequested()
        {
            try { if (!Services.ReadOnly && Services.Config != null) { Services.Config.VoiceBar = false; Services.Save(); } } catch { }
            if (Services.Manager != null) Services.Manager.HideVoiceBar();
            else { try { Close(); } catch { } }
        }

        void ToggleHistory()
        {
            bool show = histHost.Visibility != Visibility.Visible;
            if (show) RebuildHistory();
            histHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!shot) Dispatcher.BeginInvoke(new Action(Reposition));
        }

        void OnHistoryChanged()
        {
            if (histHost.Visibility == Visibility.Visible) RebuildHistory();
        }

        void RebuildHistory()
        {
            FillHistory(VoiceEngine.History());
        }

        void FillHistory(string[] items)
        {
            histList.Children.Clear();
            if (items == null || items.Length == 0)
            {
                histList.Children.Add(Ui.T("Rien encore. Maintiens Ctrl + Alt et parle.", 12, Ui.FaintB));
                return;
            }
            for (int i = items.Length - 1; i >= 0; i--)
            {
                string full = items[i];
                var line = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBlock tb = Ui.T(full, 12.5, Ui.DimB);
                tb.TextWrapping = TextWrapping.Wrap;
                tb.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(tb);
                string copyText = full;
                FrameworkElement copy = IconBtn("", "Copier", delegate { try { Clipboard.SetText(copyText); } catch { } });
                Grid.SetColumn(copy, 1);
                line.Children.Add(copy);
                histList.Children.Add(line);
            }
        }

        void Refresh()
        {
            bool running = VoiceEngine.Running;
            bool rec = VoiceEngine.IsRecording;
            bool paused = VoiceEngine.Paused;
            bool trans = VoiceEngine.Transcribing;
            Color c; string s;
            if (!running) { c = Ui.Gray; s = "Dictée désactivée"; }
            else if (paused) { c = Ui.Yellow; s = "En pause"; }
            else if (rec) { c = Ui.Red; s = "J'écoute…"; }
            else if (trans) { c = Ui.Teal; s = "Transcription…"; }
            else { c = Ui.Teal; s = "Prêt · Ctrl + Alt"; }
            dot.Fill = Ui.B(c);
            statusText.Text = Loc.S(s);
            pauseIcon.Text = paused ? "" : "";
            pauseIcon.Foreground = paused ? Ui.B(Ui.Yellow) : Ui.DimB;
            if (rec) StartPulse(); else StopPulse();
        }

        void StartPulse()
        {
            if (pulsing) return;
            pulsing = true;
            var a = new DoubleAnimation(1.0, 0.25, new Duration(TimeSpan.FromMilliseconds(600)));
            a.AutoReverse = true;
            a.RepeatBehavior = RepeatBehavior.Forever;
            dot.BeginAnimation(UIElement.OpacityProperty, a);
        }

        void StopPulse()
        {
            if (!pulsing) return;
            pulsing = false;
            dot.BeginAnimation(UIElement.OpacityProperty, null);
            dot.Opacity = 1.0;
        }

        void Reposition()
        {
            try
            {
                UpdateLayout();
                Rect wa = SystemParameters.WorkArea;
                Left = wa.Left + (wa.Width - ActualWidth) / 2;
                Top = wa.Bottom - ActualHeight - 12;
            }
            catch { }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
                ex = (ex | WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW;
                Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(ex));
            }
            catch { }
        }

        // ------------------------------------------------------------------ off-screen capture (verification)

        /// <summary>"DesktopApp.exe --voicebar-shot out.png [--state paused|history]" draws the bar off-screen
        /// into a picture and exits. Read-only, runs beside the real instance.</summary>
        public static int Shot(string[] args, string outPath)
        {
            Services.ReadOnly = true;
            try { Services.Config = AppConfig.Load(); } catch { }
            if (Array.IndexOf(args, "--light") >= 0 && Services.Config != null) Services.Config.LightTheme = true;
            Ui.ApplyTheme(Services.Config != null && Services.Config.LightTheme);

            string state = null;
            int si = Array.IndexOf(args, "--state");
            if (si >= 0 && si + 1 < args.Length) state = args[si + 1];

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var bar = new VoiceBar(true);
            bar.WindowStartupLocation = WindowStartupLocation.Manual;
            bar.Left = -30000; bar.Top = 60; bar.ShowActivated = false; bar.ShowInTaskbar = false;
            bar.Show();

            string[] sample = new string[]
            {
                Loc.S("Bonjour, ceci est un test de la dictée vocale locale."),
                Loc.S("La barre flottante remplace Wispr Flow et fonctionne hors ligne."),
                Loc.S("Maintiens Ctrl plus Alt pour parler, relâche pour insérer le texte.")
            };
            bar.dot.Fill = Ui.B(state == "paused" ? Ui.Yellow : Ui.Teal);
            bar.statusText.Text = Loc.S(state == "paused" ? "En pause" : "Prêt · Ctrl + Alt");
            if (state == "history" || state == null) { bar.FillHistory(sample); bar.histHost.Visibility = Visibility.Visible; }

            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += delegate
            {
                timer.Stop();
                try { bar.RenderPng(outPath); }
                catch (Exception ex) { try { System.IO.File.WriteAllText(outPath + ".err.txt", ex.ToString()); } catch { } }
                try { app.Shutdown(); } catch { }
            };
            timer.Start();
            app.Run();
            return 0;
        }

        public void RenderPng(string path)
        {
            UpdateLayout();
            double s = 1.5;
            int w = (int)Math.Ceiling(root.ActualWidth * s);
            int h = (int)Math.Ceiling(root.ActualHeight * s);
            if (w < 2 || h < 2) { w = 600; h = 120; }
            var rtb = new RenderTargetBitmap(w, h, 96 * s, 96 * s, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Create))
                enc.Save(fs);
        }
    }
}
