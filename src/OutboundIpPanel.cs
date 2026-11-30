using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AtelierPC
{
    internal sealed class OutboundIpPanel
    {
        readonly OutboundIpDatabase database;
        readonly Func<IPAddress, string> reverse;
        readonly Action<Uri> browse;
        readonly Expander card;
        readonly ComboBox addresses;
        readonly Button install, host, registry;
        readonly StackPanel online;
        readonly TextBlock addressLabel, local, credit, updateStatus, hostResult;
        string[] choices = new string[0];
        IPAddress selected;
        int selectionVersion, localRead;
        bool settingChoices, installed;
        CancellationTokenSource updating;

        internal OutboundIpPanel(Window window, OutboundIpDatabase database, Func<IPAddress, string> reverse, Action<Uri> browse)
        {
            this.database = database;
            this.reverse = reverse ?? OutboundIpActions.Reverse;
            this.browse = browse ?? OpenRegistry;
            card = (Expander)window.FindName("OutboundIpCard");
            addresses = (ComboBox)window.FindName("OutboundIpAddresses");
            install = (Button)window.FindName("OutboundIpInstall");
            host = (Button)window.FindName("OutboundReverse");
            registry = (Button)window.FindName("OutboundRegistry");
            online = (StackPanel)window.FindName("OutboundIpOnline");
            addressLabel = (TextBlock)window.FindName("OutboundIpAddress");
            local = (TextBlock)window.FindName("OutboundIpLocal");
            credit = (TextBlock)window.FindName("OutboundIpCredit");
            updateStatus = (TextBlock)window.FindName("OutboundIpUpdateStatus");
            hostResult = (TextBlock)window.FindName("OutboundHostResult");
            card.Expanded += delegate { SelectAddress(); };
            card.Collapsed += delegate { SelectAddress(); };
            addresses.SelectionChanged += delegate { if (!settingChoices) SelectAddress(); };
            install.Click += async delegate { await Update(); };
            host.Click += async delegate { await Reverse(); };
            registry.Click += delegate { Browse(); };
            window.Closed += delegate { Leave(); };
        }

        internal void SetAddresses(string[] values)
        {
            values = values ?? new string[0];
            if (choices.SequenceEqual(values)) return;
            string prior = addresses.SelectedItem as string;
            choices = values;
            settingChoices = true;
            try
            {
                addresses.ItemsSource = values;
                addresses.SelectedItem = values.Contains(prior) ? prior : values.FirstOrDefault();
                addresses.Visibility = values.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
                addressLabel.Text = values.Length > 1 ? "Adresse à identifier" : values.FirstOrDefault() ?? "";
            }
            finally { settingChoices = false; }
            if (values.Length == 0) card.IsExpanded = false;
            SelectAddress();
        }

        internal void Leave()
        {
            if (updating != null) updating.Cancel();
            SetAddresses(null);
            SetMessage(updateStatus, null);
        }

        void SelectAddress()
        {
            IPAddress ip = null;
            if (card.IsExpanded) IPAddress.TryParse(addresses.SelectedItem as string, out ip);
            if (Equals(ip, selected)) return;
            selected = ip;
            ++selectionVersion;
            SetMessage(hostResult, null);
            bool isPublic = ip != null && OutboundIpDatabase.IsPublic(ip);
            host.IsEnabled = registry.IsEnabled = isPublic;
            online.Visibility = install.Visibility = credit.Visibility = isPublic ? Visibility.Visible : Visibility.Collapsed;
            if (!isPublic)
            {
                local.Text = ip == null ? "Adresse indisponible." : OutboundIpDatabase.IsLocal(ip) ?
                    "Réseau local · Le pays et l’opérateur ne s’appliquent pas à cette adresse." :
                    "Adresse réservée · Aucun pays ni opérateur public à identifier.";
                return;
            }
            LoadLocal();
        }

        async void LoadLocal()
        {
            int version = selectionVersion;
            int read = ++localRead;
            IPAddress ip = selected;
            local.Text = "Lecture des bases locales…";
            credit.Text = "";
            try
            {
                var info = await Task.Run(() => database.Lookup(ip));
                if (version != selectionVersion || read != localRead) return;
                installed = !string.IsNullOrEmpty(info.Edition);
                local.Text = installed ? "Pays estimé · " + (info.Country ?? "Inconnu") + Environment.NewLine +
                    "Opérateur réseau · " + (info.Operator ?? "Inconnu") :
                    "Téléchargez les bases pour identifier le pays et l’opérateur hors ligne.";
                credit.Text = "DB-IP Lite · db-ip.com · CC BY 4.0" + (installed ? " · Édition " + info.Edition : "");
            }
            catch (Exception ex)
            {
                if (version != selectionVersion || read != localRead) return;
                local.Text = "Lecture des bases impossible. " + ex.Message;
            }
            SetInstallLabel();
        }

        void SetInstallLabel()
        {
            install.Content = updating != null ? "Annuler le téléchargement" :
                installed ? "Actualiser les bases locales" : "Télécharger les bases locales";
        }

        async Task Update()
        {
            if (updating != null) { updating.Cancel(); return; }
            if (selected == null || !OutboundIpDatabase.IsPublic(selected)) return;
            using (var operation = new CancellationTokenSource())
            {
                updating = operation;
                SetInstallLabel();
                SetMessage(updateStatus, "Téléchargement et préparation des bases DB-IP…");
                string message;
                try
                {
                    await Task.Run(() => database.Update(operation.Token));
                    message = "Les bases locales sont à jour.";
                }
                catch (OperationCanceledException) { message = "Téléchargement annulé."; }
                catch (Exception ex) { message = "Mise à jour impossible. " + ex.Message; }
                finally { updating = null; }
                SetInstallLabel();
                SetMessage(updateStatus, choices.Length == 0 ? null : message);
                if (selected != null && OutboundIpDatabase.IsPublic(selected)) LoadLocal();
            }
        }

        async Task Reverse()
        {
            if (selected == null || !host.IsEnabled) return;
            int version = selectionVersion;
            IPAddress ip = selected;
            host.IsEnabled = false;
            SetMessage(hostResult, "Recherche du nom d’hôte auprès du DNS…");
            string message;
            try
            {
                string name = await Task.Run(() => reverse(ip));
                message = name == null ? "Aucun nom d’hôte publié pour cette IP." :
                    "Nom d’hôte déclaré (PTR) · " + name + Environment.NewLine +
                    "Plusieurs sites peuvent utiliser ce serveur.";
            }
            catch (Exception ex) { message = "Recherche DNS impossible. " + ex.Message; }
            if (version != selectionVersion) return;
            SetMessage(hostResult, message);
            host.IsEnabled = true;
        }

        void Browse()
        {
            if (selected == null || !registry.IsEnabled) return;
            try { browse(OutboundIpActions.Registry(selected)); }
            catch (Exception ex) { SetMessage(hostResult, "Ouverture du registre impossible. " + ex.Message); }
        }

        static void OpenRegistry(Uri uri)
        {
            using (Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })) { }
        }

        static void SetMessage(TextBlock block, string message)
        {
            block.Text = message ?? "";
            block.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
