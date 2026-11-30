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
        CatalogEntry[] visibleEntries = new CatalogEntry[0];
        static readonly CompareInfo catalogCompare = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;
        const CompareOptions CatalogComparison = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        const string FavoriteFilter = "Favoris";
        static readonly string[] catalogFamilies = { "Fichiers", "Matériel", "Réseau", "Système" };
        string SelectedCatalogFamily = "";
        bool splitCatalog;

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
                Button = new Button { Content = tool.OpenLabel, Style = style, DataContext = this, ToolTip = Summary };
                Favorite = new ToggleButton { Style = favoriteStyle };
                Card = new Grid { DataContext = this };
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
                case "OutboundNav": return "Voyez où vos programmes envoient des données et quel volume quitte le PC.";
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
                case "OutboundNav": return "requêtes trafic site douteux malveillant exfiltration domaine IP transfert données processus surveillance";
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
                    else if (visibleEntries.Length > 0) visibleEntries[0].Favorite.Focus();
                    else FocusCatalogSearch();
                };
                entry.Favorite.Checked += changeFavorite;
                entry.Favorite.Unchecked += changeFavorite;
                catalogEntries.Add(entry);
            }
            var compactFilter = Get<ComboBox>("CatalogCompactFilter");
            compactFilter.ItemsSource = new[] { "" }.Concat(catalogFamilies).Concat(new[] { FavoriteFilter })
                .Select(key => new KeyValuePair<string, string>(key, key.Length == 0 ? "Tous" : key)).ToArray();
            compactFilter.SelectedValue = SelectedCatalogFamily;
            compactFilter.SelectionChanged += delegate(object sender, SelectionChangedEventArgs e) {
                if (e.AddedItems.Count == 0) return;
                var option = (KeyValuePair<string, string>)e.AddedItems[0];
                if (option.Key != SelectedCatalogFamily) SetCatalogFamily(option.Key);
            };
            var search = Get<TextBox>("CatalogSearch");
            var openFirst = Get<Button>("CatalogOpenFirst");
            openFirst.Click += async delegate {
                if (visibleEntries.Length > 0) await OpenCatalogEntryAsync(visibleEntries[0]);
            };
            search.PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                if (Keyboard.Modifiers != ModifierKeys.None || visibleEntries.Length == 0) return;
                var first = visibleEntries[0];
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
            bool showFamilies = !searching && SelectedCatalogFamily.Length == 0;
            visibleEntries = visible.OrderBy(item => item.TitleRank(query, words)).ThenByDescending(item => item.Tool.IsFavorite)
                .ThenBy(item => showFamilies && !item.Tool.IsFavorite ? Array.IndexOf(catalogFamilies, item.Family) : 0).ToArray();
            ArrangeCatalog(showFamilies);
            foreach (var entry in visibleEntries)
            {
                AutomationProperties.SetItemStatus(entry.Button, entry.Tool.IsFavorite ? "Favori" : "");
                entry.Favorite.IsChecked = entry.Tool.IsFavorite;
                string favoriteAction = (entry.Tool.IsFavorite ? "Retirer des favoris" : "Ajouter aux favoris") + " · " + entry.Title;
                entry.Favorite.ToolTip = favoriteAction;
                AutomationProperties.SetName(entry.Favorite, favoriteAction);
                entry.Button.Tag = searching && entry == visibleEntries[0] ? "Premier résultat" : null;
            }
            int count = visibleEntries.Length;
            Get<TextBlock>("CatalogTitle").Text = searching ? "Résultats" : favorites ? "Favoris" :
                SelectedCatalogFamily.Length == 0 ? "Tous les outils" : SelectedCatalogFamily;
            var counter = Get<TextBlock>("CatalogCount");
            counter.Text = count.ToString(CultureInfo.CurrentCulture) + (count > 1 ? " outils" : " outil");
            UpdateCatalogMenuSelection();
            var openFirst = Get<Button>("CatalogOpenFirst");
            openFirst.Visibility = searching && count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (openFirst.Visibility == Visibility.Visible)
            {
                string action = "Ouvrir « " + visibleEntries[0].Title + " »";
                Get<TextBlock>("CatalogOpenLabel").Text = action;
                AutomationProperties.SetName(openFirst, action);
                openFirst.ToolTip = action + " (Entrée)";
            }
            Get<TextBlock>("CatalogEmpty").Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (count == 0)
                ShowCatalogEmptyState(favorites && !searching, searching && matches.Count > 0);
            Get<Button>("CatalogClear").Visibility = search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ArrangeCatalog(bool showFamilies)
        {
            var sections = Get<StackPanel>("CatalogGrid");
            foreach (var entry in catalogEntries)
            {
                var previous = entry.Card.Parent as Panel;
                if (previous != null) previous.Children.Remove(entry.Card);
            }
            sections.Children.Clear();
            if (!showFamilies)
            {
                foreach (var entry in visibleEntries) sections.Children.Add(entry.Card);
                return;
            }

            var fileColumn = new StackPanel();
            var pcColumn = new StackPanel();
            foreach (var group in visibleEntries.GroupBy(entry => entry.Tool.IsFavorite ? FavoriteFilter : entry.Family))
            {
                var column = group.Key == FavoriteFilter ? sections : group.Key == "Fichiers" ? fileColumn : pcColumn;
                var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 5) };
                string symbol = group.Key == "Fichiers" ? "\uE8A5" : group.Key == "Matériel" ? "\uE7F4" :
                    group.Key == "Réseau" ? "\uE968" : group.Key == FavoriteFilter ? "\uE734" : "\uE770";
                var icon = Glyph(symbol, 22, "AccentBrush");
                icon.Width = 25;
                heading.Children.Add(icon);
                var title = Text(group.Key, 21, true, "TextBrush");
                title.Margin = new Thickness(9, 0, 5, 0);
                heading.Children.Add(title);
                heading.Children.Add(Text("(" + group.Count() + ")", 21, false, "MutedBrush"));
                column.Children.Add(heading);
                foreach (var entry in group) column.Children.Add(entry.Card);
            }
            if (splitCatalog && fileColumn.Children.Count > 0 && pcColumn.Children.Count > 0)
            {
                var columns = new Grid();
                columns.ColumnDefinitions.Add(new ColumnDefinition());
                columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                columns.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(pcColumn, 2);
                columns.Children.Add(fileColumn);
                columns.Children.Add(pcColumn);
                sections.Children.Add(columns);
            }
            else
            {
                if (fileColumn.Children.Count > 0) sections.Children.Add(fileColumn);
                if (pcColumn.Children.Count > 0) sections.Children.Add(pcColumn);
            }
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
            if (family == SelectedCatalogFamily) return;
            SelectedCatalogFamily = family ?? "";
            Get<ComboBox>("CatalogCompactFilter").SelectedValue = SelectedCatalogFamily;
            FilterCatalog();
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
            bool split = width >= 700;
            if (splitCatalog != split)
            {
                var focused = Keyboard.FocusedElement as Control;
                bool restore = Get<StackPanel>("CatalogGrid").IsKeyboardFocusWithin;
                splitCatalog = split;
                FilterCatalog();
                if (restore && focused != null && focused.IsVisible) focused.Focus();
            }
            Get<TextBlock>("CatalogTitle").FontSize = compact ? 29 : 36;
            Get<Border>("CatalogEnterKey").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("CatalogEmptyActions").Orientation = compact ? Orientation.Vertical : Orientation.Horizontal;
            var picker = Get<ComboBox>("CatalogCompactFilter");
            bool moveFocus = !compactMenu && picker.IsKeyboardFocusWithin;
            picker.Visibility = compactMenu ? Visibility.Visible : Visibility.Collapsed;
            if (moveFocus) FocusCatalogSearch();
        }
    }
}
