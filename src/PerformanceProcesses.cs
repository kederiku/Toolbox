using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace AtelierPC
{
    internal sealed class ProcessObservation
    {
        internal int Id;
        internal string Name;
        internal DateTime? Started;
        internal long? CpuTicks, MemoryBytes;
        internal long Timestamp;

        internal static Dictionary<int, ProcessObservation> Capture(CancellationToken token)
        {
            var readings = new Dictionary<int, ProcessObservation>();
            Process[] processes;
            try { processes = Process.GetProcesses(); }
            catch (Win32Exception) { return readings; }
            catch (InvalidOperationException) { return readings; }
            try
            {
                foreach (var process in processes)
                {
                    token.ThrowIfCancellationRequested();
                    if (process.Id == 0) continue; // The idle pseudo-process is unused CPU capacity.
                    try
                    {
                        var reading = new ProcessObservation { Id = process.Id, Name = process.ProcessName };
                        reading.MemoryBytes = process.WorkingSet64;
                        readings[reading.Id] = reading;
                        reading.Started = process.StartTime.ToUniversalTime();
                        reading.CpuTicks = process.TotalProcessorTime.Ticks;
                        reading.Timestamp = Stopwatch.GetTimestamp();
                    }
                    catch (InvalidOperationException) { } // The process exited during enumeration.
                    catch (Win32Exception) { } // Protected processes may expose only their working set.
                    catch (NotSupportedException) { }
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
            return readings;
        }
    }

    internal sealed class PerformanceProcess
    {
        static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
        internal double? Cpu;
        internal long? Bytes;
        public int Id { get; private set; }
        public string Name { get; private set; }
        public string CpuText { get { return !Cpu.HasValue ? "—" : Cpu > 0 && Cpu < 0.1 ? "< 0,1 %" : Cpu.Value.ToString("0.#", French) + " %"; } }
        public string MemoryText { get { return Bytes.HasValue ? (Bytes.Value / 1048576.0).ToString("N0", French) + " Mio" : "—"; } }
        public string Description { get { return Name + " (PID " + Id + ") · processeur " + CpuText + " · mémoire " + MemoryText; } }

        internal static PerformanceProcess[] Compare(Dictionary<int, ProcessObservation> before,
            IEnumerable<ProcessObservation> after, int processors)
        {
            return after.Select(last => {
                var row = new PerformanceProcess { Name = last.Name, Id = last.Id, Bytes = last.MemoryBytes };
                ProcessObservation first;
                if (processors > 0 && before.TryGetValue(last.Id, out first) && first.Started.HasValue
                    && first.Started == last.Started && first.CpuTicks.HasValue && last.CpuTicks >= first.CpuTicks
                    && last.Timestamp > first.Timestamp)
                {
                    double elapsed = (last.Timestamp - first.Timestamp) / (double)Stopwatch.Frequency;
                    row.Cpu = Math.Min(100, (last.CpuTicks.Value - first.CpuTicks.Value) * 100.0
                        / TimeSpan.TicksPerSecond / elapsed / processors);
                }
                return row;
            }).ToArray();
        }

        internal static PerformanceProcess[] Leaders(IEnumerable<PerformanceProcess> rows, bool byMemory)
        {
            var sorted = byMemory ? rows.Where(p => p.Bytes.HasValue).OrderByDescending(p => p.Bytes)
                : rows.Where(p => p.Cpu.HasValue).OrderByDescending(p => p.Cpu);
            return sorted.ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id).Take(5).ToArray();
        }

        internal static int ProcessorCount()
        {
            uint count = GetActiveProcessorCount(0xffff); // ALL_PROCESSOR_GROUPS
            return count > 0 ? (int)count : Environment.ProcessorCount;
        }

        [DllImport("kernel32.dll")]
        static extern uint GetActiveProcessorCount(ushort group);
    }
}
