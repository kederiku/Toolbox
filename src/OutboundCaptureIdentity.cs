using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AtelierPC
{
    internal sealed class OutboundProcessIdentity : IDisposable
    {
        readonly SafeProcessHandle process;
        internal readonly string Path, Sid;
        internal readonly long Start;

        OutboundProcessIdentity(SafeProcessHandle process, string path, string sid, long start)
        {
            this.process = process;
            Path = path;
            Sid = sid;
            Start = start;
        }

        internal static bool Allowed(string sid, string caller)
        {
            return !String.IsNullOrEmpty(sid) && !String.IsNullOrEmpty(caller) &&
                (sid == caller || sid == "S-1-5-18" || sid == "S-1-5-19" || sid == "S-1-5-20");
        }

        internal static OutboundProcessIdentity Read(int pid)
        {
            var handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            try
            {
                long creation, exit, kernel, user;
                if (handle.IsInvalid || !GetProcessTimes(handle, out creation, out exit, out kernel, out user)) return null;
                SafeAccessTokenHandle token;
                if (!OpenProcessToken(handle, 8, out token)) return null;
                string sid;
                using (token)
                using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
                {
                    if (identity.User == null) return null;
                    sid = identity.User.Value;
                }
                int length = 32768;
                var name = new StringBuilder(length);
                string path = QueryFullProcessImageName(handle, 0, name, ref length) ? name.ToString() : null;
                var result = new OutboundProcessIdentity(handle, path, sid, DateTime.FromFileTimeUtc(creation).Ticks);
                handle = null;
                return result;
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            finally { if (handle != null) handle.Dispose(); }
        }

        internal bool Covers(DateTime utc)
        {
            long creation, exit, kernel, user;
            return utc.Ticks >= Start && GetProcessTimes(process, out creation, out exit, out kernel, out user) &&
                (exit == 0 || utc <= DateTime.FromFileTimeUtc(exit));
        }

        public void Dispose() { process.Dispose(); }

        [DllImport("kernel32.dll")]
        static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        static extern bool GetProcessTimes(SafeProcessHandle handle, out long creation, out long exit, out long kernel, out long user);
        [DllImport("advapi32.dll")]
        static extern bool OpenProcessToken(SafeProcessHandle handle, uint access, out SafeAccessTokenHandle token);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);
    }

    internal sealed class OutboundProcessCache : IDisposable
    {
        readonly Dictionary<int, OutboundProcessIdentity> identities = new Dictionary<int, OutboundProcessIdentity>();
        readonly string caller;
        internal OutboundProcessCache(string caller) { this.caller = caller; }

        internal OutboundProcessIdentity Find(int pid, DateTime utc)
        {
            OutboundProcessIdentity value;
            if (identities.TryGetValue(pid, out value))
            {
                if (value.Covers(utc)) return OutboundProcessIdentity.Allowed(value.Sid, caller) ? value : null;
                value.Dispose();
                identities.Remove(pid);
            }
            value = OutboundProcessIdentity.Read(pid);
            if (value == null) return null;
            if (!value.Covers(utc)) { value.Dispose(); return null; }
            if (identities.Count >= 512) Dispose();
            identities.Add(pid, value);
            return OutboundProcessIdentity.Allowed(value.Sid, caller) ? value : null;
        }

        public void Dispose()
        {
            foreach (var value in identities.Values) value.Dispose();
            identities.Clear();
        }
    }
}
