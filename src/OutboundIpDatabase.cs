using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Threading;

namespace AtelierPC
{
    internal sealed class OutboundIpInfo
    {
        internal string Country { get; set; }
        internal string Operator { get; set; }
        internal string Edition { get; set; }
    }

    internal sealed class OutboundIpDatabase
    {
        // Header: signature/version, year, month, 4 counts, string pool length (8 little-endian Int32).
        // Four sorted tables: country v4/v6, then ASN v4/v6. Each record stores both inclusive
        // endpoints in network order and a 32-bit offset into the shared UTF-8 string pool.
        internal const int Signature = 0x31495044, HeaderSize = 32, MaxRows = 5000000;
        internal const int MaxPool = 32 * 1024 * 1024, MaxString = 8192;
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        readonly string directory, indexPath;
        readonly Action<Uri, Stream, CancellationToken> download;

        internal OutboundIpDatabase(string directory) : this(directory, Download) { }

        internal OutboundIpDatabase(string directory, Action<Uri, Stream, CancellationToken> download)
        {
            this.directory = directory;
            indexPath = Path.Combine(directory, "dbip-lite.idx");
            this.download = download;
        }

        internal OutboundIpInfo Lookup(IPAddress ip)
        {
            try
            {
                using (var file = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new BinaryReader(file, Utf8))
                {
                    if (reader.ReadInt32() != Signature) return new OutboundIpInfo();
                    int year = reader.ReadInt32(), month = reader.ReadInt32();
                    if (year < 2000 || year > 9999 || month < 1 || month > 12) return new OutboundIpInfo();
                    var counts = new int[4];
                    var offsets = new long[4];
                    long pool = HeaderSize;
                    for (int i = 0; i < counts.Length; i++)
                    {
                        counts[i] = reader.ReadInt32();
                        if (counts[i] <= 0 || counts[i] > MaxRows) return new OutboundIpInfo();
                        offsets[i] = pool;
                        pool += (long)counts[i] * ((i % 2 == 0) ? 12 : 36);
                    }
                    int length = reader.ReadInt32();
                    if (length <= 0 || length > MaxPool || pool + length != file.Length) return new OutboundIpInfo();
                    var info = new OutboundIpInfo { Edition = new DateTime(year, month, 1).ToString("yyyy-MM", CultureInfo.InvariantCulture) };
                    if (!IsPublic(ip)) return info;
                    byte[] address = Normalize(ip).GetAddressBytes();
                    int family = address.Length == 4 ? 0 : 1;
                    string code = Find(reader, offsets[family], counts[family], pool, address);
                    info.Country = OutboundIpCountries.Name(code);
                    info.Operator = Find(reader, offsets[family + 2], counts[family + 2], pool, address);
                    return info;
                }
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                    ex is SecurityException || ex is DecoderFallbackException)) throw;
                return new OutboundIpInfo();
            }
        }

        static string Find(BinaryReader reader, long offset, int count, long pool, byte[] address)
        {
            int low = 0, high = count - 1, size = address.Length;
            while (low <= high)
            {
                int mid = low + (high - low) / 2;
                reader.BaseStream.Position = offset + (long)mid * (size * 2 + 4);
                byte[] first = reader.ReadBytes(size), last = reader.ReadBytes(size);
                if (Compare(address, first) < 0) high = mid - 1;
                else if (Compare(address, last) > 0) low = mid + 1;
                else
                {
                    int relative = reader.ReadInt32();
                    if (relative == -1) return null;
                    if (relative < 0 || pool + relative + 2 > reader.BaseStream.Length) throw new InvalidDataException();
                    reader.BaseStream.Position = pool + relative;
                    int bytes = reader.ReadUInt16();
                    if (bytes > MaxString || bytes > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException();
                    return Utf8.GetString(reader.ReadBytes(bytes));
                }
            }
            return null;
        }

        internal static int Compare(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) throw new InvalidDataException("Familles d’adresses incompatibles.");
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return a[i] - b[i];
            return 0;
        }

        internal static IPAddress Normalize(IPAddress ip)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetworkV6) return ip;
            // RFC 6052 §3.1 restricts the well-known NAT64 prefix to global IPv4 destinations.
            if (ip.IsIPv4MappedToIPv6 || Matches(Nat64, ip.GetAddressBytes())) return ip.MapToIPv4();
            return ip;
        }

        // IANA special-purpose registries. Public exceptions to broader reservations are listed separately.
        static readonly IpPrefix[] Nat64 = Prefixes("64:ff9b::/96");
        static readonly IpPrefix[] Local = Prefixes("10.0.0.0/8 127.0.0.0/8 169.254.0.0/16 172.16.0.0/12 192.168.0.0/16 ::1/128 fc00::/7 fe80::/10");
        static readonly IpPrefix[] Special = Prefixes("0.0.0.0/8 100.64.0.0/10 192.0.0.0/24 192.0.2.0/24 192.88.99.0/24 " +
            "198.18.0.0/15 198.51.100.0/24 203.0.113.0/24 224.0.0.0/3 2001::/23 2001:db8::/32 2002::/16 3fff::/20");
        static readonly IpPrefix[] PublicExceptions = Prefixes("192.0.0.9/32 192.0.0.10/32 2001:1::1/128 2001:1::2/128 " +
            "2001:1::3/128 2001:3::/32 2001:4:112::/48 2001:20::/28 2001:30::/28");

        internal static bool IsLocal(IPAddress ip)
        {
            return ip != null && Matches(Local, Normalize(ip).GetAddressBytes());
        }

        internal static bool IsPublic(IPAddress ip)
        {
            if (ip == null) return false;
            byte[] address = Normalize(ip).GetAddressBytes();
            if (Matches(PublicExceptions, address)) return true;
            if (address.Length == 16 && (address[0] & 0xe0) != 0x20) return false;
            return !Matches(Local, address) && !Matches(Special, address);
        }

        sealed class IpPrefix { internal byte[] Address; internal int FullBytes, Mask; }
        static IpPrefix[] Prefixes(string ranges)
        {
            return Array.ConvertAll(ranges.Split(' '), value => {
                string[] parts = value.Split('/');
                int bits = int.Parse(parts[1], CultureInfo.InvariantCulture);
                return new IpPrefix { Address = IPAddress.Parse(parts[0]).GetAddressBytes(), FullBytes = bits / 8,
                    Mask = bits % 8 == 0 ? 0 : (0xff << (8 - bits % 8)) & 0xff };
            });
        }

        static bool Matches(IpPrefix[] prefixes, byte[] address)
        {
            foreach (var prefix in prefixes)
            {
                if (address.Length != prefix.Address.Length) continue;
                int i = 0;
                while (i < prefix.FullBytes && address[i] == prefix.Address[i]) i++;
                if (i == prefix.FullBytes && (prefix.Mask == 0 || (address[i] & prefix.Mask) == prefix.Address[i])) return true;
            }
            return false;
        }

        internal void Update(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.CreateDirectory(directory);
                using (new FileStream(Path.Combine(directory, "dbip-update.lock"), FileMode.OpenOrCreate,
                    FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
                {
                    var month = DateTime.UtcNow;
                    try { Install(month, token); }
                    catch (WebException ex)
                    {
                        var response = ex.Response as HttpWebResponse;
                        if (response == null || response.StatusCode != HttpStatusCode.NotFound) throw;
                        response.Close();
                        Install(month.AddMonths(-1), token);
                    }
                }
            }
            catch (Exception ex)
            {
                token.ThrowIfCancellationRequested();
                if (ex is WebException)
                {
                    if (((WebException)ex).Response != null) ((WebException)ex).Response.Close();
                    throw new IOException("Les fichiers DB-IP Lite sont inaccessibles. Vérifiez la connexion Internet puis réessayez.", ex);
                }
                if (ex is InvalidDataException || ex is DecoderFallbackException || ex is EndOfStreamException)
                    throw new InvalidDataException("Le fichier DB-IP Lite est incomplet ou invalide. Relancez la mise à jour.", ex);
                if (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
                    throw new IOException("Impossible d’enregistrer la base DB-IP Lite. Vérifiez l’espace disponible, les droits du dossier et les autres mises à jour en cours.", ex);
                throw;
            }
        }

        void Install(DateTime month, CancellationToken token)
        {
            string temporary = Path.Combine(directory, "dbip-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
                using (var index = new OutboundIpImport(output))
                {
                    for (int i = 0; i < 2; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        string source = i == 0 ? "country" : "asn";
                        string edition = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                        var uri = new Uri("https://download.db-ip.com/free/dbip-" + source + "-lite-" + edition + ".csv.gz");
                        using (var archive = new FileStream(temporary + ".gz", FileMode.CreateNew, FileAccess.ReadWrite,
                            FileShare.None, 65536, FileOptions.DeleteOnClose))
                        {
                            download(uri, archive, token);
                            index.Import(archive, i, token);
                        }
                    }
                    index.Finish(month);
                    output.Flush(true);
                }
                token.ThrowIfCancellationRequested();
                if (File.Exists(indexPath)) File.Replace(temporary, indexPath, null);
                else File.Move(temporary, indexPath);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        static void Download(Uri uri, Stream output, CancellationToken token)
        {
            const int maxDownload = 128 * 1024 * 1024;
            var request = InternetSpeedTest.CreateRequest(uri);
            request.Timeout = request.ReadWriteTimeout = 30000;
            using (token.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > maxDownload) throw new InvalidDataException();
                using (var body = response.GetResponseStream())
                {
                    var buffer = new byte[65536];
                    int count;
                    while ((count = body.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (output.Length + count > maxDownload) throw new InvalidDataException();
                        output.Write(buffer, 0, count);
                    }
                    if (response.ContentLength >= 0 && response.ContentLength != output.Length) throw new EndOfStreamException();
                }
            }
        }
    }
}
