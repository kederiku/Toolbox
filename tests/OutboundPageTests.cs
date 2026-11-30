using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckOutboundPage()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var history = new OutboundHistory(directory);
            int calls = 0;
            Action<Action<OutboundEvent>, Action<DateTime, DateTime>, Action, CancellationToken> capture = (observe, partial, ready, token) => {
                if (Interlocked.Increment(ref calls) == 2) throw new System.ComponentModel.Win32Exception(1223);
                ready();
                var first = Outgoing(DateTime.UtcNow, 300000, "alerte.example");
                first.Address = "1.1.1.1";
                observe(first);
                var other = Outgoing(DateTime.UtcNow, 100000, "alerte.example");
                other.Address = "192.168.10.2";
                observe(other);
                observe(Outgoing(DateTime.UtcNow, 600000, "autre.example"));
                token.WaitHandle.WaitOne();
            };
            Func<OutboundReputation> feeds = () => new OutboundReputation(Path.Combine(directory, "Listes"),
                (uri, token) => uri.Host == "hole.cert.pl" ? "alerte.example" : "source indisponible");
            int reverseCalls = 0;
            Uri registryUri = null;
            var finishDns = new ManualResetEventSlim();
            OutboundPage page = null;
            var shell = new Shell(() => new List<Device>(), createOutboundPage: w => page = new OutboundPage(w, history, capture, feeds,
                ip => { Interlocked.Increment(ref reverseCalls); finishDns.Wait(TimeSpan.FromSeconds(10)); return "hebergeur.example"; },
                uri => registryUri = uri));
            var window = shell.Window;
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            try
            {
                ShowNavigationWindow(window);
                var search = (TextBox)window.FindName("CatalogSearch");
                search.Text = "exfiltration";
                ClickVisible(FindAction((FrameworkElement)window.FindName("CatalogItems"), "Surveiller les connexions sortantes"));
                Check(((FrameworkElement)window.FindName("OutboundView")).IsVisible, "Ouverture de Connexions sortantes depuis la recherche");
                var start = (Button)window.FindName("OutboundStart");
                var status = (TextBlock)window.FindName("OutboundStatus");
                WaitForDevicePage(window, () => start.IsEnabled);
                Check(calls == 0 && !((Button)window.FindName("OutboundStop")).IsEnabled, "Ouvrir l’outil laisse la surveillance arrêtée");
                Check(!((FrameworkElement)window.FindName("OutboundFilters")).IsVisible &&
                    ((TextBlock)window.FindName("OutboundCount")).Text == "Aucune session enregistrée", "Premier démarrage guidé avant la première session");
                ClickVisible(start);
                var table = (DataGrid)window.FindName("OutboundTable");
                var onlyAlerts = (CheckBox)window.FindName("OutboundAlerts");
                onlyAlerts.IsChecked = true;
                WaitForDevicePage(window, () => table.Items.Count == 1);
                table.SelectedIndex = 0;
                Check(((TextBlock)window.FindName("OutboundDetail")).Text.Contains("CERT Polska"),
                    "Une liste arrivée après le contact signale la destination et sa source");
                var ipCard = window.FindName("OutboundIpCard") as Expander;
                Check(ipCard != null && !ipCard.IsExpanded, "La fiche Identifier cette IP est accessible depuis une destination");
                ipCard.IsExpanded = true;
                var addresses = (ComboBox)window.FindName("OutboundIpAddresses");
                Check(addresses.Items.Count == 2, "Chaque IP observée pour le domaine peut être identifiée séparément");
                var reverseButton = (Button)window.FindName("OutboundReverse");
                var registryButton = (Button)window.FindName("OutboundRegistry");
                var result = (TextBlock)window.FindName("OutboundHostResult");
                var ipLocal = (TextBlock)window.FindName("OutboundIpLocal");
                WaitForDevicePage(window, () => ipLocal.Text.Contains("hors ligne"));
                Check(reverseCalls == 0 && registryUri == null, "Ouvrir la fiche et lire les bases ne contacte aucun service pour l’IP");
                ClickVisible(reverseButton);
                WaitForDevicePage(window, () => reverseCalls == 1);
                addresses.SelectedItem = "192.168.10.2";
                finishDns.Set();
                Check(ipLocal.Text.Contains("Réseau local") && !registryButton.IsEnabled && result.Text == "",
                    "Une adresse privée reste dans la fiche locale");
                addresses.SelectedItem = "1.1.1.1";
                ClickVisible(registryButton);
                Check(registryUri != null && registryUri.AbsolutePath.EndsWith("/ip/1.1.1.1") && result.Text == "",
                    "Le registre reçoit uniquement l’IP choisie et la sélection écarte les réponses DNS tardives");
                ClickVisible(reverseButton);
                WaitForDevicePage(window, () => result.Text.Contains("hebergeur.example"));
                ((TextBox)window.FindName("OutboundFilter")).Text = "outil";
                Check(ipCard.IsExpanded && result.Text.Contains("PTR") &&
                    !((TextBlock)window.FindName("OutboundFacts")).Text.Contains("hebergeur.example"),
                    "Le rafraîchissement conserve le PTR à part du domaine constaté");
                Check(((TextBlock)window.FindName("OutboundComparisonVolume")).Text.Length > 0,
                    "La comparaison explique le volume disponible pour le programme sélectionné");
                Check(((TextBlock)window.FindName("OutboundProgramTotal")).Text.Contains("1 Mo"),
                    "Le volume du programme inclut aussi sa destination masquée par le filtre d’alertes");
                window.Width = 415;
                UpdateNavigationLayout(window);
                Check(table.Tag as string == "Compact" && table.Columns.Last().Visibility == Visibility.Collapsed &&
                    ((FrameworkElement)window.FindName("OutboundSelection")).IsVisible, "Fenêtre minimale avec destination et alerte sélectionnée lisibles");
                window.Width = 1100;
                UpdateNavigationLayout(window);
                Check(table.Columns.Last().Visibility == Visibility.Visible, "Signalements en colonne dans la grande fenêtre");
                ClickVisible((Button)window.FindName("OutboundStop"));
                WaitForDevicePage(window, () => !page.IsBusy);
                Check(table.SelectedItem != null && ipCard.IsExpanded && result.Text.Contains("hebergeur.example"),
                    "Arrêter conserve la destination, l’IP et le nom d’hôte lors du passage dans l’historique");
                ClickVisible((Button)window.FindName("BackNav"));
                WaitForDevicePage(window, () => !page.IsBusy);
                Check(search.Text == "exfiltration", "Retour au filtre du catalogue");
                Check(history.Load(DateTime.UtcNow).Single().Rows.Sum(row => row.Bytes) == 1000000, "La session arrêtée est enregistrée");
                ClickVisible(FindAction((FrameworkElement)window.FindName("CatalogItems"), "Surveiller les connexions sortantes"));
                WaitForDevicePage(window, () => start.IsEnabled);
                ClickVisible(start);
                WaitForDevicePage(window, () => !page.IsBusy);
                Check(status.Text.Contains("refusée") && history.Load(DateTime.UtcNow).Count == 1, "Refus d’élévation visible, historique disponible");
                ClickVisible(start);
                WaitForDevicePage(window, () => table.Items.Count == 1);
                ClickVisible((Button)window.FindName("BackNav"));
                WaitForDevicePage(window, () => !page.IsBusy);
                Check(history.Load(DateTime.UtcNow).Count == 2, "Quitter la page arrête et enregistre une capture en cours");
            }
            finally
            {
                finishDns.Set();
                page.Leave();
                WaitForDevicePage(window, () => !page.IsBusy);
                window.Close();
                SynchronizationContext.SetSynchronizationContext(previous);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
