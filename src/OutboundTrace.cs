using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace AtelierPC
{
    internal sealed class OutboundLosses
    {
        readonly DateTime start;
        DateTime previousCheck, first, last;
        ulong previousCount;

        internal OutboundLosses(DateTime start) { this.start = previousCheck = start; }

        internal void Stats(ulong count, DateTime utc)
        {
            if (count != previousCount) Marker(previousCheck, utc);
            previousCount = count;
            previousCheck = utc;
        }

        internal void Marker(DateTime eventUtc, DateTime now)
        {
            // Include two one-second flush periods for records still in ETW buffers.
            DateTime earlier = eventUtc < previousCheck ? eventUtc : previousCheck;
            DateTime since = earlier > start.AddSeconds(2) ? earlier.AddSeconds(-2) : start;
            if (first == default(DateTime) || first > since) first = since;
            DateTime end = now > since ? now : since;
            if (end > last) last = end;
        }

        internal bool Take(out DateTime from, out DateTime until)
        {
            from = first;
            until = last;
            first = last = default(DateTime);
            return from != default(DateTime);
        }
    }

    internal sealed class OutboundTrace
    {
        static readonly Guid Tcp = new Guid("9a280ac0-c8e0-11d1-84e2-00c04fb998a2");
        static readonly Guid Udp = new Guid("bf3a50c5-a9c9-4988-a005-2df0b7c80f80");
        static readonly Guid Dns = new Guid("1c95126e-7eea-49a9-a3fe-a378b03ddb4d");
        static readonly Guid LostEvent = new Guid("6a399ae0-4bc6-4de9-870b-3657f8947e7e");
        readonly string name = "Toolbox-Outbound-" + Guid.NewGuid().ToString("N");
        readonly OutboundNames names = new OutboundNames();
        readonly OutboundProcessCache processes;
        readonly Action<OutboundEvent> observed;
        readonly Action<DateTime, DateTime> partial;
        readonly Action flush;
        readonly object sessionLock = new object();
        readonly Stopwatch statsClock = Stopwatch.StartNew();
        ulong session, reader = UInt64.MaxValue;
        OutboundLosses losses;
        uint stopError;
        Exception callbackError;

        internal OutboundTrace(string sid, Action<OutboundEvent> observed, Action<DateTime, DateTime> partial, Action flush)
        {
            processes = new OutboundProcessCache(sid);
            this.observed = observed;
            this.partial = partial;
            this.flush = flush;
        }

        internal void Run(Action ready, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var settings = OutboundTraceNative.Properties.Create();
            settings.SessionGuid = Guid.NewGuid();
            settings.Clock = 1; // QPC. ProcessTrace supplies converted UTC FILETIME.
            settings.Mode = 0x02000100; // EVENT_TRACE_SYSTEM_LOGGER_MODE | EVENT_TRACE_REAL_TIME_MODE
            settings.EnableFlags = 0x10000 | 0x10000000; // NETWORK_TCPIP | NO_SYSCONFIG
            settings.FlushSeconds = 1;
            settings.BufferKb = 64;
            ulong started;
            losses = new OutboundLosses(DateTime.UtcNow);
            Check(OutboundTraceNative.StartTrace(out started, name, ref settings));
            session = started;
            try
            {
                var provider = Dns;
                // DNS enrichment is optional. IP and network volumes remain available.
                OutboundTraceNative.EnableTraceEx2(session, ref provider, 1, 5, 0, 0, 0, IntPtr.Zero);
                var onRecord = new OutboundTraceNative.RecordCallback(Record);
                var onBuffer = new OutboundTraceNative.BufferCallback(BufferFinished);
                IntPtr loggerName = Marshal.StringToHGlobalUni(name);
                try
                {
                    var log = new OutboundTraceNative.Log {
                        LoggerName = loggerName, Mode = 0x10000100, // PROCESS_TRACE_MODE_EVENT_RECORD | REAL_TIME
                        Record = Marshal.GetFunctionPointerForDelegate(onRecord), Buffer = Marshal.GetFunctionPointerForDelegate(onBuffer)
                    };
                    ulong consumer = OutboundTraceNative.OpenTrace(ref log);
                    if (consumer == UInt64.MaxValue || (IntPtr.Size == 4 && consumer == UInt32.MaxValue))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    reader = consumer;
                    try
                    {
                        using (token.Register(Stop))
                        {
                            token.ThrowIfCancellationRequested();
                            ready();
                            uint result = OutboundTraceNative.ProcessTrace(new[] { consumer }, 1, IntPtr.Zero, IntPtr.Zero);
                            if (callbackError != null) throw new IOException("Lecture de la capture Windows interrompue.", callbackError);
                            if (!token.IsCancellationRequested)
                            {
                                Check(result);
                                throw new IOException("La session ETW a été interrompue par Windows.");
                            }
                            if (result != 0 && result != 1223) Check(result);
                        }
                    }
                    finally
                    {
                        CloseReader();
                        GC.KeepAlive(onRecord);
                        GC.KeepAlive(onBuffer);
                    }
                }
                finally { Marshal.FreeHGlobal(loggerName); }
            }
            finally
            {
                Stop();
                processes.Dispose();
                ReportLoss();
                Check(stopError);
            }
        }

        void Stop()
        {
            ulong handle;
            lock (sessionLock)
            {
                if (session == 0) return;
                handle = session;
                session = 0;
            }
            // STOP may wait for a buffer callback. That callback also checks the loss counters.
            var state = OutboundTraceNative.Properties.Create();
            uint result = OutboundTraceNative.ControlTrace(handle, null, ref state, 1);
            lock (sessionLock)
            {
                if (result == 0 || result == 234) UpdateLoss(state);
                stopError = result == 234 || result == 4201 ? 0 : result;
                if (stopError == 0) return;
                session = handle; // Retry during final disposal.
            }
            CloseReader();
        }

        void CloseReader()
        {
            ulong handle;
            lock (sessionLock)
            {
                handle = reader;
                reader = UInt64.MaxValue;
            }
            if (handle != UInt64.MaxValue) OutboundTraceNative.CloseTrace(handle);
        }

        void UpdateLoss(OutboundTraceNative.Properties state)
        {
            ulong count = (ulong)state.EventsLost + state.RealtimeBuffersLost + state.LogBuffersLost;
            losses.Stats(count, DateTime.UtcNow);
        }

        void ReportLoss()
        {
            DateTime from, until;
            lock (sessionLock) if (!losses.Take(out from, out until)) return;
            names.Lost(until);
            partial(from, until);
        }

        uint BufferFinished(IntPtr buffer)
        {
            try
            {
                if (callbackError != null) return 0;
                if (statsClock.ElapsedMilliseconds >= 1000)
                {
                    statsClock.Restart();
                    lock (sessionLock)
                    {
                        var state = OutboundTraceNative.Properties.Create();
                        if (session != 0 && OutboundTraceNative.ControlTrace(session, null, ref state, 0) == 0) UpdateLoss(state);
                    }
                    ReportLoss();
                }
                flush();
                return 1;
            }
            catch (Exception ex) { callbackError = ex; return 0; }
        }

        void Record(ref OutboundTraceNative.Record record)
        {
            try
            {
                var h = record.Header;
                if (callbackError != null) return;
                if (h.Provider == LostEvent)
                {
                    lock (sessionLock) losses.Marker(DateTime.FromFileTimeUtc(h.Time), DateTime.UtcNow);
                    ReportLoss();
                    return;
                }
                bool dns = h.Provider == Dns;
                bool tcp = h.Provider == Tcp;
                if (dns)
                {
                    if (h.EventId != 3008 || h.Version != 0) return;
                }
                else
                {
                    if ((!tcp && h.Provider != Udp) || !OutboundPacketInfo.Supports(tcp, h.Opcode)) return;
                    // Version 1 has the same IPv4 prefix; version 2 adds IPv6.
                    if (h.Version != 2 && !(h.Version == 1 && h.Opcode < 26))
                    {
                        lock (sessionLock) losses.Marker(DateTime.FromFileTimeUtc(h.Time), DateTime.UtcNow);
                        return;
                    }
                }
                if (record.Length < 4 || record.Data == IntPtr.Zero) return;
                var utc = DateTime.FromFileTimeUtc(h.Time);
                int pid = dns ? h.ProcessId : Marshal.ReadInt32(record.Data);
                var identity = processes.Find(pid, utc);
                if (identity == null) return;
                byte[] data = new byte[dns ? record.Length : Math.Min((int)record.Length, 44)];
                Marshal.Copy(record.Data, data, 0, data.Length);
                if (dns)
                {
                    string query, result;
                    if (OutboundNames.ReadDns(data, out query, out result)) names.Resolve(pid, identity.Start, utc, query, result);
                    return;
                }
                var packet = OutboundPacketInfo.Decode(tcp, h.Opcode, data);
                if (packet == null) return;
                string domain = names.ForFlow(packet, identity.Start, utc);
                if (h.Opcode == 13 || h.Opcode == 29) return;
                observed(new OutboundEvent {
                    Utc = utc, Pid = pid, ProcessStartUtcTicks = identity.Start, Path = identity.Path,
                    Name = String.IsNullOrEmpty(identity.Path) ? "PID " + pid : Path.GetFileName(identity.Path),
                    Domain = domain, Address = packet.Address, Protocol = packet.Protocol, Port = packet.Port, Bytes = packet.Bytes
                });
            }
            catch (Exception ex) { callbackError = ex; }
        }

        static void Check(uint result) { if (result != 0) throw new Win32Exception((int)result); }
    }

    internal static class OutboundTraceNative
    {
        // The variable-length UTF-16 storage following EVENT_TRACE_PROPERTIES is owned by ETW.
        [StructLayout(LayoutKind.Sequential, Size = 4096)] internal struct NameStorage { }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Properties
        {
            internal uint Size, Provider;
            internal ulong Context, Time;
            internal Guid SessionGuid;
            internal uint Clock, WnodeFlags, BufferKb, Minimum, Maximum, FileSize, Mode, FlushSeconds, EnableFlags, Age;
            internal uint BufferCount, FreeBuffers, EventsLost, Written, LogBuffersLost, RealtimeBuffersLost;
            internal IntPtr Thread;
            internal uint FileOffset, NameOffset;
            internal NameStorage Names;
            internal static Properties Create()
            {
                return new Properties {
                    Size = (uint)Marshal.SizeOf(typeof(Properties)), WnodeFlags = 0x20000,
                    NameOffset = (uint)((Marshal.OffsetOf(typeof(Properties), "Names").ToInt32() + 7) & ~7)
                };
            }
        }

        [StructLayout(LayoutKind.Explicit, Size = 80)]
        internal struct Header
        {
            [FieldOffset(12)] internal int ProcessId;
            [FieldOffset(16)] internal long Time;
            [FieldOffset(24)] internal Guid Provider;
            [FieldOffset(40)] internal ushort EventId;
            [FieldOffset(42)] internal byte Version;
            [FieldOffset(45)] internal byte Opcode;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Record
        {
            internal Header Header;
            internal uint BufferContext;
            internal ushort ExtendedCount, Length;
            internal IntPtr Extended, Data, User;
        }

        [StructLayout(LayoutKind.Sequential, Size = 88)] internal struct CurrentEvent { }
        [StructLayout(LayoutKind.Sequential, Size = 172)] internal struct TimeZoneInfo { }
        [StructLayout(LayoutKind.Sequential)]
        internal struct LogHeader
        {
            internal uint Size, Version, Provider, CpuCount;
            internal long End;
            internal uint Timer, MaximumFile, Mode, Written, StartBuffers, PointerWidth, Lost, CpuMHz;
            internal IntPtr Logger, File;
            internal TimeZoneInfo Zone;
            internal long Boot, Frequency, Start;
            internal uint Flags, LostBuffers;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Log
        {
            internal IntPtr File, LoggerName;
            internal long Time;
            internal uint Read, Mode;
            internal CurrentEvent Current;
            internal LogHeader Header;
            internal IntPtr Buffer;
            internal uint BufferSize, Filled, Lost;
            internal IntPtr Record;
            internal uint IsKernel;
            internal IntPtr Context;
        }
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void RecordCallback(ref Record record);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate uint BufferCallback(IntPtr logfile);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint StartTrace(out ulong handle, string name, ref Properties properties);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint ControlTrace(ulong handle, string name, ref Properties properties, uint control);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        internal static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern ulong OpenTrace(ref Log log);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        internal static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll", ExactSpelling = true)]
        internal static extern uint CloseTrace(ulong handle);
    }
}
