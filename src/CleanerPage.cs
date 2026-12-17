using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopApp.Cleaning;

namespace DesktopApp
{
    /// <summary>The cleaner tab: the engine of the former Windows Cleaner app, shown in the hub's own style.</summary>
    internal class CleanerPage : HubPage
    {
        /// <summary>Bytes the last analysis found in the ticked categories; -1 before any analysis.</summary>
        public static long LastTotal = -1;

        public override string Key { get { return "nettoyeur"; } }
        public override string Title { get { return "Nettoyeur"; } }
        public override string Glyph { get { return ""; } }
        public override Color Accent { get { return Ui.Teal; } }

        class RowUi
        {
            public CheckBox Check;
            public TextBlock Primary, Secondary;
        }

        List<CleanItem> items;
        readonly Dictionary<CleanItem, RowUi> ui = new Dictionary<CleanItem, RowUi>();
        readonly bool elevated = Sys.IsElevated;
        TextBlock subtitle, totalText, totalNote;
        Button scanBtn, cleanBtn;
        CancellationTokenSource cts;
        bool busy, scannedOnce;

        public override bool Busy { get { return busy; } }

        public override FrameworkElement Build()
        {
            items = Catalog.Build();
            Selection.Apply(items);

            var body = new StackPanel();

            var top = new DockPanel();
            Border badge = Ui.Badge("", Ui.Teal, 54);
            badge.Margin = new Thickness(0, 0, 16, 0);
            top.Children.Add(badge);
            var totals = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            totalText = Ui.T("Lancez une analyse", 22, Ui.ForeB, FontWeights.SemiBold);
            totalText.FontFamily = Ui.Display;
            totals.Children.Add(totalText);
            totalNote = Ui.T("Elle ne supprime rien : elle mesure seulement ce qui peut être libéré.", 12.5, Ui.DimB);
            totals.Children.Add(totalNote);
            top.Children.Add(totals);
            body.Children.Add(Ui.Card(top));

            foreach (string group in new[] { Catalog.GroupWindows, Catalog.GroupBrowsers, Catalog.GroupApps })
            {
                var list = new StackPanel { Margin = new Thickness(-12, 8, -12, -6) };
                int n = 0;
                foreach (CleanItem item in items)
                {
                    if (item.Group != group) continue;
                    list.Children.Add(BuildRow(item));
                    n++;
                }
                if (n == 0) continue;
                var card = new StackPanel();
                card.Children.Add(Ui.H2(group));
                card.Children.Add(list);
                Border c = Ui.Card(card);
                c.Margin = new Thickness(0, 12, 0, 0);
                body.Children.Add(c);
            }

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            scanBtn = Ui.Ghost("", "Analyser", Scan);
            cleanBtn = Ui.Primary("", "Nettoyer", Clean);
            cleanBtn.Margin = new Thickness(10, 0, 0, 0);
            cleanBtn.IsEnabled = false;
            actions.Children.Add(scanBtn);
            actions.Children.Add(cleanBtn);

            return Frame("Temporaires, caches, Corbeille. Jamais vos documents.", out subtitle, actions, Ui.Scroll(body));
        }

