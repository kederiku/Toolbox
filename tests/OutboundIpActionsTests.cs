using System;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;

namespace AtelierPC
{
    internal static partial class Tests
    {
        [DllImport("dnsapi.dll", ExactSpelling = true)]
        static extern int DnsExtractRecordsFromMessage_W(byte[] message, ushort length, out IntPtr records);

        static void CheckOutboundIpActions()
        {
            var mapped = IPAddress.Parse("::ffff:4.3.2.1");
            Check(OutboundIpActions.ReverseName(mapped) == "1.2.3.4.in-addr.arpa.",
                "Les IPv4 mappées utilisent le nom inverse IPv4");
            var ipv6 = IPAddress.Parse("2606:4700:abcd:edcb:1234:5678:9abc:def0");
            Check(OutboundIpActions.ReverseName(ipv6) ==
                "0.f.e.d.c.b.a.9.8.7.6.5.4.3.2.1.b.c.d.e.d.c.b.a.0.0.7.4.6.0.6.2.ip6.arpa.",
                "Les 32 chiffres hexadécimaux d’une IPv6 sont inversés individuellement");
            Check(OutboundIpActions.Registry(mapped).AbsoluteUri == "https://rdap-bootstrap.arin.net/bootstrap/ip/4.3.2.1",
                "Le lien RDAP cible uniquement l’adresse IPv4 sélectionnée");
            var translated = IPAddress.Parse("64:ff9b::4.3.2.1");
            Check(OutboundIpActions.Registry(translated) == OutboundIpActions.Registry(mapped) &&
                OutboundIpActions.ReverseName(translated) == OutboundIpActions.ReverseName(mapped),
                "Les recherches NAT64 utilisent la même destination IPv4 que les bases locales");
            Check(OutboundIpActions.Registry(ipv6).AbsoluteUri ==
                "https://rdap-bootstrap.arin.net/bootstrap/ip/2606:4700:abcd:edcb:1234:5678:9abc:def0",
                "Le lien RDAP conserve l’adresse IPv6 dans le chemin HTTPS");
            Check(OutboundIpActions.Registry(new IPAddress(ipv6.GetAddressBytes(), 17)) == OutboundIpActions.Registry(ipv6),
                "L’identifiant d’interface local est exclu du lien RDAP");

            foreach (string value in new[] { "127.0.0.1", "::ffff:192.168.10.3", "2001:db8::1", "fe80::1%12", "64:ff9b::10.0.0.1" })
            {
                var address = IPAddress.Parse(value);
                bool refused = false;
                try { OutboundIpActions.Registry(address); }
                catch (ArgumentException) { refused = true; }
                Check(refused, "Aucun lien registre pour " + value);
                refused = false;
                try { OutboundIpActions.ReverseName(address); }
                catch (ArgumentException) { refused = true; }
                Check(refused, "Aucune requête DNS construite pour " + value);
            }

            Check(OutboundIpActions.ReadAndFreeAnswer(9003, IntPtr.Zero) == null &&
                OutboundIpActions.ReadAndFreeAnswer(9501, IntPtr.Zero) == null, "NXDOMAIN et NODATA indiquent l’absence de PTR");
            bool failed = false;
            try { OutboundIpActions.ReadAndFreeAnswer(9002, IntPtr.Zero); }
            catch (Win32Exception error) { failed = error.NativeErrorCode == 9002; }
            Check(failed, "Une panne du serveur DNS conserve son code d’erreur");

            // Response with one PTR for 1.2.3.4.in-addr.arpa. Windows expects the header counts in host byte order.
            byte[] message = {
                0, 1, 0x81, 0x80, 1, 0, 1, 0, 0, 0, 0, 0,
                1, 49, 1, 50, 1, 51, 1, 52, 7, 105, 110, 45, 97, 100, 100, 114, 4, 97, 114, 112, 97, 0,
                0, 12, 0, 1, 0xc0, 12, 0, 12, 0, 1, 0, 0, 0, 60, 0, 15,
                5, 82, 101, 108, 97, 121, 7, 101, 120, 97, 109, 112, 108, 101, 0
            };
            IntPtr records;
            int status = DnsExtractRecordsFromMessage_W(message, (ushort)message.Length, out records);
            Check(OutboundIpActions.ReadAndFreeAnswer(status, records) == "relay.example", "Lecture d’un PTR natif Windows");
            // Repeat the PTR as additional data, with a CNAME as the only answer.
            const int answerOffset = 38;
            int recordLength = message.Length - answerOffset;
            Array.Resize(ref message, message.Length + recordLength);
            Array.Copy(message, answerOffset, message, answerOffset + recordLength, recordLength);
            message[answerOffset + 3] = 5;
            message[10] = 1;
            status = DnsExtractRecordsFromMessage_W(message, (ushort)message.Length, out records);
            Check(OutboundIpActions.ReadAndFreeAnswer(status, records) == null, "Un PTR additionnel est exclu de la réponse");
        }
    }
}
