using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace AtelierPC
{
    internal static class OutboundCapture
    {
        internal const string Command = "--outbound-capture";
        const string Prefix = "Toolbox.Outbound.";
        const byte Ready = 1, Observation = 2, Loss = 3, Failure = 4, End = 5, Stop = 6, Begin = 7;

        internal static void Run(Action<OutboundEvent> observed, Action<DateTime, DateTime> partial, Action ready, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var identity = WindowsIdentity.GetCurrent())
            using (var self = Process.GetCurrentProcess())
            using (var parent = OutboundProcessIdentity.Read(self.Id))
            {
                if (parent == null || String.IsNullOrEmpty(parent.Path)) throw new IOException("Impossible de vérifier le processus de Toolbox.");
                var access = new PipeSecurity();
                access.SetAccessRuleProtection(true, false);
                access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                    PipeAccessRights.FullControl, AccessControlType.Deny));
                access.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
                access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    PipeAccessRights.FullControl, AccessControlType.Allow));
                string nonce = Guid.NewGuid().ToString("N");
                using (var pipe = new NamedPipeServerStream(Prefix + nonce, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 65536, 4096, access))
                {
                    var start = new ProcessStartInfo {
                        FileName = parent.Path, UseShellExecute = true,
                        Arguments = String.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}", Command, self.Id, parent.Start, nonce)
                    };
                    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) start.Verb = "runas";
                    var launch = Task.Factory.StartNew(() => Process.Start(start), token, TaskCreationOptions.None, TaskScheduler.Default);
                    using (var worker = AwaitLaunch(launch, token))
                    {
                        token.ThrowIfCancellationRequested();
                        IAsyncResult pending = pipe.BeginWaitForConnection(null, null);
                        var deadline = Stopwatch.StartNew();
                        while (!pending.AsyncWaitHandle.WaitOne(100))
                        {
                            token.ThrowIfCancellationRequested();
                            if (worker == null || worker.HasExited || deadline.Elapsed > TimeSpan.FromSeconds(15))
                                throw new IOException("Le collecteur Windows ne s’est pas connecté.");
                        }
                        pipe.EndWaitForConnection(pending);
                        int clientPid;
                        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out clientPid) || worker == null || clientPid != worker.Id)
                            throw new IOException("Identité du collecteur Windows non confirmée.");
                        token.ThrowIfCancellationRequested();
                        pipe.WriteByte(Begin);
                        pipe.Flush();
                        using (token.Register(delegate { RequestStop(pipe); }))
                        using (var reader = new BinaryReader(new BufferedStream(pipe, 65536), Encoding.UTF8, true))
                        {
                            while (true)
                            {
                                switch (reader.ReadByte())
                                {
                                    case Ready: ready(); break;
                                    case Loss: partial(new DateTime(reader.ReadInt64(), DateTimeKind.Utc),
                                        new DateTime(reader.ReadInt64(), DateTimeKind.Utc)); break;
                                    case Observation: observed(ReadEvent(reader)); break;
                                    case Failure: throw new IOException(reader.ReadString());
                                    case End: return;
                                    default: throw new InvalidDataException("Message du collecteur Windows inconnu.");
                                }
                            }
                        }
                    }
                }
            }
        }

        internal static Process AwaitLaunch(Task<Process> launch, CancellationToken token)
        {
            // ShellExecute can remain inside the UAC prompt after the page closes.
            if (WaitHandle.WaitAny(new[] { token.WaitHandle, ((IAsyncResult)launch).AsyncWaitHandle }) == 0)
            {
                launch.ContinueWith(delegate(Task<Process> ended) {
                    if (ended.Status == TaskStatus.RanToCompletion && ended.Result != null) ended.Result.Dispose();
                    else if (ended.IsFaulted) ended.Exception.Handle(delegate { return true; });
                }, TaskScheduler.Default);
                token.ThrowIfCancellationRequested();
            }
            return launch.GetAwaiter().GetResult();
        }

        static void RequestStop(NamedPipeServerStream pipe)
        {
            try { pipe.WriteByte(Stop); pipe.Flush(); }
            catch (IOException) { }
            catch (InvalidOperationException) { }
        }

        internal static int Worker(string[] args)
        {
            int pid;
            long start;
            Guid nonce;
            if (args == null || args.Length != 4 || args[0] != Command ||
                !Int32.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out pid) || pid <= 0 ||
                !Int64.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out start) || start <= 0 ||
                !Guid.TryParseExact(args[3], "N", out nonce)) return 2;
            try
            {
                using (var self = Process.GetCurrentProcess())
                using (var parentProcess = Process.GetProcessById(pid))
                {
                    if (pid == self.Id) return 2;
                    using (var pipe = new NamedPipeClientStream(".", Prefix + nonce.ToString("N"), PipeDirection.InOut,
                        PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
                    {
                        pipe.Connect(5000);
                        int serverPid;
                        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out serverPid) || serverPid != pid) return 2;
                        // The elevated helper may have been started using another account.
                        // Its process/token opens still request only query access.
                        try { Process.EnterDebugMode(); }
                        catch (Win32Exception) { }
                        using (var parent = OutboundProcessIdentity.Read(pid))
                        using (var worker = OutboundProcessIdentity.Read(self.Id))
                        {
                            if (parent == null || worker == null || parent.Start != start || String.IsNullOrEmpty(worker.Path) ||
                                !String.Equals(parent.Path, worker.Path, StringComparison.OrdinalIgnoreCase) || parentProcess.HasExited) return 2;
                            if (pipe.ReadByte() != Begin || parentProcess.HasExited) return 2;
                            return Collect(pipe, parentProcess, parent.Sid);
                        }
                    }
                }
            }
            catch (Exception) { return 1; }
        }

        static int Collect(NamedPipeClientStream pipe, Process parent, string callerSid)
        {
            using (var stop = new CancellationTokenSource())
            using (var finished = new ManualResetEvent(false))
            using (var writer = new BinaryWriter(new BufferedStream(pipe, 65536), Encoding.UTF8, true))
            {
                byte[] command = new byte[1];
                var pending = pipe.BeginRead(command, 0, 1, null, null);
                using (var readable = pending.AsyncWaitHandle)
                {
                    var monitor = new Thread(delegate()
                    {
                        try
                        {
                            WaitHandle[] handles = { finished, readable };
                            while (WaitHandle.WaitAny(handles, 250) == WaitHandle.WaitTimeout && !parent.HasExited) { }
                        }
                        catch (InvalidOperationException) { }
                        catch (Win32Exception) { }
                        finally { if (!finished.WaitOne(0)) stop.Cancel(); }
                    });
                    monitor.IsBackground = true;
                    monitor.Start();
                    try
                    {
                        var trace = new OutboundTrace(callerSid, delegate(OutboundEvent e) { WriteEvent(writer, e); },
                            delegate(DateTime from, DateTime until) {
                                writer.Write(Loss); writer.Write(from.Ticks); writer.Write(until.Ticks); writer.Flush();
                            }, writer.Flush);
                        trace.Run(delegate { writer.Write(Ready); writer.Flush(); }, stop.Token);
                    }
                    catch (OperationCanceledException) { if (!stop.IsCancellationRequested) throw; }
                    catch (Exception ex) { writer.Write(Failure); writer.Write(ex.Message); writer.Flush(); return 1; }
                    finally
                    {
                        finished.Set();
                        monitor.Join();
                        if (!pending.IsCompleted) CancelIoEx(pipe.SafePipeHandle, IntPtr.Zero);
                        try { pipe.EndRead(pending); }
                        catch (IOException) { }
                        catch (OperationCanceledException) { }
                    }
                    writer.Write(End);
                    writer.Flush();
                    return 0;
                }
            }
        }

        static void WriteEvent(BinaryWriter writer, OutboundEvent e)
        {
            writer.Write(Observation);
            writer.Write(e.Utc.Ticks);
            writer.Write(e.Pid);
            writer.Write(e.ProcessStartUtcTicks);
            writer.Write(e.Path ?? "");
            writer.Write(e.Name ?? "");
            writer.Write(e.Address);
            writer.Write(e.Domain ?? "");
            writer.Write(e.Protocol);
            writer.Write(e.Port);
            writer.Write(e.Bytes);
        }

        static OutboundEvent ReadEvent(BinaryReader reader)
        {
            return new OutboundEvent {
                Utc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc), Pid = reader.ReadInt32(), ProcessStartUtcTicks = reader.ReadInt64(),
                Path = reader.ReadString(), Name = reader.ReadString(), Address = reader.ReadString(), Domain = reader.ReadString(),
                Protocol = reader.ReadString(), Port = reader.ReadInt32(), Bytes = reader.ReadInt64()
            };
        }

        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
        [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafePipeHandle handle, IntPtr overlapped);
    }
}
