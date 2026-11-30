using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace AtelierPC
{
    internal sealed class PerformanceCapacity
    {
        readonly long available, total;
        const long Gibibyte = 1073741824;
        double AvailablePercent { get { return available * 100.0 / total; } }
        internal long AvailableBytes { get { return available; } }
        internal double UsedPercent { get { return 100 - AvailablePercent; } }

        internal string DescribeUsage()
        {
            return string.Format(CultureInfo.GetCultureInfo("fr-FR"), "{0:0.#} / {1:0.#} Gio utilisés",
                (double)(total - available) / Gibibyte, (double)total / Gibibyte);
        }

        PerformanceCapacity(long available, long total)
        {
            this.available = available;
            this.total = total;
        }

        internal static PerformanceCapacity FromBytes(long available, long total)
        {
            return total > 0 && available >= 0 && available <= total ? new PerformanceCapacity(available, total) : null;
        }

        internal string Describe()
        {
            return string.Format(CultureInfo.GetCultureInfo("fr-FR"), "{0:0.##} Gio disponibles sur {1:0.##} Gio ({2:0.#} %)",
                (double)available / Gibibyte, (double)total / Gibibyte, AvailablePercent);
        }

        internal bool IsLow(int percentThreshold, int gibThreshold)
        {
            return AvailablePercent <= percentThreshold && available <= Gibibyte * gibThreshold;
        }
    }

    internal enum FindingState { Normal, Unavailable, Warning }

    internal sealed class PerformanceMemory
    {
        internal PerformanceCapacity Lowest { get; private set; }
        int attempts, samples;
        internal bool IsPartial { get { return samples < attempts; } }

        internal void Add(PerformanceCapacity reading)
        {
            attempts++;
            if (reading == null) return;
            samples++;
            if (Lowest == null || reading.AvailableBytes < Lowest.AvailableBytes) Lowest = reading;
        }

        internal string Describe()
        {
            return Lowest == null ? null : Lowest.Describe() + (IsPartial ? " · " + samples + "/" + attempts + " relevés disponibles" : "");
        }
    }

    internal sealed class PerformanceRate
    {
        double weightedSum, duration;
        int attempts, samples;
        double peak;
        internal double? Average { get { return duration > 0 ? (double?)(weightedSum / duration) : null; } }
        internal bool IsPartial { get { return samples < attempts; } }

        internal void Add(double? percent, double seconds)
        {
            attempts++;
            if (!(percent >= 0 && percent <= 100 && seconds > 0)) return;
            weightedSum += percent.Value * seconds;
            duration += seconds;
            peak = Math.Max(peak, percent.Value);
            samples++;
        }

        internal string Describe()
        {
            if (!Average.HasValue) return null;
            return string.Format(CultureInfo.GetCultureInfo("fr-FR"), "{0:0.#} % en moyenne · pic à {1:0.#} %", Average, peak)
                + (IsPartial ? " · " + samples + "/" + attempts + " relevés disponibles" : "");
        }
    }

    internal sealed class PerformanceFinding
    {
        public string Label { get; private set; }
        public string Value { get; private set; }
        public string Threshold { get; private set; }
        public string Advice { get; private set; }
        public FindingState State { get; private set; }
        public string Status { get { return State == FindingState.Warning ? "À examiner" :
            State == FindingState.Unavailable ? "Indisponible" : "Sans alerte"; } }
        public string AccessibleName { get { return Label + " · " + (State == FindingState.Unavailable ? Status : Value + " · " + Status); } }

        internal PerformanceFinding(string label, string value, bool warning, string threshold, string advice)
        {
            Label = label;
            State = value == null ? FindingState.Unavailable : warning ? FindingState.Warning : FindingState.Normal;
            Value = value ?? "indisponible";
            Threshold = threshold;
            Advice = State == FindingState.Unavailable ? "Relancez la mesure pour obtenir cette lecture." :
                warning ? advice : null;
        }
    }

    internal sealed class PerformanceDiagnosis
    {
        const int CpuThreshold = 85, ActivityThreshold = 90, AvailableThreshold = 10, MemoryThresholdGib = 2, DiskThresholdGib = 20;
        internal readonly string Title, Advice, Details, Stamp, NextStep;
        internal readonly PerformanceFinding[] Findings;
        internal readonly FindingState State;
        internal readonly PerformanceProcess[] CpuLeaders, MemoryLeaders;
        internal readonly bool LowMemory;

        internal PerformanceDiagnosis(DateTime start, TimeSpan elapsed, PerformanceRate cpu, PerformanceMemory memory,
            PerformanceCapacity disk, PerformanceRate activity, PerformanceProcess[] processes)
        {
            var french = CultureInfo.GetCultureInfo("fr-FR");
            LowMemory = memory.Lowest != null && memory.Lowest.IsLow(AvailableThreshold, MemoryThresholdGib);
            CpuLeaders = PerformanceProcess.Leaders(processes, false);
            MemoryLeaders = PerformanceProcess.Leaders(processes, true);
            Findings = new[] {
                new PerformanceFinding("Processeur", cpu.Describe(), cpu.Average >= CpuThreshold,
                    "Alerte à partir de " + CpuThreshold + " % d’utilisation moyenne.",
                    "Processeur très sollicité. Consultez le classement par processeur pour repérer les tâches les plus actives pendant la capture."),
                new PerformanceFinding("Mémoire physique", memory.Describe(),
                    LowMemory, "Plus faible réserve observée pendant la capture. " + CapacityThreshold(MemoryThresholdGib),
                    "Mémoire disponible faible. Consultez le classement par mémoire. Enregistrez votre travail avant de fermer une application."),
                new PerformanceFinding("Activité du disque", activity.Describe(), activity.Average >= ActivityThreshold,
                    "Alerte à partir de " + ActivityThreshold + " % de temps actif moyen sur le volume Windows.",
                    "Le disque est très sollicité. Dans le Gestionnaire des tâches (Ctrl + Maj + Échap), triez les processus par disque pendant le ralentissement."),
                new PerformanceFinding("Espace libre sur le volume Windows", disk == null ? null : disk.Describe(),
                    disk != null && disk.IsLow(AvailableThreshold, DiskThresholdGib), CapacityThreshold(DiskThresholdGib),
                    "Stockage presque plein. Dans Paramètres > Système > Stockage, repérez les fichiers ou applications qui occupent le plus d’espace.")
            };
            var advice = Findings.Where(f => f.State == FindingState.Warning).Select(f => f.Advice).ToList();
            int missing = Findings.Count(f => f.State == FindingState.Unavailable);
            bool partial = missing > 0 || cpu.IsPartial || activity.IsPartial || memory.IsPartial;
            State = advice.Count > 0 ? FindingState.Warning : partial ? FindingState.Unavailable : FindingState.Normal;
            if (missing == Findings.Length)
            {
                Title = "Mesures indisponibles";
                NextStep = "Relancez la mesure. Si les lectures restent indisponibles, consultez l’onglet Performances du Gestionnaire des tâches.";
                advice.Add(NextStep);
            }
            else if (advice.Count > 0)
            {
                string priority = advice.Count == 1 ? Findings.First(f => f.State == FindingState.Warning).Label : advice.Count + " indicateurs";
                Title = (partial ? "Bilan partiel · " : "") + priority + " à examiner";
                NextStep = advice[0];
            }
            else
            {
                Title = partial ? "Bilan partiel" : "Aucun seuil d’alerte atteint";
                NextStep = partial ? "Relancez la mesure pour compléter les lectures manquantes."
                    : "Si le PC ralentit de nouveau, relancez la mesure.";
                advice.Add("Sur les ressources mesurées, aucun seuil d’alerte n’a été atteint. Pour vérifier une lenteur intermittente, reproduisez-la puis relancez la mesure.");
            }

            Advice = string.Join(Environment.NewLine, advice);
            Stamp = string.Format(french, "Relevé du {0:dd/MM/yyyy} à {0:HH:mm:ss}  ·  {1:0.##} s", start, elapsed.TotalSeconds);
            Details = string.Format(french, "Début du relevé · {0:dd/MM/yyyy HH:mm:ss}   |   Durée · {1:0.##} s", start, elapsed.TotalSeconds)
                + Environment.NewLine + string.Join(Environment.NewLine, Findings.Select(f => f.Label + " · " + f.Value))
                + Environment.NewLine + string.Format(french, "Seuils indicatifs · processeur ≥ {0} % et disque actif ≥ {4} % en moyenne. Mémoire disponible ≤ {1} % et ≤ {2} Gio. Espace disque disponible ≤ {1} % et ≤ {3} Gio.",
                    CpuThreshold, AvailableThreshold, MemoryThresholdGib, DiskThresholdGib, ActivityThreshold)
                + Environment.NewLine + ProcessText("Processus par charge processeur moyenne", CpuLeaders)
                + Environment.NewLine + ProcessText("Processus par mémoire en fin de capture", MemoryLeaders);
        }

        static string ProcessText(string title, PerformanceProcess[] rows)
        {
            return title + Environment.NewLine + (rows.Length == 0 ? "Aucune mesure disponible."
                : string.Join(Environment.NewLine, rows.Select(p => p.Description)));
        }

        static string CapacityThreshold(int gib)
        {
            return "Alerte lorsque la réserve est de " + AvailableThreshold + " % ou moins et qu’il reste au plus " + gib + " Gio.";
        }

        internal string Format()
        {
            return Title + Environment.NewLine + Advice + Environment.NewLine + Details;
        }

        internal static PerformanceDiagnosis Measure(int seconds, CancellationToken token, IProgress<int> progress)
        {
            token.ThrowIfCancellationRequested();
            using (var sampler = new PerformanceSampler())
            {
                var before = ProcessObservation.Capture(token);
                var memory = new PerformanceMemory();
                memory.Add(sampler.Read().Memory);
                var cpu = new PerformanceRate();
                var activity = new PerformanceRate();
                var start = DateTime.Now;
                var elapsed = Stopwatch.StartNew();
                double previous = 0;
                for (int second = 0; second < seconds; second++)
                {
                    if (progress != null) progress.Report(second);
                    var remaining = TimeSpan.FromSeconds(second + 1) - elapsed.Elapsed;
                    if (remaining > TimeSpan.Zero) token.WaitHandle.WaitOne(remaining);
                    token.ThrowIfCancellationRequested();
                    var reading = sampler.Read();
                    double now = elapsed.Elapsed.TotalSeconds;
                    cpu.Add(reading.Cpu, now - previous);
                    activity.Add(reading.DiskActive, now - previous);
                    previous = now;
                    memory.Add(reading.Memory);
                }
                elapsed.Stop();
                if (progress != null) progress.Report(seconds);
                var after = ProcessObservation.Capture(token);
                var processes = PerformanceProcess.Compare(before, after.Values, PerformanceProcess.ProcessorCount());
                token.ThrowIfCancellationRequested();
                return new PerformanceDiagnosis(start, elapsed.Elapsed, cpu, memory, ReadWindowsVolume(), activity, processes);
            }
        }

        static PerformanceCapacity ReadWindowsVolume()
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                return PerformanceCapacity.FromBytes(drive.AvailableFreeSpace, drive.TotalSize);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
    }
}
