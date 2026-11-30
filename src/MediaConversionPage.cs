using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;

namespace AtelierPC
{
    internal abstract class MediaConversionPage<T> where T : class, IConversionSource
    {
        readonly Window window;
        protected readonly ComboBox formats, qualities;
        protected T selected;
        readonly string kind, pluralLabel, inputFilter;
        readonly Button choose, replace, removeSources, save, cancel, openFolder, retry, newBatch;
        readonly TextBlock name, details, warning, status, outputHint;
        readonly ProgressBar progress;
        readonly Border result, dropZone, sourcePane, settings, footer;
        readonly WrapPanel otherFolders;
        readonly ListBox batchList;
        readonly TextBlock resultTitle, resultName, resultFolder, resultGlyph;
        readonly string singleResultTitle;
        readonly Action<string> showFolder;
        readonly Func<string, string> chooseFolder;
        readonly Func<string[]> chooseFiles;
        readonly List<string> savedFolders = new List<string>();
        NavigationPage navigation;
        Func<ConversionBatch, Task> batchEncoder;
        string batchExtension, batchFolder;
        CancellationTokenSource running;
        bool closeAfterOperation, closed;
        bool hasResult;
        BatchFile[] batchFiles = new BatchFile[0];

        protected delegate void Encoder(string path, bool overwrite, CancellationToken token, Action<double> report);
        protected abstract T Open(string path, CancellationToken token);
        protected abstract Encoder GetEncoder();
        protected abstract Func<ConversionBatch, Task> GetBatchEncoder();
        protected abstract string Details { get; }
        protected abstract string Warning { get; }
        protected abstract string BatchWarning { get; }
        protected virtual bool ConfirmWarning { get { return !string.IsNullOrEmpty(Warning); } }
        protected virtual double Duration { get { return 0; } }
        protected virtual Task PrepareAsync(T media, CancellationToken token) { return Task.CompletedTask; }
        protected abstract void RefreshChoices(bool idle);
        protected virtual void SourceChanged() { }

