using System;
using System.Collections.Generic;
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
        sealed class Visit
        {
            internal NavigationPage Page, Tool;
            internal string Selection, Query, Family;
            internal double Offset;
        }

        NavigationPage currentPage, reportPage, catalogPage;
        string currentSelection;
        readonly Stack<Visit> history = new Stack<Visit>();
        readonly Dictionary<string, ToggleButton> familyToggles = new Dictionary<string, ToggleButton>();
        TextBlock familyHeading;
        bool compactMenu, menuOpen;
        Panel compactSearchParent;
        int compactSearchIndex;

        void InitializeNavigation()
        {
            var guided = new NavigationPage("StartNav", Get<StackPanel>("StartView"), "Dépannage guidé", "\uE90F",
                "Choisissez un symptôme pour ouvrir le contrôle adapté à votre PC.");
            reportPage = new NavigationPage("ReportNav", Get<StackPanel>("ReportView"), "Rapport", "\uE9F9",
                "Retrouvez les contrôles et les actions de cette session dans l’ordre de leur réalisation.") {
                    Title = "Rapport d’intervention"
                };
            catalogPage = new NavigationPage("HomeNav", Get<StackPanel>("OtherPage"), "Tous les outils", "\uECA5",
                "Ouvrez l’outil dont vous avez besoin.");
            var help = new NavigationPage("HelpNav", Get<StackPanel>("HelpPage"), "Guide d’utilisation", "\uE897",
                "Choisissez une question pour afficher la réponse.");
            var tools = CreateToolCatalog();
            foreach (var tool in tools)
            {
                tool.HiddenFromMenu = toolPreferences.Read(tool.NavName, ToolPreference.HiddenFromMenu);
                tool.IsFavorite = toolPreferences.Read(tool.NavName, ToolPreference.Favorite);
            }
            var sidebar = Get<StackPanel>("SidebarLinks");
            AddSidebarLink(sidebar, catalogPage, catalogPage.Title);
            var favorites = MenuButton("FavoritesNav", "Favoris", "\uE734", false);
            favorites.Click += async delegate {
                await OpenPageAsync(catalogPage);
                SetCatalogFamily(FavoriteFilter);
            };
            sidebar.Children.Add(favorites);
            sidebar.Children.Add(new Border { Background = Ink("LineBrush"), Height = 1, Margin = new Thickness(4, 14, 4, 10) });
            familyHeading = Text("Familles", 13, true, "MutedBrush");
            familyHeading.Margin = new Thickness(10, 4, 0, 5);
            sidebar.Children.Add(familyHeading);
            foreach (var group in tools.GroupBy(CatalogFamily).OrderBy(group => group.Key == "Fichiers" ? 0 : 1))
                AddMenuFamily(sidebar, group);
            var footer = Get<StackPanel>("SidebarFooter");
            var settings = CreateSettingsPage(tools);
            AddSidebarLink(footer, guided);
            AddSidebarLink(footer, reportPage, reportPage.Title);
            AddSidebarLink(footer, help);
            AddSidebarLink(footer, settings);
            ApplySidebarVisibility(tools);

            BuildStartView(tools, catalogPage);
            var searchFrame = Get<Border>("CatalogSearchFrame");
            compactSearchParent = (Panel)searchFrame.Parent;
            compactSearchIndex = compactSearchParent.Children.IndexOf(searchFrame);
            var search = Get<TextBox>("CatalogSearch");
            searchFrame.PreviewMouseLeftButtonDown += async delegate {
                if (!compactMenu && currentPage != catalogPage) await SearchAsync();
            };
            search.PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                if (currentPage != catalogPage && (e.Key == Key.Enter || e.Key == Key.Down)) await SearchAsync();
            };
            search.TextChanged += async delegate {
                if (currentPage == null || currentPage == catalogPage || compactMenu) return;
                string query = search.Text;
                int caret = search.CaretIndex;
                await OpenPageAsync(catalogPage);
                search.Text = query;
                search.CaretIndex = Math.Min(caret, query.Length);
            };
            InitializeCatalogSearch(tools, catalogPage);
            BuildGuide((StackPanel)help.View);
            Get<Button>("ReportGuided").Click += async delegate { await OpenPageAsync(guided); };
            Get<Button>("CatalogChooseFavorites").Click += async delegate {
                await OpenPageAsync(settings);
                var favorite = Get<CheckBox>("Favorite" + tools[0].NavName);
                favorite.Focus();
                favorite.BringIntoView();
            };
            Get<Button>("CrumbHome").Click += async delegate { await OpenPageAsync(catalogPage); };
            Get<Button>("BackNav").Click += async delegate { await GoBackAsync(); };
            Get<Button>("SearchNav").Click += async delegate { await SearchAsync(); };
            Get<Button>("MenuToggle").Click += delegate { SetMenuOpen(true, true); };
            Get<Button>("MenuClose").Click += delegate { SetMenuOpen(false, true); };
            Get<Button>("MenuShade").Click += delegate { SetMenuOpen(false, true); };
            Get<ScrollViewer>("Scroll").ScrollChanged += delegate {
                if (!compactMenu || currentPage != catalogPage || !catalogPage.View.IsVisible) return;
                UpdateNavigationChrome();
            };
            Window.PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Escape && menuOpen)
                {
                    e.Handled = true;
                    SetMenuOpen(false, true);
                }
                else if (key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)
                {
                    e.Handled = true;
                    if (menuOpen) SetMenuOpen(false, true);
                    else await GoBackAsync();
                }
                else if (key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    e.Handled = true;
                    await SearchAsync();
                }
            };
            Window.Loaded += delegate { if (currentPage == catalogPage) FocusCatalogSearch(); };
            Window.Closed += delegate { if (currentPage.OnLeave != null) currentPage.OnLeave(); };
            ShowPage(catalogPage);
        }

        void AddMenuFamily(StackPanel sidebar, IGrouping<string, NavigationPage> group)
        {
            string family = group.Key;
            string key = family == "Matériel" ? "Materiel" : family == "Réseau" ? "Reseau" : family == "Système" ? "Systeme" : "Fichiers";
            string icon = family == "Matériel" ? "\uE772" : family == "Réseau" ? "\uE968" : family == "Système" ? "\uE770" : "\uE8B7";
            var header = new ToggleButton { Name = "MenuFamily" + key, Content = family, Tag = icon,
                Style = (Style)Get<Border>("Sidebar").FindResource("FamilyToggle") };
            AutomationProperties.SetName(header, family);
            AutomationProperties.SetAutomationId(header, header.Name);
            Window.RegisterName(header.Name, header);
            familyToggles.Add(family, header);
            sidebar.Children.Add(header);
            var items = new StackPanel();
            var branch = new Border { Child = items, Visibility = Visibility.Collapsed, BorderBrush = Ink("LineBrush"),
                BorderThickness = new Thickness(1, 0, 0, 0), Margin = new Thickness(23, 1, 0, 5), Padding = new Thickness(12, 0, 0, 0) };
            sidebar.Children.Add(branch);
            foreach (var tool in group)
                AddSidebarLink(items, tool);
            header.Checked += delegate {
                foreach (var other in familyToggles.Values)
                    if (other != header && other.IsChecked == true) other.IsChecked = false;
                branch.Visibility = Visibility.Visible;
            };
            header.Unchecked += delegate { branch.Visibility = Visibility.Collapsed; };
            header.Click += delegate {
                if (!compactMenu && currentPage == catalogPage) SetCatalogFamily(family);
            };
        }

        void ApplySidebarVisibility(NavigationPage[] tools)
        {
            foreach (var group in tools.GroupBy(CatalogFamily))
            {
                foreach (var tool in group)
                    Get<Button>(tool.NavName).Visibility = tool.HiddenFromMenu ? Visibility.Collapsed : Visibility.Visible;
                var header = familyToggles[group.Key];
                bool visible = group.Any(tool => !tool.HiddenFromMenu);
                if (!visible) header.IsChecked = false;
                header.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
            familyHeading.Visibility = tools.Any(tool => !tool.HiddenFromMenu) ? Visibility.Visible : Visibility.Collapsed;
        }

        void AddSidebarLink(StackPanel parent, NavigationPage target, string menuLabel = null)
        {
            target.View.Visibility = Visibility.Collapsed;
            var button = MenuButton(target.NavName, menuLabel ?? target.Label, target.Icon, target.Category != null);
            AutomationProperties.SetName(button, target.Title);
            button.ToolTip = target.Title;
            button.Click += async delegate { await OpenPageAsync(target); };
            parent.Children.Add(button);
        }

        Button MenuButton(string name, string label, string symbol, bool tool)
        {
            var content = new DockPanel();
            if (!tool)
            {
                var icon = new TextBlock { Text = symbol, Width = 26, TextAlignment = TextAlignment.Center,
                    Style = (Style)Window.FindResource("Glyph"), FontSize = 19, Margin = new Thickness(0, 0, 11, 0) };
                content.Children.Add(icon);
            }
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap });
            var button = new Button { Name = name, Content = content, ToolTip = label,
                Style = (Style)Get<Border>("Sidebar").FindResource(tool ? "MenuTool" : "MenuLink") };
            AutomationProperties.SetName(button, label);
            AutomationProperties.SetAutomationId(button, name);
            Window.RegisterName(name, button);
            return button;
        }

        void ResizeMenu(double width)
        {
            bool compact = width < 875;
            var sidebar = Get<Border>("Sidebar");
            var toggle = Get<Button>("MenuToggle");
            bool moveFocus = compact && !compactMenu && sidebar.IsKeyboardFocusWithin;
            compactMenu = compact;
            Grid.SetColumnSpan(sidebar, compact ? 2 : 1);
            sidebar.Width = compact ? 280 : 258;
            Get<ColumnDefinition>("RailWidth").Width = new GridLength(compact ? 0 : sidebar.Width);
            toggle.Visibility = Get<Button>("MenuClose").Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            var frame = Get<Border>("CatalogSearchFrame");
            var slot = Get<Decorator>("SidebarSearchSlot");
            bool searchFocused = frame.IsKeyboardFocusWithin;
            if (!compact && slot.Child == null)
            {
                compactSearchParent.Children.Remove(frame);
                slot.Child = frame;
                frame.Margin = new Thickness(0, 0, 0, 17);
            }
            else if (compact && slot.Child != null)
            {
                slot.Child = null;
                compactSearchParent.Children.Insert(compactSearchIndex, frame);
                frame.Margin = new Thickness(0, 9, 0, 8);
            }
            SetMenuOpen(compact && menuOpen, false);
            if (searchFocused && (currentPage == catalogPage || !compact)) Get<TextBox>("CatalogSearch").Focus();
            else if (moveFocus) toggle.Focus();
            UpdateNavigationChrome();
        }

        void SetMenuOpen(bool open, bool moveFocus)
        {
            menuOpen = compactMenu && open;
            var sidebar = Get<Border>("Sidebar");
            sidebar.Visibility = !compactMenu || menuOpen ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("MenuShade").Visibility = menuOpen ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled = !menuOpen;
            KeyboardNavigation.SetTabNavigation(sidebar, menuOpen ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Continue);
            if (!moveFocus || !compactMenu) return;
            if (!menuOpen)
            {
                Get<Button>("MenuToggle").Focus();
                return;
            }
            Control destination = currentPage == catalogPage && SelectedCatalogFamily == FavoriteFilter
                ? Get<Button>("FavoritesNav") : Get<Button>(currentPage.NavName);
            if (!destination.IsVisible && currentPage.Category != null && !currentPage.HiddenFromMenu)
                destination = familyToggles[CatalogFamily(currentPage)];
            if (!destination.IsVisible) destination = Get<Button>("MenuClose");
            destination.Focus();
            destination.BringIntoView();
        }

        async Task SearchAsync()
        {
            if (currentPage != catalogPage) await OpenPageAsync(catalogPage);
            else if (menuOpen) SetMenuOpen(false, false);
            FocusCatalogSearch();
            Get<ScrollViewer>("Scroll").ScrollToTop();
        }

        void UpdateCatalogMenuSelection()
        {
            bool catalog = currentPage == catalogPage;
            var home = Get<Button>("HomeNav");
            var favorites = Get<Button>("FavoritesNav");
            if (catalog && string.IsNullOrEmpty(SelectedCatalogFamily)) AutomationProperties.SetItemStatus(home, "Page actuelle");
            else home.ClearValue(AutomationProperties.ItemStatusProperty);
            if (catalog && SelectedCatalogFamily == FavoriteFilter) AutomationProperties.SetItemStatus(favorites, "Page actuelle");
            else favorites.ClearValue(AutomationProperties.ItemStatusProperty);
            foreach (var family in familyToggles)
            {
                if (catalog && SelectedCatalogFamily == family.Key)
                    AutomationProperties.SetItemStatus(family.Value, "Famille sélectionnée");
                else if (currentPage != null && currentPage.Category != null && !currentPage.HiddenFromMenu && CatalogFamily(currentPage) == family.Key)
                    AutomationProperties.SetItemStatus(family.Value, "Contient la page actuelle");
                else family.Value.ClearValue(AutomationProperties.ItemStatusProperty);
            }
        }

        void UpdateNavigationChrome()
        {
            bool catalog = currentPage == catalogPage;
            Get<Border>("Topbar").Visibility = compactMenu || !catalog || history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            bool searchScrolledAway = false;
            var search = Get<TextBox>("CatalogSearch");
            if (compactMenu && catalog && search.IsVisible)
                searchScrolledAway = search.TranslatePoint(new Point(0, search.ActualHeight), Get<ScrollViewer>("Scroll")).Y < 0;
            Get<Button>("SearchNav").Visibility = compactMenu && (!catalog || searchScrolledAway) ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("CatalogAccess").Visibility = catalog && !searchScrolledAway ? Visibility.Visible : Visibility.Collapsed;
        }

        Task OpenPageAsync(NavigationPage target, string selection = null)
        {
            if (currentPage != target)
            {
                var scroll = Get<ScrollViewer>("Scroll");
                var visit = new Visit { Page = currentPage, Selection = currentSelection, Offset = scroll.VerticalOffset };
                if (currentPage == catalogPage)
                {
                    visit.Query = Get<TextBox>("CatalogSearch").Text;
                    visit.Family = SelectedCatalogFamily;
                    visit.Tool = target.Category == null ? null : target;
                }
                history.Push(visit);
            }
            return ActivatePageAsync(target, selection, null);
        }

        Task GoBackAsync()
        {
            if (history.Count == 0) return Task.CompletedTask;
            var visit = history.Pop();
            return ActivatePageAsync(visit.Page, visit.Selection, visit);
        }

        async Task ActivatePageAsync(NavigationPage target, string selection, Visit visit)
        {
            if (menuOpen) SetMenuOpen(false, false);
            ShowPage(target);
            currentSelection = selection;
            if (target == catalogPage)
            {
                if (visit == null) ResetCatalog();
                else
                {
                    SetCatalogFamily(visit.Family);
                    Get<TextBox>("CatalogSearch").Text = visit.Query;
                }
                if (visit != null && visit.Tool != null) FocusCatalogTool(visit.Tool);
                else FocusCatalogSearch();
            }
            else
            {
                if (target.PrimaryAction == null || !target.PrimaryAction.Focus())
                    Get<TextBlock>("PageTitle").Focus();
            }
            var scroll = Get<ScrollViewer>("Scroll");
            if (visit != null) scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(visit == null ? 0 : visit.Offset);
            if (target.OnOpen != null) await target.OnOpen(selection);
        }

        void ShowPage(NavigationPage target)
        {
            if (currentPage != target)
            {
                if (currentPage != null)
                {
                    if (currentPage.OnLeave != null) currentPage.OnLeave();
                    if (currentPage == catalogPage) Get<TextBox>("CatalogSearch").Clear();
                    currentPage.View.Visibility = Visibility.Collapsed;
                    var previous = Get<Button>(currentPage.NavName);
                    previous.ClearValue(AutomationProperties.ItemStatusProperty);
                }
                currentPage = target;
                target.View.Visibility = Visibility.Visible;
                if (target.Category != null && !target.HiddenFromMenu)
                    familyToggles[CatalogFamily(target)].IsChecked = true;
                var selected = Get<Button>(target.NavName);
                AutomationProperties.SetItemStatus(selected, "Page actuelle");
                if (selected.IsVisible) selected.BringIntoView();
                bool catalog = target == catalogPage;
                Get<ScrollViewer>("Scroll").VerticalScrollBarVisibility = catalog ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto;
                var pageElements = catalog ? Visibility.Collapsed : Visibility.Visible;
                Get<TextBlock>("Crumb").Text = target.Label;
                Get<DockPanel>("CrumbTrail").Visibility = pageElements;
                Get<TextBlock>("PageTitle").Text = target.Title;
                Get<TextBlock>("PageTitle").Visibility = pageElements;
                Get<TextBlock>("PageIntro").Text = target.Description;
                Get<TextBlock>("PageIntro").Visibility = pageElements;
            }
            Get<Button>("BackNav").IsEnabled = history.Count > 0;
            UpdateCatalogMenuSelection();
            UpdateNavigationChrome();
        }

        void BuildGuide(StackPanel guide)
        {
            AddHelp(guide, "Comment retrouver un outil ?", "Ouvrez une famille du volet ou utilisez Ctrl+K pour chercher par nom, format ou symptôme. Entrée ouvre le résultat proposé. Flèche bas place le focus dans la liste. L’étoile ajoute un outil aux favoris. Alt+Gauche revient à votre sélection.");
            AddHelp(guide, "Comment convertir une vidéo ?", "Dans Fichiers, ouvrez Convertir une vidéo. Déposez le fichier, choisissez le format de sortie, puis cliquez sur Convertir et enregistrer. Une fois la copie prête, Ouvrir le dossier permet de la retrouver.");
            AddHelp(guide, "Comment choisir les copies à garder ?", "Ouvrez Rechercher les doublons et choisissez un dossier. Comparez les fichiers d’un groupe, cochez les exemplaires à envoyer à la Corbeille, puis vérifiez votre sélection avant de confirmer.");
            AddHelp(guide, "Par où commencer pour dépanner le PC ?", "Ouvrez Dépannage guidé dans le menu et choisissez le symptôme. Pour un PC lent, lancez la mesure pendant le ralentissement. Pour Internet, le diagnostic recherche une panne de connexion et le test de débit mesure la vitesse.");
            AddHelp(guide, "Comment conserver le rapport d’intervention ?", "Le rapport rassemble les contrôles de la session et leurs résultats. Ouvrez Rapport et copiez son contenu avant de fermer Toolbox.");
            AddHelp(guide, "Comment identifier une panne USB ?", "Dans Matériel, ouvrez Carte USB et sélectionnez l’accessoire. Sa fiche indique les erreurs de ses fonctions et ses ports COM actuels. Pour une coupure intermittente, ouvrez Activité des branchements. Le suivi continue sur les autres pages jusqu’à sa suspension ou la fermeture.");
            AddHelp(guide, "Quand utiliser les droits administrateur ?", "Dépannage guidé indique vos droits actuels. Dans Intégrité de Windows, choisissez la vérification souhaitée et lisez le résultat dans la console Windows. Une réparation nécessite une confirmation et peut demander une autorisation Windows.");
            AddHelp(guide, "Comment analyser un périphérique ?", "Branchez et allumez l’appareil puis ouvrez Périphériques et cliquez sur « Lancer l’analyse ». Dans les résultats, retrouvez le nom de l’appareil et ouvrez « Étapes de résolution ». Après avoir suivi les étapes, relancez l’analyse.");
            AddHelp(guide, "Quand utiliser la réactivation ?", "Pour remettre en service un appareil désactivé, choisissez « Réactiver ». Windows peut demander l’autorisation d’un administrateur. Toolbox vérifie ensuite son nouvel état.");
            AddHelp(guide, "L’analyse est normale mais l’appareil fonctionne mal", "Un câble défectueux, un mauvais réglage ou une panne intermittente peuvent échapper au contrôle de Windows. Vérifiez le branchement et essayez l’appareil dans une autre application.");
            guide.Children.Add(ActionButton("Ouvrir le diagnostic", async delegate { await OpenPageAsync(diagnosticPage); }));
        }

        void AddHelp(StackPanel container, string title, string body)
        {
            var paragraph = Text(body, 14, false, "MutedBrush");
            paragraph.Margin = new Thickness(26, 7, 4, 2);
            var question = new Expander { Header = Text(title, 16, true, "TextBrush"), Content = paragraph };
            AutomationProperties.SetName(question, title);
            var card = Card(question);
            card.Padding = new Thickness(15, 10, 15, 10);
            card.Margin = new Thickness(0, 0, 0, 7);
            container.Children.Add(card);
        }
    }
}
