using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopApp
{
    /// <summary>Building blocks of the main window, in the colours of the desktop boxes (dark glass, one soft accent per topic).</summary>
    internal static class Ui
    {
        // The hub palette. Swappable at runtime by ApplyTheme (dark default / light). The desktop boxes keep their own per-box colours.
        public static Color Fore, Ink, Blue, Green, Yellow, Orange, Red, Teal, Violet, Pink, Cyan, Gray;

        public static Brush ForeB, DimB, FaintB, LineB, HoverB, InkB, WindowB, SideB, CardB, CardEdgeB, FieldB;

        public static bool LightTheme;

        /// <summary>The active accent palette name; remaps Ui.Blue in ApplyTheme. Set at startup from config.</summary>
        public static string AccentName = "bleu";
        static readonly string[] AccentList = { "bleu", "cyan", "emeraude", "ambre", "amethyste", "rose" };
        /// <summary>The accent palettes offered in the settings tab, default first.</summary>
        public static string[] Accents { get { return AccentList; } }
        public static bool IsAccent(string name) { return !string.IsNullOrEmpty(name) && Array.IndexOf(AccentList, name) >= 0; }

        /// <summary>The accent colour (what Ui.Blue becomes) for a palette name, in its dark or light variant.</summary>
        public static Color AccentColor(string name, bool light)
        {
            switch (name)
            {
                case "cyan":      return light ? Color.FromRgb(0x0E, 0x8E, 0x9E) : Color.FromRgb(0x5A, 0xD1, 0xD8);
                case "emeraude":  return light ? Color.FromRgb(0x1E, 0x9E, 0x5A) : Color.FromRgb(0x6F, 0xDC, 0x9C);
                case "ambre":     return light ? Color.FromRgb(0xB8, 0x78, 0x0E) : Color.FromRgb(0xFF, 0xC8, 0x57);
                case "amethyste": return light ? Color.FromRgb(0x73, 0x48, 0xCC) : Color.FromRgb(0xC3, 0x9B, 0xFF);
                case "rose":      return light ? Color.FromRgb(0xCF, 0x4F, 0x87) : Color.FromRgb(0xFF, 0x8F, 0xB8);
                default:          return light ? Color.FromRgb(0x2F, 0x6A, 0xD6) : Color.FromRgb(0x7F, 0xB0, 0xFF);
            }
        }

        static Ui() { ApplyTheme(false); }

        /// <summary>Repaints the whole hub palette in the dark default or a light theme. Call before any hub window is built; a live switch rebuilds the window and reloads the Theme dictionary.</summary>
        public static void ApplyTheme(bool light)
        {
            LightTheme = light;
            if (light)
            {
                Fore = Color.FromRgb(0x1B, 0x1D, 0x24); Ink = Color.FromRgb(0xEE, 0xF0, 0xF4);
                Blue = Color.FromRgb(0x2F, 0x6A, 0xD6); Green = Color.FromRgb(0x1E, 0x9E, 0x5A);
                Yellow = Color.FromRgb(0xB8, 0x7A, 0x0E); Orange = Color.FromRgb(0xCE, 0x6B, 0x22);
                Red = Color.FromRgb(0xD3, 0x3F, 0x3F); Teal = Color.FromRgb(0x14, 0x9E, 0x92);
                Violet = Color.FromRgb(0x73, 0x48, 0xCC); Pink = Color.FromRgb(0xCF, 0x4F, 0x87);
                Cyan = Color.FromRgb(0x12, 0x8E, 0x9E); Gray = Color.FromRgb(0x5B, 0x61, 0x72);
                WindowB = Gradient(Color.FromRgb(0xF7, 0xF8, 0xFB), Color.FromRgb(0xEA, 0xEC, 0xF1));
                SideB = B(Color.FromRgb(0xFF, 0xFF, 0xFF), 0xC8);
                CardB = Gradient(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), Color.FromArgb(0xFF, 0xF3, 0xF5, 0xF9));
                CardEdgeB = Gradient(Color.FromArgb(0x24, 0x1B, 0x1D, 0x24), Color.FromArgb(0x08, 0x1B, 0x1D, 0x24));
                LineB = B(Fore, 0x22); HoverB = B(Fore, 0x0C);
                FieldB = B(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));
            }
            else
            {
                Fore = Color.FromRgb(0xF4, 0xF4, 0xF7); Ink = Color.FromRgb(0x0E, 0x10, 0x16);
                Blue = Color.FromRgb(0x7F, 0xB0, 0xFF); Green = Color.FromRgb(0x7E, 0xE0, 0xA1);
                Yellow = Color.FromRgb(0xFF, 0xC8, 0x57); Orange = Color.FromRgb(0xFF, 0xA2, 0x6B);
                Red = Color.FromRgb(0xFF, 0x7F, 0x7F); Teal = Color.FromRgb(0x63, 0xD2, 0xC6);
                Violet = Color.FromRgb(0xC3, 0x9B, 0xFF); Pink = Color.FromRgb(0xFF, 0x8F, 0xB8);
                Cyan = Color.FromRgb(0x5A, 0xD1, 0xD8); Gray = Color.FromRgb(0xB8, 0xBD, 0xC9);
                WindowB = Gradient(Color.FromRgb(0x1D, 0x1F, 0x27), Color.FromRgb(0x14, 0x15, 0x1A));
                SideB = B(Color.FromRgb(0x10, 0x11, 0x15), 0xB0);
                CardB = Gradient(Color.FromArgb(0xFF, 0x2B, 0x2E, 0x3A), Color.FromArgb(0xFF, 0x21, 0x23, 0x2C));
                CardEdgeB = Gradient(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
                LineB = B(Fore, 0x1A); HoverB = B(Fore, 0x10);
                FieldB = B(Color.FromArgb(0x50, 0x0A, 0x0B, 0x10));
            }
            Blue = AccentColor(AccentName, light); // the one soft accent, swappable from the settings tab
            ForeB = B(Fore); DimB = B(Fore, 0x9A); FaintB = B(Fore, 0x5E); InkB = B(Ink);
        }

        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily Text = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");

        public static Brush B(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static Brush B(Color c, byte alpha)
        {
            return B(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        static Brush Gradient(Color top, Color bottom)
        {
            var g = new LinearGradientBrush(top, bottom, 90);
            g.Freeze();
            return g;
        }

        public static TextBlock T(string text, double size, Brush brush)
        {
            return new TextBlock { Text = Loc.S(text), FontSize = size, Foreground = brush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        }

        public static TextBlock T(string text, double size, Brush brush, FontWeight weight)
        {
            TextBlock t = T(text, size, brush);
            t.FontWeight = weight;
            return t;
        }

        /// <summary>Text that wraps (descriptions, notes).</summary>
        public static TextBlock Para(string text, double size, Brush brush)
        {
            return new TextBlock { Text = Loc.S(text), FontSize = size, Foreground = brush, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.45 };
        }

        public static TextBlock Icon(string glyph, double size, Brush brush)
        {
            return new TextBlock { Text = glyph, FontFamily = Icons, FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }

        /// <summary>A rounded square holding a glyph, tinted with the topic's colour.</summary>
        public static Border Badge(string glyph, Color c, double box)
        {
            return new Border
            {
                Width = box, Height = box, CornerRadius = new CornerRadius(box * 0.28), Background = B(c, 0x2A),
                Child = Icon(glyph, box * 0.48, B(c)), VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>A circular score gauge (0–100) with the number in the middle.</summary>
        public static FrameworkElement ScoreRing(int score, Color color, double box)
        {
            double r = box / 2 - 7, cx = box / 2, cy = box / 2, thick = Math.Max(7, box * 0.09);
            var grid = new Grid { Width = box, Height = box };

            var back = new System.Windows.Shapes.Ellipse { Width = r * 2, Height = r * 2, Stroke = B(Fore, 0x1E), StrokeThickness = thick, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(back);

            double frac = Math.Max(0, Math.Min(100, score)) / 100.0;
            if (frac >= 0.999)
            {
                grid.Children.Add(new System.Windows.Shapes.Ellipse { Width = r * 2, Height = r * 2, Stroke = B(color), StrokeThickness = thick, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
            else if (frac > 0.001)
            {
                double ang = frac * 2 * Math.PI;
                var start = new Point(cx, cy - r);
                var end = new Point(cx + r * Math.Sin(ang), cy - r * Math.Cos(ang));
                var fig = new PathFigure { StartPoint = start, IsClosed = false };
                fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true));
                var geo = new PathGeometry();
                geo.Figures.Add(fig);
                grid.Children.Add(new System.Windows.Shapes.Path { Data = geo, Stroke = B(color), StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }

            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextBlock num = T(score.ToString(), box * 0.3, B(color), FontWeights.Bold);
            num.FontFamily = Display;
            num.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(num);
            TextBlock max = T("/ 100", box * 0.1, DimB);
            max.HorizontalAlignment = HorizontalAlignment.Center;
            max.Margin = new Thickness(0, -2, 0, 0);
            center.Children.Add(max);
            grid.Children.Add(center);
            return grid;
        }

        public static Border Card(UIElement child)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 17, 20, 17), Background = CardB,
                BorderBrush = CardEdgeB, BorderThickness = new Thickness(1), Child = child
            };
        }

        public static Border Pill(string text, Color c)
        {
            var t = T(text, 11.5, B(c), FontWeights.SemiBold);
            return new Border
            {
                CornerRadius = new CornerRadius(8), Background = B(c, 0x2A), Padding = new Thickness(8, 2, 8, 3), Child = t,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left
            };
        }

        static Style Res(string key)
        {
            return (Style)Application.Current.FindResource(key);
        }

        static Button Btn(string style, string glyph, string text, Action click)
        {
            var b = new Button { Style = Res(style), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            if (glyph == null) b.Content = Loc.S(text);
            else
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });
                sp.Children.Add(new TextBlock { Text = Loc.S(text), VerticalAlignment = VerticalAlignment.Center });
                b.Content = sp;
            }
            if (click != null) b.Click += delegate { click(); };
            return b;
        }

        public static Button Primary(string glyph, string text, Action click) { return Btn("HubButton", glyph, text, click); }
        public static Button Ghost(string glyph, string text, Action click) { return Btn("HubGhost", glyph, text, click); }

        /// <summary>A small secondary button for list rows.</summary>
        public static Button Mini(string text, Action click)
        {
            Button b = Btn("HubGhost", null, text, click);
            b.FontSize = 12;
            b.Padding = new Thickness(10, 3, 10, 4);
            return b;
        }

        public static void SetLabel(Button b, string glyph, string text)
        {
            var sp = b.Content as StackPanel;
            if (sp != null && sp.Children.Count == 2)
            {
                if (glyph != null) ((TextBlock)sp.Children[0]).Text = glyph;
                ((TextBlock)sp.Children[1]).Text = Loc.S(text);
            }
            else b.Content = Loc.S(text);
        }

        public static CheckBox Check(bool value)
        {
            return new CheckBox { Style = Res("HubCheck"), IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        }

        public static CheckBox Switch(bool value)
        {
            return new CheckBox { Style = Res("HubSwitch"), IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        }

        public static ProgressBar Bar(Color c)
        {
            return new ProgressBar { Style = Res("HubBar"), Foreground = B(c), Minimum = 0, Maximum = 100 };
        }

        /// <summary>A list row that lights up under the mouse.</summary>
        public static Border Row(UIElement child)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Background = Brushes.Transparent, Child = child };
            b.MouseEnter += delegate { b.Background = HoverB; };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            return b;
        }

        public static FrameworkElement Divider()
        {
            return new Border { Height = 1, Background = LineB, Margin = new Thickness(0, 4, 0, 4) };
        }

        public static TextBlock H2(string text)
        {
            TextBlock t = T(text, 15, ForeB, FontWeights.SemiBold);
            t.FontFamily = Display;
            return t;
        }

        public static ScrollViewer Scroll(UIElement child)
        {
            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = child, Focusable = false
            };
        }

        /// <summary>The program's icon, loaded in the background.</summary>
        public static FrameworkElement AppIcon(string path, int size)
        {
            var img = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            if (!string.IsNullOrEmpty(path))
            {
                try { IconLoader.Request(path, size, delegate(BitmapSource bmp, string name) { if (bmp != null) img.Source = bmp; }); }
                catch { }
            }
            return img;
        }

        /// <summary>Runs work off the UI thread, then hands the result back to it.</summary>
        public static void Run<T>(Func<T> work, Action<T> done)
        {
            var disp = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                T result = default(T);
                Exception error = null;
                try { result = work(); }
                catch (Exception ex) { error = ex; }
                disp.BeginInvoke(new Action(delegate
                {
                    if (error != null) Log.Write("Tâche de fond : " + error.Message);
                    done(result);
                }));
            });
        }

        /// <summary>Dark title bar, in the window's own colour on Windows 11.</summary>
        public static void DarkChrome(Window w)
        {
            w.SourceInitialized += delegate
            {
                try
                {
                    IntPtr h = new WindowInteropHelper(w).Handle;
                    int on = 1;
                    Native.DwmSetWindowAttribute(h, 20, ref on, 4);          // DWMWA_USE_IMMERSIVE_DARK_MODE
                    int caption = 0x00271F1D;                                // COLORREF of #1D1F27
                    Native.DwmSetWindowAttribute(h, 35, ref caption, 4);     // DWMWA_CAPTION_COLOR
                }
                catch { }
            };
        }

        public static void SetAppIcon(Window w)
        {
            try
            {
                using (var s = typeof(Ui).Assembly.GetManifestResourceStream("DesktopApp.app.ico"))
                {
                    if (s != null) w.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                }
            }
            catch { }
        }

        static Window Dialog(Window owner, string title, string message, out StackPanel buttons)
        {
            var w = new Window
            {
                Title = title, Width = 470, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                Background = WindowB, Foreground = ForeB, FontFamily = Text, FontSize = 13, ShowInTaskbar = false, UseLayoutRounding = true,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            if (owner != null && owner.IsVisible) w.Owner = owner;
            DarkChrome(w);
            SetAppIcon(w);
            var sp = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            TextBlock head = T(title, 17, ForeB, FontWeights.SemiBold);
            head.FontFamily = Display;
            head.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(head);
            TextBlock body = Para(message, 13, DimB);
            body.Margin = new Thickness(0, 10, 0, 20);
            sp.Children.Add(body);
            buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            sp.Children.Add(buttons);
            w.Content = sp;
            return w;
        }

        /// <summary>Asks before doing something. "danger" paints the confirming button red.</summary>
        public static bool Confirm(Window owner, string title, string message, string okText, bool danger)
        {
            StackPanel buttons;
            Window w = Dialog(owner, title, message, out buttons);
            Button cancel = Ghost(null, "Annuler", null);
            cancel.IsCancel = true;
            cancel.MinWidth = 96;
            Button ok = Primary(null, okText, null);
            ok.MinWidth = 96;
            ok.Margin = new Thickness(10, 0, 0, 0);
            if (danger) ok.Background = B(Red);
            ok.Click += delegate { w.DialogResult = true; };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            return w.ShowDialog() == true;
        }

        public static void Tell(Window owner, string title, string message)
        {
            StackPanel buttons;
            Window w = Dialog(owner, title, message, out buttons);
            Button ok = Primary(null, "OK", null);
            ok.IsDefault = true;
            ok.IsCancel = true;
            ok.MinWidth = 96;
            ok.Click += delegate { w.Close(); };
            buttons.Children.Add(ok);
            w.ShowDialog();
        }
    }

    /// <summary>A figure with its label, a line of detail and a thin gauge (overview and accelerator pages).</summary>
    internal class StatCard
    {
        public readonly Border Root;
        readonly TextBlock value, detail;
        readonly ProgressBar bar;

        public StatCard(string glyph, string label, Color color)
        {
            var sp = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(Ui.Badge(glyph, color, 30));
            TextBlock l = Ui.T(label, 12.5, Ui.DimB);
            l.Margin = new Thickness(10, 0, 0, 0);
            head.Children.Add(l);
            sp.Children.Add(head);
            value = Ui.T("—", 25, Ui.ForeB, FontWeights.SemiBold);
            value.FontFamily = Ui.Display;
            value.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(value);
            detail = Ui.T(" ", 12, Ui.DimB);
            detail.TextWrapping = TextWrapping.Wrap;
            detail.TextTrimming = TextTrimming.None;
            detail.Margin = new Thickness(0, 1, 0, 10);
            sp.Children.Add(detail);
            bar = Ui.Bar(color);
            sp.Children.Add(bar);
            Root = Ui.Card(sp);
        }

        /// <summary>Colour of the gauge and of the detail line (e.g. to flag a value that needs attention).</summary>
        public void Tint(Color c)
        {
            bar.Foreground = Ui.B(c);
        }

        public void Warn(bool on)
        {
            detail.Foreground = on ? Ui.B(Ui.Yellow) : Ui.DimB;
        }

        public void Set(string valueText, string detailText, double percent)
        {
            value.Text = Loc.S(valueText);
            detail.Text = string.IsNullOrEmpty(detailText) ? " " : Loc.S(detailText);
            if (percent < 0) bar.Visibility = Visibility.Hidden;
            else { bar.Visibility = Visibility.Visible; bar.Value = Math.Max(0, Math.Min(100, percent)); }
        }
    }
}