        protected MediaConversionPage(Window owner, string prefix, string kind, string pluralLabel, string inputFilter,
            Action<string> showFolder, Func<string, string> chooseFolder, Func<string[]> chooseFiles)
        {
            this.kind = kind;
            this.pluralLabel = pluralLabel;
            this.inputFilter = inputFilter;
            window = owner;
            this.showFolder = showFolder ?? OpenInExplorer;
            this.chooseFolder = chooseFolder ?? (initial => ConversionBatch.ChooseFolder(window, initial));
            this.chooseFiles = chooseFiles ?? SelectFiles;
            choose = (Button)owner.FindName(prefix + "Choose");
            replace = (Button)owner.FindName(prefix + "Replace");
            removeSources = (Button)owner.FindName(prefix + "RemoveSources");
            save = (Button)owner.FindName(prefix + "Save");
            cancel = (Button)owner.FindName(prefix + "Cancel");
            openFolder = (Button)owner.FindName(prefix + "OpenFolder");
            retry = (Button)owner.FindName(prefix + "Retry");
            newBatch = (Button)owner.FindName(prefix + "NewBatch");
            otherFolders = (WrapPanel)owner.FindName(prefix + "OtherFolders");
            footer = (Border)owner.FindName(prefix + "Footer");
            formats = (ComboBox)owner.FindName(prefix + "Format");
            qualities = (ComboBox)owner.FindName(prefix + "Quality");
            name = (TextBlock)owner.FindName(prefix + "Name");
            details = (TextBlock)owner.FindName(prefix + "Details");
            warning = (TextBlock)owner.FindName(prefix + "Warning");
            status = (TextBlock)owner.FindName(prefix + "Status");
            outputHint = (TextBlock)owner.FindName(prefix + "OutputHint");
            progress = (ProgressBar)owner.FindName(prefix + "Progress");
            result = (Border)owner.FindName(prefix + "Result");
            resultTitle = (TextBlock)owner.FindName(prefix + "ResultTitle");
            resultGlyph = (TextBlock)owner.FindName(prefix + "ResultGlyph");
            resultName = (TextBlock)owner.FindName(prefix + "SavedName");
            resultFolder = (TextBlock)owner.FindName(prefix + "SavedFolder");
            singleResultTitle = resultTitle.Text;
            batchList = (ListBox)owner.FindName(prefix + "BatchFiles");

            if (qualities != null)
            {
                qualities.ItemsSource = new[] {
                    new KeyValuePair<ConversionQuality, string>(ConversionQuality.Balanced, "Équilibrée"),
                    new KeyValuePair<ConversionQuality, string>(ConversionQuality.Smaller, "Fichier plus petit"),
                    new KeyValuePair<ConversionQuality, string>(ConversionQuality.Higher, "Qualité élevée")
                };
                qualities.SelectedValue = ConversionQuality.Balanced;
            }
            choose.Click += async delegate { await ChooseAsync(choose); };
            replace.Click += async delegate { await ChooseAsync(replace); };
            newBatch.Click += async delegate { await ChooseAsync(newBatch); };
            retry.Click += async delegate { await RetryAsync(); };
            removeSources.Click += async delegate { await RemoveSelectedAsync(); };
            batchList.SelectionChanged += delegate { UpdateRemoveButton(); };
            batchList.PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Delete || !removeSources.IsEnabled) return;
                e.Handled = true;
                await RemoveSelectedAsync();
            };
            save.Click += async delegate { await SaveAsync(); };
            cancel.Click += delegate { Cancel(); };
            openFolder.Click += delegate { if (savedFolders.Count > 0) OpenSavedFolder(savedFolders[0]); };
            sourcePane = (Border)owner.FindName(prefix + "SourcePane");
            settings = (Border)owner.FindName(prefix + "Settings");
            FileWorkspace.RouteListScrolling(batchList);
            var workspace = (Grid)owner.FindName(prefix + "Workspace");
            workspace.SizeChanged += delegate(object sender, SizeChangedEventArgs e) {
                if (e.WidthChanged && e.NewSize.Width > 0) workspace.Tag = e.NewSize.Width < 600 ? "Compact" : null;
            };
            dropZone = (Border)owner.FindName(prefix + "DropZone");
            dropZone.PreviewDragOver += delegate(object sender, DragEventArgs e) {
                bool acceptsFiles = running == null && !hasResult && (e.AllowedEffects & DragDropEffects.Copy) != 0 && e.Data.GetDataPresent(DataFormats.FileDrop);
                dropZone.Tag = acceptsFiles ? "Drag" : null;
                e.Effects = acceptsFiles ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            dropZone.DragLeave += delegate { dropZone.Tag = null; };
            dropZone.Drop += async delegate(object sender, DragEventArgs e) {
                dropZone.Tag = null;
                e.Handled = true;
                await LoadDroppedAsync(e.Data);
            };
            UpdateNotice.WaitForTool(owner, () => running != null);
            owner.Closing += delegate(object sender, CancelEventArgs e) {
                if (running == null || e.Cancel) return;
                e.Cancel = true;
                closeAfterOperation = true;
                Cancel();
            };
            owner.Closed += delegate { closed = true; ClearSelection(); };
        }

