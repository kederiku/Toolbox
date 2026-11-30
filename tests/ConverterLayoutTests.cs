using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static ProgressBar RowProgress(ListBoxItem item)
        {
            var border = (Border)VisualTreeHelper.GetChild(item, 0);
            var presenter = (ContentPresenter)border.Child;
            return (ProgressBar)presenter.ContentTemplate.FindName("FileProgress", presenter);
        }

        static void CheckConverterLayouts()
        {
            var window = new Shell(() => new List<Device>()).Window;
            try
            {
                ShowNavigationWindow(window);
                var catalog = (FrameworkElement)window.FindName("OtherPage");
                foreach (var tool in new[] {
                    new { Prefix = "Image", Action = "Convertir une image" },
                    new { Prefix = "Video", Action = "Convertir une vidéo" },
                    new { Prefix = "Audio", Action = "Convertir un fichier audio" },
                    new { Prefix = "Metadata", Action = "Ouvrir le nettoyeur" }
                })
                {
                    window.Width = 1100;
                    UpdateNavigationLayout(window);
                    ClickVisible(FindAction(catalog, tool.Action));
                    var workspace = window.FindName(tool.Prefix + "Workspace") as Grid;
                    var source = window.FindName(tool.Prefix + "SourcePane") as Border;
                    var settings = window.FindName(tool.Prefix + "Settings") as Border;
                    Check(workspace != null && source != null && settings != null, tool.Action + " présente une source et des réglages");
                    bool metadata = tool.Prefix == "Metadata";
                    var drop = (Border)window.FindName(tool.Prefix + (metadata ? "Drop" : "DropZone"));
                    if (!metadata)
                    {
                        foreach (int width in new[] { 1100, 415 })
                        {
                            window.Width = width;
                            UpdateNavigationLayout(window);
                            var choose = (Button)window.FindName(tool.Prefix + "Choose");
                            var save = (Button)window.FindName(tool.Prefix + "Save");
                            Check(drop.AllowDrop && choose.IsVisible && choose.IsEnabled && !settings.IsVisible && !save.IsVisible,
                                tool.Action + " propose uniquement de déposer ou de choisir les fichiers à " + width);
                            Check(!((Border)window.FindName(tool.Prefix + "Footer")).IsVisible,
                                tool.Action + " laisse la zone de choix libre avant toute sélection");
                        }
                    }
                    if (!metadata) CheckConverterReadFailure(window, tool.Prefix, drop, settings);
                    DropConverterFiles(drop, @"C:\Photos\Jardin.jpg", @"C:\Photos\Terrasse.jpg");
                    var list = (ListBox)window.FindName(tool.Prefix + (metadata ? "Items" : "BatchFiles"));
                    var view = (StackPanel)window.FindName(tool.Prefix + "View");
                    foreach (int width in new[] { 1100, 415 })
                    {
                        window.Width = width;
                        UpdateNavigationLayout(window);
                        var input = source.TransformToAncestor(workspace).TransformBounds(new Rect(source.RenderSize));
                        var options = settings.TransformToAncestor(workspace).TransformBounds(new Rect(settings.RenderSize));
                        bool wide = width == 1100;
                        Check(source.IsVisible && settings.IsVisible && (wide ? workspace.ActualWidth >= 650 : workspace.ActualWidth < 650),
                            tool.Action + " dispose de ses deux panneaux à " + width);
                        bool sideBySide = options.Left >= input.Right - 1 && options.Top < input.Bottom && input.Top < options.Bottom;
                        bool stacked = options.Top >= input.Bottom - 1 && options.Left < input.Right && input.Left < options.Right;
                        Check(wide ? sideBySide : stacked, tool.Action + " adapte ses deux panneaux à " + width);
                        Check(options.Left >= -1 && options.Right <= workspace.ActualWidth + 1,
                            tool.Action + " contient les réglages dans la largeur de la page");
                        var formats = (ComboBox)window.FindName(tool.Prefix + "Format");
                        var save = (Button)window.FindName(tool.Prefix + "Save");
                        var controls = Descendants(settings).OfType<Control>().Where(control =>
                            control.IsVisible && (control is ComboBox || control is Button)).ToArray();
                        Check((metadata ? controls.Contains(save) : controls.Contains(formats)) && controls.All(control => {
                            var bounds = control.TransformToAncestor(settings).TransformBounds(new Rect(control.RenderSize));
                            return bounds.Width > 0 && bounds.Left >= -1 && bounds.Right <= settings.ActualWidth + 1;
                        }), tool.Action + " conserve ses réglages dans la largeur du panneau");
                        var queue = list.TransformToAncestor(view).TransformBounds(new Rect(list.RenderSize));
                        var panes = workspace.TransformToAncestor(view).TransformBounds(new Rect(workspace.RenderSize));
                        var files = source.TransformToAncestor(view).TransformBounds(new Rect(source.RenderSize));
                        var output = settings.TransformToAncestor(view).TransformBounds(new Rect(settings.RenderSize));
                        Check(list.IsVisible && list.Items.Count == 2 && (metadata
                            ? Math.Abs(queue.Width - panes.Width) < 2 && queue.Top >= panes.Bottom - 1
                            : Math.Abs(queue.Width - files.Width) < 2 && Math.Abs(queue.Left - files.Left) < 2 &&
                                queue.Top >= files.Bottom - 1 && (wide ? queue.Right <= output.Left : queue.Bottom <= output.Top)),
                            tool.Action + " garde la liste dans la zone des fichiers");
                        if (!metadata)
                        {
                            var choose = (Button)window.FindName(tool.Prefix + "Choose");
                            var details = (TextBlock)window.FindName(tool.Prefix + "Details");
                            var footer = (Border)window.FindName(tool.Prefix + "Footer");
                            var scroll = (ScrollViewer)window.FindName("Scroll");
                            Check(details.IsVisible && details.Text.Length > 0 && choose.IsVisible && choose.IsEnabled &&
                                formats.IsVisible && formats.IsEnabled && save.IsVisible && save.IsEnabled &&
                                footer.IsAncestorOf(save) && !scroll.IsAncestorOf(footer),
                                tool.Action + " donne accès à la commande de conversion hors du défilement");
                            CheckConverterTabOrder(window, choose, list, formats, save);
                        }
                        var first = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                        var second = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
                        Check(first != null && second != null && second.TranslatePoint(new Point(), list).Y >=
                            first.TranslatePoint(new Point(0, first.ActualHeight), list).Y - 1 &&
                            RowProgress(first) != null && RowProgress(second) != null,
                            tool.Action + " empile les fichiers avec une barre chacun");
                        if (wide)
                        {
                            var row = (BatchFile)list.Items[0];
                            row.Set(BatchFileState.Running, "Lecture", "");
                            row.Report(FileProgress.Conversion(42.7));
                            row.Report(FileProgress.Conversion(41));
                            UpdateNavigationLayout(window);
                            Check(RowProgress(first).Value == 42 && row.ProgressLabel == "42 %" && RowProgress(second).Value == 0,
                                tool.Action + " actualise uniquement la barre du fichier actif");
                        }
                    }
                    ClickVisible((Button)window.FindName("CrumbHome"));
                    if (!metadata)
                    {
                        Check(!((Border)window.FindName(tool.Prefix + "Footer")).IsVisible,
                            tool.Action + " masque sa barre au retour au catalogue");
                        ClickVisible((Button)window.FindName("BackNav"));
                        Check(list.Items.Count == 2 && ((Button)window.FindName(tool.Prefix + "Save")).IsEnabled,
                            tool.Action + " conserve le lot pendant la consultation du catalogue");
                        CheckEditingConverterBatch(window, tool.Prefix, drop, list, settings);
                        CheckLargeConverterLayout(window, tool.Prefix, drop);
                        ClickVisible((Button)window.FindName("CrumbHome"));
                    }
                }
            }
            finally { window.Close(); }
        }

        static void CheckConverterTabOrder(Window window, Button choose, ListBox list, ComboBox formats, Button save)
        {
            choose.Focus();
            // Tab traverse aussi la commande de remplacement et les champs propres au média.
            int stage = 0;
            for (int step = 0; step < 20; step++)
            {
                var current = FocusManager.GetFocusedElement(window) as UIElement;
                if (current == null || !current.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))) break;
                var focused = FocusManager.GetFocusedElement(window) as DependencyObject;
                if (stage == 0 && (focused == list || (focused != null && list.IsAncestorOf(focused)))) stage++;
                if (stage == 1 && focused == formats) stage++;
                if (focused == save) break;
            }
            Check(stage == 2 && FocusManager.GetFocusedElement(window) == save,
                "Tab parcourt les fichiers, les réglages puis l’action de conversion");
        }

        static void CheckLargeConverterLayout(Window window, string prefix, Border drop)
        {
            var list = (ListBox)window.FindName(prefix + "BatchFiles");
            var footer = (Border)window.FindName(prefix + "Footer");
            var scroll = (ScrollViewer)window.FindName("Scroll");
            var save = (Button)window.FindName(prefix + "Save");
            DropConverterFiles(drop, Enumerable.Range(1, 150).Select(i =>
                @"C:\Photos\" + i + "-" + new string('a', 110) + ".jpg").ToArray());
            double previousHeight = window.Height;
            try
            {
                window.Height = 390;
                foreach (int width in new[] { 415, 1100 })
                {
                    window.Width = width;
                    scroll.ScrollToHome();
                    UpdateNavigationLayout(window);
                    double top = footer.TranslatePoint(new Point(), window).Y;
                    list.ScrollIntoView(list.Items[149]);
                    scroll.ScrollToEnd();
                    UpdateNavigationLayout(window);
                    var bounds = save.TransformToAncestor(window).TransformBounds(new Rect(save.RenderSize));
                    Check(list.Items.Count == 150 && scroll.VerticalOffset > 0 &&
                        Math.Abs(footer.TranslatePoint(new Point(), window).Y - top) < 1 &&
                        scroll.TranslatePoint(new Point(0, scroll.ActualHeight), window).Y <= top + 1 &&
                        bounds.Top >= top && bounds.Bottom <= window.ActualHeight && bounds.Right <= window.ActualWidth,
                        prefix + " garde l’action visible lorsque le lot de 150 fichiers défile à " + width);
                }
            }
            finally
            {
                window.Height = previousHeight;
                UpdateNavigationLayout(window);
            }
        }

        static void DropConverterFiles(Border drop, params string[] paths)
        {
            var files = new DataObject(DataFormats.FileDrop, paths);
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
                new object[] { files, DragDropKeyStates.None, DragDropEffects.Copy, drop, new Point() }, null);
            args.RoutedEvent = DragDrop.DropEvent;
            drop.RaiseEvent(args);
        }

        static void CheckEditingConverterBatch(Window window, string prefix, Border drop, ListBox list, Border settings)
        {
            var before = list.Items.Cast<BatchFile>().Select(file => file.Source).ToArray();
            string third = @"C:\Photos\Cour.jpg", fourth = @"C:\Photos\Entrée.jpg";
            DropConverterFiles(drop, before[0].ToUpperInvariant(), third, fourth, third);
            Check(list.Items.Cast<BatchFile>().Select(file => file.Source).SequenceEqual(before.Concat(new[] { third, fourth })),
                prefix + " ajoute les nouveaux fichiers à la suite et ignore les doublons Windows");
            var choose = (Button)window.FindName(prefix + "Choose");
            var replace = window.FindName(prefix + "Replace") as Button;
            var remove = window.FindName(prefix + "RemoveSources") as Button;
            Check(Equals(choose.Content, "Ajouter des fichiers…") && choose.IsVisible && choose.IsEnabled
                && replace != null && replace.IsVisible && replace.IsEnabled && remove != null && remove.IsVisible,
                prefix + " distingue les commandes d’ajout, de remplacement et de retrait");
            list.UnselectAll();
            Check(!remove.IsEnabled, prefix + " attend la sélection des lignes à retirer");
            list.SelectedItems.Add(list.Items[0]);
            list.SelectedItems.Add(list.Items[2]);
            ClickVisible(remove);
            Check(list.Items.Cast<BatchFile>().Select(file => file.Source).SequenceEqual(new[] { before[1], fourth }),
                prefix + " retire uniquement les deux lignes sélectionnées et garde l’ordre du lot");
            list.SelectAll();
            ClickVisible(remove);
            Check(list.Items.Count == 0 && !list.IsVisible && !settings.IsVisible && choose.IsVisible && choose.IsEnabled
                && !((Button)window.FindName(prefix + "Save")).IsVisible && !replace.IsVisible,
                prefix + " retrouve la sélection initiale après le retrait de tous les fichiers");
        }

        static void CheckSingleConverterSource(Window window, string prefix, string source)
        {
            Check(((TextBlock)window.FindName(prefix + "Name")).Text == System.IO.Path.GetFileName(source)
                && ((TextBlock)window.FindName(prefix + "Details")).Text.Length > 0
                && ((Border)window.FindName(prefix + "Settings")).Visibility == Visibility.Visible
                && ((ListBox)window.FindName(prefix + "BatchFiles")).Visibility == Visibility.Collapsed
                && ((Button)window.FindName(prefix + "Save")).IsEnabled,
                prefix + " affiche les détails du fichier lu et ses réglages de sortie individuels");
        }

        static void CheckConverterReadFailure(Window window, string prefix, Border drop, Border settings)
        {
            var status = (TextBlock)window.FindName(prefix + "Status");
            var progress = (ProgressBar)window.FindName(prefix + "Progress");
            var cancel = (Button)window.FindName(prefix + "Cancel");
            var choose = (Button)window.FindName(prefix + "Choose");
            bool readingVisible = false;
            DependencyPropertyChangedEventHandler observe = delegate {
                if (!cancel.IsVisible) return;
                window.UpdateLayout();
                readingVisible = progress.IsVisible && status.IsVisible && status.Text.Length > 0 && !settings.IsVisible;
            };
            cancel.IsVisibleChanged += observe;
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            try
            {
                // Ce chemin Windows invalide échoue avant le lancement d’un moteur de conversion.
                DropConverterFiles(drop, @"C:\fichier|invalide");
                WaitForVideoPage(window, () => choose.IsEnabled && !progress.IsVisible);
                Check(readingVisible && !cancel.IsVisible && !settings.IsVisible && status.IsVisible && status.Text.Length > 0,
                    prefix + " affiche la progression et l’annulation de la lecture, puis son erreur avant les réglages" +
                    " (lecture " + readingVisible + ", annulation " + cancel.IsVisible + ", réglages " + settings.IsVisible +
                    ", erreur " + status.IsVisible + " " + status.Text + ")");
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
                cancel.IsVisibleChanged -= observe;
            }
        }
    }
}
