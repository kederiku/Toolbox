using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static void CheckOutboundIpDatabase()
        {
            foreach (string value in new[] { "127.0.0.1", "10.1.2.3", "172.31.0.1", "192.168.10.2",
                "169.254.1.1", "::1", "fd01::12", "fe80::a%2", "::ffff:192.168.0.1",
                "64:ff9b::192.168.1.2", "64:ff9b::127.0.0.1" })
                Check(OutboundIpDatabase.IsLocal(IPAddress.Parse(value)) && !OutboundIpDatabase.IsPublic(IPAddress.Parse(value)),
                    "Adresse locale : " + value);
            foreach (string value in new[] { "0.0.0.0", "100.127.255.255", "192.0.2.1", "198.19.1.1",
                "198.51.100.2", "203.0.113.1", "224.1.2.3", "255.255.255.255", "::", "ff02::1", "2001:db8::1", "3fff:123::2",
                "64:ff9b::192.0.2.100", "64:ff9b:1::1" })
                Check(!OutboundIpDatabase.IsPublic(IPAddress.Parse(value)) && !OutboundIpDatabase.IsLocal(IPAddress.Parse(value)),
                    "Adresse réservée : " + value);
            foreach (string value in new[] { "8.8.8.8", "100.128.0.1", "172.32.0.3", "2001:4860::1", "::ffff:1.2.3.4",
                "64:ff9b::8.8.8.8" })
                Check(OutboundIpDatabase.IsPublic(IPAddress.Parse(value)), "Adresse publique : " + value);

            string directory = Path.Combine(Path.GetTempPath(), "Toolbox.DbIp-" + Guid.NewGuid().ToString("N"));
            const string countryCsv = "8.8.8.0,8.8.8.3,US\r\n8.8.8.5,8.8.8.5,ZZ\r\n" +
                "10.0.0.0,10.255.255.255,FR\r\n2001:4860::1,2001:4860::ff,DE\r\n";
            const string asnCsv = "8.8.8.1,8.8.8.4,64501,\"Opérateur, \"\"Exemple\"\"\"\n" +
                "2001:4860::ff,2001:4860::100,4200000000,Exemple IPv6";
            byte[] countries = DbIpGzip(countryCsv);
            byte[] networks = DbIpGzip(asnCsv);
            var requests = new List<Uri>();
            var db = new OutboundIpDatabase(directory, (uri, output, token) => {
                requests.Add(uri);
                byte[] source = uri.AbsolutePath.Contains("country") ? countries : networks;
                output.Write(source, 0, source.Length);
            });
            try
            {
                var googleRange = IPAddress.Parse("8.8.8.3");
                Check(db.Lookup(googleRange).Edition == null && !Directory.Exists(directory) && requests.Count == 0,
                    "La consultation sans base reste intégralement locale");
                db.Update(CancellationToken.None);
                var disk = new OutboundIpDatabase(directory);
                var v4 = disk.Lookup(googleRange);
                Check(v4.Edition != null && requests.Count == 2 &&
                    requests[0].AbsoluteUri == "https://download.db-ip.com/free/dbip-country-lite-" + v4.Edition + ".csv.gz" &&
                    requests[1].AbsoluteUri == "https://download.db-ip.com/free/dbip-asn-lite-" + v4.Edition + ".csv.gz",
                    "Deux bases complètes et de même édition chez DB-IP");
                Check(v4.Country == "États-Unis" && v4.Operator.Contains("AS64501") && v4.Operator.Contains("Opérateur, \"Exemple\""),
                    "Pays en français, ASN et nom avec virgule et guillemets");
                Check(disk.Lookup(IPAddress.Parse("::ffff:8.8.8.3")).Operator == v4.Operator, "Adresse IPv4 mappée");
                Check(disk.Lookup(IPAddress.Parse("64:ff9b::8.8.8.3")).Operator == v4.Operator,
                    "Le préfixe NAT64 standard désigne la destination IPv4");
                Check(disk.Lookup(IPAddress.Parse("8.8.8.0")).Operator == null &&
                    disk.Lookup(IPAddress.Parse("8.8.8.4")).Country == null &&
                    disk.Lookup(IPAddress.Parse("8.8.8.5")).Country == null, "Bornes inclusives, trou et pays indéterminé");
                var privateIp = disk.Lookup(IPAddress.Parse("10.0.1.1"));
                Check(privateIp.Country == null && privateIp.Edition == v4.Edition, "Plage locale ignorée même si elle figure dans la base");
                var v6 = disk.Lookup(IPAddress.Parse("2001:4860::ff"));
                Check(v6.Country == "Allemagne" && v6.Operator.Contains("4200000000"), "Bornes IPv6 et ASN sur 32 bits");
                Check(disk.Lookup(IPAddress.Parse("2001:4860::100")).Country == null &&
                    disk.Lookup(IPAddress.Parse("2001:4860::101")).Operator == null, "Fin de plage IPv6");

                countries = DbIpGzip(countryCsv.Replace("US", "FR"));
                byte[] complete = DbIpGzip(asnCsv);
                foreach (byte[] invalid in new[] {
                    new ArraySegment<byte>(complete, 0, complete.Length - 1).ToArray(),
                    DbIpGzip("8.8.8.4,8.8.8.1,1,Bornes inversées\n"),
                    DbIpGzip(asnCsv + "\n2001:4860::100,2001:4860::111,12,Chevauchement\n"),
                    DbIpGzip(asnCsv.Replace("4200000000", "4294967296")),
                    DbIpGzip(asnCsv.Replace("Exemple IPv6", new string('x', 65536))),
                    DbIpGzip(asnCsv.Replace("Exemple IPv6", "\"Nom incomplet")) })
                {
                    networks = invalid;
                    bool rejected = false;
                    try { db.Update(CancellationToken.None); }
                    catch (InvalidDataException) { rejected = true; }
                    Check(rejected && disk.Lookup(googleRange).Country == "États-Unis", "Mise à jour invalide rejetée sans installation partielle");
                }
                networks = complete;
                bool canceled = false;
                try { db.Update(new CancellationToken(true)); }
                catch (OperationCanceledException) { canceled = true; }
                Check(canceled && disk.Lookup(googleRange).Country == "États-Unis", "Annulation conservant la base précédente");
                db.Update(CancellationToken.None);
                Check(disk.Lookup(googleRange).Country == "France", "Remplacement visible pour une instance déjà ouverte");
                Check(Directory.GetFiles(directory).Length == 1, "Seul l’index exploitable reste installé");
                File.WriteAllBytes(Directory.GetFiles(directory)[0], new byte[17]);
                Check(disk.Lookup(googleRange).Edition == null, "Un index local tronqué est signalé indisponible");
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }

        static byte[] DbIpGzip(string text)
        {
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
                {
                    byte[] data = Encoding.UTF8.GetBytes(text);
                    gzip.Write(data, 0, data.Length);
                }
                return output.ToArray();
            }
        }
    }
}
