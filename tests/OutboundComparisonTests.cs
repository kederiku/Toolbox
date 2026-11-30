using System;
using System.IO;
using System.Linq;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckOutboundComparison()
        {
            var start = new DateTime(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc);
            var empty = new OutboundSession[0];
            var sessions = new[] { -31, -3, -2, -1, 0, 1 }.Select(day =>
            {
                var date = start.AddDays(day);
                var capture = new OutboundAnalysis(date, empty);
                for (int i = 0; i < 6; i++)
                {
                    var item = Outgoing(date.AddMinutes(5 * i + 1),
                        day == -2 || day == -1 ? (i == 5 && day == -1 ? 9000000 : 4000000) : 90000000,
                        day == -1 ? "ailleurs.example" : "ancien.example");
                    if (day == -3) item.Path = @"D:\outil.exe";
                    if (day == -2) item.Path = item.Path.ToUpperInvariant();
                    capture.Observe(item);
                }
                if (day == -1)
                {
                    capture.Observe(Outgoing(date.AddSeconds(1), 2000000, "tiers.example"));
                    var other = Outgoing(date, 9000000);
                    other.Path = @"D:\outil.exe";
                    capture.Observe(other);
                    capture.Partial(date.AddMinutes(30), date.AddMinutes(30));
                }
                return capture.Finish(date.AddMinutes(30));
            }).ToArray();

            var current = new OutboundAnalysis(start, sessions.Concat(new[] { sessions[2] }).ToList());
            current.Observe(Outgoing(start.AddMinutes(1), 3000000));
            current.Observe(Outgoing(start.AddMinutes(6), 5000000));
            var row = current.Observe(Outgoing(start.AddMinutes(2), 4000000));
            var info = current.Session.Comparison.Describe(row.Path, row.Destination.ToUpperInvariant(),
                row.FirstUtc, row.PeakFiveMinuteBytes, false, row.ProgramReferenceBytes);
            Check(row.Bytes == 12000000 && info.PeakBytes == 7000000,
                "Les tranches fixes distinguent le pic par destination du total de la session, y compris hors ordre");
            Check(info.ReferenceBytes == 4000000,
                "Le 90e percentile du chemin ignore les sessions future, sélectionnée, expirée et les exécutables homonymes");
            Check(info.FirstSeenUtc == start.AddDays(-2).AddMinutes(1) &&
                info.DestinationSessions == 2 && info.ProgramSessions == 3,
                "La première vue et la fréquence dédupliquent les sessions du même chemin et de la même destination");

            var newRow = current.Observe(Outgoing(start.AddMinutes(7), 12000000, "neuf.example"));
            Check(newRow.Unusual != null, "La comparaison et le signal d’anomalie partagent la référence antérieure");
            var shortHistory = new OutboundComparison(start, new[] { sessions[2] });
            Check(!shortHistory.Describe(row.Path, row.Destination, row.FirstUtc, null, false, null)
                .ReferenceBytes.HasValue, "Six tranches dans une seule session ne définissent pas une habitude");

            var unidentified = current.Session.Comparison.Describe(null, row.Destination, row.FirstUtc, null, false, null);
            Check(unidentified.DestinationSessions == null && unidentified.ReferenceBytes == null &&
                unidentified.FirstSeenUtc == row.FirstUtc, "Un processus sans chemin reste identifiable dans sa seule session");
            var legacy = current.Session.Comparison.Describe(row.Path, row.Destination, row.FirstUtc, null, false, null);
            Check(legacy.PeakBytes == null && legacy.Volume.Contains("indisponible") && legacy.Volume.Contains("4 Mo"),
                "Une ancienne session sans pic conserve la référence disponible et ne présente pas le total comme un pic");
            var partial = current.Session.Comparison.Describe(row.Path, row.Destination, row.FirstUtc,
                row.PeakFiveMinuteBytes, true, row.ProgramReferenceBytes);
            Check(partial.Volume.IndexOf("partielle", StringComparison.OrdinalIgnoreCase) >= 0,
                "Une mesure partielle est indiquée à côté du volume comparé");
            string total = current.Session.Comparison.ProgramTotal(row.Path, 24000000, false);
            Check(total.Contains("24 Mo") && total.Contains("31 Mo") && total.Contains("30 min") &&
                total.Contains(start.AddDays(-1).ToLocalTime().ToString("dd/MM/yyyy")) && total.Contains("partielle"),
                "Les totaux des deux sessions couvrent toutes les destinations du même chemin et précisent la mesure partielle antérieure");
            Check(current.Session.Comparison.ProgramTotal(row.Path, 24000000, false, TimeSpan.FromMinutes(8)).Contains("24 Mo en 8 min"),
                "Une session terminée affiche aussi sa propre durée à côté du volume total");
            string noPrior = shortHistory.ProgramTotal(@"E:\outil.exe", 12000, true);
            Check(noPrior.Contains("12 ko") && noPrior.Contains("partielle") && noPrior.Contains("Aucune session") &&
                shortHistory.ProgramTotal(null, 12000, true) == null,
                "Le total actuel reste disponible sans session précédente et un programme sans chemin reste distinct");

            var store = new OutboundHistory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            try
            {
                using (store.Acquire()) store.Save(current.Finish(start.AddMinutes(8)));
                var saved = store.Load(start).Single().Rows.Single(r => r.Destination == row.Destination);
                Check(saved.PeakFiveMinuteBytes == 7000000,
                    "Le pic individuel survit à la réouverture même pour la dernière tranche entamée");
                var expired = new OutboundComparison(start, empty);
                Check(expired.Describe(saved.Path, saved.Destination, saved.FirstUtc, saved.PeakFiveMinuteBytes,
                    false, saved.ProgramReferenceBytes).ReferenceBytes == 4000000,
                    "La référence historique effectivement utilisée reste lisible après expiration des sessions d’apprentissage");
            }
            finally { if (Directory.Exists(store.DirectoryPath)) Directory.Delete(store.DirectoryPath, true); }
        }
    }
}
