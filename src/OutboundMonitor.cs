using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AtelierPC
{
    internal sealed class OutboundMonitor
    {
        readonly object gate = new object();
        readonly OutboundHistory history;
        readonly OutboundReputation feeds;
        readonly Action<Action<OutboundEvent>, Action<DateTime, DateTime>, Action, CancellationToken> capture;
        OutboundAnalysis analysis;
        OutboundReputation.Snapshot reputation;
        readonly Dictionary<OutboundRow, int> checkedAddresses = new Dictionary<OutboundRow, int>();
        internal OutboundSession Result { get; private set; }
        internal string Message { get; private set; }
        internal bool Saved { get; private set; }
        internal int Revision { get { return Volatile.Read(ref revision); } }
        int revision;

        internal OutboundMonitor(OutboundHistory history, OutboundReputation feeds,
            Action<Action<OutboundEvent>, Action<DateTime, DateTime>, Action, CancellationToken> capture)
        {
            this.history = history;
            this.feeds = feeds;
            this.capture = capture;
        }

        internal void Read(Action<OutboundSession> visit)
        {
            lock (gate) visit(analysis == null ? null : analysis.Session);
        }

        internal void Run(CancellationToken token)
        {
            using (var lease = history.Acquire())
            using (var lists = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var previous = history.Load(DateTime.UtcNow);
                token.ThrowIfCancellationRequested();
                Task refresh = null;
                try
                {
                    capture(Observe, MarkPartial, delegate {
                        token.ThrowIfCancellationRequested();
                        lock (gate)
                        {
                            analysis = new OutboundAnalysis(DateTime.UtcNow, previous);
                            analysis.Session.Sources = OutboundReputation.UncheckedStatus;
                            revision++;
                        }
                        refresh = Task.Run(() => UpdateLists(lists.Token));
                    }, token);
                    if (!token.IsCancellationRequested)
                    {
                        MarkInterrupted();
                        Message = "La collecte Windows s’est interrompue.";
                    }
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested)
                    {
                        MarkInterrupted();
                        var win = ex as System.ComponentModel.Win32Exception;
                        Message = win != null && win.NativeErrorCode == 1223 ? "Autorisation Windows refusée." : ex.Message;
                    }
                }
                finally
                {
                    lists.Cancel();
                    if (refresh != null)
                    {
                        try { refresh.GetAwaiter().GetResult(); }
                        catch (OperationCanceledException) { }
                    }
                    lock (gate)
                    {
                        if (analysis != null) Result = analysis.Finish(DateTime.UtcNow);
                    }
                    if (Result != null)
                    {
                        try { history.Save(Result); Saved = true; }
                        catch (Exception ex)
                        {
                            if (!OutboundHistory.IsStorageError(ex)) throw;
                            Message = "Écriture de l’historique impossible. Les résultats restent consultables dans cette fenêtre.";
                        }
                    }
                }
            }
        }

        void Observe(OutboundEvent item)
        {
            lock (gate)
            {
                if (analysis == null) return;
                var row = analysis.Observe(item);
                if (row == null) return;
                int count;
                if (reputation != null && (!checkedAddresses.TryGetValue(row, out count) || count != row.Addresses.Count))
                {
                    reputation.Evaluate(row);
                    checkedAddresses[row] = row.Addresses.Count;
                }
                revision++;
            }
        }

        void MarkInterrupted()
        {
            // After an abrupt IPC failure the collector cannot attest to the scope of any loss.
            if (analysis != null) MarkPartial(analysis.Session.StartUtc, DateTime.UtcNow);
        }

        void MarkPartial(DateTime from, DateTime through)
        {
            lock (gate)
            {
                if (analysis == null) return;
                analysis.Partial(from, through);
                revision++;
            }
        }

        void UpdateLists(CancellationToken token)
        {
            Apply(feeds.Cached(DateTime.UtcNow));
            while (!token.IsCancellationRequested)
            {
                Apply(feeds.Refresh(DateTime.UtcNow, token, Apply));
                if (token.WaitHandle.WaitOne(TimeSpan.FromMinutes(1))) return;
            }
        }

        void Apply(OutboundReputation.Snapshot snapshot)
        {
            lock (gate)
            {
                if (reputation != null && reputation.Status == snapshot.Status) return;
                reputation = snapshot;
                analysis.Session.Sources = snapshot.Status;
                foreach (var row in analysis.Session.Rows)
                {
                    snapshot.Evaluate(row);
                    checkedAddresses[row] = row.Addresses.Count;
                }
                revision++;
            }
        }
    }
}
