using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace AtelierPC
{
    internal sealed class OutboundPacketInfo
    {
        internal int Pid, Port, LocalPort, Opcode;
        internal long Bytes;
        internal string Address, LocalAddress, Protocol;

        internal static bool Supports(bool tcp, int opcode)
        {
            return opcode == 10 || opcode == 26 || (tcp && (opcode == 12 || opcode == 28 || opcode == 13 || opcode == 29));
        }

        internal static string Canonical(IPAddress ip)
        {
            return (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
        }

        internal static OutboundPacketInfo Decode(bool tcp, int opcode, byte[] payload)
        {
            if (!Supports(tcp, opcode)) return null;
            int width = opcode >= 26 ? 16 : 4;
            int ports = 8 + width * 2;
            if (payload == null || payload.Length < ports + 4) return null;
            int pid = BitConverter.ToInt32(payload, 0);
            if (pid <= 0) return null;
            var bytes = new byte[width];
            Array.Copy(payload, 8, bytes, 0, width);
            var ip = new IPAddress(bytes);
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return null;
            Array.Copy(payload, 8 + width, bytes, 0, width);
            return new OutboundPacketInfo {
                Pid = pid, Protocol = tcp ? "TCP" : "UDP", Opcode = opcode, Address = ip.ToString(),
                LocalAddress = Canonical(new IPAddress(bytes)), Port = payload[ports] * 256 + payload[ports + 1],
                LocalPort = payload[ports + 2] * 256 + payload[ports + 3],
                Bytes = opcode == 10 || opcode == 26 ? BitConverter.ToUInt32(payload, 4) : 0
            };
        }
    }

    internal sealed class OutboundNames
    {
        static readonly TimeSpan Recent = TimeSpan.FromMinutes(2);
        readonly int capacity;
        internal OutboundNames(int capacity = 32768) { this.capacity = capacity; }
        // Only the two most recent distinct names are needed to prove ambiguity.
        sealed class Answer
        {
            internal string LastName;
            internal DateTime Last, Other;
        }
        sealed class Flow
        {
            internal string Domain;
            internal DateTime Start, Last;
            internal bool Udp;
        }
        readonly Dictionary<string, Answer> answers = new Dictionary<string, Answer>();
        readonly Dictionary<string, Flow> flows = new Dictionary<string, Flow>();
        DateTime suppressAnswersUntil, udpUncertainUntil, nextSweep, nextAnswerSweep;

        internal void Lost(DateTime utc)
        {
            answers.Clear();
            flows.Clear();
            suppressAnswersUntil = utc.Add(Recent);
        }

        internal static bool ReadDns(byte[] data, out string name, out string results)
        {
            name = results = null;
            // Microsoft-Windows-DNS-Client, QueryCompleted (3008), manifest version 0.
            int end = UnicodeEnd(data, 0);
            int fields = end + 2;
            if (end < 2 || fields + 18 > data.Length) return false;
            uint type = BitConverter.ToUInt32(data, fields);
            if ((type != 1 && type != 28 && type != 255) || BitConverter.ToUInt32(data, fields + 12) != 0) return false;
            int start = fields + 16;
            int last = UnicodeEnd(data, start);
            if (last <= start) return false;
            name = Encoding.Unicode.GetString(data, 0, end);
            results = Encoding.Unicode.GetString(data, start, last - start);
            return true;
        }

        static int UnicodeEnd(byte[] data, int start)
        {
            for (int i = start; i + 1 < data.Length; i += 2)
                if (data[i] == 0 && data[i + 1] == 0) return i;
            return -1;
        }

        static string Instance(int pid, long start)
        {
            return pid.ToString(CultureInfo.InvariantCulture) + "/" + start.ToString(CultureInfo.InvariantCulture) + "/";
        }

        internal void Resolve(int pid, long start, DateTime utc, string name, string results)
        {
            if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(results)) return;
            name = OutboundHost.Domain(name.Trim());
            if (name == null) return;
            string prefix = Instance(pid, start);
            foreach (string part in results.Split(';'))
            {
                string text = part.Trim();
                IPAddress ip;
                if ((!text.Contains(":") && text.Count(c => c == '.') != 3) || !IPAddress.TryParse(text, out ip)) continue;
                string key = prefix + OutboundPacketInfo.Canonical(ip);
                Answer answer;
                if (!answers.TryGetValue(key, out answer))
                {
                    if (answers.Count >= capacity)
                    {
                        if (utc >= nextAnswerSweep)
                        {
                            nextAnswerSweep = utc.AddSeconds(30);
                            foreach (var old in answers.Where(p => utc - p.Value.Last > Recent).Select(p => p.Key).ToArray()) answers.Remove(old);
                        }
                        if (answers.Count >= capacity)
                        {
                            answers.Clear();
                            suppressAnswersUntil = utc.Add(Recent);
                            // New conflicting answers could not be retained for these UDP tuples.
                            foreach (var flow in flows.Values) if (flow.Udp) flow.Domain = null;
                        }
                    }
                    answers[key] = answer = new Answer();
                }
                if (utc < answer.Last) continue;
                if (name != answer.LastName) answer.Other = answer.Last;
                answer.LastName = name;
                answer.Last = utc;
            }
        }

        internal string ForFlow(OutboundPacketInfo packet, long start, DateTime utc)
        {
            string prefix = Instance(packet.Pid, start) + packet.Address;
            string key = prefix + "/" + packet.Protocol + "/" + packet.LocalAddress + "/" + packet.LocalPort + "/" + packet.Port;
            Flow flow;
            flows.TryGetValue(key, out flow);
            if (flow != null && flow.Start > utc) return null;
            if (packet.Opcode == 13 || packet.Opcode == 29) { flows.Remove(key); return null; }
            bool udp = packet.Protocol == "UDP";
            bool connect = packet.Opcode == 12 || packet.Opcode == 28;
            Answer answer;
            answers.TryGetValue(prefix, out answer);
            if (flow != null && !connect && (!udp || utc - flow.Last <= Recent))
            {
                if (udp && flow.Domain != null && answer != null && answer.Last <= utc &&
                    (answer.Other >= flow.Start || (answer.Last >= flow.Start && answer.LastName != flow.Domain))) flow.Domain = null;
                if (utc > flow.Last) flow.Last = utc;
                return flow.Domain;
            }
            if (!udp && !connect) return null;
            string name = answer != null && utc > suppressAnswersUntil &&
                answer.Last <= utc && utc - answer.Last <= Recent && utc - answer.Other > Recent ? answer.LastName : null;
            if (flows.Count >= capacity && flow == null)
            {
                if (utc >= nextSweep)
                {
                    nextSweep = utc.AddSeconds(30);
                    foreach (var old in flows.Where(p => utc - p.Value.Last > (p.Value.Udp ? Recent : TimeSpan.FromDays(1)))
                        .Select(p => p.Key).ToArray()) flows.Remove(old);
                }
                if (flows.Count >= capacity)
                {
                    if (udp) udpUncertainUntil = utc.Add(Recent);
                    return null;
                }
            }
            if (udp && utc < udpUncertainUntil) name = null;
            flows[key] = new Flow { Domain = name, Start = utc, Last = utc, Udp = udp };
            return name;
        }
    }
}