        protected void Refresh()
        {
            bool idle = running == null;
            bool batch = batchFiles.Length > 1;
            bool hasSource = selected != null || batchFiles.Length > 0;
            bool ready = selected != null || batch;
            bool editable = idle && !hasResult;
            bool canRetry = hasResult && batch && batchFiles.Any(file => file.State != BatchFileState.Saved);
            footer.Visibility = hasSource || !idle || status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            sourcePane.Tag = hasSource ? "Selected" : null;
            settings.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
            choose.Visibility = hasResult ? Visibility.Collapsed : Visibility.Visible;
            replace.Visibility = hasSource && !hasResult ? Visibility.Visible : Visibility.Collapsed;
            replace.IsEnabled = hasSource && editable;
            removeSources.Visibility = batchFiles.Length > 0 && !hasResult ? Visibility.Visible : Visibility.Collapsed;
            UpdateRemoveButton();
            choose.IsEnabled = editable;
            formats.IsEnabled = hasSource && editable;
            if (qualities != null) qualities.IsEnabled = hasSource && editable;
            RefreshChoices(hasSource && editable);
            save.Visibility = ready && editable ? Visibility.Visible : Visibility.Collapsed;
            save.IsEnabled = ready && editable && formats.SelectedItem != null && (batch || GetEncoder() != null);
            save.Content = batch ? "Convertir le lot…" : "Convertir et enregistrer…";
            cancel.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
            cancel.IsEnabled = !idle && !running.IsCancellationRequested;
            retry.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
            retry.IsEnabled = idle && canRetry;
            newBatch.Visibility = hasResult ? Visibility.Visible : Visibility.Collapsed;
            newBatch.IsEnabled = idle && hasResult;
            name.Text = batchFiles.Length == 1 ? batchFiles[0].Name : batch ? batchFiles.Length + " fichiers sélectionnés" :
                selected == null ? "Déposez " + pluralLabel + " ici" : Path.GetFileName(selected.Source);
            name.ToolTip = selected == null ? null : selected.Source;
            choose.Content = hasSource ? "Ajouter des fichiers…" : "Choisir " + pluralLabel + "…";
            choose.SetResourceReference(FrameworkElement.StyleProperty, editable && !hasSource ? "PrimaryAction" : "Action");
            batchList.Visibility = batchFiles.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            details.Text = batchFiles.Length == 1 ? "" : batch ? "Un même format de sortie pour tous les fichiers." : selected == null
                ? "Sélectionnez plusieurs fichiers avec Ctrl, ou une plage avec Maj." : Details;
            var format = formats.SelectedItem as MediaOutput;
            if (!editable) outputHint.Text = "";
            else if (batch) outputHint.Text = "Vous choisirez un dossier pour les copies.";
            else if (selected != null && format != null) outputHint.Text = "Nom proposé\n" + SuggestedName(format);
            else outputHint.Text = "";
            if (selected != null && HasDisplayableDuration(Duration))
            {
                var duration = TimeSpan.FromSeconds(Duration);
                details.Text += Duration < 1 ? " · moins d’une seconde" :
                    string.Format(" · {0}:{1:00}:{2:00}", (long)duration.TotalHours, duration.Minutes, duration.Seconds);
            }
            warning.Text = batch ? BatchWarning : selected == null ? "" : Warning;
            warning.Visibility = string.IsNullOrEmpty(warning.Text) ? Visibility.Collapsed : Visibility.Visible;
            result.Visibility = hasResult ? Visibility.Visible : Visibility.Collapsed;
            openFolder.IsEnabled = idle && hasResult && savedFolders.Count > 0;
            openFolder.Visibility = openFolder.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            otherFolders.Visibility = idle && hasResult && savedFolders.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (navigation != null) navigation.PrimaryAction = !idle ? cancel : canRetry ? retry : hasResult ? newBatch : choose;
        }

        internal NavigationPage AttachNavigation(NavigationPage page)
        {
            navigation = page;
            page.PrimaryAction = choose;
            page.OnLeave = Leave;
            return page;
        }

        static bool HasDisplayableDuration(double seconds)
        {
            return seconds > 0 && seconds < Math.Floor(TimeSpan.MaxValue.TotalSeconds);
        }

        string SuggestedName(MediaOutput format)
        {
            return Path.GetFileNameWithoutExtension(selected.Source) + (kind == "audio" ? " - converti." : " - convertie.") + format.Extension;
        }

        internal Task LoadDroppedAsync(IDataObject data)
        {
            return AddFilesAsync(data.GetData(DataFormats.FileDrop) as string[]);
        }

        string[] SelectFiles()
        {
            var dialog = new OpenFileDialog { Title = "Choisir " + pluralLabel, Multiselect = true, CheckFileExists = true, Filter = inputFilter };
            return dialog.ShowDialog(window) == true ? dialog.FileNames : null;
        }

        async Task ChooseAsync(Button origin)
        {
            if (running != null || !origin.IsEnabled) return;
            var files = chooseFiles();
            if (files == null || files.Length == 0) { FocusVisible(origin); return; }
            if (origin == choose) await AddFilesAsync(files);
            else await LoadFilesAsync(files);
            if (batchFiles.Length > 1) FocusVisible(batchList);
        }

