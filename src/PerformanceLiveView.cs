using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace AtelierPC
{
    internal sealed partial class Shell
    {
        sealed class LiveMetric
        {
            internal readonly RadioButton Choice;
            internal readonly PerformanceGraph Graph;
            internal readonly string Name;
            internal string Caption;
            readonly string description;
            readonly TextBlock value;

            internal LiveMetric(Shell shell, StackPanel view, string id, string name, string description, string accent)
            {
                Name = name;
                this.description = description;
                var content = new StackPanel();
                content.Children.Add(shell.Text(name, 13, true, "TextBrush"));
                value = shell.Text("—", 23, true, accent);
                Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
                content.Children.Add(value);
                Choice = new RadioButton {
                    Content = content, GroupName = "PerformanceResource", Margin = new Thickness(2, 0, 2, 0),
                    Style = (Style)view.FindResource("PerformanceMetricChoice"), ToolTip = "Afficher la courbe · " + name
                };
                Graph = new PerformanceGraph(shell.Ink(accent), shell.Ink("LineBrush")) { Height = 122 };
                shell.Window.RegisterName("Live" + id + "Value", value);
                shell.Window.RegisterName("Live" + id + "Choice", Choice);
            }

            internal void Reset()
            {
                Graph.Clear();
                Show("—", "Première mesure…");
            }

            internal void Update(double seconds, double? percent, string detail = null)
            {
                Graph.Append(seconds, percent);
                Show(percent.HasValue ? percent.Value.ToString("0.#", CultureInfo.GetCultureInfo("fr-FR")) + " %" : "—",
                    percent.HasValue ? detail ?? description : "Mesure indisponible");
            }

            void Show(string number, string detail)
            {
                value.Text = number;
                Caption = detail;
                AutomationProperties.SetName(Choice, Name + " · " + number + " · " + detail);
            }
        }

        LiveMetric cpuMetric, memoryMetric, diskMetric, selectedMetric;
        CancellationTokenSource liveSession;
        readonly Stopwatch liveClock = new Stopwatch();
        TextBlock liveCaption, liveStatus;
        Button livePause;

        void AddLivePerformance(StackPanel view)
        {
            var panel = new StackPanel();
            view.Children.Add(Card(panel));
            var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 13) };
            livePause = ActionButton("Figer le suivi", delegate {
                if (liveSession == null)
                {
                    foreach (var metric in new[] { cpuMetric, memoryMetric, diskMetric })
                        metric.Graph.Append(liveClock.Elapsed.TotalSeconds, null);
                    RunLivePerformance();
                }
                else
                {
                    StopLivePerformance();
                    livePause.Content = "Reprendre";
                    liveStatus.Text = "Suivi figé · dernières valeurs affichées";
                }
            });
            livePause.Margin = new Thickness(8, 0, 0, 0);
            livePause.VerticalAlignment = VerticalAlignment.Center;
            Window.RegisterName("LivePerformancePause", livePause);
            DockPanel.SetDock(livePause, Dock.Right);
            heading.Children.Add(livePause);
            var titles = new StackPanel();
            titles.Children.Add(Text("Activité en direct", 19, true, "TextBrush"));
            liveStatus = Text("", 12, false, "MutedBrush");
            titles.Children.Add(liveStatus);
            heading.Children.Add(titles);
            panel.Children.Add(heading);

            cpuMetric = new LiveMetric(this, view, "Cpu", "Processeur", "Charge de l’ensemble des processeurs logiques", "#3656B8");
            memoryMetric = new LiveMetric(this, view, "Memory", "Mémoire", "Mémoire physique utilisée", "#714BA6");
            diskMetric = new LiveMetric(this, view, "Disk", "Disque", "Temps actif du volume " + PerformanceSampler.WindowsVolume, "#16756C");
            var choices = new UniformGrid { Columns = 3, Margin = new Thickness(-2, 0, -2, 0) };
            panel.Children.Add(choices);
            liveCaption = Text("", 13, false, "MutedBrush");
            liveCaption.Margin = new Thickness(0, 12, 0, 7);
            panel.Children.Add(liveCaption);
            var plot = new DockPanel();
            var scale = new Grid { Margin = new Thickness(0, 0, 8, 0) };
            var top = Text("100 %", 11, false, "MutedBrush");
            top.VerticalAlignment = VerticalAlignment.Top;
            var bottom = Text("0 %", 11, false, "MutedBrush");
            bottom.VerticalAlignment = VerticalAlignment.Bottom;
            bottom.HorizontalAlignment = HorizontalAlignment.Right;
            scale.Children.Add(top);
            scale.Children.Add(bottom);
            plot.Children.Add(scale);
            var traces = new Grid();
            plot.Children.Add(traces);
            panel.Children.Add(plot);
            foreach (var metric in new[] { cpuMetric, memoryMetric, diskMetric })
            {
                choices.Children.Add(metric.Choice);
                traces.Children.Add(metric.Graph);
                metric.Graph.Visibility = Visibility.Collapsed;
                metric.Choice.Checked += delegate {
                    if (selectedMetric != null) selectedMetric.Graph.Visibility = Visibility.Collapsed;
                    selectedMetric = metric;
                    metric.Graph.Visibility = Visibility.Visible;
                    liveCaption.Text = metric.Caption;
                };
            }
            cpuMetric.Choice.IsChecked = true;
            var axis = new Grid { Margin = new Thickness(38, 3, 0, 0) };
            foreach (var tick in new[] { "−60 s", "−30 s", "Dernier relevé" })
            {
                var label = Text(tick, 11, false, "MutedBrush");
                label.HorizontalAlignment = tick == "−60 s" ? HorizontalAlignment.Left :
                    tick == "−30 s" ? HorizontalAlignment.Center : HorizontalAlignment.Right;
                axis.Children.Add(label);
            }
            panel.Children.Add(axis);
        }

        void StartLivePerformance()
        {
            if (liveSession != null) return;
            foreach (var metric in new[] { cpuMetric, memoryMetric, diskMetric }) metric.Reset();
            liveCaption.Text = selectedMetric.Caption;
            liveClock.Restart();
            RunLivePerformance();
        }

        async void RunLivePerformance()
        {
            using (var session = new CancellationTokenSource())
            {
                liveSession = session;
                livePause.Content = "Figer le suivi";
                liveStatus.Text = "60 secondes · actualisation 1 s";
                var token = session.Token;
                try
                {
                    using (var sampler = await Task.Run(() => new PerformanceSampler(), token))
                    {
                        bool first = true;
                        while (!token.IsCancellationRequested)
                        {
                            var sample = await Task.Run(() => sampler.Read(), token);
                            token.ThrowIfCancellationRequested();
                            double seconds = liveClock.Elapsed.TotalSeconds;
                            memoryMetric.Update(seconds, sample.Memory == null ? (double?)null : sample.Memory.UsedPercent,
                                sample.Memory == null ? null : sample.Memory.DescribeUsage());
                            if (!first)
                            {
                                cpuMetric.Update(seconds, sample.Cpu);
                                diskMetric.Update(seconds, sample.DiskActive);
                            }
                            liveCaption.Text = selectedMetric.Caption;
                            first = false;
                            await Task.Delay(1000, token);
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception)
                {
                    if (!token.IsCancellationRequested)
                    {
                        foreach (var metric in new[] { cpuMetric, memoryMetric, diskMetric })
                            metric.Update(liveClock.Elapsed.TotalSeconds, null);
                        liveCaption.Text = selectedMetric.Caption;
                        livePause.Content = "Réessayer";
                        liveStatus.Text = "Suivi interrompu";
                    }
                }
                finally { if (liveSession == session) liveSession = null; }
            }
        }

        void StopLivePerformance()
        {
            if (liveSession == null) return;
            liveSession.Cancel();
            liveSession = null;
        }
    }
}
