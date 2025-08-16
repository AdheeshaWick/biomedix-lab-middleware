namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Service interface for viewing and monitoring log files
/// </summary>
public interface ILogViewerService
{
    /// <summary>
    /// Get recent log entries
    /// </summary>
    Task<List<LogEntry>> GetRecentLogEntriesAsync(int maxEntries = 100);

    /// <summary>
    /// Get log entries from a specific time range
    /// </summary>
    Task<List<LogEntry>> GetLogEntriesAsync(DateTime fromTime, DateTime toTime, LogLevel? level = null);

    /// <summary>
    /// Search log entries by text
    /// </summary>
    Task<List<LogEntry>> SearchLogEntriesAsync(string searchText, DateTime? fromTime = null, int maxResults = 1000);

    /// <summary>
    /// Get available log files
    /// </summary>
    Task<List<LogFileInfo>> GetAvailableLogFilesAsync();

    /// <summary>
    /// Start monitoring log files for new entries
    /// </summary>
    Task StartMonitoringAsync();

    /// <summary>
    /// Stop monitoring log files
    /// </summary>
    Task StopMonitoringAsync();

    /// <summary>
    /// Clear all log files (with confirmation)
    /// </summary>
    Task<bool> ClearLogFilesAsync();

    /// <summary>
    /// Export log entries to file
    /// </summary>
    Task<bool> ExportLogEntriesAsync(List<LogEntry> entries, string filePath, ExportFormat format);

    /// <summary>
    /// Event raised when new log entries are detected
    /// </summary>
    event EventHandler<NewLogEntriesEventArgs>? NewLogEntriesDetected;
}

/// <summary>
/// Log entry information
/// </summary>
public class LogEntry
{
    public DateTime Timestamp { get; set; }
    public LogLevel Level { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? Exception { get; set; }
    public Dictionary<string, object> Properties { get; set; } = new();
    public string SourceFile { get; set; } = string.Empty;
    public string RawText { get; set; } = string.Empty;

    public bool IsError => Level == LogLevel.Error || Level == LogLevel.Critical;
    public bool IsWarning => Level == LogLevel.Warning;
    public bool IsInfo => Level == LogLevel.Information;
    public bool IsDebug => Level == LogLevel.Debug || Level == LogLevel.Trace;

    public string LevelText => Level switch
    {
        LogLevel.Trace => "TRACE",
        LogLevel.Debug => "DEBUG",
        LogLevel.Information => "INFO",
        LogLevel.Warning => "WARN",
        LogLevel.Error => "ERROR",
        LogLevel.Critical => "FATAL",
        LogLevel.None => "NONE",
        _ => "UNKNOWN"
    };

    public string ShortMessage
    {
        get
        {
            if (Message.Length <= 100) return Message;
            return Message[..97] + "...";
        }
    }
}

/// <summary>
/// Log file information
/// </summary>
public class LogFileInfo
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime LastModified { get; set; }
    public DateTime Created { get; set; }
    public int EstimatedEntryCount { get; set; }

    public string SizeText
    {
        get
        {
            if (SizeBytes < 1024) return $"{SizeBytes} B";
            if (SizeBytes < 1024 * 1024) return $"{SizeBytes / 1024:F1} KB";
            return $"{SizeBytes / (1024 * 1024):F1} MB";
        }
    }

    public bool IsActive => (DateTime.Now - LastModified) < TimeSpan.FromMinutes(5);
}

/// <summary>
/// Log levels for filtering
/// </summary>
public enum LogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5,
    None = 6
}

/// <summary>
/// Export formats for log entries
/// </summary>
public enum ExportFormat
{
    Text,
    Csv,
    Json,
    Html
}

/// <summary>
/// Event arguments for new log entries
/// </summary>
public class NewLogEntriesEventArgs : EventArgs
{
    public List<LogEntry> NewEntries { get; set; } = new();
    public string SourceFile { get; set; } = string.Empty;
    public DateTime DetectedAt { get; set; } = DateTime.UtcNow;
}