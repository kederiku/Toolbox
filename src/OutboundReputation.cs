using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AtelierPC
{
    internal sealed class OutboundReputation
    {
        const int MaxBytes = 64 * 1024 * 1024;
        sealed class Prefix
        {
            internal Prefix Zero, One;
            internal string Range;

            internal void Add(byte[] address, int length, string range)
            {
                var node = this;
                for (int bit = 0; bit < length; bit++)
                {
                    if (OneBit(address, bit)) node = node.One ?? (node.One = new Prefix());
                    else node = node.Zero ?? (node.Zero = new Prefix());
                }
                node.Range = range;
            }

            internal string Find(byte[] address)
            {
                var node = this;
                string match = node.Range;
                for (int bit = 0; bit < address.Length * 8; bit++)
                {
                    node = OneBit(address, bit) ? node.One : node.Zero;
                    if (node == null) break;
                    if (node.Range != null) match = node.Range;
                }
                return match;
            }

            static bool OneBit(byte[] bytes, int bit) { return (bytes[bit / 8] & (128 >> (bit % 8))) != 0; }
        }

        internal sealed class ListData
        {
            internal string Name;
            internal DateTime Retrieved;
            internal DateTime? Published;
            internal TimeSpan Lifetime;
            internal HashSet<string> Domains;
            readonly Prefix ranges = new Prefix();

            internal void AddRange(byte[] address, int bits, string range) { ranges.Add(address, bits, range); }
            internal string FindRange(byte[] address) { return ranges.Find(address); }
            internal string Stamp(DateTime now)
            {
                string age = now - Retrieved >= Lifetime ? "cache ancien, " : "";
                string date = Published.HasValue ? "publiée le " + Published.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm")
                    : "récupérée le " + Retrieved.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
                return Name + " · " + age + date;
            }
        }

        internal sealed class Snapshot
        {
            readonly ListData[] data;
            readonly DateTime now;
            internal string Status { get; private set; }
            internal Snapshot(ListData[] lists, DateTime date)
            {
                data = (ListData[])lists.Clone();
                now = date;
                Status = string.Join("  |  ", data.Select((list, i) => list == null ? Names[i] + " indisponible" : list.Stamp(now)));
            }

            internal string Match(OutboundRow row)
            {
                var reasons = new List<string>();
                if (data[0] != null && !string.IsNullOrEmpty(row.Domain))
                {
                    string suffix = row.Domain;
                    while (true)
                    {
                        if (data[0].Domains.Contains(suffix))
                        {
                            reasons.Add(data[0].Stamp(now) + " · domaine associé par DNS correspondant à " + suffix);
                            break;
                        }
                        int dot = suffix.IndexOf('.');
                        if (dot < 0) break;
                        suffix = suffix.Substring(dot + 1);
                    }
                }
                foreach (string value in row.Addresses)
                {
                    IPAddress ip;
                    if (!IPAddress.TryParse(value, out ip)) continue;
                    byte[] address = ip.GetAddressBytes();
                    var list = data[address.Length == 4 ? 1 : 2];
                    if (list == null) continue;
                    string range = list.FindRange(address);
                    if (range != null) reasons.Add(list.Stamp(now) + " · " + value + " dans la plage " + range);
                }
                return reasons.Count == 0 ? null : string.Join(Environment.NewLine, reasons);
            }

            internal void Evaluate(OutboundRow row)
            {
                row.Threat = Match(row);
                row.ReputationChecked = (row.Domain != null && data[0] != null) ||
                    row.Addresses.Any(ip => data[ip.IndexOf(':') < 0 ? 1 : 2] != null);
                row.Revision++;
            }
        }

        static readonly string[] Names = { "CERT Polska", "Spamhaus DROP IPv4", "Spamhaus DROP IPv6" };
        internal static string UncheckedStatus { get { return string.Join("  |  ", Names.Select(n => n + " non consultée")); } }
        static readonly string[] Files = { "cert-polska.txt", "spamhaus-v4.json", "spamhaus-v6.json" };
        static readonly Uri[] Urls = { new Uri("https://hole.cert.pl/domains/v2/domains.txt"),
            new Uri("https://www.spamhaus.org/drop/drop_v4.json"), new Uri("https://www.spamhaus.org/drop/drop_v6.json") };
        readonly ListData[] data = new ListData[3];
        readonly DateTime[] lastAttempt = new DateTime[3];
        readonly string directory;
        readonly Func<Uri, CancellationToken, string> download;
        bool loaded;

        internal OutboundReputation(string directory, Func<Uri, CancellationToken, string> download = null)
        {
            this.directory = directory;
            this.download = download ?? Download;
        }

        static TimeSpan Lifetime(int i) { return i == 0 ? TimeSpan.FromMinutes(5) : TimeSpan.FromDays(1); }

        internal Snapshot Cached(DateTime now)
        {
            if (!loaded)
            {
                for (int i = 0; i < Files.Length; i++)
                {
                    var file = new FileInfo(Path.Combine(directory, Files[i]));
                    try
                    {
                        if (file.Exists && file.Length <= MaxBytes)
                            data[i] = Parse(i, File.ReadAllText(file.FullName), file.LastWriteTimeUtc);
                    }
                    catch (Exception ex) { if (!SourceError(ex)) throw; }
                }
                loaded = true;
            }
            return new Snapshot(data, now);
        }

        internal Snapshot Refresh(DateTime now, CancellationToken token, Action<Snapshot> publish = null)
        {
            if (!loaded) Cached(now);
            for (int i = 0; i < Files.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if ((data[i] != null && now - data[i].Retrieved < Lifetime(i)) || now - lastAttempt[i] < Lifetime(i)) continue;
                lastAttempt[i] = now;
                try
                {
                    string raw = download(Urls[i], token);
                    var parsed = Parse(i, raw, now);
                    token.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(directory);
                    string target = Path.Combine(directory, Files[i]);
                    string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(temporary, raw, new UTF8Encoding(false));
                        File.SetLastWriteTimeUtc(temporary, now);
                        if (File.Exists(target)) File.Replace(temporary, target, null);
                        else File.Move(temporary, target);
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                    data[i] = parsed;
                    if (publish != null) publish(new Snapshot(data, now));
                }
                catch (Exception ex)
                {
                    token.ThrowIfCancellationRequested();
                    if (!SourceError(ex)) throw;
                }
            }
            return new Snapshot(data, now);
        }

        static bool SourceError(Exception ex)
        {
            return OutboundHistory.IsStorageError(ex) || ex is WebException || ex is FormatException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is DecoderFallbackException;
        }

        static ListData Parse(int i, string raw, DateTime date)
        {
            var list = new ListData { Name = Names[i], Retrieved = date, Lifetime = Lifetime(i) };
            if (i == 0) list.Domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var json = new JavaScriptSerializer();
            int count = 0;
            bool metadata = false;
            using (var input = new StringReader(raw))
            {
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0) continue;
                    if (i == 0)
                    {
                        string name = OutboundHost.Domain(line);
                        if (name == null || name.IndexOf('.') < 0) throw new InvalidDataException();
                        list.Domains.Add(name);
                    }
                    else
                    {
                        var entry = json.Deserialize<Dictionary<string, object>>(line);
                        object value;
                        if (entry == null || metadata) throw new InvalidDataException();
                        if (entry.TryGetValue("type", out value) && Equals(value, "metadata"))
                        {
                            long seconds;
                            metadata = entry.TryGetValue("timestamp", out value) && entry.ContainsKey("copyright");
                            if (!metadata) throw new InvalidDataException();
                            if (!long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.None,
                                CultureInfo.InvariantCulture, out seconds) || seconds > 253402300799L) throw new InvalidDataException();
                            list.Published = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);
                            continue;
                        }
                        if (!entry.TryGetValue("cidr", out value) || !(value is string)) throw new InvalidDataException();
                        string range = (string)value;
                        string[] parts = range.Split('/');
                        IPAddress address;
                        int bits;
                        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out address) ||
                            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out bits)) throw new InvalidDataException();
                        byte[] bytes = address.GetAddressBytes();
                        if (bytes.Length != (i == 1 ? 4 : 16) || bits < 1 || bits > bytes.Length * 8) throw new InvalidDataException();
                        list.AddRange(bytes, bits, range);
                    }
                    count++;
                }
            }
            if (count == 0 || (i != 0 && !metadata)) throw new InvalidDataException();
            return list;
        }

        static string Download(Uri uri, CancellationToken token)
        {
            var request = InternetSpeedTest.CreateRequest(uri);
            request.Timeout = request.ReadWriteTimeout = 15000;
            using (token.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > MaxBytes) throw new InvalidDataException();
                using (var stream = response.GetResponseStream())
                using (var body = new MemoryStream())
                {
                    var buffer = new byte[16384];
                    int count;
                    while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (body.Length + count > MaxBytes) throw new InvalidDataException();
                        body.Write(buffer, 0, count);
                    }
                    if (response.ContentLength >= 0 && body.Length != response.ContentLength) throw new EndOfStreamException();
                    body.Position = 0;
                    using (var reader = new StreamReader(body, new UTF8Encoding(false, true), true))
                        return reader.ReadToEnd();
                }
            }
        }
    }
}
