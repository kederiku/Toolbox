using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckConversionBatches()
        {
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "AtelierPC-lots-" + Guid.NewGuid().ToString("N"))).FullName;
            var previous = SynchronizationContext.Current;
            Window window;
            using (var xaml = typeof(Shell).Assembly.GetManifestResourceStream("AtelierPC.Fenetre.xaml"))
                window = (Window)System.Windows.Markup.XamlReader.Load(xaml);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            try
            {
                CheckImageBatchCycle(window, dir);
                CheckMediaBatchCycle(window, dir);
            }
            finally { window.Close(); SynchronizationContext.SetSynchronizationContext(previous); Directory.Delete(dir, true); }
        }

        static void CheckImageBatchCycle(Window window, string dir)
        {
            string opened = null;
            string replacementFolder = null;
            string[] replacementFiles = null;
            int folderRequests = 0, fileRequests = 0;
            var images = new ImageConversionPage(window, folder => opened = folder,
                initial => { folderRequests++; return replacementFolder; },
                () => { fileRequests++; return replacementFiles; });
            string output = Directory.CreateDirectory(Path.Combine(dir, "copies")).FullName;
            string a = Path.Combine(dir, "été.ppm");
            string other = Directory.CreateDirectory(Path.Combine(dir, "autres")).FullName;
            string b = Path.Combine(other, "été.bmp");
            File.WriteAllText(a, "P3\n2 1\n255\n255 0 0 0 255 0\n", Encoding.ASCII);
            var bmp = new BmpBitmapEncoder();
            bmp.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr24, null, new byte[] { 255, 0, 0 }, 3)));
            using (var stream = File.Create(b)) bmp.Save(stream);
            string broken = Path.Combine(dir, "été.jpg");
            File.WriteAllText(broken, "pas une image");
            string existing = Path.Combine(output, "été.png");
            File.WriteAllText(existing, "copie existante");
            var drop = new DataObject(DataFormats.FileDrop, new[] { a, broken, b });
            WaitBatch(window, images.LoadDroppedAsync(drop));
            var list = (ListBox)window.FindName("ImageBatchFiles");
            Check(list.Items.Count == 3 && ((Button)window.FindName("ImageSave")).IsEnabled, "Un dépôt multiple prépare le lot d’images");
            CheckBatchActions(window, "Image", false, false);
            var save = (Button)window.FindName("ImageSave");
            var progress = (ProgressBar)window.FindName("ImageProgress");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(folderRequests == 1 && save.IsEnabled && list.Items.Cast<BatchFile>().All(file => file.State == BatchFileState.Waiting)
                && Directory.GetFiles(output).Length == 1, "Annuler le choix initial du dossier conserve la préparation du lot");
            replacementFolder = output;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitForVideoPage(window, () => progress.Visibility != Visibility.Visible);
            var first = Path.Combine(output, "été (2).png");
            var second = Path.Combine(output, "été (3).png");
            Check(File.ReadAllText(existing) == "copie existante" && File.ReadAllBytes(first)[1] == 80 && File.ReadAllBytes(second)[1] == 80,
                "Le lot écrit deux PNG distincts malgré un nom occupé et un fichier intermédiaire illisible");
            Check(((TextBlock)window.FindName("ImageSavedName")).Text.Contains("2 sur 3") &&
                ((TextBlock)window.FindName("ImageResultGlyph")).Text != "\uE73E" &&
                ((BatchFile)list.Items[1]).Status.Contains("Échec"), "Le bilan distingue une erreur des copies terminées");
            var results = list.Items.Cast<BatchFile>().ToArray();
            Check(results[0].Progress == 100 && results[1].Progress < 100 && results[2].Progress == 100 &&
                results.All(row => !row.IsIndeterminate), "Les barres distinguent les deux images enregistrées de l’image illisible");
            ((Button)window.FindName("ImageOpenFolder")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(opened == output, "Le résultat du lot ouvre le dossier choisi");
            CheckBatchActions(window, "Image", true, true);
            File.Copy(a, broken, true);
            var stamps = new[] { first, second }.Select(path => new SavedCopy(path)).ToArray();
            string offline = Path.Combine(dir, "copies hors connexion");
            Directory.Move(output, offline);
            var retry = (Button)window.FindName("ImageRetry");
            replacementFolder = null;
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(folderRequests == 3 && ((TextBlock)window.FindName("ImageSavedName")).Text.Contains("2 sur 3")
                && results[1].State == BatchFileState.Failed, "Fermer le choix du dossier de repli conserve le bilan partiel");
            replacementFolder = Directory.CreateDirectory(Path.Combine(dir, "suite")).FullName;
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitForVideoPage(window, () => progress.Visibility != Visibility.Visible);
            Directory.Move(offline, output);
            Check(folderRequests == 4 && Directory.GetFiles(replacementFolder).Length == 1
                && File.ReadAllBytes(Path.Combine(replacementFolder, "été.png"))[1] == 80
                && stamps.All(copy => copy.Unchanged()) && Directory.GetFiles(output).Length == 3,
                "La reprise écrit uniquement l’image réparée dans le dossier de repli et préserve le contenu et la date des deux copies");
            Check(results.All(row => row.State == BatchFileState.Saved) && list.Items.Cast<BatchFile>().SequenceEqual(results)
                && ((TextBlock)window.FindName("ImageSavedName")).Text.Contains("3 sur 3"),
                "Le bilan de reprise garde les trois lignes et cumule leurs succès");
            CheckBatchActions(window, "Image", true, false);
            var folderButtons = ((Panel)window.FindName("ImageOtherFolders")).Children.OfType<Button>()
                .Concat(new[] { (Button)window.FindName("ImageOpenFolder") }).ToArray();
            var openedFolders = folderButtons.Select(button => {
                opened = null;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return opened;
            }).ToArray();
            Check(openedFolders.Length == 2 && openedFolders.Contains(output) && openedFolders.Contains(replacementFolder),
                "Le bilan permet de rouvrir chacun des deux dossiers contenant les copies");
            var newBatch = (Button)window.FindName("ImageNewBatch");
            newBatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(fileRequests == 1 && list.Items.Cast<BatchFile>().SequenceEqual(results)
                && ((Border)window.FindName("ImageResult")).Visibility == Visibility.Visible,
                "Fermer le sélecteur de nouveau lot conserve les fichiers et le bilan");
            replacementFiles = new[] { first, second };
            newBatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(fileRequests == 2 && ((Border)window.FindName("ImageResult")).Visibility == Visibility.Collapsed,
                "Choisir les fichiers du nouveau lot ramène à la préparation");
            CheckBatchActions(window, "Image", false, false);
            Check(list.Items.Cast<BatchFile>().Select(file => file.Source).SequenceEqual(new[] { first, second }),
                "Remplacer la sélection conserve uniquement les fichiers du nouveau lot");
            replacementFolder = null;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(folderRequests == 5 && list.Items.Cast<BatchFile>().All(file => file.State == BatchFileState.Waiting),
                "Le nouveau lot demande sa propre destination au lancement");
            var cancelled = images.SaveBatchToAsync(output);
            ((Button)window.FindName("ImageCancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitBatch(window, cancelled);
            Check(((TextBlock)window.FindName("ImageResultGlyph")).Text != "\uE73E" && !((Button)window.FindName("ImageOpenFolder")).IsEnabled,
                "Un lot entièrement annulé affiche un bilan neutre");
            Check(Directory.GetFiles(output, "*.png").Length == 3 && !Directory.GetFiles(output, ".AtelierPC-*.tmp").Any(),
                "L’annulation du lot protège les originaux de même extension et ne laisse pas de fichier incomplet");
            CheckBatchActions(window, "Image", true, true);
            var finished = (BatchFile)list.Items[0];
            finished.PropertyChanged += delegate {
                if (finished.Status.StartsWith("Enregistré")) ((Button)window.FindName("ImageCancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            WaitBatch(window, images.RetryBatchToAsync(output));
            string interrupted = Path.Combine(output, "été (2) (2).png");
            Check(File.Exists(interrupted) && Directory.GetFiles(output, "*.png").Length == 4 &&
                ((TextBlock)window.FindName("ImageSavedName")).Text.Contains("1 sur 2") &&
                ((Button)window.FindName("ImageOpenFolder")).IsEnabled, "Un lot interrompu conserve et signale la première copie terminée");
            var completedCopy = new SavedCopy(interrupted);
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitForVideoPage(window, () => progress.Visibility != Visibility.Visible);
            Check(folderRequests == 5 && completedCopy.Unchanged() && Directory.GetFiles(output, "*.png").Length == 5
                && File.Exists(Path.Combine(output, "été (3) (2).png")) && ((TextBlock)window.FindName("ImageSavedName")).Text.Contains("2 sur 2"),
                "Reprendre après une interruption écrit la dernière copie dans le dossier initial sans redemander sa destination");
            CheckBatchActions(window, "Image", true, false);
            WaitBatch(window, images.LoadFilesAsync(new[] { first }));
            Check(list.Visibility == Visibility.Collapsed && ((Image)window.FindName("ImagePreview")).Source != null,
                "Une nouvelle sélection unique retrouve l’aperçu habituel");
            var hint = window.FindName("ImageOutputHint") as TextBlock;
            Check(hint != null && hint.Visibility == Visibility.Visible && hint.Text.Contains("été (2) - convertie.png"),
                "Le nom proposé à l’enregistrement correspond à la source et au format PNG");
            var formats = (ComboBox)window.FindName("ImageFormat");
            formats.SelectedItem = ImageOutput.Formats.Single(f => f.Code == "JPEG");
            Check(hint.Text.Contains("été (2) - convertie.jpg") && !hint.Text.Contains("été (2) - convertie.png"),
                "Le passage au JPEG actualise le nom proposé avec l’extension .jpg");
            WaitBatch(window, images.LoadFilesAsync(new[] { first, second }));
            Check(((ImageOutput)formats.SelectedItem).Code == "JPEG", "Le nouveau lot d’images reprend le format choisi");
            Check(hint.Visibility != Visibility.Visible || !hint.Text.Contains("été (2) - convertie"),
                "Le passage au lot retire le nom de sortie du fichier individuel");
            File.WriteAllText(broken, "pas une image");
            CheckLastImageAfterRemoval(window, images, a, broken, false);
            CheckLastImageAfterRemoval(window, images, a, b, true);
            images.Leave();
        }

        static void CheckLastImageAfterRemoval(Window window, ImageConversionPage page, string valid, string remaining, bool cancel)
        {
            var list = (ListBox)window.FindName("ImageBatchFiles");
            var remove = (Button)window.FindName("ImageRemoveSources");
            var add = (Button)window.FindName("ImageChoose");
            var replace = (Button)window.FindName("ImageReplace");
            var save = (Button)window.FindName("ImageSave");
            var progress = (ProgressBar)window.FindName("ImageProgress");
            WaitBatch(window, page.LoadFilesAsync(new[] { valid, remaining }));
            list.SelectedIndex = 0;
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (cancel) ((Button)window.FindName("ImageCancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitForVideoPage(window, () => progress.Visibility != Visibility.Visible);
            bool rowIdentifiesFile = list.Visibility == Visibility.Visible && list.Items.Count == 1
                && ((BatchFile)list.Items[0]).Source == remaining;
            var name = (TextBlock)window.FindName("ImageName");
            Check(rowIdentifiesFile || (name.Visibility == Visibility.Visible && name.Text.Contains(Path.GetFileName(remaining))),
                "Après " + (cancel ? "annulation" : "échec") + " de la lecture, le dernier fichier reste identifiable");
            if (rowIdentifiesFile) list.SelectedIndex = 0;
            Check(new[] { remove, replace, add }.All(button => button.IsEnabled && button.Visibility == Visibility.Visible)
                && !save.IsEnabled, "Le fichier restant peut être retiré, remplacé ou complété après une lecture inachevée");
            WaitBatch(window, page.LoadDroppedAsync(new DataObject(DataFormats.FileDrop, new[] { valid })));
            Check(list.Items.Cast<BatchFile>().Select(file => file.Source).SequenceEqual(new[] { remaining, valid }),
                "Ajouter un fichier après une lecture inachevée conserve la première source");
            list.SelectedIndex = 0;
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitForVideoPage(window, () => progress.Visibility != Visibility.Visible);
            Check(list.Visibility == Visibility.Collapsed && ((Image)window.FindName("ImagePreview")).Source != null
                && name.Text == Path.GetFileName(valid) && save.IsEnabled,
                "Retirer une ligne pour ne garder qu’une image valide retrouve l’aperçu et l’enregistrement");
        }

        static void CheckMediaBatchCycle(Window window, string dir)
        {
            using (var engine = new VideoEngine(CancellationToken.None))
            {
                string clip = Path.Combine(dir, "film 1.mkv");
                string clip2 = Path.Combine(dir, "film 2.mp4");
                engine.Run("ffmpeg", new[] { "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=64x48:r=5:d=0.4",
                    "-f", "lavfi", "-i", "sine=f=440:d=0.4", "-f", "lavfi", "-i", "sine=f=880:r=32000:d=0.4",
                    "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-c:a", "flac",
                    "-disposition:a:0", "0", "-disposition:a:1", "default", clip }, CancellationToken.None);
                engine.Run("ffmpeg", new[] { "-v", "error", "-i", clip, "-map", "0:v", "-map", "0:a:0",
                    "-c:v", "copy", "-c:a", "aac", clip2 }, CancellationToken.None);
                var files = new[] { clip, clip2 };
                byte[] secondClip = File.ReadAllBytes(clip2);
                File.WriteAllText(clip2, "fichier incomplet");
                var audio = new AudioConversionPage(window);
                WaitBatch(window, audio.LoadFilesAsync(files));
                var audioFormat = (ComboBox)window.FindName("AudioFormat");
                audioFormat.SelectedItem = AudioOutput.Formats.Single(f => f.Code == "FLAC");
                CheckCanceledMediaBatch(window, "Audio", audio.SaveBatchToAsync(dir));
                WaitBatch(window, audio.RetryBatchToAsync(dir));
                CheckBatchActions(window, "Audio", true, true);
                var video = new VideoConversionPage(window);
                WaitBatch(window, video.LoadDroppedAsync(new DataObject(DataFormats.FileDrop, files)));
                var videoFormat = (ComboBox)window.FindName("VideoFormat");
                var codec = (ComboBox)window.FindName("VideoCodec");
                var quality = (ComboBox)window.FindName("VideoQuality");
                videoFormat.SelectedItem = VideoOutput.Formats.Single(f => f.Code == "WEBM");
                codec.SelectedItem = VideoCodec.Vp9;
                quality.SelectedValue = ConversionQuality.Smaller;
                CheckCanceledMediaBatch(window, "Video", video.SaveBatchToAsync(dir));
                WaitBatch(window, video.RetryBatchToAsync(dir));
                CheckBatchActions(window, "Video", true, true);
                Check(new[] { "Video", "Audio" }.All(prefix =>
                    ((TextBlock)window.FindName(prefix + "SavedName")).Text.Contains("1 sur 2")
                    && ((BatchFile)((ListBox)window.FindName(prefix + "BatchFiles")).Items[1]).State == BatchFileState.Failed),
                    "Les bilans audio et vidéo conservent le premier succès et le fichier à réparer");
                var savedAudio = new SavedCopy(Path.ChangeExtension(clip, ".flac"));
                var savedVideo = new SavedCopy(Path.ChangeExtension(clip, ".webm"));
                File.WriteAllBytes(clip2, secondClip);
                WaitBatch(window, audio.RetryBatchToAsync(dir));
                WaitBatch(window, video.RetryBatchToAsync(dir));
                Check(savedAudio.Unchanged() && savedVideo.Unchanged() && Directory.GetFiles(dir, "*.flac").Length == 2
                    && Directory.GetFiles(dir, "*.webm").Length == 2, "Les reprises audio et vidéo préservent les copies terminées");
                CheckBatchActions(window, "Audio", true, false);
                CheckBatchActions(window, "Video", true, false);
                Check(new[] { "Video", "Audio" }.All(prefix => ((TextBlock)window.FindName(prefix + "SavedName")).Text.Contains("2 sur 2")),
                    "Les bilans de reprise audio et vidéo comptabilisent la totalité du lot");
                Check(new[] { "VideoBatchFiles", "AudioBatchFiles" }.All(id =>
                    ((ListBox)window.FindName(id)).Items.Cast<BatchFile>().All(row =>
                        row.State == BatchFileState.Saved && row.Progress == 100 && row.ProgressLabel == "100 %")),
                    "Les résultats audio et vidéo confirment séparément les copies enregistrées");
                foreach (string file in files)
                {
                    var sound = ProbeVideo(engine, Path.ChangeExtension(file, ".flac"));
                    string rate = file == clip ? "32000" : "44100";
                    Check(sound.SelectSingleNode("//stream[@codec_name='flac']/@sample_rate").Value == rate,
                        "Le lot audio utilise le profil FLAC et la piste par défaut de " + Path.GetFileName(file));
                    var movie = ProbeVideo(engine, Path.ChangeExtension(file, ".webm"));
                    int audioTracks = file == clip ? 2 : 1;
                    Check(movie.SelectSingleNode("//stream[@codec_name='vp9']") != null && movie.SelectNodes("//stream[@codec_type='audio']").Count == audioTracks,
                        "Le lot vidéo applique WebM/VP9 et conserve les pistes audio de " + Path.GetFileName(file));
                }
                WaitBatch(window, video.LoadFilesAsync(new[] { clip2 }));
                Check(((VideoOutput)videoFormat.SelectedItem).Code == "WEBM" && codec.SelectedItem == VideoCodec.Vp9
                    && (ConversionQuality)quality.SelectedValue == ConversionQuality.Smaller,
                    "Remplacer un lot vidéo conserve le conteneur, le codec compatible et la qualité");
                WaitBatch(window, audio.LoadFilesAsync(new[] { clip2 }));
                var tracks = (ComboBox)window.FindName("AudioTrack");
                WaitBatch(window, audio.LoadFilesAsync(new[] { clip }));
                Check(((AudioOutput)audioFormat.SelectedItem).Code == "FLAC" && tracks.Items.Count == 2
                    && tracks.SelectedIndex == 1 && ((AudioTrack)tracks.SelectedItem).SampleRate == 32000,
                    "La sélection audio reprend le format et actualise les pistes pour la nouvelle source");
            }
        }

        static void CheckCanceledMediaBatch(Window window, string prefix, Task saving)
        {
            ((Button)window.FindName(prefix + "Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitBatch(window, saving);
            Check(((TextBlock)window.FindName(prefix + "SavedName")).Text.Contains("0 sur 2")
                && !((Button)window.FindName(prefix + "OpenFolder")).IsEnabled,
                prefix + " présente un bilan sans copie quand le lot est annulé avant le premier fichier");
            CheckBatchActions(window, prefix, true, true);
        }

        sealed class SavedCopy
        {
            readonly string path;
            readonly byte[] contents;
            readonly DateTime lastWritten;

            internal SavedCopy(string path)
            {
                this.path = path;
                contents = File.ReadAllBytes(path);
                File.SetLastWriteTimeUtc(path, new DateTime(2015, 6, 3, 10, 0, 0, DateTimeKind.Utc));
                lastWritten = File.GetLastWriteTimeUtc(path);
            }

            internal bool Unchanged()
            {
                return File.Exists(path) && File.GetLastWriteTimeUtc(path) == lastWritten
                    && contents.SequenceEqual(File.ReadAllBytes(path));
            }
        }

        static void CheckBatchActions(Window window, string prefix, bool newBatch, bool retry)
        {
            foreach (var action in new[] { "NewBatch", "Retry" })
            {
                var button = window.FindName(prefix + action) as Button;
                bool expected = action == "NewBatch" ? newBatch : retry;
                Check(button != null && (expected ? button.Visibility == Visibility.Visible && button.IsEnabled
                    : button.Visibility != Visibility.Visible), prefix + " affiche " + action + " selon les fichiers à traiter");
            }
        }

        static void WaitBatch(Window window, Task task)
        {
            var deadline = DateTime.UtcNow.AddMinutes(2);
            while (!task.IsCompleted && DateTime.UtcNow < deadline)
                window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            Check(task.IsCompleted, "Le traitement du lot se termine");
            task.GetAwaiter().GetResult();
        }
    }
}
