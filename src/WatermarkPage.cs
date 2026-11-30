using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AtelierPC
{
    internal sealed partial class Shell
    {
        NavigationPage CreateWatermarkPage()
        {
            var page = new WatermarkPage(Window);
            return new NavigationPage("WatermarkNav", Get<StackPanel>("WatermarkView"), "Ajouter un filigrane", "\uE8D2",
                "Inscrivez votre texte sur un PDF, un document Word ou une image et enregistrez une copie.") {
                Category = "Fichiers", OpenLabel = "Ajouter un filigrane", PrimaryAction = Get<Button>("WatermarkChoose"), OnLeave = page.Leave
            };
        }
    }

    internal sealed class WatermarkPage
    {
        readonly Window window;
        readonly TextBox text;
        readonly ComboBox position;
        readonly RadioButton light, repeated;
        readonly Slider size, opacity;
        readonly TextBlock status, name, notice;
        readonly Button choose, save, cancel, folder;
        readonly DispatcherTimer previewTimer;
        WatermarkSource source;
        FileStream original;
        CancellationTokenSource operation;
        string savedDirectory;
        bool leaving, closeAfterOperation, copyJustSaved;

        T Get<T>(string suffix) where T : FrameworkElement { return (T)window.FindName("Watermark" + suffix); }

        internal WatermarkPage(Window owner)
        {
            window = owner;
            text = Get<TextBox>("Text"); position = Get<ComboBox>("Position");
            light = Get<RadioButton>("Light"); repeated = Get<RadioButton>("Repeat");
            size = Get<Slider>("Size"); opacity = Get<Slider>("Opacity");
            status = Get<TextBlock>("Status"); name = Get<TextBlock>("Name"); notice = Get<TextBlock>("Notice");
            choose = Get<Button>("Choose"); save = Get<Button>("Save"); cancel = Get<Button>("Cancel"); folder = Get<Button>("Folder");
            previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
            previewTimer.Tick += delegate { previewTimer.Stop(); DrawPreview(); };
            text.TextChanged += delegate { SettingsChanged(); };
            repeated.Checked += delegate { SettingsChanged(); };
            repeated.Unchecked += delegate { SettingsChanged(); };
            position.SelectionChanged += delegate { SettingsChanged(); };
            light.Checked += delegate { SettingsChanged(); };
            light.Unchecked += delegate { SettingsChanged(); };
            size.ValueChanged += delegate { SettingsChanged(); };
            opacity.ValueChanged += delegate { SettingsChanged(); };
            choose.Click += ChooseFile;
            Get<Button>("Replace").Click += ChooseFile;
            Get<Button>("Enlarge").Click += delegate { EnlargePreview(); };
            Get<Button>("CompactEnlarge").Click += delegate { EnlargePreview(); };
            var drop = Get<Border>("Drop");
            drop.PreviewDragOver += delegate(object sender, DragEventArgs e) {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                bool allowed = operation == null && files != null && files.Length == 1;
                e.Effects = allowed ? DragDropEffects.Copy : DragDropEffects.None;
                drop.Tag = allowed ? "Drag" : null;
                e.Handled = true;
            };
            drop.DragLeave += delegate { drop.Tag = null; };
            drop.Drop += async delegate(object sender, DragEventArgs e) {
                e.Handled = true;
                drop.Tag = null;
                if (operation != null) return;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length != 1) { ShowMessage("Déposez un seul fichier à la fois.", true); return; }
                await LoadAsync(files[0]);
            };
            save.Click += async delegate {
                if (!save.IsEnabled) return;
                string ext = source.Extension;
                var dialog = new SaveFileDialog {
                    Title = "Enregistrer la copie avec filigrane", DefaultExt = ext, Filter = "Copie (" + ext + ")|*" + ext,
                    FileName = Path.GetFileNameWithoutExtension(original.Name) + "-filigrane" + ext,
                    InitialDirectory = Path.GetDirectoryName(original.Name), OverwritePrompt = true
                };
                if (dialog.ShowDialog(window) == true) await SaveAsync(dialog.FileName, File.Exists(dialog.FileName));
            };
            cancel.Click += delegate {
                if (operation == null) return;
                bool moveFocus = cancel.IsKeyboardFocusWithin;
                operation.Cancel();
                ShowMessage("Annulation en cours…");
                if (moveFocus) status.Focus();
                cancel.IsEnabled = false;
            };
            folder.Click += delegate {
                if (savedDirectory == null) return;
                try { using (Process.Start(new ProcessStartInfo(savedDirectory) { UseShellExecute = true, Verb = "open" })) { } }
                catch (Win32Exception ex) { ShowMessage(ex.Message, true); }
            };
            var workspace = Get<Grid>("Workspace");
            workspace.SizeChanged += delegate(object sender, SizeChangedEventArgs e) {
                if (!e.WidthChanged || e.NewSize.Width <= 0) return;
                bool compact = e.NewSize.Width < 690;
                var pane = Get<Border>("SettingsPane");
                Grid.SetColumn(pane, compact ? 0 : 1);
                Grid.SetRow(pane, compact ? 1 : 0);
                workspace.ColumnDefinitions[1].Width = compact ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
                Get<Border>("PreviewPane").Margin = compact ? new Thickness(0, 0, 0, 12) : new Thickness(0, 0, 14, 0);
                Get<Grid>("Artwork").Tag = compact ? "Compact" : null;
                Get<Grid>("Stage").MinHeight = compact ? 180 : 274;
                Get<Viewbox>("Sheet").MaxHeight = compact ? 220 : 420;
            };
            UpdateNotice.WaitForTool(window, () => operation != null);
            window.Closing += delegate(object sender, CancelEventArgs e) {
                if (e.Cancel || operation == null) return;
                e.Cancel = true;
                closeAfterOperation = true;
                Leave();
            };
            window.Closed += delegate { Leave(); };
            SettingsChanged();
        }

        async void ChooseFile(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Title = "Choisir un document ou une image", Filter = "Documents et images|*.*|PDF et Word|*.pdf;*.docx|Images courantes|*.jpg;*.jpeg;*.png;*.gif;*.webp;*.tif;*.tiff;*.heic;*.heif;*.avif;*.bmp" };
            if (dialog.ShowDialog(window) == true) await LoadAsync(dialog.FileName);
        }

        internal async Task LoadAsync(string path)
        {
            if (operation != null) return;
            Begin("Lecture du fichier…");
            var token = operation.Token;
            FileStream nextFile = null;
            WatermarkSource nextSource = null;
            bool loaded = false;
            try
            {
                nextSource = await Task.Run<WatermarkSource>(delegate {
                    token.ThrowIfCancellationRequested();
                    nextFile = File.OpenRead(path);
                    token.ThrowIfCancellationRequested();
                    switch (Path.GetExtension(path).ToLowerInvariant())
                    {
                        case ".pdf": return new PdfWatermark(path, token);
                        case ".docx": return new WordWatermark(path, token);
                        case ".doc": throw new NotSupportedException("Enregistrez d’abord cet ancien document Word au format .docx.");
                        default: return new ImageWatermark(path, token);
                    }
                }, token);
                token.ThrowIfCancellationRequested();
                ClearSource();
                original = nextFile;
                source = nextSource;
                nextFile = null;
                nextSource = null;
                name.Text = Path.GetFileName(path);
                name.ToolTip = path;
                notice.Text = source is WordWatermark ? "" : source.Notice;
                Get<Image>("Background").Source = source.Preview;
                ShowMessage("");
                DrawPreview();
                loaded = true;
            }
            catch (OperationCanceledException) { ShowMessage("Lecture annulée."); }
            catch (Exception ex) { ShowMessage("Impossible d’ouvrir « " + Path.GetFileName(path) + " ». " + ex.Message, true); }
            finally
            {
                if (nextSource != null) nextSource.Dispose();
                if (nextFile != null) nextFile.Dispose();
                End();
                if (loaded && !leaving && text.IsVisible && String.IsNullOrWhiteSpace(text.Text)) text.Focus();
            }
        }

        internal async Task SaveAsync(string destination, bool overwrite)
        {
            if (!save.IsEnabled) return;
            var options = Options();
            Begin("Enregistrement de la copie…");
            try
            {
                var token = operation.Token;
                string path = original.Name;
                await Task.Run(() => source.Save(path, destination, overwrite, options, token), token);
                savedDirectory = Path.GetDirectoryName(destination);
                ShowMessage("Copie enregistrée · " + Path.GetFileName(destination), saved: true);
                status.ToolTip = destination;
            }
            catch (OperationCanceledException) { ShowMessage("Enregistrement annulé."); }
            catch (Exception ex) { ShowMessage(ex.Message, true); }
            finally { End(); }
        }

        WatermarkOptions Options()
        {
            return new WatermarkOptions(text.Text, repeated.IsChecked == true, (WatermarkPosition)position.SelectedIndex,
                size.Value / 100, opacity.Value / 100, light.IsChecked == true ? WatermarkTone.Light : WatermarkTone.Dark);
        }

        void SettingsChanged()
        {
            Get<Label>("SizeLabel").Content = "Taille · " + size.Value.ToString("0") + " %";
            Get<Label>("OpacityLabel").Content = "Opacité · " + opacity.Value.ToString("0") + " %";
            Get<StackPanel>("PositionRow").Visibility = repeated.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            if (savedDirectory != null) { savedDirectory = null; ShowMessage(""); }
            Refresh();
            if (source == null) return;
            previewTimer.Stop();
            previewTimer.Start();
        }

        void DrawPreview()
        {
            if (source == null) return;
            double scale = Math.Min(720 / source.Width, 520 / source.Height);
            var paper = Get<Grid>("Paper");
            bool darkSimulation = source is WordWatermark && light.IsChecked == true;
            paper.Background = source is ImageWatermark ? (Brush)paper.FindResource("WatermarkTransparency")
                : darkSimulation ? (Brush)window.FindResource("InkBrush") : Brushes.White;
            Get<TextBlock>("Caption").Text = source is WordWatermark
                ? (darkSimulation ? "Simulation du placement · fond foncé" : "Simulation du placement")
                : source is PdfWatermark ? "Document PDF" : String.Format("{0:0} × {1:0} px", source.Width, source.Height);
            int w = Math.Max(1, (int)Math.Round(source.Width * scale)), h = Math.Max(1, (int)Math.Round(source.Height * scale));
            paper.Width = w;
            paper.Height = h;
            var overlay = Get<Image>("Overlay");
            overlay.Source = null;
            if (!String.IsNullOrWhiteSpace(text.Text))
            {
                try { overlay.Source = WatermarkArt.Render(w, h, Options()); }
                catch (Exception ex) { ShowMessage("Aperçu indisponible. " + ex.Message, true); }
            }
        }

        void EnlargePreview()
        {
            if (source == null || operation != null) return;
            if (previewTimer.IsEnabled) { previewTimer.Stop(); DrawPreview(); }
            var monitor = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle).WorkingArea;
            var work = PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice.Transform(new Vector(monitor.Width, monitor.Height));
            var dialog = new Window {
                Owner = window, Title = "Aperçu · " + name.Text, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(1100, work.X), Height = Math.Min(820, work.Y), ShowInTaskbar = false,
                FontFamily = window.FontFamily, FontSize = window.FontSize, Background = (Brush)window.FindResource("CanvasBrush")
            };
            var layout = new DockPanel { Margin = new Thickness(16) };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var close = new Button { Content = "Fermer", IsCancel = true, Style = (Style)window.FindResource("Action") };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new TextBlock { Text = name.Text + " · " + Get<TextBlock>("Caption").Text,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
                FontWeight = FontWeights.SemiBold, Foreground = (Brush)window.FindResource("TextBrush") });
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);
            double scale = Math.Min(1600 / source.Width, 1200 / source.Height);
            int width = Math.Max(1, (int)Math.Round(source.Width * scale)), height = Math.Max(1, (int)Math.Round(source.Height * scale));
            var paper = new Grid { Width = width, Height = height, ClipToBounds = true, Background = Get<Grid>("Paper").Background };
            paper.Children.Add(new Image { Source = source.Preview, Stretch = Stretch.Fill });
            if (!String.IsNullOrWhiteSpace(text.Text))
            {
                BitmapSource overlay;
                try { overlay = WatermarkArt.Render(width, height, Options()); }
                catch (Exception ex) { ShowMessage("Aperçu indisponible. " + ex.Message, true); return; }
                paper.Children.Add(new Image { Source = overlay, Stretch = Stretch.Fill });
            }
            layout.Children.Add(new Viewbox { Child = paper, Stretch = Stretch.Uniform });
            dialog.Content = layout;
            dialog.ContentRendered += delegate { close.Focus(); };
            dialog.ShowDialog();
        }

        void Begin(string message)
        {
            bool moveFocus = Get<StackPanel>("View").IsKeyboardFocusWithin;
            operation = new CancellationTokenSource();
            leaving = false;
            ShowMessage(message);
            Refresh();
            if (moveFocus) cancel.Focus();
            if (cancel.IsVisible) cancel.BringIntoView();
        }

        void End()
        {
            bool moveFocus = cancel.IsKeyboardFocusWithin || status.IsKeyboardFocusWithin;
            operation.Dispose();
            operation = null;
            if (leaving) { ClearSource(); ShowMessage(""); }
            Refresh();
            if (!leaving && Get<StackPanel>("View").IsVisible)
            {
                if (status.Text.Length > 0)
                {
                    Get<Border>("Feedback").BringIntoView();
                    if (moveFocus)
                    {
                        if (copyJustSaved && folder.IsVisible) folder.Focus();
                        else status.Focus();
                    }
                }
                else if (moveFocus) text.Focus();
            }
            if (closeAfterOperation) window.Dispatcher.BeginInvoke(new Action(window.Close));
        }

        void Refresh()
        {
            bool hasFile = source != null;
            var whenLoaded = hasFile ? Visibility.Visible : Visibility.Collapsed;
            choose.IsEnabled = Get<StackPanel>("Settings").IsEnabled = operation == null;
            Get<Button>("Replace").IsEnabled = Get<Button>("Enlarge").IsEnabled = operation == null;
            save.IsEnabled = operation == null && source != null && !String.IsNullOrWhiteSpace(text.Text);
            cancel.Visibility = operation == null ? Visibility.Collapsed : Visibility.Visible;
            cancel.IsEnabled = operation != null && !operation.IsCancellationRequested;
            folder.Visibility = savedDirectory != null && operation == null ? Visibility.Visible : Visibility.Collapsed;
            Get<ProgressBar>("Progress").Visibility = cancel.Visibility;
            Get<Button>("Enlarge").Visibility = Get<Button>("Replace").Visibility = whenLoaded;
            Get<StackPanel>("FileInfo").Visibility = Get<Border>("Canvas").Visibility = whenLoaded;
            Get<StackPanel>("Placeholder").Visibility = hasFile ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("PreviewHeading").Text = hasFile ? "Aperçu" : "Fichier source";
            Get<TextBlock>("SaveHint").Text = !hasFile ? (String.IsNullOrWhiteSpace(text.Text) ? "" : "Choisissez un fichier pour enregistrer la copie.")
                : String.IsNullOrWhiteSpace(text.Text) ? "Saisissez le texte à inscrire sur la copie."
                : "Format de la copie · " + source.Extension.TrimStart('.').ToUpperInvariant();
        }

        void ShowMessage(string message, bool error = false, bool saved = false)
        {
            var panel = Get<Border>("Feedback");
            copyJustSaved = saved;
            panel.SetResourceReference(Border.BackgroundProperty, error ? "WarningSoftBrush" : saved ? "SuccessSoftBrush" : "CanvasBrush");
            panel.SetResourceReference(Border.BorderBrushProperty, error ? "WarningLineBrush" : saved ? "SuccessLineBrush" : "LineBrush");
            folder.ToolTip = savedDirectory;
            status.Text = message;
            status.ToolTip = null;
            panel.Visibility = String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        void ClearSource()
        {
            previewTimer.Stop();
            if (source != null) { source.Dispose(); source = null; }
            if (original != null) { original.Dispose(); original = null; }
            savedDirectory = null;
            Get<Image>("Overlay").Source = Get<Image>("Background").Source = null;
            Get<TextBlock>("Caption").Text = "";
            name.Text = "";
            name.ToolTip = null;
            notice.Text = "";
        }

        internal void Leave()
        {
            leaving = true;
            previewTimer.Stop();
            if (operation != null) { operation.Cancel(); return; }
            ClearSource();
            ShowMessage("");
            Refresh();
        }
    }
}
