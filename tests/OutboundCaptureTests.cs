using System;
using System.Diagnostics;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;

namespace AtelierPC
{
    internal static partial class Tests
    {
        static byte[] OutboundPacket(string destination, int size)
        {
            byte[] address = IPAddress.Parse(destination).GetAddressBytes();
            byte[] packet = new byte[8 + address.Length * 2 + 4];
            BitConverter.GetBytes(2456).CopyTo(packet, 0);
            BitConverter.GetBytes(size).CopyTo(packet, 4);
            address.CopyTo(packet, 8);
            packet[packet.Length - 4] = 1;
            packet[packet.Length - 3] = 187;
            packet[packet.Length - 2] = 0xc3;
            packet[packet.Length - 1] = 0x50;
            return packet;
        }

        static void CheckOutboundCapture()
        {
            var v4 = OutboundPacket("192.0.2.27", 12000);
            var v6 = OutboundPacket("2001:db8::123", 9000);
            foreach (bool tcp in new[] { false, true })
            {
                var send = OutboundPacketInfo.Decode(tcp, 10, v4);
                Check(send != null && send.Pid == 2456 && send.Bytes == 12000 && send.Port == 443 &&
                    send.Address == "192.0.2.27" && send.LocalPort == 50000, "Envoi IPv4 attribué au PID du paquet ETW");
                send = OutboundPacketInfo.Decode(tcp, 26, v6);
                Check(send != null && send.Bytes == 9000 && send.Address == "2001:db8::123", "Envoi IPv6");
                Check(OutboundPacketInfo.Decode(tcp, 11, v4) == null && OutboundPacketInfo.Decode(tcp, 27, v6) == null,
                    "Réception exclue");
            }
            Check(OutboundPacketInfo.Decode(true, 12, v4).Bytes == 0 && OutboundPacketInfo.Decode(true, 28, v6).Bytes == 0,
                "Connexion TCP brève avec zéro octet envoyé");
            Check(OutboundPacketInfo.Decode(false, 12, v4) == null && OutboundPacketInfo.Decode(true, 14, v4) == null &&
                OutboundPacketInfo.Decode(true, 30, v6) == null && OutboundPacketInfo.Decode(true, 15, v4) == null,
                "Acceptation, retransmission et opcode UDP inattendu exclus");
            foreach (string loop in new[] { "127.1.2.3", "::1", "::ffff:127.0.0.1" })
                Check(OutboundPacketInfo.Decode(true, loop.Contains(":") ? 26 : 10, OutboundPacket(loop, 1)) == null, "Bouclage exclu");
            Check(OutboundPacketInfo.Decode(true, 10, new byte[12]) == null, "Charge utile tronquée ignorée");

            var names = new OutboundNames();
            DateTime now = DateTime.UtcNow;
            var flow = OutboundPacketInfo.Decode(true, 12, v4);
            var data = OutboundPacketInfo.Decode(true, 10, v4);
            names.Resolve(2456, 100, now, "a.example", "192.0.2.27;::ffff:192.0.2.28;");
            Check(names.ForFlow(data, 100, now) == null, "Connexion TCP déjà établie avant la capture");
            Check(names.ForFlow(flow, 200, now) == null, "DNS du PID réutilisé ignoré");
            Check(names.ForFlow(flow, 100, now.AddSeconds(-1)) == null, "Résolution ultérieure ignorée");
            flow.Pid++;
            Check(names.ForFlow(flow, 100, now) == null, "Résolution d'un autre processus ignorée");
            flow.Pid--;
            Check(names.ForFlow(flow, 100, now) == "a.example", "Domaine unique associé à la connexion");
            names.Resolve(2456, 100, now.AddSeconds(1), "b.example", "192.0.2.27");
            Check(names.ForFlow(data, 100, now.AddMinutes(10)) == "a.example", "Domaine conservé pendant le flux TCP");
            Check(names.ForFlow(flow, 100, now.AddSeconds(2)) == null, "Adresse commune à deux noms");
            Check(names.ForFlow(flow, 100, now.AddMinutes(10)) == null, "Résolution périmée");
            var limited = new OutboundNames(2);
            var datagram = OutboundPacketInfo.Decode(false, 10, v4);
            limited.Resolve(datagram.Pid, 100, now, "a.example", datagram.Address);
            Check(limited.ForFlow(datagram, 100, now) == "a.example", "Association UDP initiale");
            datagram.LocalPort++;
            limited.ForFlow(datagram, 100, now);
            datagram.LocalPort++;
            Check(limited.ForFlow(datagram, 100, now) == null, "Saturation des flux UDP");
            limited.Resolve(datagram.Pid, 100, now.AddMinutes(3), "b.example", datagram.Address);
            Check(limited.ForFlow(datagram, 100, now.AddMinutes(3)) == "b.example",
                "Les flux UDP expirés libèrent les places et l’incertitude se termine");
            limited.Resolve(datagram.Pid, 100, now.AddMinutes(3).AddSeconds(1), "c.example", datagram.Address);
            Check(limited.ForFlow(datagram, 100, now.AddMinutes(3).AddSeconds(2)) == null,
                "Un tuple UDP réutilisé après une résolution concurrente perd son attribution");
            var losses = new OutboundLosses(now);
            DateTime from, until;
            losses.Stats(0, now.AddMinutes(8));
            losses.Stats(1, now.AddMinutes(8).AddSeconds(3));
            Check(losses.Take(out from, out until) && from == now.AddMinutes(8).AddSeconds(-2) &&
                until == now.AddMinutes(8).AddSeconds(3), "Perte bornée par le dernier contrôle et le délai des tampons");
            losses.Stats(1, now.AddMinutes(9));
            Check(!losses.Take(out from, out until), "Compteur ETW inchangé");
            losses.Marker(now.AddMinutes(4), now.AddMinutes(10));
            Check(losses.Take(out from, out until) && from == now.AddMinutes(4).AddSeconds(-2), "Marqueur ETW livré en retard");
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, Encoding.Unicode))
            {
                writer.Write(Encoding.Unicode.GetBytes("resolu.example\0"));
                writer.Write((uint)1);
                writer.Write((ulong)0x40000000);
                writer.Write((uint)0);
                writer.Write(Encoding.Unicode.GetBytes("type: 5 alias.example;::ffff:192.0.2.27;\0"));
                string query, result;
                var payload = buffer.ToArray();
                Check(OutboundNames.ReadDns(payload, out query, out result) && query == "resolu.example", "Décodage de QueryCompleted v0");
                var dns = new OutboundNames();
                dns.Resolve(2456, 100, now, query, result);
                Check(dns.ForFlow(flow, 100, now) == "resolu.example", "Résultat DNS avec CNAME et IPv4 mappée");
                payload[Encoding.Unicode.GetByteCount("resolu.example\0") + 12] = 3;
                Check(!OutboundNames.ReadDns(payload, out query, out result), "Échec DNS exclu");
                dns.Lost(now);
                Check(dns.ForFlow(data, 100, now) == null, "Une perte ETW invalide l’association DNS");
                dns.Resolve(2456, 100, now.AddSeconds(90), "avant.example", flow.Address);
                dns.Resolve(2456, 100, now.AddSeconds(130), "apres.example", flow.Address);
                Check(dns.ForFlow(flow, 100, now.AddSeconds(130)) == null,
                    "Les résolutions observées pendant l’incertitude continuent à compter après sa fin");
            }

