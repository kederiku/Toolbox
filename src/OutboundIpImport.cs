using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading;

namespace AtelierPC
{
    internal sealed class OutboundIpImport : IDisposable
    {
        const int MaxExpanded = 256 * 1024 * 1024;
        readonly BinaryWriter records;
        readonly BinaryWriter strings = new BinaryWriter(new MemoryStream(), OutboundIpDatabase.Utf8);
        readonly Dictionary<string, int> labels = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly int[] counts = new int[4];
        static readonly uint[] CrcTable = CreateCrcTable();

        internal OutboundIpImport(Stream output)
        {
            records = new BinaryWriter(output, OutboundIpDatabase.Utf8, true);
            output.Position = OutboundIpDatabase.HeaderSize;
        }

        internal void Import(Stream archive, int source, CancellationToken token)
        {
            // Some Framework versions silently accept truncated gzip files. Verify both fields
            // of the gzip trailer against the bytes we actually parsed, even for chunked HTTP.
            if (archive.Length < 18) throw new InvalidDataException();
            archive.Position = archive.Length - 8;
            uint size, checksum;
            using (var trailer = new BinaryReader(archive, Encoding.ASCII, true))
            {
                checksum = trailer.ReadUInt32();
                size = trailer.ReadUInt32();
            }
            if (size == 0 || size > MaxExpanded) throw new InvalidDataException();
            archive.Position = 0;
            using (var gzip = new GZipStream(archive, CompressionMode.Decompress, true))
            {
                var buffer = new byte[65536];
                var record = new byte[OutboundIpDatabase.MaxString];
                int used = 0, total = 0, read;
                uint crc = UInt32.MaxValue;
                bool quoted = false;
                byte[] previous = null;
                while ((read = gzip.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    total += read;
                    if (total > size) throw new InvalidDataException();
                    for (int i = 0; i < read; i++)
                    {
                        byte b = buffer[i];
                        crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
                        if (b == '"') quoted = !quoted;
                        if (b == '\n' && !quoted)
                        {
                            previous = WriteRecord(record, used, source, previous);
                            used = 0;
                        }
                        else
                        {
                            if (used == record.Length) throw new InvalidDataException();
                            record[used++] = b;
                        }
                    }
                }
                if (quoted || total != size || ~crc != checksum) throw new InvalidDataException();
                if (used > 0) WriteRecord(record, used, source, previous);
            }
            if (counts[source * 2] == 0 || counts[source * 2 + 1] == 0) throw new InvalidDataException();
        }

        byte[] WriteRecord(byte[] record, int used, int source, byte[] previous)
        {
            if (used > 0 && record[used - 1] == '\r') used--;
            string line = OutboundIpDatabase.Utf8.GetString(record, 0, used);
            string[] fields = CsvFields(line);
            if (fields.Length != (source == 0 ? 3 : 4)) throw new InvalidDataException();
            byte[] first = Address(fields[0]), last = Address(fields[1]);
            if (OutboundIpDatabase.Compare(first, last) > 0 || (previous != null && (previous.Length > first.Length ||
                (previous.Length == first.Length && OutboundIpDatabase.Compare(previous, first) >= 0)))) throw new InvalidDataException();
            int table = source * 2 + (first.Length == 4 ? 0 : 1);
            if (++counts[table] > OutboundIpDatabase.MaxRows) throw new InvalidDataException();

            string value = fields[2];
            if (source == 0)
            {
                if (value.Length != 2 || value[0] < 'A' || value[0] > 'Z' || value[1] < 'A' || value[1] > 'Z')
                    throw new InvalidDataException();
            }
            else
            {
                uint asn;
                if (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out asn)) throw new InvalidDataException();
                string name = fields[3].Replace('\r', ' ').Replace('\n', ' ').Trim();
                value = asn == 0 ? null : "AS" + value + (name.Length == 0 ? "" : " · " + name);
            }
            records.Write(first);
            records.Write(last);
            records.Write(StringOffset(value));
            return last;
        }

        static byte[] Address(string text)
        {
            IPAddress ip;
            if (text.IndexOf('%') >= 0 || !IPAddress.TryParse(text, out ip)) throw new InvalidDataException();
            byte[] bytes = ip.GetAddressBytes();
            if (bytes.Length == 4 && ip.ToString() != text) throw new InvalidDataException();
            return bytes;
        }

        int StringOffset(string value)
        {
            if (value == null) return -1;
            int offset;
            if (!labels.TryGetValue(value, out offset))
            {
                byte[] encoded = OutboundIpDatabase.Utf8.GetBytes(value);
                offset = (int)strings.BaseStream.Position;
                if (encoded.Length > OutboundIpDatabase.MaxString || offset + encoded.Length + 2 > OutboundIpDatabase.MaxPool ||
                    labels.Count >= 300000) throw new InvalidDataException();
                labels.Add(value, offset);
                strings.Write((ushort)encoded.Length);
                strings.Write(encoded);
            }
            return offset;
        }

        static string[] CsvFields(string line)
        {
            if (line.IndexOf('"') < 0) return line.Split(',');
            var fields = new List<string>(4);
            int pos = 0;
            while (true)
            {
                if (fields.Count == 4) throw new InvalidDataException();
                if (pos < line.Length && line[pos] == '"')
                {
                    var value = new StringBuilder();
                    pos++;
                    while (true)
                    {
                        int quote = line.IndexOf('"', pos);
                        if (quote < 0) throw new InvalidDataException();
                        value.Append(line, pos, quote - pos);
                        pos = quote + 1;
                        if (pos == line.Length || line[pos] != '"') break;
                        value.Append('"');
                        pos++;
                    }
                    fields.Add(value.ToString());
                }
                else
                {
                    int end = line.IndexOf(',', pos);
                    if (end < 0) end = line.Length;
                    string value = line.Substring(pos, end - pos);
                    if (value.IndexOf('"') >= 0) throw new InvalidDataException();
                    fields.Add(value);
                    pos = end;
                }
                if (pos == line.Length) return fields.ToArray();
                if (line[pos++] != ',') throw new InvalidDataException();
            }
        }

        internal void Finish(DateTime edition)
        {
            strings.BaseStream.Position = 0;
            strings.BaseStream.CopyTo(records.BaseStream);
            records.BaseStream.Position = 0;
            records.Write(OutboundIpDatabase.Signature);
            records.Write(edition.Year);
            records.Write(edition.Month);
            foreach (int count in counts) records.Write(count);
            records.Write((int)strings.BaseStream.Length);
            records.Flush();
        }

        static uint[] CreateCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                    value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xedb88320u;
                table[i] = value;
            }
            return table;
        }

        public void Dispose()
        {
            records.Dispose();
            strings.Dispose();
        }
    }
}
