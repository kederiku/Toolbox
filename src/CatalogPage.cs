using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AtelierPC
{
    internal sealed partial class Shell
    {
        readonly List<CatalogEntry> catalogEntries = new List<CatalogEntry>();
        static readonly CompareInfo catalogCompare = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;
        const CompareOptions CatalogComparison = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        const string FavoriteFilter = "Favoris";
        string SelectedCatalogFamily { get; set; }

        static string CatalogFamily(NavigationPage tool)
        {
            switch (tool.Category)
            {
                case "Images":
                case "Vidéos":
                case "Audio":
                case "Confidentialité":
                    return "Fichiers";
                default:
                    return tool.Category;
            }
        }

        sealed class CatalogEntry
        {
            internal readonly NavigationPage Tool;
            internal readonly string Keywords;
            internal readonly Button Button;
            internal readonly Grid Card;
            internal readonly ToggleButton Favorite;
            public string Title { get { return Tool.Title; } }
            public string Icon { get { return Tool.Icon; } }
            public string Family { get { return CatalogFamily(Tool); } }
            public string Category { get { return Tool.Category; } }
            public string Summary { get; private set; }

            internal CatalogEntry(NavigationPage tool, Style style, Style favoriteStyle)
            {
                Tool = tool;
                Summary = CatalogSummary(tool);
                Keywords = string.Join(" ", tool.Title, tool.Label, tool.OpenLabel, tool.Description, tool.Category,
                    Family, Summary, CatalogKeywords(tool));
                Button = new Button { Content = tool.OpenLabel, Style = style, DataContext = this };
                Favorite = new ToggleButton { Style = favoriteStyle };
                Card = new Grid { DataContext = this, Margin = new Thickness(5, 0, 5, 10) };
                Card.Children.Add(Button);
                Card.Children.Add(Favorite);
                AutomationProperties.SetName(Button, tool.Title);
                AutomationProperties.SetHelpText(Button, tool.Description);
            }

            internal int TitleRank(string query, string[] words)
            {
                if (words.Length == 0) return 0;
                if (catalogCompare.Compare(Title, query, CatalogComparison) == 0) return 0;
                if (catalogCompare.IsPrefix(Title, query, CatalogComparison)) return 1;
                if (words.All(word => ContainsWord(Title, word))) return 2;
                return 3;
            }
        }

        static string CatalogSummary(NavigationPage tool)
        {
            switch (tool.NavName)
            {
                case "DiagNav": return "Identifiez les appareils en erreur et leurs pilotes.";
                case "MapNav": return "Repérez un port USB ou suivez les déconnexions.";
                case "SpeedNav": return "Mesurez la latence et la vitesse de votre connexion.";
                case "NetworkRepairNav": return "Trouvez la cause d’une panne de connexion.";
                case "NetworkDevicesNav": return "Repérez les appareils et leur adresse IP locale.";
                case "PerformanceNav": return "Capturez une lenteur et identifiez les ressources et les processus les plus sollicités.";
                case "IntegrityNav": return "Vérifiez les fichiers système et l’image de Windows.";
                case "ImageNav": return "Changez le format d’une image ou d’un lot de photos.";
                case "VideoNav": return "Choisissez le format, le codec et la qualité vidéo.";
                case "YoutubeNav": return "Enregistrez une vidéo en MP4 ou uniquement le son en MP3.";
                case "AudioNav": return "Convertissez vos pistes audio en MP3, FLAC ou WAV.";
                case "WatermarkNav": return "Marquez une photo, un PDF ou un document Word.";
                case "MetadataNav": return "Supprimez les données GPS, EXIF et d’auteur.";
                case "DuplicateNav": return "Comparez les copies et choisissez les fichiers à garder.";
                default: return tool.Description;
            }
        }

        static string CatalogKeywords(NavigationPage tool)
        {
            switch (tool.NavName)
            {
                case "PerformanceNav": return "Mon PC est lent diagnostic de lenteur CPU processeur RAM mémoire disque saturé processus capture suivi en direct";
                case "SpeedNav": return "Ma connexion est lente";
                case "NetworkRepairNav": return "Internet ne fonctionne plus";
                case "DiagNav": return "Un appareil ne fonctionne plus";
                case "ImageNav": return string.Join(" ", ImageOutput.Formats.Select(format => format.ToString()));
                case "VideoNav": return string.Join(" ", VideoOutput.Formats.Select(format => format.ToString())
                    .Concat(VideoOutput.Formats.SelectMany(format => format.Codecs).Distinct().Select(codec => codec.ToString())));
                case "AudioNav": return string.Join(" ", AudioOutput.Formats.Select(format => format.Code + " " + format));
                case "MetadataNav": return "PDF Office Word Excel PowerPoint DOCX XLSX PPTX JPEG PNG WebP";
                case "WatermarkNav": return "filigrane watermark tampon mention texte répété PDF Word DOCX photo image JPEG JPG PNG HEIC GIF WebP TIFF";
                case "DuplicateNav": return "doublons doubles copies fichiers photos identiques comparer trier supprimer corbeille";
                default: return "";
            }
        }

        void InitializeCatalogSearch(NavigationPage[] tools, NavigationPage catalog)
        {
            var view = catalog.View;
            var style = (Style)view.FindResource("CatalogCardButton");
            var favoriteStyle = (Style)view.FindResource("CatalogFavoriteButton");
            foreach (var tool in tools)
            {
                var entry = new CatalogEntry(tool, style, favoriteStyle);
                entry.Button.Click += async delegate { await OpenCatalogEntryAsync(entry); };
                RoutedEventHandler changeFavorite = delegate {
                    bool selected = entry.Favorite.IsChecked == true;
                    if (selected == entry.Tool.IsFavorite) return;
                    var notice = Get<TextBlock>("CatalogNotice");
                    if (!SaveToolPreference(entry.Tool, ToolPreference.Favorite, selected, notice))
                    {
                        entry.Favorite.IsChecked = entry.Tool.IsFavorite;
                        return;
                    }
                    entry.Tool.IsFavorite = selected;
                    Get<CheckBox>("Favorite" + entry.Tool.NavName).IsChecked = selected;
                    FilterCatalog();
                    if (entry.Card.Parent != null) entry.Favorite.Focus();
                    else if (Get<UniformGrid>("CatalogGrid").Children.Count > 0) FirstCatalogResult().Favorite.Focus();
                    else FocusCatalogSearch();
                };
                entry.Favorite.Checked += changeFavorite;
                entry.Favorite.Unchecked += changeFavorite;
                catalogEntries.Add(entry);
            }
            SelectedCatalogFamily = "";
            foreach (RadioButton option in Get<UniformGrid>("CatalogFilters").Children)
                option.Checked += delegate {
                    SelectedCatalogFamily = (string)option.Tag;
                    FilterCatalog();
                };
            var search = Get<TextBox>("CatalogSearch");
            var grid = Get<UniformGrid>("CatalogGrid");
            var openFirst = Get<Button>("CatalogOpenFirst");
            openFirst.Click += async delegate {
                if (grid.Children.Count > 0) await OpenCatalogEntryAsync(FirstCatalogResult());
            };
            search.PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                if (Keyboard.Modifiers != ModifierKeys.None || grid.Children.Count == 0) return;
                var first = FirstCatalogResult();
                if (e.Key == Key.Down)
                {
                    e.Handled = true;
                    first.Button.Focus();
                }
                else if (e.Key == Key.Enter && openFirst.Visibility == Visibility.Visible)
                {
                    e.Handled = true;
                    await OpenCatalogEntryAsync(first);
                }
            };
            search.TextChanged += delegate { FilterCatalog(); };
            Get<Button>("CatalogClear").Click += delegate { search.Clear(); search.Focus(); };
            Get<Button>("CatalogBroaden").Click += delegate { SetCatalogFamily(""); FocusCatalogSearch(); };
            Get<Button>("CatalogReset").Click += delegate { ResetCatalog(); FocusCatalogSearch(); };
            Get<Border>("CatalogSearchFrame").MouseLeftButtonDown += delegate { search.Focus(); };
            view.SizeChanged += delegate { SizeCatalog(view.ActualWidth); };
            FilterCatalog();
        }

        CatalogEntry FirstCatalogResult()
        {
            return (CatalogEntry)((Grid)Get<UniformGrid>("CatalogGrid").Children[0]).DataContext;
        }

        async Task OpenCatalogEntryAsync(CatalogEntry entry)
        {
            await OpenPageAsync(entry.Tool);
            if (currentPage == entry.Tool && entry.Tool.PrimaryAction != null) entry.Tool.PrimaryAction.Focus();
        }

        static bool ContainsWord(string text, string word)
        {
            return catalogCompare.IndexOf(text, word, CatalogComparison) >= 0;
        }

        static string SearchWord(string word)
        {
            if (word.Length > 2 && word.StartsWith("*.", StringComparison.Ordinal)) return word.Substring(2);
            if (word.Length > 1 && word[0] == '.') return word.Substring(1);
            return word;
        }

        void FilterCatalog()
        {
            var search = Get<TextBox>("CatalogSearch");
            var words = search.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .Select(SearchWord).ToArray();
            string query = string.Join(" ", words);
            bool searching = words.Length > 0;
            var matches = catalogEntries.Where(entry => words.All(word => ContainsWord(entry.Keywords, word))).ToList();
            bool favorites = SelectedCatalogFamily == FavoriteFilter;
            var visible = matches.Where(entry => favorites ? entry.Tool.IsFavorite :
                SelectedCatalogFamily.Length == 0 || entry.Family == SelectedCatalogFamily);
            var grid = Get<UniformGrid>("CatalogGrid");
            grid.Children.Clear();
            foreach (var entry in visible.OrderBy(item => item.TitleRank(query, words)).ThenByDescending(item => item.Tool.IsFavorite))
            {
                AutomationProperties.SetItemStatus(entry.Button, entry.Tool.IsFavorite ? "Favori" : "");
                entry.Favorite.IsChecked = entry.Tool.IsFavorite;
                string favoriteAction = (entry.Tool.IsFavorite ? "Retirer des favoris" : "Ajouter aux favoris") + " · " + entry.Title;
                entry.Favorite.ToolTip = favoriteAction;
                AutomationProperties.SetName(entry.Favorite, favoriteAction);
                entry.Button.Tag = searching && grid.Children.Count == 0 ? "Premier résultat" : null;
                grid.Children.Add(entry.Card);
            }
            int count = grid.Children.Count;
            Get<TextBlock>("CatalogHeading").Text = searching ? "Résultats" : favorites ? "Mes favoris" :
                SelectedCatalogFamily.Length == 0 ? "Tous les outils" : SelectedCatalogFamily;
            var counter = Get<TextBlock>("CatalogCount");
            counter.Text = count.ToString(CultureInfo.CurrentCulture);
            AutomationProperties.SetName(counter, count + (count > 1 ? " outils" : " outil"));
            var openFirst = Get<Button>("CatalogOpenFirst");
            openFirst.Visibility = searching && count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (openFirst.Visibility == Visibility.Visible)
            {
                string action = "Ouvrir « " + FirstCatalogResult().Title + " »";
                Get<TextBlock>("CatalogOpenLabel").Text = action;
                AutomationProperties.SetName(openFirst, action);
                openFirst.ToolTip = action + " (Entrée)";
            }
            Get<TextBlock>("CatalogEmpty").Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (count == 0)
                ShowCatalogEmptyState(favorites && !searching, searching && matches.Count > 0);
            Get<Button>("CatalogClear").Visibility = search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowCatalogEmptyState(bool chooseFavorites, bool broaden)
        {
            Get<TextBlock>("CatalogEmpty").Text = chooseFavorites ? "Aucun favori pour le moment" : "Aucun outil trouvé";
            Get<TextBlock>("CatalogEmptyIcon").Text = chooseFavorites ? "\uE734" : "\uE721";
            Get<TextBlock>("CatalogEmptyDetail").Text = chooseFavorites ? "Dans le catalogue, sélectionnez l’étoile d’un outil pour le retrouver ici."
                : broaden ? "Des outils correspondent à votre recherche en dehors du filtre sélectionné."
                : "Essayez un autre nom, un symptôme comme « PC lent » ou un format comme « MP3 ».";
            Get<Button>("CatalogBroaden").Visibility = broaden ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("CatalogChooseFavorites").Visibility = chooseFavorites ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetCatalogFamily(string family)
        {
            var options = Get<UniformGrid>("CatalogFilters").Children.OfType<RadioButton>();
            var selected = options.FirstOrDefault(option => (string)option.Tag == family) ?? Get<RadioButton>("CatalogAll");
            selected.IsChecked = true;
        }

        void ResetCatalog()
        {
            SetCatalogFamily("");
            Get<TextBox>("CatalogSearch").Clear();
        }

        void FocusCatalogSearch()
        {
            var search = Get<TextBox>("CatalogSearch");
            search.Focus();
            search.SelectAll();
            search.BringIntoView();
        }

        void FocusCatalogTool(NavigationPage tool)
        {
            var entry = catalogEntries.FirstOrDefault(item => item.Tool == tool);
            if (entry == null || !entry.Button.IsVisible || !entry.Button.Focus()) FocusCatalogSearch();
        }

        void SizeCatalog(double width)
        {
            if (width <= 0) return;
            bool compact = width < 510;
            bool stacked = width < 700;
            Get<UniformGrid>("CatalogGrid").Columns = width >= 1010 ? 3 : width >= 585 ? 2 : 1;
            Get<Border>("CatalogHeader").Padding = compact ? new Thickness(14) : new Thickness(24, 18, 24, 22);
            Get<TextBlock>("CatalogTitle").FontSize = compact ? 26 : 33;
            Get<TextBlock>("CatalogGuidedLabel").Text = compact ? "Dépannage" : "Dépannage guidé";
            Get<Border>("CatalogEnterKey").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Get<UniformGrid>("CatalogFilters").Columns = compact ? 3 : 6;
            Get<StackPanel>("CatalogEmptyActions").Orientation = compact ? Orientation.Vertical : Orientation.Horizontal;
            var frame = Get<Border>("CatalogFilterFrame");
            Grid.SetRow(frame, stacked ? 1 : 0);
            Grid.SetColumn(frame, stacked ? 0 : 1);
            Grid.SetColumnSpan(frame, stacked ? 2 : 1);
            frame.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(10, 0, 0, 0);
        }
    }
}
