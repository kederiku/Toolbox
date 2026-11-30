using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckCatalogNavigation()
        {
            var window = new Shell(() => new List<Device>()).Window;
            try
            {
                ShowNavigationWindow(window);
                var catalog = (FrameworkElement)window.FindName("OtherPage");
                var cards = (FrameworkElement)window.FindName("CatalogItems");
                var search = (TextBox)window.FindName("CatalogSearch");
                var back = window.FindName("BackNav") as Button;
                Check(catalog.IsVisible, "Le catalogue des outils est visible dès l’ouverture");
                Check(back != null && !back.IsEnabled, "Le catalogue initial n’a pas de page précédente");
                Action<string> click = name => ClickVisible((Button)window.FindName(name));
                Func<int> cardCount = () => Descendants(cards).OfType<Button>().Count(b => b.IsVisible);
                Check(cardCount() == 14, "Les quatorze outils peuvent être ouverts depuis le catalogue initial");
                Check(AutomationProperties.GetName(FindAction(cards, "Ouvrir le diagnostic")) == "Diagnostic des périphériques",
                    "Le nom accessible d’une carte reprend son titre visible");
                CheckCatalogDiscovery(window);
                foreach (var group in new[] {
                    new { Filter = "CatalogHardware", Count = 2, Tool = "Ouvrir la carte USB" },
                    new { Filter = "CatalogNetwork", Count = 3, Tool = "Ouvrir le dépannage réseau" },
                    new { Filter = "CatalogSystem", Count = 2, Tool = "Ouvrir les vérifications" },
                    new { Filter = "CatalogFiles", Count = 7, Tool = "Télécharger une vidéo YouTube" }
                })
                {
                    var filter = (RadioButton)window.FindName(group.Filter);
                    Check(filter.IsVisible, "Famille accessible dans le catalogue : " + filter.Content);
                    filter.IsChecked = true;
                    Check(cardCount() == group.Count && FindAction(cards, group.Tool) != null,
                        "La famille limite les résultats aux outils correspondants : " + filter.Content);
                }
                search.Text = "aucun-outil-correspondant";
                UpdateNavigationLayout(window);
                Check(cardCount() == 0 && ((TextBlock)window.FindName("CatalogEmpty")).IsVisible,
                    "Une recherche sans correspondance présente l’état vide");
                click("CatalogReset");
                Check(search.Text.Length == 0 && cardCount() == 14 && ((RadioButton)window.FindName("CatalogAll")).IsChecked == true,
                    "Afficher tous les outils enlève la recherche et le filtre de famille");
                ((RadioButton)window.FindName("CatalogFiles")).IsChecked = true;
                search.Text = "youtube";
                Check(cardCount() == 1, "La recherche YouTube identifie une seule carte dans Fichiers");
                ClickVisible(FindAction(cards, "Télécharger une vidéo YouTube"));
                var youtube = (FrameworkElement)window.FindName("YoutubeView");
                Check(youtube.IsVisible && !((FrameworkElement)window.FindName("VideoView")).IsVisible,
                    "La carte YouTube ouvre sa page dédiée");
                var fileMenu = (ToggleButton)window.FindName("MenuFamilyFichiers");
                fileMenu.IsChecked = false;
                Check(AutomationProperties.GetItemStatus(fileMenu) == "Contient la page actuelle"
                    && !((Button)window.FindName("YoutubeNav")).IsVisible, "La famille repliée signale l’outil actif");
                click("BackNav");
                Check(string.IsNullOrEmpty(AutomationProperties.GetItemStatus(fileMenu)),
                    "Revenir au catalogue retire le repère de la famille précédente");
                OpenFilesToolFromMenu(window, "YoutubeNav");
                Check(youtube.IsVisible, "Le menu Fichiers ouvre la même page YouTube");
                click("BackNav");
                search.Clear();

                window.Width = 470;
                window.Height = 400;
                UpdateNavigationLayout(window);
                var sidebar = (FrameworkElement)window.FindName("Sidebar");
                Check(!sidebar.IsVisible, "Le menu compact laisse toute la largeur au catalogue");
                click("MenuToggle");
                Check(sidebar.IsVisible && ((Button)window.FindName("HomeNav")).IsVisible,
                    "Le bouton Menu révèle les destinations en fenêtre étroite");
                var hardwareMenu = (ToggleButton)window.FindName("MenuFamilyMateriel");
                hardwareMenu.IsChecked = true;
                fileMenu.IsChecked = true;
                Check(hardwareMenu.IsChecked == false && ((Button)window.FindName("ImageNav")).IsVisible
                    && !((Button)window.FindName("MapNav")).IsVisible, "Ouvrir une famille replie la précédente dans le menu");
                click("MenuClose");
                Check(!sidebar.IsVisible && catalog.IsVisible, "Fermer le menu compact retrouve la page en cours");
                click("MenuToggle");
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window),
                    Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                window.RaiseEvent(escape);
                Check(escape.Handled && !sidebar.IsVisible, "Échap ferme le menu compact au clavier");

                click("MenuToggle");
                click("DuplicateNav");
                click("MenuToggle");
                UpdateNavigationLayout(window);
                var menuScroll = (ScrollViewer)window.FindName("MenuScroll");
                var lastTool = (Button)window.FindName("DuplicateNav");
                var toolTop = lastTool.TranslatePoint(new Point(), menuScroll).Y;
                Check(toolTop >= -1 && toolTop + lastTool.ActualHeight <= menuScroll.ViewportHeight + 1,
                    "Rouvrir un petit menu amène le dernier outil sélectionné dans la zone visible");
                menuScroll.ScrollToEnd();
                UpdateNavigationLayout(window);
                var guide = (Button)window.FindName("HelpNav");
                Check(guide.TranslatePoint(new Point(0, guide.ActualHeight), menuScroll).Y <= menuScroll.ViewportHeight + 1,
                    "Le guide reste atteignable sous les outils en petite fenêtre");
                click("MenuClose");
                click("BackNav");

                search.Text = "convertir";
                var video = FindAction(cards, "Convertir une vidéo");
                Check(cardCount() > 1 && cardCount() < 4 && video != null,
                    "Le texte et la famille Fichiers filtrent ensemble les résultats");
                var scroll = (ScrollViewer)window.FindName("Scroll");
                UpdateNavigationLayout(window);
                scroll.ScrollToEnd();
                UpdateNavigationLayout(window);
                var offset = scroll.VerticalOffset;
                Check(offset > 0, "La consultation du catalogue en fenêtre étroite permet de défiler");
                click("SearchNav");
                UpdateNavigationLayout(window);
                Check(((RadioButton)window.FindName("CatalogFiles")).IsChecked == true && search.Text == "convertir" && scroll.VerticalOffset == 0,
                    "Rejoindre la recherche du catalogue conserve la famille et le texte");
                scroll.ScrollToEnd();
                UpdateNavigationLayout(window);
                ClickVisible(video);
                Check(((FrameworkElement)window.FindName("VideoView")).IsVisible && back.IsEnabled,
                    "La carte ouvre le convertisseur et autorise le retour");
                click("BackNav");
                UpdateNavigationLayout(window);
                Check(catalog.IsVisible && search.Text == "convertir"
                    && ((RadioButton)window.FindName("CatalogFiles")).IsChecked == true
                    && Math.Abs(scroll.VerticalOffset - offset) < 2, "Retour restaure le texte, la famille et la position de lecture");
                Check(!back.IsEnabled, "Les changements de filtre et l’ouverture du menu ne créent pas d’étapes de retour");

                ClickVisible(FindAction(cards, "Convertir une vidéo"));
                click("CrumbHome");
                Check(catalog.IsVisible && search.Text.Length == 0 && cardCount() == 14,
                    "La commande du catalogue complet réinitialise la recherche et la famille");
                search.Text = "EXIF";
                click("BackNav");
                Check(((FrameworkElement)window.FindName("VideoView")).IsVisible,
                    "Le retour depuis une deuxième recherche retrouve le dernier outil");
                click("BackNav");
                UpdateNavigationLayout(window);
                Check(catalog.IsVisible && search.Text == "convertir"
                    && ((RadioButton)window.FindName("CatalogFiles")).IsChecked == true
                    && Math.Abs(scroll.VerticalOffset - offset) < 2,
                    "Une recherche ultérieure ne modifie pas le catalogue mémorisé dans l’historique");
                click("MenuToggle");
                click("StartNav");
                var guided = (FrameworkElement)window.FindName("StartView");
                Check(guided.IsVisible && !sidebar.IsVisible, "Choisir Dépannage guidé ferme le menu compact");
                click("MenuToggle");
                click("StartNav");
                click("BackNav");
                Check(catalog.IsVisible, "Choisir deux fois la même page ne duplique pas l’historique");
            }
            finally { window.Close(); }
        }

        static void CheckCatalogDiscovery(Window window)
        {
            var search = (TextBox)window.FindName("CatalogSearch");
            var grid = (UniformGrid)window.FindName("CatalogGrid");
            var count = (TextBlock)window.FindName("CatalogCount");
            var open = (Button)window.FindName("CatalogOpenFirst");
            var back = (Button)window.FindName("BackNav");
            var catalog = (FrameworkElement)window.FindName("OtherPage");
            double width = catalog.ActualWidth;

            ClickVisible((Button)window.FindName("CatalogGuided"));
            Check(((FrameworkElement)window.FindName("StartView")).IsVisible, "L’accueil ouvre le dépannage guidé");
            ClickVisible((Button)window.FindName("StartReport"));
            Check(!((Button)window.FindName("CopyReport")).IsVisible, "Le rapport vide propose une première vérification");
            ClickVisible((Button)window.FindName("ReportGuided"));
            Check(((FrameworkElement)window.FindName("StartView")).IsVisible, "Le rapport vide mène au choix du symptôme");
            ClickVisible(back);
            ClickVisible(back);
            ClickVisible(back);
            ((RadioButton)window.FindName("CatalogHardware")).IsChecked = true;
            search.Text = "*.MP3";
            UpdateNavigationLayout(window);
            Check(count.Text == "0" && !open.IsVisible && Math.Abs(catalog.ActualWidth - width) < 1,
                "Un filtre sans correspondance retire l’ouverture rapide et garde la largeur du catalogue");
            ClickVisible((Button)window.FindName("CatalogBroaden"));
            Check(search.Text == "*.MP3" && ((RadioButton)window.FindName("CatalogAll")).IsChecked == true
                && grid.Children.Count > 0, "Élargir la recherche conserve l’extension saisie");

            search.Text = "convertir une video";
            var first = Descendants(grid).OfType<Button>().First();
            Check(AutomationProperties.GetName(first) == "Convertir une vidéo" && AutomationProperties.GetName(open).Contains("Convertir une vidéo"),
                "Le premier titre et l’action rapide correspondent à la recherche sans accents");
            Check(((TextBlock)window.FindName("CatalogOpenLabel")).Text == AutomationProperties.GetName(open),
                "L’ouverture rapide indique à l’écran le même outil qu’au lecteur d’écran");
            search.Focus();
            var down = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, Key.Down)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            search.RaiseEvent(down);
            Check(down.Handled && FocusManager.GetFocusedElement(window) == first, "Flèche bas place le focus sur le premier outil");
            search.Focus();
            var enter = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            search.RaiseEvent(enter);
            Check(enter.Handled && ((FrameworkElement)window.FindName("VideoView")).IsVisible, "Entrée ouvre le premier résultat");
            ClickVisible(back);
            Check(search.Text == "convertir une video", "Le retour après Entrée retrouve les mots saisis");
            ClickVisible(open);
            Check(((FrameworkElement)window.FindName("VideoView")).IsVisible, "Le bouton Ouvrir mène au même outil");
            ClickVisible(back);
            ClickVisible((Button)window.FindName("CatalogClear"));
            Check(!open.IsVisible && count.Text == grid.Children.Count.ToString() && grid.Children.Count == 14,
                "Effacer rétablit le compteur et les quatorze outils");
        }

        static void ShowNavigationWindow(Window window)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.Left = -32000;
            window.Top = -32000;
            window.Width = 1100;
            window.Height = 690;
            window.Show();
            UpdateNavigationLayout(window);
        }

        static void UpdateNavigationLayout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
        }

        static void ClickVisible(Button button)
        {
            Check(button != null && button.IsVisible && button.IsEnabled,
                "Commande accessible : " + (button == null ? "introuvable" : AutomationProperties.GetName(button)));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void OpenFilesToolFromMenu(Window window, string name)
        {
            var family = (ToggleButton)window.FindName("MenuFamilyFichiers");
            Check(family.IsVisible, "La famille Fichiers est disponible dans le menu");
            if (family.IsChecked != true) family.IsChecked = true;
            var tool = (Button)window.FindName(name);
            ClickVisible(tool);
        }
    }
}
