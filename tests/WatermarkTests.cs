using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AtelierPC
{
    internal static partial class Tests
    {
        sealed class InterruptedWatermark : WatermarkSource
        {
            internal InterruptedWatermark() { Extension = ".pdf"; }
            internal override void WriteCopy(string temporary, WatermarkOptions options, CancellationToken token)
            {
                File.WriteAllText(temporary, "incomplet");
                throw new OperationCanceledException();
            }
        }

        internal static void RunWatermarkTests()
        {
            const int width = 360, height = 240;
            var options = new WatermarkOptions("Réservé à Zoé · n° 5", false, WatermarkPosition.BottomRight, .5, .4);
            var art = WatermarkArt.Render(width, height, options);
            var pixels = new byte[width * height * 4];
            art.CopyPixels(pixels, width * 4, 0);
            var ink = Enumerable.Range(0, width * height).Where(i => pixels[i * 4 + 3] > 0).ToArray();
            Check(art.IsFrozen && ink.Length > 20 && ink.All(i => i / width > height / 2), "Texte personnalisé visible dans le coin inférieur");
            Check(ink.Max(i => pixels[i * 4 + 3]) <= 104, "Opacité du motif respectée");
            var white = WatermarkArt.Render(width, height, new WatermarkOptions(options.Text, false,
                options.Position, options.Size, options.Opacity, WatermarkTone.Light));
            Check(HasWhiteWatermarkInk(white) && !HasWhiteWatermarkInk(art)
                && WatermarkTestAlpha(white).SequenceEqual(WatermarkTestAlpha(art)),
                "La teinte change la couleur tout en conservant le placement et l’opacité");
            WatermarkArt.Render(width, height, new WatermarkOptions("Été", true, WatermarkPosition.Center, .4, .8)).CopyPixels(pixels, width * 4, 0);
            Check(Enumerable.Range(0,4).All(band => Enumerable.Range(band * width * height / 4, width * height / 4).Any(i => pixels[i*4+3] > 0)),
                "Le motif répété couvre plusieurs rangées");
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "AtelierPC-filigrane-test-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                string input = Path.Combine(folder, "source.pdf"), target = Path.Combine(folder, "copie.pdf");
                File.WriteAllText(input, "original");
                File.WriteAllText(target, "copie existante");
                using (var source = new InterruptedWatermark())
                {
                    bool refused = false, cancelled = false;
                    try { source.Save(input, input, true, options, CancellationToken.None); } catch (IOException) { refused = true; }
                    try { source.Save(input, target, true, options, CancellationToken.None); } catch (OperationCanceledException) { cancelled = true; }
                    Check(refused && cancelled && File.ReadAllText(input) == "original" && File.ReadAllText(target) == "copie existante"
                        && Directory.GetFiles(folder).Length == 2, "Original protégé et copie existante intacte après annulation");
                    string alias = Path.Combine(folder, "alias.pdf");
                    if (CreateHardLink(alias, input, IntPtr.Zero))
                    {
                        refused = false;
                        try { source.Save(input, alias, true, options, CancellationToken.None); } catch (IOException) { refused = true; }
                        Check(refused && File.ReadAllText(alias) == "original", "Un lien physique vers l’original est protégé");
                    }
                }
                CheckWatermarkPage(folder);
            }
            finally { Directory.Delete(folder, true); }
        }

        static void CheckWatermarkPage(string folder)
        {
            string photo = Path.Combine(folder, "échantillon.png");
            WatermarkTestPng(photo, 320, 180, 25, 25, 25, 255);
            var shell = new Shell(() => new System.Collections.Generic.List<Device>()).Window;
            try
            {
                ShowNavigationWindow(shell);
                ((TextBox)shell.FindName("CatalogSearch")).Text = "filigrane";
                var action = FindAction((FrameworkElement)shell.FindName("CatalogItems"), "Ajouter un filigrane");
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(((StackPanel)shell.FindName("WatermarkView")).Visibility == Visibility.Visible, "Ouverture du filigrane depuis la recherche");
                var dark = (RadioButton)shell.FindName("WatermarkDark");
                var light = (RadioButton)shell.FindName("WatermarkLight");
                Check(dark != null && light != null && dark.IsChecked == true && light.IsChecked == false,
                    "Les teintes foncée et claire sont proposées avec le gris foncé initialement sélectionné");
                UpdateNavigationLayout(shell);
                var preview = (Border)shell.FindName("WatermarkPreviewPane");
                var settings = (Border)shell.FindName("WatermarkSettingsPane");
                Check(Grid.GetColumn(preview) == 0 && Grid.GetColumn(settings) == 1 && Grid.GetRow(settings) == 0,
                    "Les réglages et l’aperçu sont côte à côte sur grand écran");
                shell.Width = shell.MinWidth;
                UpdateNavigationLayout(shell);
                Check(Grid.GetRow(settings) == 1 && Grid.GetColumn(settings) == 0 && preview.ActualWidth > 0,
                    "L’aperçu précède les réglages à la largeur minimale");
            }
            finally { shell.Close(); }
            Window window;
            using (var xaml = typeof(Shell).Assembly.GetManifestResourceStream("AtelierPC.Fenetre.xaml"))
                window = (Window)System.Windows.Markup.XamlReader.Load(xaml);
            var page = new WatermarkPage(window);
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(window.Dispatcher));
            try
            {
                ((StackPanel)window.FindName("WatermarkView")).Visibility = Visibility.Visible;
                ShowNavigationWindow(window);
                var save = (Button)window.FindName("WatermarkSave");
                var previewPane = (Border)window.FindName("WatermarkPreviewPane");
                var choose = (Button)window.FindName("WatermarkChoose");
                var replace = window.FindName("WatermarkReplace") as Button;
                Check(replace != null && previewPane.IsAncestorOf(choose) && replace.Visibility == Visibility.Collapsed,
                    "Le fichier se choisit dans l’aperçu et le remplacement attend un premier fichier");
                WaitForImageAction(window, page.LoadAsync(photo));
                Check(!save.IsEnabled && ((Image)window.FindName("WatermarkBackground")).Source != null, "Aperçu réel de la photo, en attente du texte");
                var background = ((Image)window.FindName("WatermarkBackground")).Source;
                Check(((Grid)window.FindName("WatermarkPaper")).Background is DrawingBrush,
                    "Les images disposent d’un fond de transparence sous l’aperçu");
                WaitForImageAction(window, page.LoadAsync(Path.Combine(folder, "absent.png")));
                Check(((Image)window.FindName("WatermarkBackground")).Source == background && replace.IsVisible
                    && ((TextBlock)window.FindName("WatermarkName")).Text == Path.GetFileName(photo)
                    && ((TextBlock)window.FindName("WatermarkStatus")).Text.Contains("absent.png"),
                    "Un remplacement en échec signale le fichier et conserve l’aperçu précédent");
                ((TextBox)window.FindName("WatermarkText")).Text = "À partager";
                ((RadioButton)window.FindName("WatermarkRepeat")).IsChecked = true;
                Check(save.IsEnabled && ((StackPanel)window.FindName("WatermarkPositionRow")).Visibility == Visibility.Collapsed,
                    "Le texte active l’enregistrement en mode répété");
                ((Slider)window.FindName("WatermarkOpacity")).Value = 100;
                var light = (RadioButton)window.FindName("WatermarkLight");
                Check(HasWhiteWatermarkInk(ChangedWatermarkPreview(window, () => light.IsChecked = true)),
                    "Choisir Clair affiche du texte blanc dans l’aperçu");
                bool enlarged = false;
                window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate {
                    var dialog = window.OwnedWindows.Cast<Window>().FirstOrDefault();
                    if (dialog == null) return;
                    try
                    {
                        var images = Descendants(dialog).OfType<Image>().ToArray();
                        enlarged = images.Length == 2 && images[0].Source == background &&
                            HasWhiteWatermarkInk((BitmapSource)images[1].Source);
                    }
                    finally { dialog.Close(); }
                }));
                ((Button)window.FindName("WatermarkEnlarge")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(enlarged && save.IsEnabled, "L’agrandissement présente le fichier et la teinte choisis, puis rend la main aux réglages");
                var shortcut = (Button)window.FindName("WatermarkCompactEnlarge");
                Check(!shortcut.IsVisible, "Sur grand écran, une seule commande permet d’agrandir l’aperçu");
                window.Width = window.MinWidth;
                UpdateNavigationLayout(window);
                Check(shortcut.IsVisible, "En fenêtre étroite, l’aperçu est accessible au pied des réglages");
                string dest = Path.Combine(folder, "copie.png");
                WaitForImageAction(window, page.SaveAsync(dest, false));
                Check(File.Exists(dest) && ((Button)window.FindName("WatermarkFolder")).Visibility == Visibility.Visible, "Copie disponible depuis la page");
                using (var stream = File.OpenRead(dest))
                    Check(HasWhiteWatermarkInk(BitmapFrame.Create(stream)), "La copie PNG contient le filigrane blanc sur le fond sombre");
                var pending = page.LoadAsync(photo);
                ((Button)window.FindName("WatermarkCancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForImageAction(window, pending);
                Check(((Button)window.FindName("WatermarkFolder")).IsVisible && save.IsEnabled
                    && ((Image)window.FindName("WatermarkBackground")).Source == background
                    && ((TextBlock)window.FindName("WatermarkStatus")).Text.Contains("annulée"),
                    "Annuler le remplacement conserve le fichier et le dossier de la dernière copie");
                var dark = (RadioButton)window.FindName("WatermarkDark");
                Check(!HasWhiteWatermarkInk(ChangedWatermarkPreview(window, () => dark.IsChecked = true)),
                    "Le retour à Foncé redessine le filigrane");
                WaitForImageAction(window, page.SaveAsync(dest, true));
                using (var stream = File.OpenRead(dest))
                    Check(!HasWhiteWatermarkInk(BitmapFrame.Create(stream)), "Un second export utilise la nouvelle teinte");
                ((TextBox)window.FindName("WatermarkText")).Text = "  ";
                Check(!save.IsEnabled, "Un texte vide désactive l’enregistrement");
            }
            finally { window.Close(); SynchronizationContext.SetSynchronizationContext(previous); }
        }

        static BitmapSource ChangedWatermarkPreview(Window window, Action change)
        {
            var overlay = (Image)window.FindName("WatermarkOverlay");
            var previous = overlay.Source;
            change();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while ((overlay.Source == previous || overlay.Source == null) && DateTime.UtcNow < deadline)
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate { }));
            Check(overlay.Source != null && overlay.Source != previous, "Le changement de teinte actualise l’aperçu");
            return (BitmapSource)overlay.Source;
        }

        static bool HasWhiteWatermarkInk(BitmapSource source)
        {
            var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 3] > 32 && pixels[i] > 245 && pixels[i + 1] > 245 && pixels[i + 2] > 245) return true;
            return false;
        }
    }
}
