using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using Polly;
using System.Collections.Concurrent;

namespace SyncSentinel.Services
{
    public class SyncEngine
    {
        private readonly Channel<string> _fileQueue;
        private readonly FileSystemWatcher _watcher;
        private CancellationTokenSource _cts;

        private readonly string _sourcePath;
        private readonly string _destinationPath;

        private readonly ConcurrentDictionary<string, CancellationTokenSource> _debounceTokens = new();
        private readonly int _debounceWaitTimeMs = 500;

        // Tracks files that are currently in the queue or actively syncing
        private readonly ConcurrentDictionary<string, bool> _activeFiles = new();
        private readonly Action<string, string, double> _onProgressUpdate;

        public SyncEngine(string sourcePath, string destinationPath, Action<string, string, double> onProgressUpdate)
        {
            _onProgressUpdate = onProgressUpdate;

            _sourcePath = sourcePath;
            _destinationPath = destinationPath;

            _fileQueue = Channel.CreateUnbounded<string>();

            _watcher = new FileSystemWatcher(sourcePath)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                IncludeSubdirectories = true
            };

            _watcher.Created += OnFileChanged;
            _watcher.Changed += OnFileChanged;
            _watcher.Renamed += OnFileRenamed;
            _watcher.Deleted += OnFileDeleted;
        }

        private void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            if (Directory.Exists(e.FullPath))
            {
                string relativePath = Path.GetRelativePath(_sourcePath, e.FullPath);
                string destDirPath = Path.Combine(_destinationPath, relativePath);

                Directory.CreateDirectory(destDirPath);

                _onProgressUpdate?.Invoke(e.Name, "Folder Created", 100);
                return;
            }

            DebounceFileEvent(e.FullPath);
        }

        private void OnFileRenamed(object sender, RenamedEventArgs e)
        {
            string oldDestinationPath = Path.Combine(_destinationPath, e.OldName);
            string newDestinationPath = Path.Combine(_destinationPath, e.Name);

            try
            {
                if (Directory.Exists(oldDestinationPath))
                {
                    if (Directory.Exists(newDestinationPath))
                    {
                        Directory.Delete(newDestinationPath, true);
                    }

                    Directory.Move(oldDestinationPath, newDestinationPath);

                    _onProgressUpdate?.Invoke(e.OldName, $"Folder Renamed to {e.Name}", 100);
                }
                else if (File.Exists(oldDestinationPath))
                {
                    if (File.Exists(newDestinationPath))
                    {
                        File.Delete(newDestinationPath);
                    }

                    File.Move(oldDestinationPath, newDestinationPath);

                    _onProgressUpdate?.Invoke(e.OldName, $"Renamed to {e.Name}", 100);
                }
                else
                {
                    DebounceFileEvent(e.FullPath);
                }
            }
            catch (IOException)
            {
                _onProgressUpdate?.Invoke(e.OldName, "Rename Failed (Locked)", 0);
            }
        }

        private void OnFileDeleted(object sender, FileSystemEventArgs e)
        {
            string relativePath = Path.GetRelativePath(_sourcePath, e.FullPath);
            string destPath = Path.Combine(_destinationPath, relativePath);

            try
            {
                if (File.Exists(destPath))
                {
                    File.Delete(destPath);
                    _onProgressUpdate?.Invoke(e.Name, "File Deleted", 100);
                }
                else if (Directory.Exists(destPath))
                {
                    Directory.Delete(destPath, true);
                    _onProgressUpdate?.Invoke(e.Name, "Folder Deleted", 100);
                }
            }
            catch (IOException)
            {
                _onProgressUpdate?.Invoke(e.Name, "Delete Failed (Locked)", 0);
            }
            catch (UnauthorizedAccessException)
            {
                _onProgressUpdate?.Invoke(e.Name, "Delete Failed (Access Denied)", 0);
            }
        }

        private void DebounceFileEvent(string filePath)
        {
            if (_debounceTokens.TryGetValue(filePath, out var existingCts))
            {
                existingCts.Cancel();
            }

            var newCts = new CancellationTokenSource();
            _debounceTokens[filePath] = newCts;

            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(_debounceWaitTimeMs, newCts.Token);

                    if (_activeFiles.TryAdd(filePath, true))
                    {
                        _fileQueue.Writer.TryWrite(filePath);
                    }
                }
                catch (TaskCanceledException)
                {
                    // Another event came in for this file and cancelled this timer.
                    // We just silently swallow this exception and let the newer timer handle it.
                }
                finally
                {
                    if (_debounceTokens.TryGetValue(filePath, out var activeCts) && activeCts == newCts)
                    {
                        _debounceTokens.TryRemove(filePath, out _);
                        newCts.Dispose();
                    }
                }
            });
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _watcher.EnableRaisingEvents = true;

            Task.Run(() => ProcessQueueAsync(_cts.Token));
        }

        public void Stop()
        {
            _watcher.EnableRaisingEvents = false;
            _cts?.Cancel();
        }

        private async Task ProcessQueueAsync(CancellationToken token)
        {
            try
            {
                while (await _fileQueue.Reader.WaitToReadAsync(token))
                {
                    while (_fileQueue.Reader.TryRead(out string filePath))
                    {
                        await SyncSingleFileAsync(filePath, token);
                    }
                }
            }
            catch (OperationCanceledException)
            {}
        }

        private async Task SyncSingleFileAsync(string filePath, CancellationToken token)
        {
            try
            {
                string fileName = Path.GetFileName(filePath);

                var retryPolicy = Policy
                    .Handle<IOException>()
                    .WaitAndRetryAsync(
                        retryCount: 5,
                        sleepDurationProvider: attempt => TimeSpan.FromSeconds(Math.Pow(2, attempt)),
                        onRetry: (exception, timeSpan, retryCount, context) =>
                        {
                            _onProgressUpdate?.Invoke(fileName, $"Locked. Retry {retryCount}/5...", 0);
                        });

                await retryPolicy.ExecuteAsync(async () =>
                {
                    token.ThrowIfCancellationRequested();

                    string relativePath = Path.GetRelativePath(_sourcePath, filePath);
                    string destFilePath = Path.Combine(_destinationPath, relativePath);

                    string fileName = Path.GetFileName(filePath);

                    string destFolder = Path.GetDirectoryName(destFilePath);
                    if (!Directory.Exists(destFolder))
                    {
                        Directory.CreateDirectory(destFolder);
                    }

                    _onProgressUpdate?.Invoke(fileName, "Starting...", 0);

                    using (var sourceStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var destinationStream = new FileStream(destFilePath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[81920]; // Read in 80KB chunks
                        long totalBytes = sourceStream.Length;
                        long totalRead = 0;
                        int bytesRead;

                        while ((bytesRead = await sourceStream.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                        {
                            await destinationStream.WriteAsync(buffer, 0, bytesRead, token);

                            totalRead += bytesRead;

                            if (totalBytes > 0)
                            {
                                double progress = ((double)totalRead / totalBytes) * 100;
                                _onProgressUpdate?.Invoke(fileName, "Syncing...", progress);
                            }
                        }
                    }

                    _onProgressUpdate?.Invoke(fileName, "Completed", 100);
                });
            }
            finally
            {
                _activeFiles.TryRemove(filePath, out _);
            }
        }
    }
}
