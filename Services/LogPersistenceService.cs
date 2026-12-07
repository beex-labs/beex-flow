using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace BeeXFlow.Services;

/// <summary>
/// Persists runtime logs asynchronously to data/logs/beexflow-yyyyMMdd.log while the UI
/// keeps only the latest 500 entries in memory. Supports full cleanup on demand and on app exit.
/// </summary>
public sealed class LogPersistenceService
{
    private readonly ConcurrentQueue<string> _writeQueue = new();
    private readonly object _fileLock = new();
    private readonly System.Threading.Timer _flushTimer;
    private volatile bool _disposed;

    public static string LogsDir => Path.Combine(ConfigStore.DataDir, "logs");

    public LogPersistenceService()
    {
        _flushTimer = new System.Threading.Timer(_ => Flush(), null, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(1.5));
    }

    public void Enqueue(string line)
    {
        if (_disposed || string.IsNullOrWhiteSpace(line)) return;
        _writeQueue.Enqueue(line);
    }

    public void Flush()
    {
        if (_writeQueue.IsEmpty) return;

        var batch = new List<string>();
        while (_writeQueue.TryDequeue(out var line))
            batch.Add(line);

        if (batch.Count == 0) return;

        lock (_fileLock)
        {
            try
            {
                Directory.CreateDirectory(LogsDir);
                var filePath = Path.Combine(LogsDir, $"beexflow-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllLines(filePath, batch, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    public void ClearAllLogFiles()
    {
        while (_writeQueue.TryDequeue(out _)) { }

        lock (_fileLock)
        {
            try
            {
                if (!Directory.Exists(LogsDir)) return;
                foreach (var file in Directory.EnumerateFiles(LogsDir, "*.log", SearchOption.TopDirectoryOnly))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }
    }

    public void Shutdown(bool clearLogsOnExit)
    {
        if (_disposed) return;
        _disposed = true;
        try { _flushTimer.Dispose(); } catch { }

        if (clearLogsOnExit)
            ClearAllLogFiles();
        else
            Flush();
    }
}