        Task AddFilesAsync(string[] paths)
        {
            if (running != null || hasResult) return Task.CompletedTask;
            if (selected == null && batchFiles.Length == 0) return LoadFilesAsync(paths);
            var current = selected != null ? new[] { selected.Source } : batchFiles.Select(file => file.Source).ToArray();
            var combined = current.Concat(paths ?? new string[0]).Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return combined.Length == current.Length ? Task.CompletedTask : LoadFilesAsync(combined);
        }

        void UpdateRemoveButton()
        {
            removeSources.IsEnabled = running == null && !hasResult && batchList.SelectedItems.Count > 0;
        }

        async Task RemoveSelectedAsync()
        {
            if (!removeSources.IsEnabled) return;
            int index = batchList.SelectedIndex;
            var removed = new HashSet<BatchFile>(batchList.SelectedItems.Cast<BatchFile>());
            var remaining = batchFiles.Where(file => !removed.Contains(file)).Select(file => file.Source).ToArray();
            if (remaining.Length == 0)
            {
                ClearSelection();
                Refresh();
            }
            else if (remaining.Length == 1) await LoadSingleAsync(remaining[0], true);
            else await LoadFilesAsync(remaining);

            if (!batchList.IsVisible)
            {
                if (choose.IsVisible) choose.Focus();
                return;
            }
            batchList.SelectedIndex = Math.Min(index, batchList.Items.Count - 1);
            batchList.ScrollIntoView(batchList.SelectedItem);
            batchList.UpdateLayout();
            var row = batchList.ItemContainerGenerator.ContainerFromIndex(batchList.SelectedIndex) as ListBoxItem;
            if (row != null) row.Focus();
        }

