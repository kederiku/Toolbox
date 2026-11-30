using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AtelierPC
{
    internal sealed class UpdateNotice
    {
        enum Step { Unchecked, Checking, Current, CheckFailed, Available, Downloading, Ready, Preparing, Manual }

        static readonly ConditionalWeakTable<Window, List<Func<bool>>> activeTools = new ConditionalWeakTable<Window, List<Func<bool>>>();

        readonly Window window;
        readonly Border banner;
        readonly TextBlock message;
        readonly ProgressBar progress;
        readonly Button primary, secondary;
        readonly FrameworkElement settings;
        readonly TextBlock status, lastCheck;
        readonly Button settingsPrimary, settingsSecondary;
        readonly Func<CancellationToken, UpdateRelease> lookupRelease;
        readonly Action<UpdateRelease, string, CancellationToken, Action<int>> downloadRelease;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly string target = Assembly.GetExecutingAssembly().Location;
        UpdateRelease release;
        CancellationTokenSource operation;
        UpdateHandoff handoff;
        string stagedFile;
        Step step;
        bool closed, closeWhenIdle, showBanner;

        internal UpdateNotice(Window window, Func<CancellationToken, UpdateRelease> lookupRelease = null,
            Action<UpdateRelease, string, CancellationToken, Action<int>> downloadRelease = null)
        {
            this.window = window;
            var installed = Assembly.GetExecutingAssembly().GetName().Version;
            this.lookupRelease = lookupRelease ?? (token => UpdateRelease.Check(installed, token));
            this.downloadRelease = downloadRelease ?? ((update, path, token, report) => update.Download(path, token, report));
            banner = (Border)window.FindName("UpdateBanner");
            message = (TextBlock)window.FindName("UpdateMessage");
            progress = (ProgressBar)window.FindName("UpdateProgress");
            primary = (Button)window.FindName("UpdatePrimary");
            secondary = (Button)window.FindName("UpdateSecondary");
            settings = (FrameworkElement)window.FindName("SettingsView");
            status = (TextBlock)window.FindName("SettingsUpdateStatus");
            lastCheck = (TextBlock)window.FindName("SettingsUpdateTime");
            settingsPrimary = (Button)window.FindName("SettingsUpdatePrimary");
            settingsSecondary = (Button)window.FindName("SettingsUpdateSecondary");
            ((TextBlock)window.FindName("SettingsInstalledVersion")).Text = "Version installée · " + installed.ToString(3);
            var body = (Grid)window.FindName("SettingsUpdateBody");
            var actions = (WrapPanel)window.FindName("SettingsUpdateActions");
            var summary = (StackPanel)window.FindName("SettingsUpdateSummary");
            body.SizeChanged += delegate {
                bool compact = body.ActualWidth < 640;
                Grid.SetColumnSpan(summary, compact ? 2 : 1);
                Grid.SetColumnSpan(actions, compact ? 2 : 1);
                Grid.SetColumn(actions, compact ? 0 : 1);
                Grid.SetRow(actions, compact ? 1 : 0);
                actions.Margin = compact ? new Thickness(0, 10, 0, 0) : new Thickness(16, 0, 0, 0);
            };
            settings.IsVisibleChanged += delegate { RenderBanner(); };
            primary.Click += Activate;
            settingsPrimary.Click += Activate;
            secondary.Click += SecondaryAction;
            settingsSecondary.Click += SecondaryAction;
            SetStep(Step.Unchecked, "Version à vérifier", "", null, null);
            window.Closing += Closing;
            window.Closed += Closed;
        }

        internal void Start()
        {
            window.ContentRendered += FirstRender;
        }

        async void FirstRender(object sender, EventArgs e)
        {
            window.ContentRendered -= FirstRender;
            if (step == Step.Unchecked) await CheckAsync(lookupRelease, WindowsIntegrity.IsElevated());
        }

        async void Activate(object sender, RoutedEventArgs e)
        {
            if (closed || operation != null) return;
            if (step == Step.Available) await DownloadAsync();
            else if (step == Step.Ready) await RestartAsync();
            else if (step == Step.Manual) OpenRelease();
            else if (step == Step.Unchecked || step == Step.Current || step == Step.CheckFailed)
                await CheckAsync(lookupRelease, WindowsIntegrity.IsElevated(), false);
        }

        void SecondaryAction(object sender, RoutedEventArgs e)
        {
            if (operation != null)
            {
                operation.Cancel();
                secondary.IsEnabled = settingsSecondary.IsEnabled = false;
                return;
            }
            showBanner = false;
            if (step == Step.Ready)
            {
                DiscardStage();
                Available(Announcement());
            }
            RenderBanner();
        }

        internal async Task CheckAsync(Func<CancellationToken, UpdateRelease> lookup, bool elevated, bool notify = true)
        {
            if (closed || step == Step.Checking || step == Step.Ready || operation != null) return;
            var token = lifetime.Token;
            UpdateRelease found;
            showBanner = false;
            SetStep(Step.Checking, "Vérification en cours…", "", null, null);
            try { found = await Task.Run(() => lookup(token), token); }
            catch (Exception)
            {
                if (closed) return;
                StampCheck("Dernière tentative");
                SetStep(Step.CheckFailed, "Vérification impossible", "La version publiée sur GitHub n’a pas pu être vérifiée. Réessayez dans un instant.", null, null);
                return;
            }
            if (closed) return;
            StampCheck("Dernière vérification");
            release = found;
            if (release == null)
            {
                SetStep(Step.Current, "Toolbox est à jour", "", null, null);
                return;
            }
            showBanner = notify;
            if (elevated)
                Manual(Announcement() + " Relancez Toolbox en mode standard pour l’installer ici, ou téléchargez-la sur GitHub.");
            else Available(Announcement());
        }

        string Announcement()
        {
            return "Toolbox " + release.Version + " est disponible (" +
                (release.Size / 1048576.0).ToString("0.##", CultureInfo.GetCultureInfo("fr-FR")) + " Mio).";
        }

        void StampCheck(string label)
        {
            lastCheck.Text = label + " · " + DateTime.Now.ToString("g", CultureInfo.GetCultureInfo("fr-FR"));
            lastCheck.Visibility = Visibility.Visible;
        }

        void RenderBanner()
        {
            banner.Visibility = showBanner && !settings.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetStep(Step next, string title, string text, string action, string other)
        {
            step = next;
            status.Text = title;
            string ink = next == Step.Current || next == Step.Ready ? "SuccessBrush" :
                next == Step.CheckFailed || next == Step.Manual ? "WarningBrush" :
                next == Step.Available || next == Step.Downloading ? "AccentBrush" : "TextBrush";
            status.SetResourceReference(TextBlock.ForegroundProperty, ink);
            message.Text = text;
            primary.Content = action;
            primary.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
            secondary.Content = other;
            secondary.IsEnabled = true;
            secondary.Visibility = other == null ? Visibility.Collapsed : Visibility.Visible;
            progress.Visibility = next == Step.Downloading ? Visibility.Visible : Visibility.Collapsed;
            settingsPrimary.Content = action ?? (next == Step.CheckFailed ? "Réessayer" : "Vérifier les mises à jour");
            settingsPrimary.IsEnabled = next != Step.Checking;
            settingsPrimary.Visibility = next == Step.Downloading || next == Step.Preparing ? Visibility.Collapsed : Visibility.Visible;
            settingsSecondary.Content = other;
            settingsSecondary.IsEnabled = true;
            settingsSecondary.Visibility = next == Step.Downloading || next == Step.Ready ? Visibility.Visible : Visibility.Collapsed;
            RenderBanner();
        }

        void Available(string text) { SetStep(Step.Available, "Mise à jour disponible", text, "Mettre à jour", "Plus tard"); }
        void Manual(string text) { SetStep(Step.Manual, "Installation manuelle", text, "Ouvrir la version sur GitHub", "Fermer"); }
        void Ready(string text) { SetStep(Step.Ready, "Mise à jour prête", text, "Redémarrer et installer", "Annuler la mise à jour"); }

        async Task DownloadAsync()
        {
            var stop = operation = new CancellationTokenSource();
            showBanner = true;
            progress.Value = 0;
            SetStep(Step.Downloading, "Téléchargement en cours", "Téléchargement de Toolbox " + release.Version + "…", null, "Annuler");
            IProgress<int> report = new Progress<int>(percent => {
                if (!closed && operation == stop && step == Step.Downloading) progress.Value = percent;
            });
            try
            {
                stagedFile = UpdateInstaller.CreateStage(target);
                await Task.Run(() => downloadRelease(release, stagedFile, stop.Token, report.Report), stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                Ready("La mise à jour vers Toolbox " + release.Version + " est prête. Redémarrez pour l’installer.");
            }
            catch (OperationCanceledException) { DiscardStage(); Available("Téléchargement de Toolbox " + release.Version + " annulé."); }
            catch (Exception)
            {
                bool noStage = stagedFile == null;
                DiscardStage();
                if (noStage) Manual("Ce dossier ne permet pas l’installation de Toolbox " + release.Version + ". Vous pouvez télécharger la version officielle.");
                else Available("Le téléchargement ou sa vérification a échoué. Vous pouvez réessayer.");
            }
            finally { EndOperation(stop); }
        }

        async Task RestartAsync()
        {
            if (ToolIsBusy()) return;
            var stop = operation = new CancellationTokenSource();
            SetStep(Step.Preparing, "Installation de Toolbox " + release.Version, "Préparation du redémarrage…", null, null);
            try
            {
                handoff = await Task.Run(() => UpdateInstaller.Prepare(target, stagedFile, release.Sha256));
                if (stop.IsCancellationRequested)
                {
                    CancelHandoff();
                    Ready("Le redémarrage a été reporté. Vous pouvez installer la mise à jour quand vous le souhaitez.");
                }
            }
            catch (Exception)
            {
                DiscardStage();
                Manual("Impossible de préparer le remplacement. Vous pouvez télécharger la version officielle.");
            }
            finally { EndOperation(stop); }
            if (closed || handoff == null) return;
            if (!TryCloseForUpdate())
            {
                CancelHandoff();
                Ready("Le redémarrage a été reporté. Vous pouvez terminer votre travail puis installer la mise à jour.");
            }
        }

        internal static void WaitForTool(Window window, Func<bool> isRunning)
        {
            activeTools.GetOrCreateValue(window).Add(isRunning);
        }

        bool ToolIsBusy()
        {
            List<Func<bool>> checks;
            if (!activeTools.TryGetValue(window, out checks) || !checks.Exists(isRunning => isRunning())) return false;
            Ready("Un outil est en cours d’utilisation. Vous pourrez redémarrer dès qu’il aura terminé.");
            return true;
        }

        internal bool TryCloseForUpdate()
        {
            if (ToolIsBusy()) return false;
            window.Close();
            return closed;
        }

        void Closing(object sender, CancelEventArgs e)
        {
            if (e.Cancel || operation == null) return;
            e.Cancel = true;
            closeWhenIdle = true;
            operation.Cancel();
        }

        void EndOperation(CancellationTokenSource stop)
        {
            operation = null;
            stop.Dispose();
            if (!closeWhenIdle) return;
            closeWhenIdle = false;
            window.Close();
        }

        void Closed(object sender, EventArgs e)
        {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            if (handoff == null) { DiscardStage(); return; }
            try { handoff.Commit(); stagedFile = null; }
            catch (Exception)
            {
                MessageBox.Show("Impossible de lancer la mise à jour. Rouvrez Toolbox pour réessayer.",
                    "Mise à jour de Toolbox", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { CancelHandoff(); DiscardStage(); }
        }

        void CancelHandoff()
        {
            if (handoff != null) { handoff.Dispose(); handoff = null; }
        }

        void DiscardStage()
        {
            if (stagedFile != null) { UpdateInstaller.CleanStage(stagedFile); stagedFile = null; }
        }

        void OpenRelease()
        {
            var url = "https://github.com/kederiku/Toolbox/releases/tag/v" + release.Version;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Win32Exception) { message.Text = "Ouvrez cette adresse dans votre navigateur : " + url; }
        }
    }
}
