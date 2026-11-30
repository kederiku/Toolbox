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
                observe(Outgoing(DateTime.UtcNow, 400000, "alerte.example"));
                token.WaitHandle.WaitOne();
            };
            Func<OutboundReputation> feeds = () => new OutboundReputation(Path.Combine(directory, "Listes"),
                (uri, token) => uri.Host == "hole.cert.pl" ? "alerte.example" : "source indisponible");
            OutboundPage page = null;
            var shell = new Shell(() => new List<Device>(), createOutboundPage: w => page = new OutboundPage(w, history, capture, feeds));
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
                window.Width = 415;
                UpdateNavigationLayout(window);
                Check(table.Tag as string == "Compact" && table.Columns.Last().Visibility == Visibility.Collapsed &&
                    ((FrameworkElement)window.FindName("OutboundSelection")).IsVisible, "Fenêtre minimale avec destination et alerte sélectionnée lisibles");
                window.Width = 1100;
                UpdateNavigationLayout(window);
                Check(table.Columns.Last().Visibility == Visibility.Visible, "Signalements en colonne dans la grande fenêtre");
                ClickVisible((Button)window.FindName("BackNav"));
                WaitForDevicePage(window, () => !page.IsBusy);
                Check(search.Text == "exfiltration", "Retour au filtre du catalogue");
                Check(history.Load(DateTime.UtcNow).Single().Rows.Single().Bytes == 400000, "Quitter la page arrête et enregistre la session");
                ClickVisible(FindAction((FrameworkElement)window.FindName("CatalogItems"), "Surveiller les connexions sortantes"));
                WaitForDevicePage(window, () => start.IsEnabled);
                ClickVisible(start);
                WaitForDevicePage(window, () => !page.IsBusy);
                Check(status.Text.Contains("refusée") && history.Load(DateTime.UtcNow).Count == 1, "Refus d’élévation visible, historique disponible");
            }
            finally
            {
                page.Leave();
                WaitForDevicePage(window, () => !page.IsBusy);
                window.Close();
                SynchronizationContext.SetSynchronizationContext(previous);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
