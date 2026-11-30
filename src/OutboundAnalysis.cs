using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;

namespace AtelierPC
{
    internal sealed class OutboundEvent
    {
        internal DateTime Utc;
        internal string Path, Name, Address, Domain, Protocol;
        internal int Pid, Port;
        internal long Bytes, ProcessStartUtcTicks;
    }

    [DataContract]
    internal sealed class OutboundRow
    {
        [DataMember] public string Program { get; internal set; }
        [DataMember] public string Path { get; internal set; }
        [DataMember] public string Destination { get; internal set; }
        [DataMember] public string Domain { get; internal set; }
        [DataMember] public long Bytes { get; internal set; }
        [DataMember] internal DateTime FirstUtc, LastUtc, KnownSinceUtc;
        [DataMember] internal HashSet<string> Addresses = new HashSet<string>();
        [DataMember] internal HashSet<int> Pids = new HashSet<int>(), Ports = new HashSet<int>();
        [DataMember] internal HashSet<string> Protocols = new HashSet<string>();
        [DataMember] internal string Unusual, Threat;
        [DataMember] internal bool Learning, ReputationChecked;
        internal int Revision;
        public string Sent { get { return Volume(Bytes); } }
        public string Last { get { return LastUtc.ToLocalTime().ToString("HH:mm:ss"); } }
        public string Ip { get { return Addresses.Count == 1 ? Addresses.First() : Addresses.Count + " adresses"; } }
        public string Signal
        {
            get
            {
                if (Threat != null && Unusual != null) return "Destination signalée · Envoi inhabituel";
                if (Threat != null) return "Destination signalée";
                if (Unusual != null) return "Envoi inhabituel";
                return Learning ? "Apprentissage en cours" : "—";
            }
        }

        internal static string Volume(long bytes)
        {
            if (bytes < 1000) return bytes.ToString() + " o";
            if (bytes < 1000000) return (bytes / 1000d).ToString("0.#", SpeedResult.French) + " ko";
            if (bytes < 1000000000) return (bytes / 1000000d).ToString("0.##", SpeedResult.French) + " Mo";
            if (bytes < 1000000000000) return (bytes / 1000000000d).ToString("0.##", SpeedResult.French) + " Go";
            return (bytes / 1000000000000d).ToString("0.##", SpeedResult.French) + " To";
        }
    }

    [DataContract]
    internal sealed class OutboundSample
    {
        [DataMember] internal string Path;
        [DataMember] internal long Bytes;
        [DataMember] internal DateTime EndUtc;
    }

    [DataContract]
    internal sealed class OutboundSession
    {
        [DataMember] internal DateTime StartUtc, EndUtc;
        [DataMember] internal bool Partial;
        [DataMember] internal string Sources;
        [DataMember] internal List<OutboundRow> Rows = new List<OutboundRow>();
        [DataMember] internal List<OutboundSample> Samples = new List<OutboundSample>();
        public override string ToString()
        {
            return StartUtc.ToLocalTime().ToString("dd/MM/yyyy à HH:mm:ss") + " · " + DestinationCount(Rows.Count);
        }

        internal static string DestinationCount(int count) { return count + (count > 1 ? " destinations" : " destination"); }
    }

    internal static class OutboundHost
    {
        internal static string Domain(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string name;
            try { name = new IdnMapping().GetAscii(value.TrimEnd('.')).ToLowerInvariant(); }
            catch (ArgumentException) { return null; }
            return name.Length <= 253 && Uri.CheckHostName(name) == UriHostNameType.Dns ? name : null;
        }
    }

    internal sealed class OutboundAnalysis
    {
        const long Window = TimeSpan.TicksPerMinute * 5;
        readonly Dictionary<string, DateTime> known = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, long> reference = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, OutboundRow> rows = new Dictionary<string, OutboundRow>(StringComparer.OrdinalIgnoreCase);
        // Only destinations eligible for an alert need a rolling total.
        sealed class RollingVolume
        {
            readonly SortedDictionary<long, long> bytesAt = new SortedDictionary<long, long>();
            long total;

            internal long Add(long timestamp, long latest, long bytes)
            {
                long cutoff = latest - Window;
                while (bytesAt.Count != 0)
                {
                    var first = bytesAt.First();
                    if (first.Key > cutoff) break;
                    total -= first.Value;
                    bytesAt.Remove(first.Key);
                }
                if (timestamp <= cutoff) return total;
                long prior;
                bytesAt.TryGetValue(timestamp, out prior);
                bytesAt[timestamp] = prior + bytes;
                return total += bytes;
            }
        }
        readonly Dictionary<OutboundRow, RollingVolume> recent = new Dictionary<OutboundRow, RollingVolume>();
        readonly Dictionary<long, Dictionary<OutboundRow, long>> training = new Dictionary<long, Dictionary<OutboundRow, long>>();
        readonly List<Tuple<long, long>> incomplete = new List<Tuple<long, long>>();
        long lastPrune;
        internal readonly OutboundSession Session;

