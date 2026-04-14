using System.Text;

namespace LanScreenShare.Diagnostics;

public sealed class FileAppLogger : IAppLogger
{
    private readonly string _logFilePath;
    private readonly object _syncRoot = new();

    public FileAppLogger(string applicationName)
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            applicationName,
            "logs");
        Directory.CreateDirectory(root);

        _logFilePath = Path.Combine(root, $"{DateTime.Now:yyyyMMdd}.log");
    }

    public event EventHandler<LogEntry>? EntryWritten;

    public void Log(AppLogLevel level, string category, string message)
    {
        var entry = new LogEntry(DateTimeOffset.Now, level, category, message);
        var line = $"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{entry.Level}] {entry.Category}: {entry.Message}";

        lock (_syncRoot)
        {
            File.AppendAllText(_logFilePath, line + Environment.NewLine, Encoding.UTF8);
        }

        EntryWritten?.Invoke(this, entry);
    }

    public void Dispose()
    {
    }
}
