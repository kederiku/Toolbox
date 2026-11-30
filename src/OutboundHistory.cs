using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security;

namespace AtelierPC
{
    internal sealed class OutboundHistory
    {
        internal readonly string DirectoryPath;
        internal string ReadWarning { get; private set; }

        internal OutboundHistory(string directory = null)
        {
            DirectoryPath = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AtelierPC", "Connexions");
        }

        internal IDisposable Acquire()
        {
            Directory.CreateDirectory(DirectoryPath);
            var lease = new FileStream(Path.Combine(DirectoryPath, "capture.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            try
            {
                foreach (string abandoned in Directory.GetFiles(DirectoryPath, "session-*.json.tmp")) File.Delete(abandoned);
                return lease;
            }
            catch { lease.Dispose(); throw; }
        }

        internal List<OutboundSession> Load(DateTime now)
        {
            var result = new List<OutboundSession>();
            ReadWarning = null;
            if (!Directory.Exists(DirectoryPath)) return result;
            var cutoff = now.AddDays(-30);
            foreach (string file in Directory.GetFiles(DirectoryPath, "session-*.json"))
            {
                string[] parts = Path.GetFileNameWithoutExtension(file).Split('-');
                long end;
                if (parts.Length != 3 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out end)) continue;
                try
                {
                    if (end < cutoff.Ticks) { File.Delete(file); continue; }
                    using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        var session = (OutboundSession)Serializer().ReadObject(input);
                        if (!Valid(session)) throw new InvalidDataException();
                        result.Add(session);
                    }
                }
                catch (FileNotFoundException) { }
                catch (Exception ex)
                {
                    if (!IsStorageError(ex)) throw;
                    ReadWarning = "Une partie de l’historique local est illisible.";
                }
            }
            return result.OrderByDescending(s => s.StartUtc).ToList();
        }

        static bool Valid(OutboundSession s)
        {
            return s != null && s.Rows != null && s.Samples != null && s.StartUtc <= s.EndUtc &&
                s.Rows.All(r => r != null && !string.IsNullOrEmpty(r.Destination) && r.Addresses != null &&
                    r.Pids != null && r.Ports != null && r.Protocols != null && r.Bytes >= 0) &&
                s.Samples.All(i => i != null && !string.IsNullOrEmpty(i.Path) && i.Bytes > 0);
        }

        static DataContractJsonSerializer Serializer()
        {
            return new DataContractJsonSerializer(typeof(OutboundSession),
                new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = int.MaxValue });
        }

        internal static bool IsStorageError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException ||
                ex is SerializationException || ex is InvalidDataException || ex is System.Xml.XmlException;
        }

        // The caller holds the session lock until publication finishes.
        internal void Save(OutboundSession session)
        {
            string file = Path.Combine(DirectoryPath, "session-" + session.EndUtc.Ticks.ToString(CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N") + ".json");
            string temp = file + ".tmp";
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    Serializer().WriteObject(output, session);
                    output.Flush(true);
                }
                File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal void Clear()
        {
            foreach (string file in Directory.GetFiles(DirectoryPath, "session-*.json")) File.Delete(file);
            ReadWarning = null;
        }
    }
}
