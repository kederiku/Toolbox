using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckUpdateNotice()
        {
            var shell = new Shell(() => new System.Collections.Generic.List<Device>());
            try
            {
                ShowNavigationWindow(shell.Window);
                Check(shell.Updates.TryCloseForUpdate() && !shell.Window.IsVisible,
                    "La fenêtre de production au repos peut se fermer pour installer la mise à jour");
            }
            finally { if (shell.Window.IsVisible) shell.Window.Close(); }

            Window window;
            using (var stream = typeof(App).Assembly.GetManifestResourceStream("AtelierPC.Fenetre.xaml"))
                window = (Window)XamlReader.Load(stream);
            int manualChecks = 0;
            var finishCheck = new ManualResetEventSlim(false);
            bool waitForCancel = true;
            var notice = new UpdateNotice(window, token => {
                Interlocked.Increment(ref manualChecks);
                if (!finishCheck.Wait(TimeSpan.FromSeconds(5), token)) throw new TimeoutException();
                return null;
            }, (release, path, token, report) => {
                report(37);
                if (waitForCancel && !token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                token.ThrowIfCancellationRequested();
                report(100);
            });
            var banner = (Border)window.FindName("UpdateBanner");
            var primary = (Button)window.FindName("UpdatePrimary");
            var later = (Button)window.FindName("UpdateSecondary");
            var message = (TextBlock)window.FindName("UpdateMessage");
            var settings = (StackPanel)window.FindName("SettingsView");
            var action = (Button)window.FindName("SettingsUpdatePrimary");
            var status = (TextBlock)window.FindName("SettingsUpdateStatus");
            var stamp = (TextBlock)window.FindName("SettingsUpdateTime");
            Check(((TextBlock)window.FindName("SettingsInstalledVersion")).Text.Contains(typeof(App).Assembly.GetName().Version.ToString(3))
                && status.Text == "Version à vérifier" && stamp.Visibility == Visibility.Collapsed,
                "Les paramètres identifient la version exécutée avant toute vérification");
            Check(banner.Visibility == Visibility.Collapsed, "Le démarrage garde le catalogue accessible");
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            try
            {
                string signal = UpdateFiles.ReadyPrefix + Guid.NewGuid().ToString("N");
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, signal))
                {
                    Environment.SetEnvironmentVariable(UpdateFiles.ReadyVariable, signal);
                    App.AcknowledgeUpdateOnFirstRender(window);
                    Check(!ready.WaitOne(0) && Environment.GetEnvironmentVariable(UpdateFiles.ReadyVariable) == null,
                        "Le signal privé attend le premier affichage");
                    window.ShowActivated = false;
                    window.ShowInTaskbar = false;
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = -20000;
                    window.Show();
                    var displayed = Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(4)));
                    AwaitUpdateNotice(displayed);
                    Check(displayed.Result, "La fenêtre affichée confirme le démarrage à l’assistant");
                }
                AwaitUpdateNotice(notice.CheckAsync(delegate { throw new System.Net.WebException("hors ligne"); }, false));
                Check(banner.Visibility == Visibility.Collapsed && status.Text == "Vérification impossible" && (string)action.Content == "Réessayer"
                    && stamp.Text.StartsWith("Dernière tentative"), "Hors ligne, les paramètres permettent de réessayer");
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!action.IsEnabled && status.Text == "Vérification en cours…", "Une vérification en cours est visible");
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                finishCheck.Set();
                WaitForUpdateState(() => action.IsEnabled);
                Check(manualChecks == 1 && action.IsEnabled && status.Text == "Toolbox est à jour"
                    && stamp.Text.StartsWith("Dernière vérification") && banner.Visibility == Visibility.Collapsed,
                    "Un seul contrôle manuel aboutit à un état daté, sans bandeau");
                string json = "{\"tag_name\":\"v1.8.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{" +
                    "\"name\":\"Toolbox.exe\",\"state\":\"uploaded\",\"size\":167772160," +
                    "\"digest\":\"sha256:" + new string('a', 64) + "\"," +
                    "\"browser_download_url\":\"https://github.com/kederiku/Toolbox/releases/download/v1.8.0/Toolbox.exe\"}]}";
                var available = UpdateRelease.Parse(json, new Version(1, 7, 0, 0));
                AwaitUpdateNotice(notice.CheckAsync(delegate { return available; }, false));
                Check(banner.Visibility == Visibility.Visible && (string)primary.Content == "Mettre à jour"
                    && message.Text.Contains("1.8.0") && message.Text.Contains("160"),
                    "Une mise à jour attend le clic et annonce sa version et sa taille");
                later.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                settings.Visibility = Visibility.Visible;
                Check(banner.Visibility == Visibility.Collapsed && status.Text == "Mise à jour disponible"
                    && (string)action.Content == "Mettre à jour" && ((TextBlock)window.FindName("SettingsUpdateDetail")).Text.Contains("1.8.0"),
                    "Après Plus tard, le téléchargement reste disponible dans les paramètres");
                var cancel = (Button)window.FindName("SettingsUpdateSecondary");
                var progress = (ProgressBar)window.FindName("SettingsUpdateProgress");
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForUpdateState(() => progress.Value == 37);
                Check(progress.IsVisible && cancel.IsVisible && (string)cancel.Content == "Annuler" && !action.IsVisible,
                    "Le téléchargement lancé depuis les paramètres affiche son avancement et son annulation");
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForUpdateState(() => action.IsVisible);
                Check(message.Text.Contains("annulé") && !progress.IsVisible && (string)action.Content == "Mettre à jour",
                    "L’annulation du téléchargement permet un nouvel essai");
                waitForCancel = false;
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForUpdateState(() => (string)action.Content == "Redémarrer et installer");
                bool activeTool = true;
                UpdateNotice.WaitForTool(window, () => activeTool);
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(message.Text.Contains("outil est en cours") && (string)action.Content == "Redémarrer et installer",
                    "L’installation demandée depuis les paramètres attend la fin du travail en cours");
                activeTool = false;
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(status.Text == "Mise à jour disponible" && (string)action.Content == "Mettre à jour",
                    "Annuler une mise à jour prête restaure le téléchargement");
                AwaitUpdateNotice(notice.CheckAsync(delegate { return available; }, true));
                Check((string)action.Content == "Ouvrir la version sur GitHub" && status.Text == "Installation manuelle"
                    && banner.Visibility == Visibility.Collapsed, "Le lien officiel est proposé une seule fois dans les paramètres");
                settings.Visibility = Visibility.Collapsed;
                Check(banner.Visibility == Visibility.Visible && (string)primary.Content == "Ouvrir la version sur GitHub",
                    "En quittant les paramètres, le bandeau retrouve la même action");
                bool busy = true, veto = true;
                int closing = 0;
                window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs args) { closing++; args.Cancel = veto; };
                UpdateNotice.WaitForTool(window, () => busy);
                Check(!notice.TryCloseForUpdate() && closing == 0, "Un outil actif termine son travail sans demande de fermeture");
                busy = false;
                Check(!notice.TryCloseForUpdate() && closing == 1, "Un refus de fermeture reporte le redémarrage");
                veto = false;
            }
            finally { finishCheck.Set(); window.Close(); finishCheck.Dispose(); SynchronizationContext.SetSynchronizationContext(context); }
        }

        static void AwaitUpdateNotice(Task task)
        {
            WaitForUpdateState(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        static void WaitForUpdateState(Func<bool> reached)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!reached() && DateTime.UtcNow < deadline)
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { Thread.Sleep(2); }));
            Check(reached(), "Le parcours de mise à jour atteint l’état attendu");
        }
    }
}
