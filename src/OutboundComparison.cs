using System;
using System.Collections.Generic;
using System.Linq;

namespace AtelierPC
{
    // Built from completed sessions only. Reading a selected row never enumerates a capture in progress.
    internal sealed class OutboundComparison
    {
        sealed class Sighting
        {
            internal DateTime FirstObserved, KnownSince;
            internal int Sessions;
        }

        sealed class ProgramHistory
        {
            internal int Sessions;
            internal DateTime PreviousStart, PreviousEnd;
            internal long PreviousTotal;
            internal bool PreviousPartial;
        }

        readonly Dictionary<string, Sighting> destinations = new Dictionary<string, Sighting>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, ProgramHistory> programs = new Dictionary<string, ProgramHistory>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, long> references = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        internal OutboundComparison(DateTime startUtc, IEnumerable<OutboundSession> history)
        {
            DateTime cutoff = startUtc.Ticks < TimeSpan.TicksPerDay * 30 ? DateTime.MinValue : startUtc.AddDays(-30);
            var completed = history.Where(s => s.StartUtc < startUtc && s.EndUtc <= startUtc && s.EndUtc >= cutoff)
                .GroupBy(s => s.StartUtc).Select(g => g.First()).ToArray();
            foreach (var session in completed)
            {
                var byPath = session.Rows.Where(r => !string.IsNullOrEmpty(r.Path) && r.LastUtc <= startUtc)
                    .GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase);
                foreach (var program in byPath) AddSession(session, program, cutoff);
            }

            var samples = completed.SelectMany(h => h.Samples.Where(s => s.EndUtc >= cutoff && s.EndUtc <= startUtc)
                .Select(s => new { Sample = s, Session = h.StartUtc }));
            foreach (var group in samples.GroupBy(x => x.Sample.Path, StringComparer.OrdinalIgnoreCase))
            {
                long[] values = group.Select(x => x.Sample.Bytes).OrderBy(n => n).ToArray();
                if (values.Length >= 12 && group.Select(x => x.Session).Distinct().Skip(1).Any())
                    references[group.Key] = values[(int)Math.Ceiling(values.Length * .9) - 1];
            }
        }

