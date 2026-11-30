using System;
using System.IO;
using System.Threading;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckOutboundReputation()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string cidr4 = "{\"cidr\":\"192.0.2.128/25\",\"sblid\":\"TEST\"}\n" +
                "{\"type\":\"metadata\",\"copyright\":\"Test\",\"timestamp\":1720000000}";
            string cidr6 = cidr4.Replace("192.0.2.128/25", "2001:db8:200::/39");
            var now = DateTime.UtcNow;
            bool broken = false;
            var feed = new OutboundReputation(path, (uri, token) => broken ? "<html>unavailable</html>" :
                uri.Host == "hole.cert.pl" ? "alerte.example\n" : uri.AbsolutePath.Contains("v6") ? cidr6 : cidr4);
            try
            {
                var row = new OutboundRow { Domain = "sous.alerte.example" };
                row.Addresses.Add("192.0.2.128");
                var empty = feed.Cached(now);
                empty.Evaluate(row);
                Check(!row.ReputationChecked, "L’absence de source reste distincte d’une vérification négative");
                Check(empty.Match(row) == null && empty.Status.Contains("indisponible"), "Sources absentes identifiées");
                bool firstReady = false;
                var valid = feed.Refresh(now, CancellationToken.None, snapshot => {
                    if (snapshot.Status.Contains("IPv4 indisponible") && snapshot.Match(row) != null) firstReady = true;
                });
                Check(firstReady, "Un domaine signalé est visible avant le téléchargement des plages IP");
                Check(valid.Status.Contains("2024"), "La date de publication provient des métadonnées de l’éditeur");
                valid.Evaluate(row);
                Check(row.ReputationChecked, "La couverture de la destination est enregistrée");
                Check(valid.Match(row).Contains("CERT Polska") && valid.Match(row).Contains("Spamhaus"), "Deux correspondances expliquées");
                row.Domain = "autre-alerte.example";
                row.Addresses.Clear();
                row.Addresses.Add("192.0.2.127");
                Check(valid.Match(row) == null, "Frontières d’un domaine et d’un préfixe IPv4 respectées");
                row.Addresses.Add("2001:db8:3ff::22");
                Check(valid.Match(row).Contains("2001:db8:200::/39"), "Préfixe IPv6 non aligné sur un octet");
                broken = true;
                var stale = feed.Refresh(now.AddDays(2), CancellationToken.None);
                Check(stale.Match(row).Contains("cache") && stale.Status.Contains("ancien"), "Réponse invalide, cache valide daté préservé");
                var reopened = new OutboundReputation(path).Cached(now.AddDays(2));
                Check(reopened.Match(row) != null, "Les listes restent disponibles après fermeture");
            }
            finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
        }
    }
}
