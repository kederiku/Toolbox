using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AtelierPC
{
    internal sealed class OutboundPage
    {
        // The grid binds to display snapshots. The ETW reader may keep updating the session on another thread.
        sealed class Line
        {
            internal readonly OutboundRow Source;
            internal readonly string Search;
            internal readonly bool Alert;
            internal readonly DateTime LastUtc;
            internal readonly int Revision;
            readonly string path, domain, threat, unusual;
            internal string ProgramPath { get { return path; } }
            internal readonly string[] Addresses;
            readonly long? peak, normal;
            readonly int[] ports, pids;
            readonly string[] protocols;
            readonly bool learning, checkedSource;
            readonly long bytes;
            readonly DateTime first;
            public string Program { get; private set; }
            public string Destination { get; private set; }
            public string AddressLabel { get; private set; }
            public string Sent { get; private set; }
            public string Last { get; private set; }
            public string ShortSignal { get; private set; }
            public bool HasAlert { get { return Alert; } }

            internal Line(OutboundRow row)
            {
                Source = row;
                Program = row.Program ?? "Programme inconnu";
                Destination = row.Destination;
                AddressLabel = row.Domain == null ? "Domaine indéterminé" : row.Ip;
                Sent = row.Sent;
                Last = row.Last;
                LastUtc = row.LastUtc;
                ShortSignal = row.Threat != null && row.Unusual != null ? "Deux alertes" :
                    row.Learning && row.Threat == null && row.Unusual == null ? "Apprentissage" : row.Signal;
                Revision = row.Revision;
                Alert = row.Unusual != null || row.Threat != null;
                path = row.Path;
                domain = row.Domain;
                threat = row.Threat;
                unusual = row.Unusual;
                learning = row.Learning;
                checkedSource = row.ReputationChecked;
                bytes = row.Bytes;
                peak = row.PeakFiveMinuteBytes;
                normal = row.ProgramReferenceBytes;
                first = row.FirstUtc;
                ports = row.Ports.ToArray();
                pids = row.Pids.ToArray();
                protocols = row.Protocols.ToArray();
                Addresses = row.Addresses.OrderBy(x => x, StringComparer.Ordinal).ToArray();
                Search = string.Join(" ", Program, row.Path, Destination, string.Join(" ", Addresses));
            }

            internal OutboundComparisonDetail Compare(OutboundComparison baseline, bool partial)
            {
                return baseline.Describe(path, Destination, first, peak, partial, normal);
            }

            internal string Facts()
            {
                var facts = new List<string> {
                    path ?? Program,
                    (domain == null ? "Domaine indéterminé" : domain + " (domaine associé par DNS)") + " · IP " + string.Join(", ", Addresses),
                    string.Join(", ", protocols.OrderBy(x => x)) + " · Ports " + string.Join(", ", ports.OrderBy(x => x)) +
                        " · PID " + string.Join(", ", pids.OrderBy(x => x)),
                    "Du " + first.ToLocalTime().ToString("dd/MM HH:mm:ss") + " au " + LastUtc.ToLocalTime().ToString("dd/MM HH:mm:ss") +
                        " · " + bytes.ToString("N0", SpeedResult.French) + " octets envoyés"
                };
                if (Alert && threat == null) facts.Add(ReputationSummary());
                return string.Join(Environment.NewLine, facts);
            }

            string ReputationSummary()
            {
                return checkedSource ? "Aucun signalement dans les listes consultées." : "Vérification indisponible pour cette destination.";
            }

            internal string Reasons()
            {
                var messages = new List<string>();
                if (threat != null) messages.Add(threat);
                if (unusual != null) messages.Add(unusual);
                if (!Alert) messages.Add(ReputationSummary());
                if (!Alert && learning) messages.Add("Apprentissage en cours pour ce programme.");
                return string.Join(Environment.NewLine, messages);
            }
        }

        readonly Window window;
        readonly OutboundHistory history;
        readonly Action<Action<OutboundEvent>, Action<DateTime, DateTime>, Action, CancellationToken> capture;
        readonly Func<OutboundReputation> reputation;
        readonly DispatcherTimer timer;
        readonly ComboBox sessions;
        readonly DataGrid table;
        readonly TextBlock status, sources, detail, count, empty;
        readonly Button start, stop, clear;
        readonly TextBox filter;
        readonly CheckBox alerts;
        readonly OutboundIpPanel ipPanel;
        List<OutboundSession> previous = new List<OutboundSession>();
        readonly List<OutboundSession> unsaved = new List<OutboundSession>();
        readonly Dictionary<OutboundRow, Line> display = new Dictionary<OutboundRow, Line>();
        readonly Dictionary<string, long> programTotals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        OutboundSession displayedSession;
        OutboundComparison comparison;
        TimeSpan? displayedDuration;
        bool displayedPartial, refreshingTable, refreshingSessions;
        OutboundMonitor monitor;
        CancellationTokenSource cancellation;
        Task work;
        int generation, revision = -1;
        bool open, closePending, restoreStartFocus;
        internal bool IsBusy { get { return work != null; } }

        internal OutboundPage(Window window, OutboundHistory history,
            Action<Action<OutboundEvent>, Action<DateTime, DateTime>, Action, CancellationToken> capture, Func<OutboundReputation> reputation = null,
            Func<IPAddress, string> reverse = null, Action<Uri> browse = null)
        {
            this.window = window;
            this.history = history;
            this.capture = capture;
            this.reputation = reputation ?? (() => new OutboundReputation(Path.Combine(history.DirectoryPath, "Listes")));
            ipPanel = new OutboundIpPanel(window, new OutboundIpDatabase(Path.Combine(history.DirectoryPath, "IdentificationIP")), reverse, browse);
            start = Find<Button>("OutboundStart");
            stop = Find<Button>("OutboundStop");
            clear = Find<Button>("OutboundClear");
            status = Find<TextBlock>("OutboundStatus");
            sources = Find<TextBlock>("OutboundSources");
            detail = Find<TextBlock>("OutboundDetail");
            count = Find<TextBlock>("OutboundCount");
            empty = Find<TextBlock>("OutboundEmpty");
            table = Find<DataGrid>("OutboundTable");
            sessions = Find<ComboBox>("OutboundSessions");
            filter = Find<TextBox>("OutboundFilter");
            alerts = Find<CheckBox>("OutboundAlerts");
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += delegate { Render(false); };
            start.Click += async delegate { await Start(); };
            stop.Click += delegate { Stop(); };
            clear.Click += async delegate { await Clear(); };
            sessions.SelectionChanged += delegate { if (!refreshingSessions) Render(true); };
            filter.TextChanged += delegate { Render(true); };
            alerts.Checked += delegate { Render(true); };
            alerts.Unchecked += delegate { Render(true); };
            table.SelectionChanged += delegate { if (!refreshingTable) ShowSelection(table.SelectedItem as Line); };
            Find<StackPanel>("OutboundView").SizeChanged += delegate(object sender, SizeChangedEventArgs e) {
                if (e.WidthChanged && e.NewSize.Width > 0) SizeResults(e.NewSize.Width);
            };
            window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (e.Cancel || work == null) return;
                e.Cancel = closePending = true;
                Stop();
            };
        }

        T Find<T>(string name) where T : class { return (T)window.FindName(name); }

        void SizeResults(double width)
        {
            bool compact = width < 555;
            table.Tag = compact ? "Compact" : null;
            Find<DataGridColumn>("OutboundSignalColumn").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            // WPF can retain the widths of hidden star columns until the grid is measured again.
            // Give the three compact columns a predictable share, leaving room for the vertical scrollbar.
            double fields = Math.Max(0, width - SystemParameters.VerticalScrollBarWidth - 80);
            table.Columns[0].Width = compact ? new DataGridLength(Math.Floor(fields * .42)) : new DataGridLength(1.05, DataGridLengthUnitType.Star);
            table.Columns[1].Width = compact ? new DataGridLength(Math.Floor(fields * .58)) : new DataGridLength(1.55, DataGridLengthUnitType.Star);
            table.Columns[2].Width = compact ? new DataGridLength(76) : DataGridLength.Auto;
            bool stack = width < 460;
            var searchField = Find<StackPanel>("OutboundSearchField");
            Grid.SetColumnSpan(Find<StackPanel>("OutboundSessionField"), stack ? 2 : 1);
            Grid.SetRow(searchField, stack ? 1 : 0);
            Grid.SetColumn(searchField, stack ? 0 : 1);
            Grid.SetColumnSpan(searchField, stack ? 2 : 1);
            searchField.Margin = stack ? new Thickness(0, 8, 0, 0) : new Thickness(16, 0, 0, 0);
        }

        void ShowSelection(Line line)
        {
            Find<StackPanel>("OutboundSelection").Visibility = line == null ? Visibility.Collapsed : Visibility.Visible;
            ipPanel.SetAddresses(line == null ? null : line.Addresses);
            if (line == null) { detail.Text = ""; return; }
            Find<TextBlock>("OutboundSelectedName").Text = line.Program + " vers " + line.Destination;
            var box = Find<Border>("OutboundReasonBox");
            box.Background = line.Alert ? (Brush)window.FindResource("WarningSoftBrush") : Brushes.Transparent;
            box.Padding = line.Alert ? new Thickness(10, 7, 10, 7) : new Thickness(0);
            detail.Foreground = (Brush)window.FindResource(line.Alert ? "WarningBrush" : "TextBrush");
            detail.Text = line.Reasons();
            Find<TextBlock>("OutboundFacts").Text = line.Facts();
            var info = line.Compare(comparison, displayedPartial);
            long total;
            string path = line.ProgramPath;
            var totalLabel = Find<TextBlock>("OutboundProgramTotal");
            string totalText = path != null && programTotals.TryGetValue(path, out total) ? comparison.ProgramTotal(path, total, displayedPartial, displayedDuration) : null;
            totalLabel.Text = totalText ?? "";
            totalLabel.Visibility = totalText == null ? Visibility.Collapsed : Visibility.Visible;
            Find<TextBlock>("OutboundComparisonVolume").Text = info.Volume;
            Find<TextBlock>("OutboundComparisonVisits").Text = string.Join(" ", new[] { info.FirstSeen, info.Frequency }.Where(s => !string.IsNullOrEmpty(s)));
        }

        internal async Task Open()
        {
            open = true;
            int current = ++generation;
            if (work != null) { timer.Start(); Render(true); return; }
            start.IsEnabled = clear.IsEnabled = false;
            status.Text = "Lecture de l’historique…";
            try
            {
                var loaded = await Task.Run(() => history.Load(DateTime.UtcNow));
                if (current != generation) return;
                previous = unsaved.Concat(loaded).OrderByDescending(s => s.StartUtc).ToList();
                status.Text = history.ReadWarning ?? "Surveillance arrêtée.";
            }
            catch (Exception ex)
            {
                if (!OutboundHistory.IsStorageError(ex)) throw;
                if (current != generation) return;
                status.Text = "Lecture de l’historique impossible. " + ex.Message;
            }
            if (current == generation) ShowHistory();
        }

        internal void Leave()
        {
            open = false;
            generation++;
            timer.Stop();
            ipPanel.Leave();
            Stop();
        }

        void Stop()
        {
            if (cancellation == null) return;
            restoreStartFocus |= stop.IsKeyboardFocusWithin;
            stop.IsEnabled = false;
            status.Text = "Arrêt de la surveillance…";
            cancellation.Cancel();
        }

        internal async Task Start()
        {
            if (!open || work != null || !start.IsEnabled) return;
            generation++;
            revision = -1;
            bool focusStop = start.IsKeyboardFocusWithin;
            start.IsEnabled = clear.IsEnabled = sessions.IsEnabled = false;
            stop.IsEnabled = true;
            start.Visibility = Visibility.Collapsed;
            stop.Visibility = Visibility.Visible;
            clear.Visibility = Visibility.Collapsed;
            if (focusStop) stop.Focus();
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            monitor = new OutboundMonitor(history, reputation(), capture);
            sessions.ItemsSource = new[] { "Session en cours" };
            sessions.SelectedIndex = 0;
            status.Text = "Démarrage du collecteur Windows…";
            timer.Start();
            work = Task.Run(() => monitor.Run(token));
            string message = null;
            try { await work; }
            catch (OperationCanceledException) { }
            catch (IOException ex)
            {
                int code = ex.HResult & 0xFFFF;
                message = code == 32 || code == 33 ? "Une autre instance utilise déjà l’historique." : ex.Message;
            }
            catch (Exception ex) { message = ex.Message; }
            finally
            {
                timer.Stop();
                var result = monitor.Result;
                if (result != null)
                {
                    previous.Insert(0, result);
                    if (!monitor.Saved) unsaved.Add(result);
                }
                message = message ?? monitor.Message;
                status.Text = message ?? (result == null ? "La surveillance n’a pas démarré." :
                    result.Partial ? "Surveillance arrêtée. Mesure partielle enregistrée." : "Surveillance arrêtée. Session enregistrée sur ce PC.");
                work = null;
                monitor = null;
                cancellation.Dispose();
                cancellation = null;
                ShowHistory();
                if (closePending) { closePending = false; window.Close(); }
            }
        }

        void ShowHistory()
        {
            // Replacing ItemsSource clears the ComboBox before it selects the completed session.
            // Render once to keep the very same row and IP selected when live capture stops.
            refreshingSessions = true;
            try
            {
                sessions.ItemsSource = previous.ToArray();
                sessions.SelectedIndex = previous.Count == 0 ? -1 : 0;
            }
            finally { refreshingSessions = false; }
            sessions.IsEnabled = previous.Count != 0;
            clear.IsEnabled = previous.Count != 0 || !string.IsNullOrEmpty(history.ReadWarning);
            start.IsEnabled = true;
            stop.IsEnabled = false;
            start.Visibility = Visibility.Visible;
            stop.Visibility = Visibility.Collapsed;
            clear.Visibility = clear.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (restoreStartFocus && open && window.IsActive) start.Focus();
            restoreStartFocus = false;
            Render(true);
        }

        void Render(bool force)
        {
            if (!open) return;
            OutboundSession selected = sessions.SelectedItem as OutboundSession;
            Line[] lines = null;
            string listStatus = "";
            bool partial = false, active = false;
            string query = filter.Text.Trim();
            bool alertsOnly = alerts.IsChecked == true;
            Action<OutboundSession> read = delegate(OutboundSession session) {
                programTotals.Clear();
                if (session == null) return;
                active = true;
                listStatus = session.Sources;
                partial = session.Partial;
                displayedDuration = monitor == null ? session.EndUtc - session.StartUtc : (TimeSpan?)null;
                if (displayedSession != session)
                {
                    display.Clear();
                    displayedSession = session;
                    comparison = session.Comparison ?? new OutboundComparison(session.StartUtc, previous);
                }
                lines = new Line[session.Rows.Count];
                for (int i = 0; i < session.Rows.Count; i++)
                {
                    var row = session.Rows[i];
                    Line line;
                    if (!display.TryGetValue(row, out line) || line.Revision != row.Revision) display[row] = line = new Line(row);
                    lines[i] = line;
                    if (!string.IsNullOrEmpty(row.Path))
                    {
                        long sent;
                        programTotals.TryGetValue(row.Path, out sent);
                        programTotals[row.Path] = sent + row.Bytes;
                    }
                }
            };
            if (monitor != null)
            {
                int next = monitor.Revision;
                if (!force && next == revision) return;
                revision = next;
                monitor.Read(read);
                if (active && stop.IsEnabled) status.Text = partial ? "Surveillance en cours · mesure partielle." : "Surveillance en cours.";
            }
            else read(selected);
            var old = table.SelectedItem as Line;
            int total = lines == null ? 0 : lines.Length;
            if (lines == null) { lines = new Line[0]; display.Clear(); displayedSession = null; }
            else lines = lines.Where(l => (!alertsOnly || l.Alert) &&
                (query.Length == 0 || l.Search.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderByDescending(l => l.Alert).ThenByDescending(l => l.LastUtc).ToArray();
            displayedPartial = partial;
            refreshingTable = true;
            try
            {
                table.ItemsSource = lines;
                if (old != null) table.SelectedItem = lines.FirstOrDefault(l => l.Source == old.Source);
            }
            finally { refreshingTable = false; }
            ShowSelection(table.SelectedItem as Line);
            bool hasSession = monitor != null || selected != null;
            Find<Grid>("OutboundFilters").Visibility = hasSession ? Visibility.Visible : Visibility.Collapsed;
            alerts.Visibility = hasSession ? Visibility.Visible : Visibility.Collapsed;
            table.Visibility = lines.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            count.Text = !hasSession ? "Aucune session enregistrée" : total == 0 ? "Destinations" :
                OutboundSession.DestinationCount(lines.Length) + (lines.Length < total ? " sur " + total : "");
            empty.Visibility = lines.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (lines.Length == 0)
                empty.Text = !hasSession ? "Démarrez une surveillance, puis ouvrez le programme à examiner." :
                    query.Length > 0 ? "Aucune destination ne correspond à la recherche." :
                    alertsOnly ? "Aucune alerte dans cette session." :
                    monitor != null ? "En attente du premier contact détecté…" : "Aucun contact détecté pendant cette session.";
            sources.Text = (partial ? "Mesure partielle. " : "") + (listStatus ?? "");
            sources.Visibility = sources.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        async Task Clear()
        {
            if (work != null || MessageBox.Show(window, "Effacer les sessions enregistrées et les références apprises pour ce compte Windows ?",
                "Effacer l’historique", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            clear.IsEnabled = start.IsEnabled = false;
            try
            {
                await Task.Run(delegate { using (history.Acquire()) history.Clear(); });
                previous.Clear();
                unsaved.Clear();
                status.Text = "Historique et références effacés.";
            }
            catch (Exception ex)
            {
                if (!OutboundHistory.IsStorageError(ex)) throw;
                status.Text = "Effacement impossible. " + ex.Message;
            }
            finally { ShowHistory(); }
        }
    }
}
