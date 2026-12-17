using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopApp
{
    /// <summary>A translucent box pinned at desktop level. Shows files (icons or list) or a widget (note, tasks, clock).</summary>
    internal class BoxWindow : Window
    {
        public const double HeaderH = 32;
        const string DragFormat = "DesktopApp.Items";
        const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";
        const int MaxTiles = 400;

        public readonly BoxConfig Cfg;
        public IntPtr Handle;
        public bool AllowClose;

        readonly BoxManager mgr;
        readonly List<UIElement> contentParts = new List<UIElement>();
        readonly List<Border> selection = new List<Border>();
        Border root, filterBar, todoInputBorder;
        Grid header;
        TextBlock titleText, countText, collapseGlyph, emptyHint, todoHint, clockTime, clockDate;
        StackPanel buttons, todoList;
        ScrollViewer scroller;
        Panel panel; // WrapPanel (icons) or StackPanel (list)
        TextBox noteBox, filterBox, todoInput;
        Thumb tRight, tLeft, tBottom, tCornerR, tCornerL;
        Brush fgBrush, hoverBrush, selBrush, dimBrush, fieldBrush;
        List<BoxItem> items = new List<BoxItem>();
        string filter = "";
        Border anchorTile, pendingCollapse;
        BoxItem dragItem;
        Point dragStart;
        bool dragging, dragOver, peeking, menuOpen, moveTracked;
        TextBlock iconGlyph;
        Border countPill;
        System.Windows.Shapes.Rectangle divider;
        Brush accentBrush, selBorderBrush, hoverBorderBrush;
        int grabX, grabY;
        DispatcherTimer peekTimer, refreshTimer, clockTimer;
        FileSystemWatcher watcher;

        public static double TileW(int icon) { return icon == 48 ? 88 : 76; }
        public static double TileH(int icon) { return icon == 48 ? 94 : 74; }

        /// <summary>Window size that shows cols x rows tiles without scrolling.</summary>
        public static Size SizeFor(int cols, int rows, int icon)
        {
            return new Size(cols * TileW(icon) + 24, HeaderH + rows * TileH(icon) + 10);
        }

        public bool Expanded { get { return !Cfg.Collapsed || peeking; } }

        public BoxWindow(BoxManager manager, BoxConfig cfg)
        {
            mgr = manager;
            Cfg = cfg;
            Title = "Casier";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            MinWidth = 150;
            MinHeight = HeaderH;
            Left = cfg.X;
            Top = cfg.Y;
            Width = cfg.W;
            Height = cfg.Collapsed ? HeaderH : cfg.H;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Focusable = true;
            FocusVisualStyle = null;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            AllowDrop = true;

            peekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
            peekTimer.Tick += OnPeekTimer;
            refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            refreshTimer.Tick += delegate { refreshTimer.Stop(); RefreshItems(); };

            BuildUi();
            ApplyTheme();
            UpdateCollapseVisuals();

            DragEnter += OnDragEnter;
            DragOver += OnDragOver;
            DragLeave += delegate { dragOver = false; EndPeekSoon(); };
            Drop += OnDrop;
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) { if (!AllowClose && !mgr.ShuttingDown) e.Cancel = true; };
            Activated += delegate { mgr.RaiseAmongBoxes(this); }; // the box in use sits above overlapping boxes

            if (mgr.UseOwner && mgr.DesktopTop != IntPtr.Zero) new WindowInteropHelper(this).Owner = mgr.DesktopTop;
            StartWatcher();
            Loaded += delegate { root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(220)))); };
        }

        // ------------------------------------------------------------------ UI

        void BuildUi()
        {
            root = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) }; // 8 = the radius Windows 11 clips the blur to
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderH - 1) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.Child = grid;
            Content = root;

            header = new Grid { Background = Brushes.Transparent };
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0) };
            iconGlyph = new TextBlock { Text = Palette.Glyph(Cfg), FontFamily = new FontFamily(IconFont), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) };
            titleText = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Text = Cfg.Title, VerticalAlignment = VerticalAlignment.Center };
            countText = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            countPill = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 1), Height = 16, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = countText, Visibility = Visibility.Collapsed };
            titleRow.Children.Add(iconGlyph);
            titleRow.Children.Add(titleText);
            titleRow.Children.Add(countPill);
            header.Children.Add(titleRow);
            divider = new System.Windows.Shapes.Rectangle { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 0), IsHitTestVisible = false };
            header.Children.Add(divider);

            buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Opacity = 0 };
            TextBlock unused;
            if (Cfg.IsItemBox) buttons.Children.Add(HeaderButton("", "Filtrer ce casier (ou tapez directement)", ToggleFilter, out unused));
            buttons.Children.Add(HeaderButton("", "Options du casier", ShowBoxMenu, out unused));
            buttons.Children.Add(HeaderButton("", "Replier / déplier", ToggleCollapsed, out collapseGlyph));
            header.Children.Add(buttons);

            header.MouseLeftButtonDown += OnHeaderDown;
            header.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowBoxMenu(); };

            if (Cfg.Kind == "note") BuildNote(grid);
            else if (Cfg.Kind == "todo") BuildTodo(grid);
            else if (Cfg.Kind == "clock") BuildClock(grid);
            else BuildItems(grid);

            tRight = Grip(Cursors.SizeWE, HorizontalAlignment.Right, VerticalAlignment.Stretch, 5, double.NaN);
            tLeft = Grip(Cursors.SizeWE, HorizontalAlignment.Left, VerticalAlignment.Stretch, 5, double.NaN);
            tBottom = Grip(Cursors.SizeNS, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 5);
            tCornerR = Grip(Cursors.SizeNWSE, HorizontalAlignment.Right, VerticalAlignment.Bottom, 14, 14);
            tCornerL = Grip(Cursors.SizeNESW, HorizontalAlignment.Left, VerticalAlignment.Bottom, 14, 14);
            tRight.Margin = new Thickness(0, HeaderH, 0, 0);
            tLeft.Margin = new Thickness(0, HeaderH, 0, 0);
            foreach (var t in new[] { tRight, tLeft, tBottom, tCornerR, tCornerL })
            {
                Grid.SetRowSpan(t, 3);
                grid.Children.Add(t);
                t.DragCompleted += delegate { StoreBounds(); };
            }
            tRight.DragDelta += delegate(object s, DragDeltaEventArgs e) { ResizeBy(0, e.HorizontalChange, 0); };
            tLeft.DragDelta += delegate(object s, DragDeltaEventArgs e) { ResizeBy(e.HorizontalChange, 0, 0); };
            tBottom.DragDelta += delegate(object s, DragDeltaEventArgs e) { ResizeBy(0, 0, e.VerticalChange); };
            tCornerR.DragDelta += delegate(object s, DragDeltaEventArgs e) { ResizeBy(0, e.HorizontalChange, e.VerticalChange); };
            tCornerL.DragDelta += delegate(object s, DragDeltaEventArgs e) { ResizeBy(e.HorizontalChange, 0, e.VerticalChange); };
        }

        void BuildItems(Grid grid)
        {
            filterBox = new TextBox { FontSize = 12, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(8, 4, 8, 4) };
            filterBox.TextChanged += delegate { filter = filterBox.Text.Trim(); RefreshItems(); };
            filterBar = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(8, 0, 8, 6), Child = filterBox, Visibility = Visibility.Collapsed };
            Grid.SetRow(filterBar, 1);
            grid.Children.Add(filterBar);

            scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = true, FocusVisualStyle = null, Background = Brushes.Transparent
            };
            scroller.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                // Empty space inside the box: clear the selection and let the user drag the box from there too.
                SetSelection(null);
                FocusItems();
                if (e.ClickCount != 1 || mgr.Config.Locked) return;
                e.Handled = true;
                mgr.RaiseAmongBoxes(this);
                try { DragMove(); } catch { }
                StoreBounds();
            };
            scroller.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowBoxMenu(); };
            Grid.SetRow(scroller, 2);
            grid.Children.Add(scroller);
            contentParts.Add(scroller);

            string hint = "Glissez des fichiers ou des raccourcis ici";
            if (Cfg.Kind == "portal") hint = "Ce dossier est vide";
            else if (Cfg.Kind == "recent") hint = "Aucun fichier récent";
            else if (Cfg.Kind == "category") hint = "Rien dans cette catégorie pour l'instant";
            emptyHint = new TextBlock
            {
                FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 16, 10), IsHitTestVisible = false, Text = hint, Tag = hint
            };
            Grid.SetRow(emptyHint, 2);
            grid.Children.Add(emptyHint);
        }

        void BuildNote(Grid grid)
        {
            noteBox = new TextBox
            {
                AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13,
                Padding = new Thickness(9, 0, 9, 9), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Text = Cfg.Note ?? ""
            };
            noteBox.TextChanged += delegate { Cfg.Note = noteBox.Text; mgr.SaveSoon(); };
            Grid.SetRow(noteBox, 2);
            grid.Children.Add(noteBox);
            contentParts.Add(noteBox);
        }

        void BuildTodo(Grid grid)
        {
            var dock = new DockPanel { Margin = new Thickness(8, 0, 8, 8) };
            todoInput = new TextBox { FontSize = 12.5, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(8, 5, 8, 5) };
            todoHint = new TextBlock { Text = Loc.S("Ajouter une tâche, puis Entrée"), FontSize = 12.5, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var host = new Grid();
            host.Children.Add(todoInput);
            host.Children.Add(todoHint);
            todoInputBorder = new Border { CornerRadius = new CornerRadius(6), Child = host, Margin = new Thickness(0, 6, 0, 0) };
            todoInput.TextChanged += delegate { todoHint.Visibility = todoInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            todoInput.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string t = todoInput.Text.Trim();
                if (t.Length == 0) return;
                Cfg.Tasks.Add(new TodoItem { Text = t });
                todoInput.Text = "";
                RenderTodo();
                mgr.SaveSoon();
            };
            DockPanel.SetDock(todoInputBorder, Dock.Bottom);
            todoList = new StackPanel();
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = todoList };
            dock.Children.Add(todoInputBorder);
            dock.Children.Add(sv);
            Grid.SetRow(dock, 2);
            grid.Children.Add(dock);
            contentParts.Add(dock);
        }

        void BuildClock(Grid grid)
        {
            clockTime = new TextBlock { FontSize = 46, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
            clockDate = new TextBlock { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -3, 0, 0) };
            var sp = new StackPanel();
            sp.Children.Add(clockTime);
            sp.Children.Add(clockDate);
            var vb = new Viewbox { Child = sp, Stretch = Stretch.Uniform, Margin = new Thickness(14, 0, 14, 12) };
            Grid.SetRow(vb, 2);
            grid.Children.Add(vb);
            contentParts.Add(vb);
            clockTimer = new DispatcherTimer();
            clockTimer.Tick += delegate { UpdateClock(); };
        }

        Thumb Grip(Cursor cursor, HorizontalAlignment ha, VerticalAlignment va, double w, double h)
        {
            return new Thumb { Opacity = 0, Cursor = cursor, HorizontalAlignment = ha, VerticalAlignment = va, Width = w, Height = h, Focusable = false };
        }

        Border HeaderButton(string glyph, string tip, Action click, out TextBlock glyphText)
        {
            var t = new TextBlock { Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var b = new Border { Width = 26, Height = 22, CornerRadius = new CornerRadius(5), Background = Brushes.Transparent, Child = t, ToolTip = tip, Margin = new Thickness(1, 0, 0, 0) };
            b.MouseEnter += delegate { b.Background = hoverBrush; };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; click(); };
            glyphText = t;
            return b;
        }

        public void ApplyTheme()
        {
            Color back = Palette.Back(Cfg.Color), fore = Palette.Fore(Cfg.Color), accent = Palette.AccentFor(Cfg);
            bool light = Cfg.Color == "clair";
            double op = mgr.Config.Opacity;
            if (mgr.BlurActive) op = Math.Min(op, 0.66); // the blur already separates the box from the wallpaper
            byte a = (byte)Math.Round(255 * op);

            // Glass card: a touch lighter at the top, and an edge that catches the light at the top only.
            Color top = Mix(back, light ? Colors.White : Color.FromRgb(0x62, 0x66, 0x7C), light ? 0.55 : 0.24);
            var glass = new LinearGradientBrush(Color.FromArgb(a, top.R, top.G, top.B), Color.FromArgb(a, back.R, back.G, back.B), 90);
            glass.Freeze();
            root.Background = glass;
            var edge = new LinearGradientBrush(Color.FromArgb(0x52, fore.R, fore.G, fore.B), Color.FromArgb(0x16, fore.R, fore.G, fore.B), 90);
            edge.Freeze();
            root.BorderBrush = edge;

            fgBrush = Frozen(fore);
            dimBrush = Frozen(Color.FromArgb(0x9A, fore.R, fore.G, fore.B));
            fieldBrush = Frozen(Color.FromArgb(0x1C, fore.R, fore.G, fore.B));
            hoverBrush = Frozen(Color.FromArgb(0x1E, fore.R, fore.G, fore.B));
            hoverBorderBrush = Frozen(Color.FromArgb(0x24, fore.R, fore.G, fore.B));
            selBrush = Frozen(Color.FromArgb(0x3C, accent.R, accent.G, accent.B));
            selBorderBrush = Frozen(Color.FromArgb(0xA6, accent.R, accent.G, accent.B));
            accentBrush = Frozen(accent);

            Foreground = fgBrush;
            titleText.Foreground = fgBrush;
            iconGlyph.Foreground = accentBrush;
            countText.Foreground = accentBrush;
            countPill.Background = Frozen(Color.FromArgb(0x30, accent.R, accent.G, accent.B));
            var line = new LinearGradientBrush();
            line.StartPoint = new Point(0, 0);
            line.EndPoint = new Point(1, 0);
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0, fore.R, fore.G, fore.B), 0));
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0x26, fore.R, fore.G, fore.B), 0.15));
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0x26, fore.R, fore.G, fore.B), 0.85));
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0, fore.R, fore.G, fore.B), 1));
            line.Freeze();
            divider.Fill = line;

            foreach (Border b in buttons.Children) ((TextBlock)b.Child).Foreground = fgBrush;
            if (emptyHint != null) emptyHint.Foreground = dimBrush;
            foreach (var box in new[] { noteBox, filterBox, todoInput })
            {
                if (box == null) continue;
                box.Foreground = fgBrush;
                box.CaretBrush = fgBrush;
            }
            if (filterBar != null) filterBar.Background = fieldBrush;
            if (todoInputBorder != null) { todoInputBorder.Background = fieldBrush; todoHint.Foreground = dimBrush; }
            if (clockTime != null) { clockTime.Foreground = fgBrush; clockDate.Foreground = accentBrush; }
        }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        /// <summary>Applies the folded state and the "locked" setting to what is visible.</summary>
        public void UpdateCollapseVisuals()
        {
            bool open = Expanded;
            collapseGlyph.Text = open ? "" : "";
            Visibility v = open ? Visibility.Visible : Visibility.Collapsed;
            foreach (var part in contentParts) part.Visibility = v;
            if (filterBar != null && !open) filterBar.Visibility = Visibility.Collapsed;
            divider.Visibility = v;
            if (emptyHint != null) emptyHint.Visibility = open && items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Visibility grips = open && !mgr.Config.Locked ? Visibility.Visible : Visibility.Collapsed;
            tBottom.Visibility = tCornerL.Visibility = tCornerR.Visibility = tLeft.Visibility = tRight.Visibility = grips;
        }

        // ------------------------------------------------------------------ window plumbing

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(Handle).AddHook(WndProc);
            long ex = Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64();
            ex = (ex | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW;
            Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, new IntPtr(ex));
            int one = 1;
            Native.DwmSetWindowAttribute(Handle, 12 /* DWMWA_EXCLUDED_FROM_PEEK */, ref one, 4);
            mgr.ApplyBackdrop(this);
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_WINDOWPOSCHANGING) mgr.OnPosChanging(this, lParam);
            else if (msg == Native.WM_ENTERSIZEMOVE)
            {
                // Remember where the mouse grabbed the box: while moving, the position is always derived
                // from the cursor, so snapping can never make the box stick to a line.
                POINT p = new POINT();
                RECT r = new RECT();
                moveTracked = Native.GetCursorPos(out p) && Native.GetWindowRect(hwnd, out r);
                if (moveTracked) { grabX = p.X - r.Left; grabY = p.Y - r.Top; }
            }
            else if (msg == Native.WM_EXITSIZEMOVE) moveTracked = false;
            else if (msg == Native.WM_MOVING) Snap(lParam);
            else if (ShellMenu.Active)
            {
                IntPtr res;
                if (ShellMenu.HandleMsg(msg, wParam, lParam, out res)) { handled = true; return res; }
            }
            return IntPtr.Zero;
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            peekTimer.Stop();
            refreshTimer.Stop();
            if (clockTimer != null) clockTimer.Stop();
            if (watcher != null) { try { watcher.Dispose(); } catch { } watcher = null; }
            mgr.OnBoxClosed(this);
        }

        /// <summary>Snaps a moving box to screen edges and to its neighbours.</summary>
        void Snap(IntPtr lParam)
        {
            var r = (RECT)Marshal.PtrToStructure(lParam, typeof(RECT));
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            POINT cur;
            if (moveTracked && Native.GetCursorPos(out cur))
            {
                r.Left = cur.X - grabX;
                r.Top = cur.Y - grabY;
                r.Right = r.Left + w;
                r.Bottom = r.Top + h;
            }
            if (Native.IsKeyDown(0x12)) // Alt: free placement
            {
                Marshal.StructureToPtr(r, lParam, false);
                return;
            }
            const int T = 9, M = 12, G = 10;
            var wa = System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle(r.Left, r.Top, w, h)).WorkingArea;
            var xs = new List<int> { wa.Left + M, wa.Right - M - w };
            var ys = new List<int> { wa.Top + M, wa.Bottom - M - h };
            foreach (var o in mgr.Windows)
            {
                if (o == this || !o.IsVisible) continue;
                RECT q;
                if (!Native.GetWindowRect(o.Handle, out q)) continue;
                if (r.Top < q.Bottom + 60 && r.Bottom > q.Top - 60) { xs.Add(q.Left); xs.Add(q.Right - w); xs.Add(q.Right + G); xs.Add(q.Left - G - w); }
                if (r.Left < q.Right + 60 && r.Right > q.Left - 60) { ys.Add(q.Top); ys.Add(q.Bottom - h); ys.Add(q.Bottom + G); ys.Add(q.Top - G - h); }
            }
            int x = Nearest(xs, r.Left, T), y = Nearest(ys, r.Top, T);
            r.Left = x; r.Top = y; r.Right = x + w; r.Bottom = y + h;
            Marshal.StructureToPtr(r, lParam, false);
        }

        static int Nearest(List<int> candidates, int value, int tolerance)
        {
            int best = value, bestD = tolerance + 1;
            foreach (int c in candidates)
            {
                int d = Math.Abs(c - value);
                if (d < bestD) { bestD = d; best = c; }
            }
            return best;
        }

        void OnHeaderDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (e.ClickCount == 2) { ToggleCollapsed(); return; }
            mgr.RaiseAmongBoxes(this);
            if (mgr.Config.Locked) return;
            try { DragMove(); } catch { }
            StoreBounds();
        }

        void ResizeBy(double dLeft, double dRight, double dBottom)
        {
            if (dRight != 0) Width = Math.Max(MinWidth, Width + dRight);
            if (dLeft != 0)
            {
                double nw = Math.Max(MinWidth, Width - dLeft);
                Left += Width - nw;
                Width = nw;
            }
            if (dBottom != 0 && Expanded)
            {
                Cfg.AutoHeight = false; // the user chose a height by hand
                Height = Math.Max(HeaderH + 44, Height + dBottom);
            }
            else if (dLeft != 0 || dRight != 0) FitHeight();
        }

        void StoreBounds()
        {
            // A move/resize loop can leave WPF's hover state stale: recompute it from the real cursor.
            ShowButtons(Native.CursorInside(Handle));
            Cfg.X = Left;
            Cfg.Y = Top;
            Cfg.W = Width;
            if (Expanded) Cfg.H = Height;
            titleText.MaxWidth = Math.Max(40, Width - 170);
            mgr.SaveSoon();
        }

        public void ToggleCollapsed()
        {
            if (peeking) { peeking = false; Cfg.Collapsed = false; } // clicking while peeking keeps it open
            else Cfg.Collapsed = !Cfg.Collapsed;
            Height = Cfg.Collapsed ? HeaderH : Cfg.H;
            UpdateCollapseVisuals();
            mgr.SaveSoon();
        }

        // ------------------------------------------------------------------ hover peek

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            ShowButtons(true);
            BeginPeek();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (!menuOpen) ShowButtons(false);
            EndPeekSoon();
        }

        void BeginPeek()
        {
            if (!Cfg.Collapsed || peeking || !mgr.Config.PeekOnHover) return;
            peeking = true;
            mgr.RaiseAmongBoxes(this);
            Height = Cfg.H;
            UpdateCollapseVisuals();
        }

        void EndPeekSoon()
        {
            if (!peeking) return;
            peekTimer.Stop();
            peekTimer.Start();
        }

        void OnPeekTimer(object sender, EventArgs e)
        {
            peekTimer.Stop();
            if (!peeking) return;
            if (menuOpen || dragging || dragOver || IsKeyboardFocusWithin && IsActive && Native.CursorInside(Handle)) { peekTimer.Start(); return; }
            if (IsMouseOver) return;
            peeking = false;
            if (Cfg.Collapsed) Height = HeaderH;
            UpdateCollapseVisuals();
        }

        // ------------------------------------------------------------------ items

        void StartWatcher()
        {
            string folder = null;
            if (Cfg.Kind == "portal") folder = Cfg.Folder;
            else if (Cfg.Kind == "recent") folder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            if (string.IsNullOrEmpty(folder)) return;
            try
            {
                if (!Directory.Exists(folder)) return;
                watcher = new FileSystemWatcher(folder);
                watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName;
                FileSystemEventHandler h = delegate { Dispatcher.BeginInvoke(new Action(RefreshSoon)); };
                watcher.Created += h;
                watcher.Deleted += h;
                watcher.Renamed += delegate { Dispatcher.BeginInvoke(new Action(RefreshSoon)); };
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Log.Write("Surveillance du dossier impossible : " + ex.Message); }
        }

        public void RefreshSoon()
        {
            refreshTimer.Stop();
            refreshTimer.Start();
        }

        public void RefreshItems()
        {
            titleText.Text = Cfg.Title;
            titleText.MaxWidth = Math.Max(40, Width - 170);
            if (Cfg.Kind == "todo") { RenderTodo(); return; }
            if (Cfg.Kind == "clock") { SetCount(""); UpdateClock(); return; }
            if (!Cfg.IsItemBox) { SetCount(""); return; }

            List<BoxItem> all = mgr.GetItems(Cfg);
            int total = all.Count;
            if (filter.Length > 0)
            {
                string f = TextUtil.Normalize(filter);
                all = all.Where(delegate(BoxItem i) { return TextUtil.Normalize(i.Name).Contains(f); }).ToList();
            }
            items = all;
            SortItems();

            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in selection) keep.Add(((BoxItem)t.Tag).Path);
            bool list = Cfg.View == "list";
            if (panel == null || (panel is StackPanel) != list)
            {
                if (list) panel = new StackPanel { Margin = new Thickness(6, 0, 6, 6) };
                else panel = new WrapPanel { Margin = new Thickness(6, 0, 6, 6) };
                scroller.Content = panel;
            }
            double offset = scroller.VerticalOffset;
            panel.Children.Clear();
            selection.Clear();
            anchorTile = null;
            pendingCollapse = null;
            int n = 0;
            foreach (var it in items)
            {
                if (n++ >= MaxTiles) break;
                Border tile = list ? MakeRow(it) : MakeTile(it);
                panel.Children.Add(tile);
                if (keep.Contains(it.Path)) { selection.Add(tile); Paint(tile, 2); }
            }
            if (items.Count > MaxTiles)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = Loc.F("+ {0} autres éléments (filtrez ou ouvrez le dossier pour tout voir)", items.Count - MaxTiles),
                    Foreground = dimBrush, FontSize = 11.5, Margin = new Thickness(8), Width = Math.Max(100, Width - 40), TextWrapping = TextWrapping.Wrap
                });
            }
            if (filter.Length > 0) SetCount(items.Count + " / " + total);
            else SetCount(total > 0 ? total.ToString() : "");
            emptyHint.Text = filter.Length > 0 ? Loc.F("Aucun élément ne correspond à « {0} »", filter) : (string)emptyHint.Tag;
            if (Cfg.Kind == "portal" && !string.IsNullOrEmpty(Cfg.Folder) && !Directory.Exists(Cfg.Folder)) emptyHint.Text = Loc.F("Dossier introuvable :\n{0}", Cfg.Folder);
            emptyHint.Visibility = Expanded && items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            scroller.ScrollToVerticalOffset(offset);
            FitHeight();
        }

        void SortItems()
        {
            Comparison<BoxItem> byName = delegate(BoxItem a, BoxItem b) { return NaturalCompare(a.Name, b.Name); };
            if (Cfg.Sort == "date")
            {
                if (Cfg.Kind == "recent") return; // already newest-opened first
                items.Sort(delegate(BoxItem a, BoxItem b) { int c = b.Modified.CompareTo(a.Modified); return c != 0 ? c : byName(a, b); });
            }
            else if (Cfg.Sort == "type")
                items.Sort(delegate(BoxItem a, BoxItem b)
                {
                    int c = a.IsDir != b.IsDir ? (a.IsDir ? -1 : 1) : string.Compare(a.Ext, b.Ext, StringComparison.OrdinalIgnoreCase);
                    return c != 0 ? c : byName(a, b);
                });
            else if (Cfg.Kind == "portal")
                items.Sort(delegate(BoxItem a, BoxItem b) { return a.IsDir != b.IsDir ? (a.IsDir ? -1 : 1) : byName(a, b); });
            else items.Sort(byName);
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);

        static int NaturalCompare(string a, string b)
        {
            return StrCmpLogicalW(a ?? "", b ?? "");
        }

        Border MakeTile(BoxItem it)
        {
            int isz = Cfg.IconSize;
            var img = new Image { Width = isz, Height = isz, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 3) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var label = new TextBlock
            {
                Text = it.Name, FontSize = 11.5, Foreground = fgBrush,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                LineHeight = 15, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 30,
                Margin = new Thickness(2, 0, 2, 0)
            };
            var sp = new StackPanel();
            sp.Children.Add(img);
            sp.Children.Add(label);
            var tile = new Border { Width = TileW(isz), Height = TileH(isz), CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Child = sp, Tag = it };
            Wire(tile, it, img, label, isz);
            return tile;
        }

        Border MakeRow(BoxItem it)
        {
            var img = new Image { Width = 20, Height = 20, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var label = new TextBlock { Text = it.Name, FontSize = 12, Foreground = fgBrush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var date = new TextBlock
            {
                Text = it.Virtual || it.Modified == DateTime.MinValue ? "" : it.Modified.ToString("dd/MM/yy"),
                FontSize = 11, Foreground = dimBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0)
            };
            var dock = new DockPanel();
            DockPanel.SetDock(img, Dock.Left);
            DockPanel.SetDock(date, Dock.Right);
            dock.Children.Add(img);
            dock.Children.Add(date);
            dock.Children.Add(label);
            var tile = new Border { Height = 28, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Child = dock, Tag = it };
            Wire(tile, it, img, label, 32);
            return tile;
        }

        void Wire(Border tile, BoxItem it, Image img, TextBlock label, int iconSize)
        {
            // Full name (labels are cut after two lines); the folder too when the item does not live on the desktop.
            tile.ToolTip = it.Virtual || BoxManager.IsDesktopPath(it.Path) ? it.Name : it.Name + "\n" + System.IO.Path.GetDirectoryName(it.Path);
            ToolTipService.SetInitialShowDelay(tile, 900);
            tile.MouseEnter += delegate { if (!selection.Contains(tile)) Paint(tile, 1); };
            tile.MouseLeave += delegate { if (!selection.Contains(tile)) Paint(tile, 0); };
            tile.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                FocusItems();
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                dragItem = null;
                pendingCollapse = null;
                if (e.ClickCount == 2 && !ctrl && !shift)
                {
                    SetSelection(new[] { tile });
                    ShellUtil.Open(it.Path);
                    return;
                }
                if (ctrl)
                {
                    if (selection.Contains(tile)) { selection.Remove(tile); Paint(tile, 1); }
                    else { selection.Add(tile); Paint(tile, 2); }
                    anchorTile = tile;
                    return;
                }
                if (shift && anchorTile != null && panel.Children.Contains(anchorTile))
                {
                    int a = panel.Children.IndexOf(anchorTile), b = panel.Children.IndexOf(tile);
                    var range = new List<Border>();
                    for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++)
                    {
                        var t = panel.Children[i] as Border;
                        if (t != null) range.Add(t);
                    }
                    SetSelection(range);
                    return;
                }
                if (selection.Contains(tile)) pendingCollapse = tile; // keep the group for a possible drag
                else SetSelection(new[] { tile });
                anchorTile = tile;
                dragItem = it;
                dragStart = e.GetPosition(this);
            };
            tile.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (dragItem != it || e.LeftButton != MouseButtonState.Pressed) return;
                Point p = e.GetPosition(this);
                if (Math.Abs(p.X - dragStart.X) < 5 && Math.Abs(p.Y - dragStart.Y) < 5) return;
                dragItem = null;
                pendingCollapse = null;
                StartDrag(tile);
            };
            tile.MouseLeftButtonUp += delegate
            {
                dragItem = null;
                if (pendingCollapse == tile) SetSelection(new[] { tile });
                pendingCollapse = null;
            };
            tile.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                FocusItems();
                if (!selection.Contains(tile)) SetSelection(new[] { tile });
                if (selection.Count > 1) ShowMultiMenu();
                else ShowItemMenu(it);
            };
            IconLoader.Request(it.Path, iconSize, delegate(BitmapSource bmp, string name)
            {
                if (bmp != null) img.Source = bmp;
                if (!string.IsNullOrEmpty(name)) label.Text = name;
            });
        }

        /// <summary>Tile look: 0 = idle, 1 = under the mouse, 2 = selected (in the accent colour of the box).</summary>
        void Paint(Border tile, int state)
        {
            if (state == 2) { tile.Background = selBrush; tile.BorderBrush = selBorderBrush; }
            else if (state == 1) { tile.Background = hoverBrush; tile.BorderBrush = hoverBorderBrush; }
            else { tile.Background = Brushes.Transparent; tile.BorderBrush = Brushes.Transparent; }
        }

        void SetCount(string text)
        {
            countText.Text = text;
            countPill.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowButtons(bool on)
        {
            buttons.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, new Duration(TimeSpan.FromMilliseconds(on ? 90 : 180))));
        }

        /// <summary>Automatic height: just tall enough for the content, never lower than the bottom of the screen.</summary>
        void FitHeight()
        {
            if (!Cfg.AutoHeight || !Cfg.IsItemBox || filter.Length > 0) return;
            int count = Math.Min(items.Count, MaxTiles);
            double want;
            if (Cfg.View == "list") want = HeaderH + Math.Max(1, count) * 28 + 10;
            else
            {
                int cols = Math.Max(1, (int)Math.Floor((Width - 14) / TileW(Cfg.IconSize)));
                want = HeaderH + Math.Max(1, (count + cols - 1) / cols) * TileH(Cfg.IconSize) + 10;
            }
            if (items.Count > MaxTiles) want += 44;
            double s = mgr.DpiScale;
            var wa = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)((Left + Width / 2) * s), (int)((Top + 10) * s))).WorkingArea;
            double max = wa.Bottom / s - 12 - Top;
            want = Math.Max(HeaderH + 44, Math.Min(want, Math.Max(HeaderH + 44, max)));
            if (Math.Abs(Cfg.H - want) > 0.5) { Cfg.H = want; mgr.SaveSoon(); }
            if (Expanded && Math.Abs(Height - want) > 0.5) Height = want;
        }

        void SetSelection(IEnumerable<Border> tiles)
        {
            foreach (var t in selection) Paint(t, 0);
            selection.Clear();
            if (tiles == null) return;
            foreach (var t in tiles)
            {
                selection.Add(t);
                Paint(t, 2);
            }
        }

        List<BoxItem> SelectedItems()
        {
            var list = new List<BoxItem>();
            foreach (var t in selection) list.Add((BoxItem)t.Tag);
            return list;
        }

        List<Border> Tiles()
        {
            var list = new List<Border>();
            if (panel == null) return list;
            foreach (UIElement c in panel.Children)
            {
                var b = c as Border;
                if (b != null && b.Tag is BoxItem) list.Add(b);
            }
            return list;
        }

        // ------------------------------------------------------------------ filter and keyboard

        /// <summary>Gives the keyboard to the item area (and takes it away from the filter box).</summary>
        void FocusItems()
        {
            if (scroller != null) scroller.Focus();
            else Focus();
        }

        void ToggleFilter()
        {
            if (filterBar.Visibility == Visibility.Visible) CloseFilter();
            else OpenFilter(null);
        }

        void OpenFilter(string initial)
        {
            if (!Cfg.IsItemBox || !Expanded) return;
            filterBar.Visibility = Visibility.Visible;
            if (initial != null) filterBox.Text = initial;
            filterBox.Focus();
            filterBox.CaretIndex = filterBox.Text.Length;
        }

        void CloseFilter()
        {
            filterBox.Text = "";
            filterBar.Visibility = Visibility.Collapsed;
            FocusItems();
        }

        protected override void OnPreviewTextInput(TextCompositionEventArgs e)
        {
            base.OnPreviewTextInput(e);
            // Typing while a file box has the focus starts filtering it.
            if (!Cfg.IsItemBox || !Expanded || filterBox.IsKeyboardFocusWithin) return;
            if (e.Text.Length == 1 && char.IsLetterOrDigit(e.Text[0]))
            {
                OpenFilter(e.Text);
                e.Handled = true;
            }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (!Cfg.IsItemBox) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool inFilter = filterBox.IsKeyboardFocusWithin;
            if (e.Key == Key.Escape)
            {
                if (filterBar.Visibility == Visibility.Visible) CloseFilter();
                else SetSelection(null);
                e.Handled = true;
                return;
            }
            if (inFilter)
            {
                if (e.Key == Key.Down || e.Key == Key.Enter)
                {
                    var first = Tiles().FirstOrDefault();
                    if (first != null) { SetSelection(new[] { first }); anchorTile = first; FocusItems(); }
                    e.Handled = true;
                }
                return;
            }
            switch (e.Key)
            {
                case Key.Enter:
                    var open = SelectedItems();
                    if (open.Count > 0 && open.Count <= 15) foreach (var it in open) ShellUtil.Open(it.Path);
                    e.Handled = true;
                    break;
                case Key.Delete:
                    DeleteSelected();
                    e.Handled = true;
                    break;
                case Key.F2:
                    if (selection.Count == 1) RenameItem((BoxItem)selection[0].Tag);
                    e.Handled = true;
                    break;
                case Key.A:
                    if (ctrl) { SetSelection(Tiles()); e.Handled = true; }
                    break;
                case Key.F:
                    if (ctrl) { OpenFilter(null); e.Handled = true; }
                    break;
                case Key.Left: MoveSelection(-1, false); e.Handled = true; break;
                case Key.Right: MoveSelection(1, false); e.Handled = true; break;
                case Key.Up: MoveSelection(-1, true); e.Handled = true; break;
                case Key.Down: MoveSelection(1, true); e.Handled = true; break;
            }
        }

        void MoveSelection(int dir, bool vertical)
        {
            var tiles = Tiles();
            if (tiles.Count == 0) return;
            int cols = 1;
            if (Cfg.View != "list") cols = Math.Max(1, (int)(panel.ActualWidth / TileW(Cfg.IconSize)));
            int cur = anchorTile == null ? -1 : tiles.IndexOf(anchorTile);
            int next = cur < 0 ? 0 : cur + dir * (vertical ? cols : 1);
            if (next < 0 || next >= tiles.Count) return;
            SetSelection(new[] { tiles[next] });
            anchorTile = tiles[next];
            tiles[next].BringIntoView();
        }

        /// <summary>Delete key: references are simply removed from the box, real files go to the Recycle Bin after confirmation.</summary>
        void DeleteSelected()
        {
            var sel = SelectedItems();
            if (sel.Count == 0 || Cfg.Kind == "recent") return;
            var files = new List<string>();
            foreach (var it in sel)
            {
                if (it.Virtual) continue;
                if (it.Pinned) Cfg.Items.RemoveAll(delegate(string x) { return string.Equals(x, it.Path, StringComparison.OrdinalIgnoreCase); });
                else files.Add(it.Path);
            }
            if (files.Count > 0)
            {
                string what = files.Count == 1 ? "« " + System.IO.Path.GetFileName(files[0]) + " »" : Loc.F("ces {0} éléments", files.Count);
                var r = MessageBox.Show(Loc.F("Envoyer {0} à la Corbeille ?", what), "Desktop App", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.OK) ShellUtil.Recycle(files, Handle);
            }
            mgr.SaveSoon();
            mgr.Rescan();
            RefreshSoon();
        }

        // ------------------------------------------------------------------ drag and drop

        void StartDrag(Border tile)
        {
            var dragged = selection.Contains(tile) ? SelectedItems() : new List<BoxItem> { (BoxItem)tile.Tag };
            var data = new DataObject();
            var files = new System.Collections.Specialized.StringCollection();
            foreach (var it in dragged) { if (!it.Virtual) files.Add(it.Path); }
            if (files.Count > 0) data.SetFileDropList(files);
            data.SetData(DragFormat, Cfg.Id + "|" + string.Join("\n", dragged.Select(delegate(BoxItem i) { return i.Path; })));
            dragging = true;
            try { DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
            catch (Exception ex) { Log.Write("Glisser-déposer : " + ex.Message); }
            dragging = false;
            RefreshSoon();
            mgr.RescanSoon();
            EndPeekSoon();
        }

        DragDropEffects EffectFor(DragEventArgs e)
        {
            if (Cfg.Kind != "category" && Cfg.Kind != "free" && Cfg.Kind != "portal") return DragDropEffects.None;
            if (e.Data.GetDataPresent(DragFormat))
            {
                string src = e.Data.GetData(DragFormat) as string;
                return src != null && !src.StartsWith(Cfg.Id + "|") ? DragDropEffects.Move : DragDropEffects.None;
            }
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                return (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
            return DragDropEffects.None;
        }

        void OnDragEnter(object sender, DragEventArgs e)
        {
            e.Effects = EffectFor(e);
            e.Handled = true;
            if (e.Effects != DragDropEffects.None) { dragOver = true; BeginPeek(); }
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = EffectFor(e);
            e.Handled = true;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            dragOver = false;
            EndPeekSoon();
            e.Effects = EffectFor(e);
            if (e.Effects == DragDropEffects.None) return;

            string srcId = null;
            string[] paths = null;
            if (e.Data.GetDataPresent(DragFormat))
            {
                string src = e.Data.GetData(DragFormat) as string;
                int bar = src.IndexOf('|');
                srcId = src.Substring(0, bar);
                paths = src.Substring(bar + 1).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            }
            else paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;

            // Run after the OLE drop has returned: the shell may show progress or conflict dialogs.
            Dispatcher.BeginInvoke(new Action(delegate { mgr.HandleDrop(this, paths, srcId); }));
        }

        // ------------------------------------------------------------------ menus

        List<MenuEntry> MoveTargets(string[] paths)
        {
            var targets = new List<MenuEntry>();
            foreach (var b in mgr.Config.Boxes)
            {
                if (b == Cfg || (b.Kind != "category" && b.Kind != "free")) continue;
                var dest = b;
                targets.Add(new MenuEntry(PopupMenu.Esc(b.Title), delegate { mgr.HandleDrop(mgr.WindowOf(dest), paths, Cfg.Id); }));
            }
            return targets;
        }

        string MoveLabel { get { return Cfg.Kind == "portal" || Cfg.Kind == "recent" ? "Épingler dans le casier" : "Déplacer vers le casier"; } }

        void ShowItemMenu(BoxItem it)
        {
            POINT p;
            Native.GetCursorPos(out p);
            var extras = new List<MenuEntry>();
            var targets = MoveTargets(new[] { it.Path });
            if (targets.Count > 0) extras.Add(new MenuEntry(MoveLabel, targets));
            if (it.Pinned) extras.Add(new MenuEntry("Retirer de ce casier (le fichier reste en place)", delegate { mgr.Unpin(Cfg, it.Path); }));
            if (!it.Virtual) extras.Add(new MenuEntry("Afficher dans l'Explorateur", delegate { ShellUtil.Reveal(it.Path); }));
            if (it.IsDir && !it.Virtual) extras.Add(new MenuEntry("Ouvrir comme portail (nouveau casier)", delegate { mgr.NewBox("portal", null, it.Path); }));

            menuOpen = true;
            try
            {
                if (!ShellMenu.Show(Handle, p.X, p.Y, it.Path, extras, delegate { RenameItem(it); }))
                {
                    var list = new List<MenuEntry>();
                    list.Add(new MenuEntry("Ouvrir", delegate { ShellUtil.Open(it.Path); }));
                    if (extras.Count > 0) list.Add(MenuEntry.Sep());
                    list.AddRange(extras);
                    PopupMenu.Show(Handle, p.X, p.Y, list);
                }
            }
            finally { menuOpen = false; }
            RefreshSoon();
            mgr.RescanSoon();
            EndPeekSoon();
        }

        /// <summary>Menu for several selected items at once.</summary>
        void ShowMultiMenu()
        {
            POINT p;
            Native.GetCursorPos(out p);
            var sel = SelectedItems();
            string[] paths = sel.Select(delegate(BoxItem i) { return i.Path; }).ToArray();
            var m = new List<MenuEntry>();
            m.Add(new MenuEntry { Text = Loc.F("Ouvrir les {0} éléments", sel.Count), Disabled = sel.Count > 15, Run = delegate { foreach (var it in sel) ShellUtil.Open(it.Path); } });
            var targets = MoveTargets(paths);
            if (targets.Count > 0) m.Add(new MenuEntry(MoveLabel, targets));
            if (sel.Any(delegate(BoxItem i) { return i.Pinned; }))
                m.Add(new MenuEntry("Retirer de ce casier (les fichiers restent en place)", delegate
                {
                    foreach (var it in sel) { if (it.Pinned) mgr.Unpin(Cfg, it.Path); }
                }));
            if (Cfg.Kind != "recent" && sel.Any(delegate(BoxItem i) { return !i.Pinned && !i.Virtual; }))
            {
                m.Add(MenuEntry.Sep());
                m.Add(new MenuEntry("Envoyer à la Corbeille…", DeleteSelected));
            }
            menuOpen = true;
            try { PopupMenu.Show(Handle, p.X, p.Y, m); }
            finally { menuOpen = false; }
            EndPeekSoon();
        }

        public void ShowBoxMenu()
        {
            POINT p;
            Native.GetCursorPos(out p);
            var m = new List<MenuEntry>();
            m.Add(new MenuEntry("Renommer le casier…", RenameBox));

            var colors = new List<MenuEntry>();
            foreach (string k in Palette.Keys)
            {
                string key = k;
                colors.Add(MenuEntry.Check(Palette.Label(key), Cfg.Color == key, delegate { Cfg.Color = key; ApplyTheme(); RefreshItems(); mgr.SaveSoon(); }));
            }
            m.Add(new MenuEntry("Couleur", colors));

            if (Cfg.IsItemBox)
            {
                var views = new List<MenuEntry>();
                views.Add(MenuEntry.Check("Icônes", Cfg.View != "list", delegate { Cfg.View = "icons"; RefreshItems(); mgr.SaveSoon(); }));
                views.Add(MenuEntry.Check("Liste", Cfg.View == "list", delegate { Cfg.View = "list"; RefreshItems(); mgr.SaveSoon(); }));
                views.Add(MenuEntry.Sep());
                views.Add(MenuEntry.Check("Petites icônes", Cfg.IconSize == 32, delegate { Cfg.IconSize = 32; RefreshItems(); mgr.SaveSoon(); }));
                views.Add(MenuEntry.Check("Grandes icônes", Cfg.IconSize == 48, delegate { Cfg.IconSize = 48; RefreshItems(); mgr.SaveSoon(); }));
                views.Add(MenuEntry.Sep());
                views.Add(MenuEntry.Check("Hauteur automatique", Cfg.AutoHeight, delegate { Cfg.AutoHeight = !Cfg.AutoHeight; FitHeight(); mgr.SaveSoon(); }));
                m.Add(new MenuEntry("Affichage", views));

                var sorts = new List<MenuEntry>();
                sorts.Add(MenuEntry.Check("Nom", Cfg.Sort == "name", delegate { Cfg.Sort = "name"; RefreshItems(); mgr.SaveSoon(); }));
                sorts.Add(MenuEntry.Check("Type", Cfg.Sort == "type", delegate { Cfg.Sort = "type"; RefreshItems(); mgr.SaveSoon(); }));
                sorts.Add(MenuEntry.Check(Cfg.Kind == "recent" ? "Ouverture la plus récente" : "Date de modification", Cfg.Sort == "date", delegate { Cfg.Sort = "date"; RefreshItems(); mgr.SaveSoon(); }));
                m.Add(new MenuEntry("Trier par", sorts));
                m.Add(new MenuEntry("Filtrer…\tCtrl+F", delegate { OpenFilter(null); }));
            }
            if (Cfg.Kind == "free")
                m.Add(MenuEntry.Check("Règle de rangement automatique…", Cfg.Rule.Trim().Length > 0, EditRule));
            if (Cfg.Kind == "todo")
                m.Add(new MenuEntry("Effacer les tâches terminées", delegate
                {
                    Cfg.Tasks.RemoveAll(delegate(TodoItem t) { return t.Done; });
                    RenderTodo();
                    mgr.SaveSoon();
                }));

            m.Add(new MenuEntry(Expanded ? "Replier" : "Déplier", ToggleCollapsed));
            if (Cfg.Kind == "portal") m.Add(new MenuEntry("Ouvrir le dossier", delegate { ShellUtil.Open(Cfg.Folder); }));
            if (Cfg.IsItemBox) m.Add(new MenuEntry("Actualiser", delegate { IconLoader.ClearCache(); mgr.Rescan(); }));
            m.Add(MenuEntry.Sep());
            m.Add(new MenuEntry("Nouveau casier", mgr.NewBoxEntries()));
            m.Add(MenuEntry.Sep());
            m.Add(new MenuEntry("Supprimer ce casier…", delegate { mgr.DeleteBox(this); }));

            menuOpen = true;
            try { PopupMenu.Show(Handle, p.X, p.Y, m); }
            finally { menuOpen = false; }
            if (!IsMouseOver) ShowButtons(false);
            EndPeekSoon();
        }

        void RenameBox()
        {
            string t = Prompt.Ask("Renommer le casier", "Nom du casier :", Cfg.Title);
            if (t == null || t.Trim().Length == 0) return;
            Cfg.Title = t.Trim();
            titleText.Text = Cfg.Title;
            mgr.SaveSoon();
        }

        void EditRule()
        {
            string r = Prompt.Ask("Règle de rangement automatique",
                "Les éléments du bureau qui correspondent arrivent d'eux-mêmes dans ce casier.\nIndiquez des extensions et/ou des mots du nom, séparés par des espaces\n(exemple : .psd .ai facture). Laissez vide pour désactiver.", Cfg.Rule);
            if (r == null) return;
            Cfg.Rule = r.Trim();
            mgr.SaveSoon();
            mgr.Rescan();
        }

        void RenameItem(BoxItem it)
        {
            if (it.Virtual) return;
            string old = System.IO.Path.GetFileName(it.Path);
            string nn = Prompt.Ask("Renommer", "Nouveau nom :", old);
            if (nn == null) return;
            nn = nn.Trim();
            if (nn.Length == 0 || nn == old) return;
            mgr.RenamePath(it.Path, nn);
        }

        // ------------------------------------------------------------------ widgets: tasks and clock

        void RenderTodo()
        {
            todoList.Children.Clear();
            int left = 0;
            var iconFont = new FontFamily(IconFont);
            foreach (var task in Cfg.Tasks)
            {
                var t = task;
                if (!t.Done) left++;
                var check = new TextBlock { Text = t.Done ? "" : "", FontFamily = iconFont, FontSize = 15, Foreground = t.Done ? accentBrush : fgBrush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 6, 8, 0) };
                var text = new TextBlock { Text = t.Text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = t.Done ? dimBrush : fgBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 4, 5) };
                if (t.Done) text.TextDecorations = TextDecorations.Strikethrough;
                var del = new TextBlock { Text = "", FontFamily = iconFont, FontSize = 10, Foreground = dimBrush, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 4, 8, 4), Opacity = 0, ToolTip = "Supprimer la tâche", Background = Brushes.Transparent };
                var dock = new DockPanel();
                DockPanel.SetDock(check, Dock.Left);
                DockPanel.SetDock(del, Dock.Right);
                dock.Children.Add(check);
                dock.Children.Add(del);
                dock.Children.Add(text);
                var row = new Border { CornerRadius = new CornerRadius(5), Background = Brushes.Transparent, Child = dock, Cursor = Cursors.Hand };
                row.MouseEnter += delegate { row.Background = hoverBrush; del.Opacity = 1; };
                row.MouseLeave += delegate { row.Background = Brushes.Transparent; del.Opacity = 0; };
                row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    if (e.OriginalSource == del) Cfg.Tasks.Remove(t);
                    else t.Done = !t.Done;
                    RenderTodo();
                    mgr.SaveSoon();
                };
                todoList.Children.Add(row);
            }
            SetCount(left > 0 ? left.ToString() : "");
        }

        void UpdateClock()
        {
            DateTime now = DateTime.Now;
            clockTime.Text = now.ToString("HH:mm");
            string d = now.ToString("dddd d MMMM", CultureInfo.CurrentCulture);
            clockDate.Text = d.Length > 0 ? char.ToUpper(d[0]) + d.Substring(1) : d;
            clockTimer.Stop();
            clockTimer.Interval = TimeSpan.FromSeconds(60 - now.Second + 0.2); // wake up once a minute, right after it changes
            clockTimer.Start();
        }
    }
}
