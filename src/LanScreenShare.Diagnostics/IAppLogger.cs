namespace LanScreenShare.Diagnostics;

public interface IAppLogger : IDisposable
{
    event EventHandler<LogEntry>? EntryWritten;

    void Log(AppLogLevel level, string category, string message);
}
