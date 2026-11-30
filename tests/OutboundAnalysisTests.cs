using System;
using System.IO;
using System.Linq;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static OutboundEvent Outgoing(DateTime utc, long bytes, string domain = "ancien.example")
        {
            return new OutboundEvent { Utc = utc, Path = @"C:\outil.exe", Name = "outil", Pid = 32,
                ProcessStartUtcTicks = utc.Date.Ticks, Address = "192.0.2.1", Domain = domain,
                Port = 443, Protocol = "TCP", Bytes = bytes };
        }

        static void CheckOutboundAnalysis()
        {
            var start = new DateTime(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc);
            var store = new OutboundHistory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            try
            {
                using (store.Acquire())
                {
                    bool locked = false;
                    try { using (store.Acquire()) { } } catch (IOException) { locked = true; }
                    Check(locked, "Une seule surveillance écrit dans un historique");
                    for (int day = 0; day < 2; day++)
                    {
                        DateTime date = start.AddDays(day);
                        var session = new OutboundAnalysis(date, store.Load(date));
                        for (int i = 0; i < 6; i++) session.Observe(Outgoing(date.AddMinutes(5 * i + 1), 4000000));
                        var result = session.Finish(date.AddMinutes(30));
                        Check(result.Samples.Count == 6, "Six tranches actives complètes par session");
                        store.Save(result);
                    }
                }
                var now = start.AddDays(2);
                var prior = store.Load(now);
                var current = new OutboundAnalysis(now, prior);
                current.Observe(Outgoing(now, 30000000));
                Check(current.Session.Rows.Single().Unusual == null, "Destination déjà connue");
                current.Observe(Outgoing(now, 11999999, "nouveau.example"));
                Check(current.Session.Rows.Last().Unusual == null, "Sous trois fois la référence");
                var next = Outgoing(now.AddSeconds(1), 1, "nouveau.example");
                next.Pid++;
                next.Address = "192.0.2.2";
                current.Observe(next);
                Check(current.Session.Rows.Last().Unusual != null && current.Session.Rows.Last().Bytes == 12000000,
                    "Seuil exact atteint entre processus et IP d’un même programme et domaine");
                current.Session.Rows.Last().Threat = "Liste fictive";
                Check(current.Session.Rows.Last().Signal == "Destination signalée · Envoi inhabituel", "Les deux motifs restent visibles");
                current.Observe(Outgoing(now, 8000000, "lent.example"));
                current.Observe(Outgoing(now.AddMinutes(6), 8000000, "lent.example"));
                Check(current.Session.Rows.Last().Unusual == null, "Des envois espacés de six minutes ne s’additionnent pas");
                current.Observe(Outgoing(now.AddMilliseconds(900), 6000000, "court.example"));
                current.Observe(Outgoing(now.AddMinutes(5).AddMilliseconds(100), 6000000, "court.example"));
                Check(current.Session.Rows.Last().Unusual != null, "Deux envois espacés de 299,2 secondes sont dans la même fenêtre");
                current.Partial(now.AddMinutes(6), now.AddMinutes(7));
                var saved = current.Finish(now.AddMinutes(10));
                Check(saved.Partial && saved.Samples.Count == 1, "Seule la tranche touchée par une perte est exclue de la référence");
                using (store.Acquire()) store.Save(saved);
                Check(store.Load(now.AddDays(1))[0].Rows.Any(x => x.Unusual != null), "Le motif reste lisible après réouverture");
                Check(store.Load(now.AddDays(31)).Count == 0, "Expiration de l’historique à trente jours");
                using (store.Acquire()) store.Clear();
                Check(store.Load(now).Count == 0, "Effacement de l’historique et de l’apprentissage");
            }
            finally { if (Directory.Exists(store.DirectoryPath)) Directory.Delete(store.DirectoryPath, true); }
        }
    }
}