        void AddSession(OutboundSession session, IGrouping<string, OutboundRow> program, DateTime cutoff)
        {
            var contacts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var row in program)
            {
                total += row.Bytes;
                if (row.LastUtc < cutoff) continue;
                string key = OutboundAnalysis.Key(row.Path, row.Destination);
                DateTime known = row.KnownSinceUtc < cutoff ? cutoff : row.KnownSinceUtc;
                Sighting seen;
                if (!destinations.TryGetValue(key, out seen))
                    destinations.Add(key, seen = new Sighting { FirstObserved = row.FirstUtc, KnownSince = known });
                if (row.FirstUtc < seen.FirstObserved) seen.FirstObserved = row.FirstUtc;
                if (known < seen.KnownSince) seen.KnownSince = known;
                if (contacts.Add(key)) seen.Sessions++;
            }
            if (contacts.Count == 0) return;
            ProgramHistory prior;
            if (!programs.TryGetValue(program.Key, out prior)) programs.Add(program.Key, prior = new ProgramHistory());
            prior.Sessions++;
            if (prior.Sessions > 1 && session.StartUtc <= prior.PreviousStart) return;
            prior.PreviousStart = session.StartUtc;
            prior.PreviousEnd = session.EndUtc;
            prior.PreviousPartial = session.Partial;
            prior.PreviousTotal = total;
        }

        internal bool TryReference(string path, out long bytes)
        {
            bytes = 0;
            return !string.IsNullOrEmpty(path) && references.TryGetValue(path, out bytes);
        }

        internal DateTime KnownSince(string key, DateTime first)
        {
            Sighting seen;
            return destinations.TryGetValue(key, out seen) ? seen.KnownSince : first;
        }

        internal string ProgramTotal(string path, long totalBytes, bool partial, TimeSpan? duration = null)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string current = "Total de la session · " + OutboundRow.Volume(totalBytes) +
                (duration.HasValue ? " en " + Elapsed(duration.Value) : " depuis le démarrage") +
                (partial ? " (mesure partielle)" : "");
            ProgramHistory prior;
            if (!programs.TryGetValue(path, out prior)) return current + Environment.NewLine + "Aucune session précédente pour ce programme.";
            string date = prior.PreviousStart.ToLocalTime().ToString("dd/MM/yyyy à HH:mm", SpeedResult.French);
            return current + Environment.NewLine + "Session du " + date + " · " + OutboundRow.Volume(prior.PreviousTotal) +
                " en " + Elapsed(prior.PreviousEnd - prior.PreviousStart) + (prior.PreviousPartial ? " (mesure partielle)" : "");
        }

        static string Elapsed(TimeSpan duration)
        {
            if (duration.TotalHours >= 1) return (long)duration.TotalHours + " h " + duration.Minutes + " min";
            if (duration.TotalMinutes >= 1) return (long)duration.TotalMinutes + " min " + duration.Seconds + " s";
            return duration.TotalSeconds < 1 ? "moins d’une seconde" : (long)duration.TotalSeconds + " s";
        }

        internal OutboundComparisonDetail Describe(string path, string destination, DateTime firstUtc, long? peakBytes,
            bool partial, long? programReferenceBytes)
        {
            if (string.IsNullOrEmpty(path))
                return new OutboundComparisonDetail(firstUtc, null, null, peakBytes, null, partial);
            Sighting seen;
            destinations.TryGetValue(OutboundAnalysis.Key(path, destination), out seen);
            ProgramHistory prior;
            programs.TryGetValue(path, out prior);
            // Legacy captures have neither a destination peak nor a saved programme reference.
            if (!peakBytes.HasValue)
            {
                long baseline;
                if (TryReference(path, out baseline)) programReferenceBytes = baseline;
            }
            return new OutboundComparisonDetail(seen == null ? firstUtc : seen.FirstObserved,
                seen == null ? 1 : seen.Sessions + 1, prior == null ? 1 : prior.Sessions + 1,
                peakBytes, programReferenceBytes > 0 ? programReferenceBytes : null, partial);
        }
    }

    internal sealed class OutboundComparisonDetail
    {
        internal readonly DateTime FirstSeenUtc;
        internal readonly int? DestinationSessions, ProgramSessions;
        internal readonly long? PeakBytes, ReferenceBytes;
        readonly bool partial;

        internal OutboundComparisonDetail(DateTime first, int? destinationSessions, int? programSessions,
            long? peak, long? reference, bool partial)
        {
            FirstSeenUtc = first;
            DestinationSessions = destinationSessions;
            ProgramSessions = programSessions;
            PeakBytes = peak;
            ReferenceBytes = reference;
            this.partial = partial;
        }

        internal string FirstSeen
        {
            get
            {
                string label = DestinationSessions.HasValue ? "Première observation conservée le " : "Première observation dans cette session le ";
                return label + FirstSeenUtc.ToLocalTime().ToString("dd/MM/yyyy à HH:mm:ss", SpeedResult.French) + ".";
            }
        }

        internal string Frequency
        {
            get
            {
                if (!DestinationSessions.HasValue) return "Fréquence inconnue sans le chemin du programme.";
                return "Destination vue dans " + DestinationSessions + (DestinationSessions == 1 ? " session" : " sessions") +
                    " sur " + ProgramSessions + " pour ce programme.";
            }
        }

        internal string Volume
        {
            get
            {
                if (!ProgramSessions.HasValue) return "Comparaison des volumes impossible sans le chemin du programme.";
                string peak = PeakBytes.HasValue ? "Pic vers cette destination · " + OutboundRow.Volume(PeakBytes.Value) +
                    " sur 5 min (tranche entamée incluse)." : "Pic sur 5 min indisponible pour cette ancienne session.";
                string reference = "Apprentissage de la référence · 12 tranches actives complètes sur 2 sessions requises.";
                if (ReferenceBytes.HasValue)
                {
                    reference = "Référence du programme · " + OutboundRow.Volume(ReferenceBytes.Value) + " par 5 min" +
                        (PeakBytes.HasValue ? "." : ", d’après les sessions antérieures encore disponibles.");
                    if (PeakBytes.HasValue)
                    {
                        double ratio = (double)PeakBytes.Value / ReferenceBytes.Value;
                        string factor = ratio > 0 && ratio < .01 ? "moins de 0,01" : ratio.ToString("0.##", SpeedResult.French);
                        reference += " Le pic représente " + factor + " fois cette référence.";
                    }
                }
                return peak + " " + reference + (partial ? " Mesure partielle." : "");
            }
        }
    }
}