        FrameworkElement BuildRow(CleanItem item)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });

            var r = new RowUi();
            r.Check = Ui.Check(item.IsChecked);
            r.Check.IsHitTestVisible = false; // the whole row is the click target
            r.Check.VerticalAlignment = VerticalAlignment.Top;
            r.Check.Margin = new Thickness(0, 2, 0, 0);
            grid.Children.Add(r.Check);

            var texts = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            texts.Children.Add(Ui.T(item.Name, 13.5, Ui.ForeB));
            TextBlock d = Ui.Para(item.Description, 12, Ui.DimB);
            d.Margin = new Thickness(0, 1, 0, 0);
            texts.Children.Add(d);
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            r.Primary = Ui.T(item.Primary, 13, Ui.ForeB, FontWeights.SemiBold);
            r.Primary.HorizontalAlignment = HorizontalAlignment.Right;
            right.Children.Add(r.Primary);
            r.Secondary = Ui.T("", 11.5, Ui.DimB);
            r.Secondary.HorizontalAlignment = HorizontalAlignment.Right;
            r.Secondary.TextWrapping = TextWrapping.Wrap;
            r.Secondary.TextAlignment = TextAlignment.Right;
            right.Children.Add(r.Secondary);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            ui[item] = r;
            Border row = Ui.Row(grid);
            row.Cursor = System.Windows.Input.Cursors.Hand;
            row.MouseLeftButtonUp += delegate
            {
                if (busy) return;
                item.IsChecked = !item.IsChecked;
                r.Check.IsChecked = item.IsChecked;
                Selection.Save(items);
                UpdateTotal();
            };
            return row;
        }

        void Refresh(CleanItem item)
        {
            RowUi r;
            if (!ui.TryGetValue(item, out r)) return;
            r.Primary.Text = item.Primary;
            r.Secondary.Text = item.Secondary;
            r.Secondary.Visibility = string.IsNullOrEmpty(item.Secondary) ? Visibility.Collapsed : Visibility.Visible;
            bool unavailable = item.Blocked || (item.NeedsAdmin && !elevated && item.Scanned && item.Files == 0);
            r.Primary.Foreground = unavailable ? Ui.DimB : (item.Scanned && item.Bytes > 0 ? Ui.B(Ui.Teal) : Ui.ForeB);
        }

        void UpdateTotal()
        {
            if (!scannedOnce) return;
            long bytes = 0, files = 0;
            int actions = 0;
            foreach (CleanItem item in items)
            {
                if (!item.IsChecked || !item.Scanned || item.Blocked) continue;
                if (item.IsAction) { actions++; continue; }
                bytes += item.Bytes;
                files += item.Files;
            }
            LastTotal = bytes;
            if (busy) return;
            totalText.Text = bytes > 0 ? Loc.F("{0} à libérer", Fr.Size(bytes)) : Loc.S("Rien à nettoyer dans la sélection");
            totalNote.Text = bytes > 0
                ? Loc.F("{0} dans les catégories cochées{1}.", Fr.Count(files, "fichier", "fichiers"), actions > 0 ? Loc.F(", plus {0}", Fr.Count(actions, "action", "actions")) : "")
                : Loc.S("Cochez d'autres catégories, ou revenez plus tard.");
            cleanBtn.IsEnabled = bytes > 0 || actions > 0;
        }

        public override void Command(string name)
        {
            if (name == "scan") Scan();
        }

        void Scan()
        {
            if (busy) return;
            busy = true;
            scannedOnce = true;
            cts = new CancellationTokenSource();
            scanBtn.IsEnabled = false;
            cleanBtn.IsEnabled = false;
            Ui.SetLabel(scanBtn, null, "Analyse…");
            totalText.Text = Loc.S("Analyse en cours…");
            totalNote.Text = Loc.S("Rien n'est supprimé pendant l'analyse.");
            foreach (CleanItem item in items) { item.ResetScan(); Refresh(item); }

            var list = new List<CleanItem>(items);
            Dispatcher disp = Hub.Dispatcher;
            CancellationToken token = cts.Token;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    foreach (CleanItem item in list)
                    {
                        CleanItem it = item;
                        disp.Invoke(new Action(delegate { it.MarkScanning(); Refresh(it); }));
                        Stats s = null;
                        try { s = CleanEngine.Scan(it, token); }
                        catch (OperationCanceledException) { break; }
                        catch (Exception) { s = new Stats(); }
                        disp.Invoke(new Action(delegate { it.MarkScanned(s, elevated); Refresh(it); }));
                    }
                }
                catch (Exception ex) { Log.Write("Analyse du nettoyeur : " + ex.Message); }
                finally
                {
                    disp.BeginInvoke(new Action(delegate
                    {
                        busy = false;
                        scanBtn.IsEnabled = true;
                        Ui.SetLabel(scanBtn, null, "Analyser à nouveau");
                        UpdateTotal();
                    }));
                }
            });
        }

        void Clean()
        {
            if (busy || Services.ReadOnly) return;
            var todo = new List<CleanItem>();
            long bytes = 0;
            bool bin = false;
            foreach (CleanItem item in items)
            {
                if (!item.IsChecked || !item.Scanned || item.Blocked) continue;
                if (!item.IsAction && item.Files == 0) continue;
                todo.Add(item);
                if (!item.IsAction) bytes += item.Bytes;
                if (item.Id == "recycle") bin = true;
            }
            if (todo.Count == 0) return;
            string message = Loc.F("{0} dans {1} vont être supprimés définitivement.", Fr.Size(bytes), Fr.Count(todo.Count, "catégorie", "catégories"))
                + (bin ? Loc.S("\n\nLa Corbeille sera vidée : ce qu'elle contient ne pourra plus être récupéré.") : "")
                + Loc.S("\n\nLes fichiers en cours d'utilisation sont conservés.");
            if (!Ui.Confirm(Hub, "Nettoyer maintenant ?", message, "Nettoyer", true)) return;

            busy = true;
            cts = new CancellationTokenSource();
            scanBtn.IsEnabled = false;
            cleanBtn.IsEnabled = false;
            totalText.Text = Loc.S("Nettoyage en cours…");
            totalNote.Text = "";
            Dispatcher disp = Hub.Dispatcher;
            CancellationToken token = cts.Token;
            ThreadPool.QueueUserWorkItem(delegate
            {
                long freed = 0;
                int kept = 0;
                try
                {
                    foreach (CleanItem item in todo)
                    {
                        CleanItem it = item;
                        disp.Invoke(new Action(delegate { it.MarkCleaning(); Refresh(it); }));
                        Stats s = null;
                        try { s = CleanEngine.Clean(it, token); }
                        catch (OperationCanceledException) { break; }
                        catch (Exception) { s = new Stats(); }
                        freed += s.Bytes;
                        kept += s.Skipped;
                        disp.Invoke(new Action(delegate { it.MarkCleaned(s); Refresh(it); }));
                    }
                }
                catch (Exception ex) { Log.Write("Nettoyage : " + ex.Message); }
                finally
                {
                    disp.BeginInvoke(new Action(delegate
                    {
                        busy = false;
                        scanBtn.IsEnabled = true;
                        LastTotal = 0;
                        totalText.Text = Loc.F("{0} libérés", Fr.Size(freed));
                        totalNote.Text = kept > 0
                            ? Fr.Count(kept, "fichier en cours d'utilisation a été conservé.", "fichiers en cours d'utilisation ont été conservés.")
                            : "Nettoyage terminé.";
                    }));
                }
            });
        }

        public override string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("total=" + LastTotal + " elevated=" + elevated + " | " + totalText.Text + " | " + totalNote.Text);
            foreach (CleanItem item in items)
                sb.AppendLine(item.Id + " | checked=" + item.IsChecked + " | " + item.Primary + " | " + item.Secondary + " | bytes=" + item.Bytes + " files=" + item.Files);
            return sb.ToString();
        }
    }
}