        internal async Task LoadFilesAsync(string[] paths)
        {
            if (running != null) return;
            var files = (paths ?? new string[0]).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0) { status.Text = "Déposez un ou plusieurs fichiers dans cette zone."; Refresh(); return; }
            if (files.Length == 1) { await LoadAsync(files[0]); return; }
            ClearSelection();
            batchFiles = files.Select(p => new BatchFile(p)).ToArray();
            BatchFile.DistinguishNames(batchFiles);
            batchList.ItemsSource = batchFiles;
            Refresh();
        }

        internal Task LoadAsync(string path)
        {
            return LoadSingleAsync(path, false);
        }

        async Task LoadSingleAsync(string path, bool keepRow)
        {
            if (running != null) return;
            ClearSelection();
            var row = keepRow ? new BatchFile(path) : null;
            if (row != null)
            {
                row.Set(BatchFileState.Running, "Lecture", "");
                batchFiles = new[] { row };
                batchList.ItemsSource = batchFiles;
                batchList.SelectedIndex = 0;
            }
            await RunAsync("Lecture du fichier…", true, async token => {
                T media = null;
                try
                {
                    media = await Task.Run(() => Open(path, token), token);
                    await PrepareAsync(media, token);
                    token.ThrowIfCancellationRequested();
                    selected = media;
                    if (row != null)
                    {
                        batchFiles = new BatchFile[0];
                        batchList.ItemsSource = null;
                    }
                    SourceChanged();
                }
                catch (OperationCanceledException)
                {
                    if (row != null) row.Set(BatchFileState.Canceled, "Lecture annulée", "");
                    throw;
                }
                catch (Exception ex)
                {
                    if (row != null) row.Set(BatchFileState.Failed, "Échec de lecture", ex.Message);
                    throw;
                }
                finally { if (media != null && selected != media) media.Dispose(); }
            });
            FocusVisible(selected == null ? (Control)choose : formats);
        }

        async Task SaveAsync()
        {
            var format = (MediaOutput)formats.SelectedItem;
            if (!save.IsEnabled || format == null) return;
            if (batchFiles.Length > 1)
            {
                string folder = chooseFolder(Path.GetDirectoryName(batchFiles[0].Source));
                if (folder != null) await SaveBatchToAsync(folder);
                else FocusVisible(save);
                return;
            }
            if (selected == null) return;
            if (ConfirmWarning && MessageBox.Show(window, Warning + "\n\nContinuer la conversion ?",
                "Enregistrer la copie", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            { FocusVisible(save); return; }
            var dialog = new SaveFileDialog {
                Title = "Enregistrer la copie " + kind, Filter = format + "|*." + format.Extension, DefaultExt = "." + format.Extension,
                AddExtension = true, OverwritePrompt = false, InitialDirectory = Path.GetDirectoryName(selected.Source),
                FileName = SuggestedName(format)
            };
            if (dialog.ShowDialog(window) != true) { FocusVisible(save); return; }
            string path = dialog.FileName;
            if (string.Equals(path, selected.Source, StringComparison.OrdinalIgnoreCase))
            {
                status.Text = "Choisissez un autre nom pour conserver le fichier d’origine.";
                FocusVisible(save);
                return;
            }
            bool overwrite = File.Exists(path);
            if (overwrite && MessageBox.Show(window, "Remplacer le fichier « " + Path.GetFileName(path) + " » ?",
                "Enregistrer la copie " + kind, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            { FocusVisible(save); return; }
            await SaveToAsync(path, overwrite);
        }

        internal async Task SaveToAsync(string path, bool overwrite)
        {
            var format = (MediaOutput)formats.SelectedItem;
            if (running != null || selected == null || format == null) return;
            // Lire les réglages WPF sur le thread de la fenêtre avant de lancer le moteur.
            var encode = GetEncoder();
            if (encode == null) return;
            hasResult = false;
            savedFolders.Clear();
            await RunAsync("Conversion en " + format.Code + "…", !HasDisplayableDuration(Duration), async token => {
                IProgress<double> report = new Progress<double>(value => {
                    if (running == null || token != running.Token || token.IsCancellationRequested || progress.IsIndeterminate) return;
                    progress.Value = Math.Max(0, Math.Min(100, value));
                    status.Text = string.Format("Conversion en {0} · {1:0} %", format.Code, progress.Value);
                });
                await Task.Run(() => encode(path, overwrite, token, report.Report), token);
                savedFolders.Add(Path.GetDirectoryName(Path.GetFullPath(path)));
                SetResult(singleResultTitle, Path.GetFileName(path), true);
            });
            FocusVisible(hasResult ? newBatch : save);
        }

        internal Task SaveBatchToAsync(string folder)
        {
            var format = (MediaOutput)formats.SelectedItem;
            if (running != null || batchFiles.Length < 2 || format == null) return Task.CompletedTask;
            if (hasResult) return RetryBatchToAsync(folder);
            batchEncoder = GetBatchEncoder();
            batchExtension = format.Extension;
            return RunBatchAsync(folder);
        }

        async Task RetryAsync()
        {
            if (!retry.IsEnabled) return;
            string folder = batchFolder;
            if (!CanWriteTo(folder))
            {
                folder = chooseFolder(Path.GetDirectoryName(batchFiles[0].Source));
                if (folder == null) { FocusVisible(retry); return; }
            }
            await RetryBatchToAsync(folder);
        }

        static bool CanWriteTo(string folder)
        {
            if (!Directory.Exists(folder)) return false;
            try
            {
                string path = Path.Combine(folder, ".AtelierPC-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal Task RetryBatchToAsync(string folder)
        {
            if (running != null || !hasResult || batchEncoder == null ||
                batchFiles.All(file => file.State == BatchFileState.Saved)) return Task.CompletedTask;
            return RunBatchAsync(folder);
        }

        async Task RunBatchAsync(string folder)
        {
            hasResult = false;
            batchFolder = folder;
            await RunAsync("Préparation du lot…", true, async token => {
                var batch = new ConversionBatch(batchFiles, folder, batchExtension, token,
                    (file, index, total, percent) => {
                        if (running == null || running.Token != token || token.IsCancellationRequested) return;
                        progress.IsIndeterminate = percent < 0;
                        if (percent >= 0) progress.Value = (index * 100.0 + percent) / total;
                        string label = string.Format("Fichier {0} sur {1} · {2}", index + 1, total, file.Name);
                        if (status.Text != label) { status.Text = label; batchList.ScrollIntoView(file); }
                    });
                try
                {
                    if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Le dossier de destination est inaccessible.");
                    await batchEncoder(batch);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { batch.FailPending(ex.Message); }
                finally
                {
                    foreach (var directory in batchFiles.Where(file => file.SavedPath != null)
                        .Select(file => Path.GetDirectoryName(file.SavedPath)).Distinct(StringComparer.OrdinalIgnoreCase))
                        if (!savedFolders.Contains(directory, StringComparer.OrdinalIgnoreCase)) savedFolders.Add(directory);
                    bool complete = batch.Saved == batchFiles.Length;
                    SetResult(!complete && token.IsCancellationRequested ? "Lot interrompu" : "Bilan du lot", batch.Summary, complete);
                }
            });
            FocusVisible(retry.IsEnabled ? retry : newBatch);
        }

        void SetResult(string title, string summary, bool complete)
        {
            hasResult = true;
            result.Tag = complete ? "Complet" : null;
            resultGlyph.Text = complete ? "\uE73E" : "\uE946";
            resultTitle.Text = title;
            resultName.Text = summary;
            resultFolder.Text = savedFolders.Count == 0 ? "" : savedFolders[0];
            openFolder.Content = savedFolders.Count > 1 ? "Ouvrir le premier dossier" : "Ouvrir le dossier";
            openFolder.ToolTip = savedFolders.FirstOrDefault();
            otherFolders.Children.Clear();
            foreach (string directory in savedFolders.Skip(1))
            {
                var button = new Button {
                    Content = new TextBlock { Text = "Ouvrir " + directory, TextWrapping = TextWrapping.Wrap },
                    ToolTip = directory, Margin = new Thickness(0, 0, 0, 4)
                };
                button.SetBinding(FrameworkElement.MaxWidthProperty, new Binding("ActualWidth") { Source = otherFolders });
                button.SetResourceReference(FrameworkElement.StyleProperty, "Action");
                AutomationProperties.SetName(button, "Ouvrir " + directory);
                string target = directory;
                button.Click += delegate { OpenSavedFolder(target); };
                otherFolders.Children.Add(button);
            }
        }

        void FocusVisible(Control control)
        {
            if (!closed && control.IsVisible && control.IsEnabled) control.Focus();
        }

        async Task RunAsync(string message, bool indeterminate, Func<CancellationToken, Task> work)
        {
            using (var operation = new CancellationTokenSource())
            {
                running = operation;
                status.Text = message;
                progress.Value = 0;
                progress.IsIndeterminate = indeterminate;
                progress.Visibility = Visibility.Visible;
                Refresh();
                FocusVisible(cancel);
                try
                {
                    await work(operation.Token);
                    status.Text = "";
                }
                catch (OperationCanceledException) { status.Text = "Opération annulée."; }
                catch (Exception ex) { status.Text = ex.Message; }
                finally
                {
                    running = null;
                    progress.IsIndeterminate = false;
                    progress.Visibility = Visibility.Collapsed;
                    Refresh();
                    if (closeAfterOperation) ScheduleClose();
                }
            }
        }

        void ScheduleClose()
        {
            closeAfterOperation = false;
            window.Dispatcher.BeginInvoke(new Action(delegate { if (!closed) window.Close(); }));
        }

        static void OpenInExplorer(string folder)
        {
            using (Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true, Verb = "open" })) { }
        }

        void OpenSavedFolder(string directory)
        {
            if (!hasResult || running != null) return;
            if (!Directory.Exists(directory)) { status.Text = "Le dossier d’enregistrement n’est plus accessible."; return; }
            try { showFolder(directory); }
            catch (Win32Exception) { status.Text = "Windows n’a pas pu ouvrir le dossier " + directory; }
        }

        void Cancel()
        {
            if (running == null || running.IsCancellationRequested) return;
            cancel.IsEnabled = false;
            status.Text = "Annulation en cours…";
            running.Cancel();
        }

        void ClearSelection()
        {
            if (selected != null) selected.Dispose();
            selected = null;
            batchFiles = new BatchFile[0];
            batchList.ItemsSource = null;
            SourceChanged();
            savedFolders.Clear();
            otherFolders.Children.Clear();
            batchFolder = batchExtension = null;
            batchEncoder = null;
            hasResult = false;
            status.Text = "";
        }

        internal void Leave()
        {
            dropZone.Tag = null;
        }
    }
}
