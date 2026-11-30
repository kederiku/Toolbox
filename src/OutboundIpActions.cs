using System;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace AtelierPC
{
    internal static class OutboundIpActions
    {
        const ushort PtrType = 12;
        const uint NoLocalName = 0x20, NoHostsFile = 0x40, NoNetBios = 0x80, NoMulticast = 0x800;
        const uint TreatAsFullyQualified = 0x1000;
        const int NameError = 9003, NoRecords = 9501, BadPacket = 9502, FreeRecordList = 1;

        [StructLayout(LayoutKind.Sequential)]
        struct RecordHeader
        {
            public IntPtr Next, Name;
            public ushort Type, DataLength;
            public uint Flags, Ttl, Reserved;
        }

        [DllImport("dnsapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int DnsQuery_W(string name, ushort type, uint options, IntPtr extra, out IntPtr records, IntPtr reserved);

        [DllImport("dnsapi.dll", ExactSpelling = true)]
        static extern void DnsFree(IntPtr records, int freeType);

        static IPAddress PublicAddress(IPAddress address)
        {
            if (address == null) throw new ArgumentNullException("address");
            address = OutboundIpDatabase.Normalize(address);
            if (!OutboundIpDatabase.IsPublic(address))
                throw new ArgumentException("Cette recherche nécessite une adresse IP publique.", "address");
            // A zone identifier belongs to the local machine and has no place in an external request.
            return new IPAddress(address.GetAddressBytes());
        }

        internal static Uri Registry(IPAddress address)
        {
            return new Uri("https://rdap-bootstrap.arin.net/bootstrap/ip/" + PublicAddress(address));
        }

        internal static string ReverseName(IPAddress address)
        {
            byte[] bytes = PublicAddress(address).GetAddressBytes();
            var name = new StringBuilder();
            const string hex = "0123456789abcdef";
            for (int i = bytes.Length - 1; i >= 0; i--)
            {
                if (bytes.Length == 4) name.Append(bytes[i].ToString(CultureInfo.InvariantCulture)).Append('.');
                else name.Append(hex[bytes[i] & 15]).Append('.').Append(hex[bytes[i] >> 4]).Append('.');
            }
            return name.Append(bytes.Length == 4 ? "in-addr.arpa." : "ip6.arpa.").ToString();
        }

        internal static string Reverse(IPAddress address)
        {
            IntPtr records;
            int status = DnsQuery_W(ReverseName(address), PtrType, TreatAsFullyQualified | NoLocalName |
                NoHostsFile | NoNetBios | NoMulticast, IntPtr.Zero, out records, IntPtr.Zero);
            return ReadAndFreeAnswer(status, records);
        }

        internal static string ReadAndFreeAnswer(int status, IntPtr records)
        {
            try
            {
                if (status == NameError || status == NoRecords) return null;
                if (status != 0) throw new Win32Exception(status);
                bool malformed = false;
                int dataOffset = Marshal.SizeOf(typeof(RecordHeader));
                for (IntPtr current = records; current != IntPtr.Zero;)
                {
                    var header = (RecordHeader)Marshal.PtrToStructure(current, typeof(RecordHeader));
                    if (header.Type == PtrType && (header.Flags & 3) == 1) // DNS answer section
                    {
                        if (header.DataLength >= IntPtr.Size)
                        {
                            var target = Marshal.ReadIntPtr(current, dataOffset);
                            string host = OutboundHost.Domain(Marshal.PtrToStringUni(target));
                            if (host != null) return host;
                        }
                        malformed = true;
                    }
                    current = header.Next;
                }
                if (malformed) throw new Win32Exception(BadPacket);
                return null;
            }
            finally { if (records != IntPtr.Zero) DnsFree(records, FreeRecordList); }
        }
    }
}
