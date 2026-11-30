using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckToolPreferences()
        {
            string path = Path.Combine(Path.GetTempPath(), "Toolbox-preferences-" + Guid.NewGuid() + ".ini");
            var window = new Shell(() => new List<Device>(), toolPreferencesPath: path).Window;
            try
            {
                ShowNavigationWindow(window);
                var settings = window.FindName("SettingsNav") as Button;
                Check(settings != null && settings.IsVisible, "Les paramètres sont accessibles depuis le menu latéral");
                var grid = (UniformGrid)window.FindName("CatalogGrid");
                Func<Button[]> cards = () => Descendants(grid).OfType<Button>().ToArray();
                var original = cards();
                var video = FindAction(grid, "Convertir une vidéo");
                var speed = FindAction(grid, "Ouvrir le test de débit");
                var favorites = (RadioButton)window.FindName("CatalogFavorites");
                var star = Descendants((Grid)video.Parent).OfType<ToggleButton>().Single();
                star.IsChecked = true;
                favorites.IsChecked = true;
                Check(cards().SequenceEqual(new[] { video }) && ((CheckBox)window.FindName("FavoriteVideoNav")).IsChecked == true,
                    "L’étoile du catalogue renseigne le filtre et les paramètres sans ouvrir l’outil");
                star.IsChecked = false;
                Check(grid.Children.Count == 0 && ((TextBlock)window.FindName("CatalogEmpty")).Text.Contains("favori"),
                    "Le filtre Favoris explique comment remplir une sélection vide");
                ClickVisible((Button)window.FindName("CatalogChooseFavorites"));
                Check(((FrameworkElement)window.FindName("SettingsView")).IsVisible, "Choisir mes favoris ouvre les paramètres");
                var options = Descendants((StackPanel)window.FindName("SettingsView")).OfType<CheckBox>().ToArray();
                var menuOptions = options.Where(box => box.Name.StartsWith("Show")).ToArray();
                Check(menuOptions.Length == original.Length && options.Length == 2 * original.Length
                    && options.All(box => box.IsChecked == box.Name.StartsWith("Show")),
                    "Chaque outil commence visible dans le menu et sans favori");

                ((CheckBox)window.FindName("FavoriteVideoNav")).IsChecked = true;
                ((CheckBox)window.FindName("FavoriteSpeedNav")).IsChecked = true;
                ClickVisible((Button)window.FindName("BackNav"));
                Check(favorites.IsChecked == true && cards().SequenceEqual(new[] { speed, video }),
                    "Au retour des paramètres, le filtre Favoris affiche les deux outils choisis");
                ((RadioButton)window.FindName("CatalogAll")).IsChecked = true;
                ((TextBox)window.FindName("CatalogSearch")).Text = "reseau";
                Check(AutomationProperties.GetName(cards().First()).Contains("réseau") && cards().Contains(speed)
                    && cards().First() != speed, "Les titres correspondants précèdent un favori qui correspond seulement par sa famille");
                ClickVisible(settings);
                foreach (var box in menuOptions) box.IsChecked = false;
                Check(!((ToggleButton)window.FindName("MenuFamilyFichiers")).IsVisible && settings.IsVisible,
                    "Une famille vide disparaît et les paramètres restent accessibles");
                ClickVisible((Button)window.FindName("HomeNav"));
                Check(cards().SequenceEqual(new[] { speed, video }.Concat(original.Except(new[] { speed, video }))),
                    "Les favoris précèdent les autres outils dans l’ordre du catalogue, sans doublon");
                Check(AutomationProperties.GetItemStatus(video) == "Favori", "Le statut favori est accessible sur la carte");
                ((RadioButton)window.FindName("CatalogFiles")).IsChecked = true;
                Check(cards().First() == video, "Les favoris restent en tête de leur famille");
                ((TextBox)window.FindName("CatalogSearch")).Text = "codec";
                Check(cards().Contains(video), "Un outil masqué reste dans la recherche");
                ClickVisible(video);
                Check(((FrameworkElement)window.FindName("VideoView")).IsVisible
                    && !((ToggleButton)window.FindName("MenuFamilyFichiers")).IsVisible,
                    "Un outil masqué s’ouvre depuis sa carte sans réafficher sa famille");
                ClickVisible((Button)window.FindName("BackNav"));
                Check(((TextBox)window.FindName("CatalogSearch")).Text == "codec", "Retour conserve la recherche");
                window.Close();

                window = new Shell(() => new List<Device>(), toolPreferencesPath: path).Window;
                ShowNavigationWindow(window);
                grid = (UniformGrid)window.FindName("CatalogGrid");
                Check(cards().First() == FindAction(grid, "Ouvrir le test de débit")
                    && !((ToggleButton)window.FindName("MenuFamilyFichiers")).IsVisible,
                    "Les favoris et le menu sont restaurés dès le redémarrage");
                window.Width = 450;
                UpdateNavigationLayout(window);
                ClickVisible((Button)window.FindName("MenuToggle"));
                ClickVisible((Button)window.FindName("SettingsNav"));
                var videoMenu = (CheckBox)window.FindName("ShowVideoNav");
                var videoFavorite = (CheckBox)window.FindName("FavoriteVideoNav");
                Check(videoMenu.IsChecked == false && videoFavorite.IsChecked == true,
                    "Les réglages du menu et des favoris sont indépendants et accessibles en fenêtre étroite");
                videoMenu.IsChecked = true;
                videoFavorite.IsChecked = false;
                ((CheckBox)window.FindName("FavoriteSpeedNav")).IsChecked = false;
                ClickVisible((Button)window.FindName("MenuToggle"));
                OpenFilesToolFromMenu(window, "VideoNav");
                ClickVisible((Button)window.FindName("MenuToggle"));
                ClickVisible((Button)window.FindName("HomeNav"));
                Check(cards().Select(b => b.Content).SequenceEqual(original.Select(b => b.Content)),
                    "Retirer les favoris restaure l’ordre initial");
            }
            finally
            {
                window.Close();
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