        internal OutboundAnalysis(DateTime start, IList<OutboundSession> history)
        {
            Session = new OutboundSession { StartUtc = start, EndUtc = start };
            DateTime cutoff = start.AddDays(-30);
            foreach (var old in history)
                foreach (var row in old.Rows.Where(r => !string.IsNullOrEmpty(r.Path)))
                {
                    if (row.LastUtc < cutoff) continue;
                    string key = Key(row.Path, row.Destination);
                    DateTime previous;
                    DateTime first = row.KnownSinceUtc < cutoff ? cutoff : row.KnownSinceUtc;
                    if (!known.TryGetValue(key, out previous) || first < previous) known[key] = first;
                }
            var samples = history.SelectMany(h => h.Samples.Where(s => s.EndUtc >= cutoff)
                .Select(s => new { Sample = s, Session = h.StartUtc }));
            foreach (var group in samples.GroupBy(x => x.Sample.Path, StringComparer.OrdinalIgnoreCase))
            {
                long[] values = group.Select(x => x.Sample.Bytes).OrderBy(n => n).ToArray();
                if (values.Length >= 12 && group.Select(x => x.Session).Distinct().Skip(1).Any())
                    reference[group.Key] = values[(int)Math.Ceiling(values.Length * .9) - 1];
            }
        }

        static string Key(string program, string destination) { return program + "\0" + destination; }

        internal OutboundRow Observe(OutboundEvent item)
        {
            IPAddress ip;
            if (item.Bytes < 0 || !IPAddress.TryParse(item.Address, out ip) || IPAddress.IsLoopback(ip) ||
                item.Utc < Session.StartUtc) return null;
            string address = ip.ToString(), domain = OutboundHost.Domain(item.Domain);
            string destination = domain ?? address;
            string program = string.IsNullOrEmpty(item.Path) ? "#" + item.Pid + "/" + item.ProcessStartUtcTicks : item.Path;
            string key = Key(program, destination);
            long normal = 0;
            bool trained = item.Path != null && reference.TryGetValue(item.Path, out normal);
            OutboundRow row;
            if (!rows.TryGetValue(key, out row))
            {
                DateTime first;
                if (!known.TryGetValue(key, out first)) first = item.Utc;
                row = new OutboundRow { Path = item.Path, Program = item.Name, Destination = destination, Domain = domain,
                    FirstUtc = item.Utc, LastUtc = item.Utc, KnownSinceUtc = first, Learning = !trained };
                rows.Add(key, row);
                Session.Rows.Add(row);
            }
            row.Bytes += item.Bytes;
            if (item.Utc > row.LastUtc) row.LastUtc = item.Utc;
            if (item.Utc < row.FirstUtc) row.FirstUtc = item.Utc;
            row.Addresses.Add(address);
            row.Ports.Add(item.Port);
            row.Pids.Add(item.Pid);
            row.Protocols.Add(item.Protocol);
            row.Revision++;
            if (item.Bytes == 0 || string.IsNullOrEmpty(item.Path)) return row;

            if (item.Utc.Ticks - lastPrune >= Window)
            {
                foreach (var old in recent.Keys.Where(r => item.Utc.Ticks - r.LastUtc.Ticks >= Window).ToArray()) recent.Remove(old);
                lastPrune = item.Utc.Ticks;
            }
            long bucket = (item.Utc - Session.StartUtc).Ticks / Window;
            Dictionary<OutboundRow, long> totals;
            if (!training.TryGetValue(bucket, out totals)) training[bucket] = totals = new Dictionary<OutboundRow, long>();
            long bytes;
            totals.TryGetValue(row, out bytes);
            totals[row] = bytes + item.Bytes;
            if (trained && row.Unusual == null && item.Utc < row.KnownSinceUtc.AddDays(1))
                CheckWindow(row, item, normal);
            return row;
        }

        void CheckWindow(OutboundRow row, OutboundEvent item, long normal)
        {
            RollingVolume window;
            if (!recent.TryGetValue(row, out window)) recent[row] = window = new RollingVolume();
            long observed = window.Add(item.Utc.Ticks, row.LastUtc.Ticks, item.Bytes);
            if (observed >= 10000000 && observed / 3 >= normal)
            {
                row.Unusual = OutboundRow.Volume(observed) + " en cinq minutes vers " +
                    (row.Domain == null ? "une nouvelle adresse IP" : "un nouveau domaine associé par DNS") +
                    ". Référence de ce programme sur cinq minutes : " + OutboundRow.Volume(normal) + ".";
                recent.Remove(row);
            }
        }

        internal void Partial(DateTime from, DateTime through)
        {
            Session.Partial = true;
            long first = Math.Max(0, (from - Session.StartUtc).Ticks) / Window;
            long last = Math.Max(0, (through - Session.StartUtc).Ticks) / Window;
            incomplete.Add(Tuple.Create(first, Math.Max(first, last)));
        }

        internal OutboundSession Finish(DateTime end)
        {
            Session.EndUtc = end < Session.StartUtc ? Session.StartUtc : end;
            Session.Samples.Clear();
            foreach (var bucket in training)
            {
                DateTime boundary = Session.StartUtc.AddTicks((bucket.Key + 1) * Window);
                if (boundary > Session.EndUtc || incomplete.Any(r => r.Item1 <= bucket.Key && bucket.Key <= r.Item2)) continue;
                foreach (var program in bucket.Value.GroupBy(entry => entry.Key.Path, StringComparer.OrdinalIgnoreCase))
                    Session.Samples.Add(new OutboundSample { Path = program.Key, EndUtc = boundary, Bytes = program.Max(x => x.Value) });
            }
            return Session;
        }
    }
}
