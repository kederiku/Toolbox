using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace AtelierPC
{
    internal sealed class ConversionBatch
    {
        readonly BatchFile[] files, pending;
        readonly string folder, extension;
        readonly HashSet<string> occupied;
        readonly Action<BatchFile, int, int, double> report;
        internal readonly CancellationToken Token;
        internal int Saved { get { return files.Count(file => file.State == BatchFileState.Saved); } }

        internal ConversionBatch(BatchFile[] files, string folder, string extension, CancellationToken token, Action<BatchFile, int, int, double> report)
        {
            this.files = files;
            pending = files.Where(file => file.State != BatchFileState.Saved).ToArray();
            this.folder = folder;
            this.extension = extension;
            this.report = report;
            Token = token;
            occupied = new HashSet<string>(files.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
            occupied.UnionWith(files.Where(f => f.SavedPath != null).Select(f => f.SavedPath));
            foreach (var file in pending) file.Set(BatchFileState.Waiting, "En attente", "");
        }

        internal string Summary
        {
            get
            {
                int saved = Saved, failed = files.Count(file => file.State == BatchFileState.Failed);
                string text = string.Format("{0} sur {1} enregistrés", saved, files.Length);
                if (saved < files.Length) text += string.Format(" · {0} à reprendre", files.Length - saved);
                if (failed > 0) text += string.Format(" · {0} échec{1}", failed, failed > 1 ? "s" : "");
                return text;
            }
        }

        internal void FailPending(string reason)
        {
            foreach (var file in pending.Where(file => file.State != BatchFileState.Saved && file.State != BatchFileState.Failed))
                file.Set(BatchFileState.Failed, "Échec", reason);
        }

        string NextDestination(string source)
        {
            string stem = Path.GetFileNameWithoutExtension(source);
            if (string.IsNullOrEmpty(stem)) stem = "Conversion";
            for (int suffix = 1; ; suffix++)
            {
                Token.ThrowIfCancellationRequested();
                string name = suffix == 1 ? stem : stem + " (" + suffix + ")";
                string path = Path.GetFullPath(Path.Combine(folder, name + "." + extension));
                if (!occupied.Contains(path) && !File.Exists(path) && !Directory.Exists(path))
                    return path;
            }
        }

        internal async Task ConvertAsync<TEngine>(Func<TEngine> createEngine, Action<TEngine, string, string, IProgress<FileProgress>> convert)
            where TEngine : IDisposable
        {
            int current = 0;
            try
            {
                using (var engine = await Task.Run(createEngine, Token))
                {
                    for (; current < pending.Length; current++)
                    {
                        Token.ThrowIfCancellationRequested();
                        int index = current;
                        var file = pending[index];
                        file.Set(BatchFileState.Running, "Lecture", "");
                        report(file, index, pending.Length, -1);
                        IProgress<FileProgress> progress = new Progress<FileProgress>(update => {
                            if (index != current || file.State != BatchFileState.Running || Token.IsCancellationRequested) return;
                            file.Report(update);
                            report(file, index, pending.Length, file.IsIndeterminate ? -1 : file.Progress);
                        });
                        try
                        {
                            string destination = await Task.Run(() => {
                                string path = NextDestination(file.Source);
                                convert(engine, file.Source, path, progress);
                                return path;
                            }, Token);
                            occupied.Add(destination);
                            file.MarkSaved(destination);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            file.Set(BatchFileState.Failed, "Échec", ex.Message);
                        }
                        report(file, index, pending.Length, 100);
                    }
                }
            }
            finally
            {
                for (; current < pending.Length; current++)
                {
                    var file = pending[current];
                    if (file.State == BatchFileState.Running && Token.IsCancellationRequested)
                        file.Set(BatchFileState.Canceled, "Annulé", "");
                    else if (file.State == BatchFileState.Waiting || file.State == BatchFileState.Running)
                        file.Set(BatchFileState.Skipped, "Non traité", "");
                }
            }
        }

        sealed class DialogOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            internal DialogOwner(Window window) { Handle = new WindowInteropHelper(window).EnsureHandle(); }
        }

        internal static string ChooseFolder(Window owner, string initial, string description = "Choisissez le dossier où enregistrer les fichiers convertis.")
        {
            using (var dialog = new Forms.FolderBrowserDialog {
                Description = description,
                SelectedPath = initial, ShowNewFolderButton = true
            })
                return dialog.ShowDialog(new DialogOwner(owner)) == Forms.DialogResult.OK ? dialog.SelectedPath : null;
        }
    }
}