            int width = IntPtr.Size;
            Check(Marshal.OffsetOf(typeof(OutboundTraceNative.Log), "Record").ToInt32() == (width == 8 ? 424 : 400) &&
                Marshal.OffsetOf(typeof(OutboundTraceNative.Record), "Data").ToInt32() == (width == 8 ? 96 : 92),
                "Emplacement des pointeurs natifs du consommateur ETW");

            using (var identity = WindowsIdentity.GetCurrent())
            using (var self = Process.GetCurrentProcess())
            using (var owner = OutboundProcessIdentity.Read(self.Id))
            {
                string sid = identity.User.Value;
                Check(owner != null && owner.Sid == sid && !String.IsNullOrEmpty(owner.Path), "Propriétaire lu depuis le jeton du processus");
                Check(owner.Covers(DateTime.UtcNow) && !owner.Covers(self.StartTime.ToUniversalTime().AddSeconds(-1)),
                    "Événement antérieur à la création du processus exclu");
                Check(OutboundProcessIdentity.Allowed(sid, sid) && OutboundProcessIdentity.Allowed("S-1-5-18", sid) &&
                    OutboundProcessIdentity.Allowed("S-1-5-19", sid) && OutboundProcessIdentity.Allowed("S-1-5-20", sid) &&
                    !OutboundProcessIdentity.Allowed("S-1-5-21-99-99-99-99", sid) && !OutboundProcessIdentity.Allowed(null, sid),
                    "Périmètre du compte et des services intégrés");
                CheckOutboundParent(self, owner, 1, false);
                CheckOutboundParent(self, owner, owner.Start, true);
            }
            Check(OutboundCapture.Worker(new[] { OutboundCapture.Command, "1", "..\\invalid" }) != 0, "Commande de collecteur mal formée refusée");
            bool started = false;
            try { OutboundCapture.Run(delegate { started = true; }, delegate {}, delegate { started = true; }, new CancellationToken(true)); }
            catch (OperationCanceledException) { }
            Check(!started, "Annulation avant le lancement du collecteur");
            var launch = new TaskCompletionSource<Process>();
            using (var cancellation = new CancellationTokenSource())
            using (var deadline = new Timer(delegate { launch.TrySetResult(null); }, null, 3000, Timeout.Infinite))
            {
                cancellation.CancelAfter(10);
                bool canceled = false;
                try { OutboundCapture.AwaitLaunch(launch.Task, cancellation.Token); }
                catch (OperationCanceledException) { canceled = true; }
                finally { launch.TrySetResult(null); }
                Check(canceled, "La fermeture libère la page pendant la demande UAC");
            }
        }

        static void CheckOutboundParent(Process self, OutboundProcessIdentity owner, long claimedStart, bool closeParentPipe)
        {
            string nonce = Guid.NewGuid().ToString("N");
            using (var pipe = new NamedPipeServerStream("Toolbox.Outbound." + nonce, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            using (var worker = Process.Start(new ProcessStartInfo {
                FileName = owner.Path, UseShellExecute = false, CreateNoWindow = true,
                Arguments = OutboundCapture.Command + " " + self.Id + " " + claimedStart + " " + nonce
            }))
            {
                var connection = pipe.BeginWaitForConnection(null, null);
                Check(connection.AsyncWaitHandle.WaitOne(8000), "Connexion du sous-processus de vérification");
                pipe.EndWaitForConnection(connection);
                if (closeParentPipe) pipe.Dispose();
                Check(worker.WaitForExit(8000) && worker.ExitCode != 0, closeParentPipe ?
                    "Disparition du canal parent avant lancement ETW" : "Un PID parent réutilisé est refusé");
            }
        }
    }
}
