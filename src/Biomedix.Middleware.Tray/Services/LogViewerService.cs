using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Implementation of log viewer service for monitoring middleware logs
/// </summary>
public class LogViewerService : ILogViewerService, IDisposable
{
    private readonly ILogger<LogViewerService> _logger;
    private readonly TrayApplicationSettings _settings;
    private readonly List<FileSystemWatcher> _fileWatchers = new();
    private readonly object _logCacheLock = new();
    private readonly List<LogEntry> _logCache = new();
    private bool _isMonitoring = false;

    public event EventHandler<NewLogEntriesEventArgs>? NewLogEntriesDetected;

    // Regex patterns for parsing different log formats
    private static readonly Regex SerilogJsonRegex = new(@"^\{.*\}$", RegexOptions.Compiled);
    private static readonly Regex SerilogTextRegex = new(
        @"^(?<timestamp>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) \[(?<level>\w+)\] (?<message>.*?)(?:\r?\n(?<exception>(?:.*\r?\n)*?))?$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public LogViewerService(
        ILogger<LogViewerService> logger,
        IOptions<TrayApplicationSettings> settings)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settings = settings.Value ?? throw new ArgumentNullException(nameof(settings));
    }

    public async Task<List<LogEntry>> GetRecentLogEntriesAsync(int maxEntries = 100)
    {
        try
        {
            var allEntries = new List<LogEntry>();
            var logFiles = await GetAvailableLogFilesAsync();
            
            // Process files in reverse chronological order (newest first)
            foreach (var logFile in logFiles.OrderByDescending(f => f.LastModified))
            {
                var entries = await ParseLogFileAsync(logFile.FullPath);
                allEntries.AddRange(entries);
                
                if (allEntries.Count >= maxEntries * 2) // Get extra to ensure we have enough after sorting
                    break;
            }

            // Sort by timestamp descending and take the most recent
            return allEntries
                .OrderByDescending(e => e.Timestamp)
                .Take(maxEntries)
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting recent log entries");
            return new List<LogEntry>();
        }
    }

    public async Task<List<LogEntry>> GetLogEntriesAsync(DateTime fromTime, DateTime toTime, LogLevel? level = null)
    {
        try
        {
            var allEntries = new List<LogEntry>();
            var logFiles = await GetAvailableLogFilesAsync();
            
            foreach (var logFile in logFiles.Where(f => f.LastModified >= fromTime))
            {
                var entries = await ParseLogFileAsync(logFile.FullPath);
                allEntries.AddRange(entries.Where(e => 
                    e.Timestamp >= fromTime && 
                    e.Timestamp <= toTime &&
                    (level == null || e.Level == level)));
            }

            return allEntries.OrderByDescending(e => e.Timestamp).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting log entries for time range");
            return new List<LogEntry>();
        }
    }

    public async Task<List<LogEntry>> SearchLogEntriesAsync(string searchText, DateTime? fromTime = null, int maxResults = 1000)
    {
        try
        {
            var allEntries = new List<LogEntry>();
            var logFiles = await GetAvailableLogFilesAsync();
            
            var searchLower = searchText.ToLowerInvariant();
            
            foreach (var logFile in logFiles.OrderByDescending(f => f.LastModified))
            {
                var entries = await ParseLogFileAsync(logFile.FullPath);
                var matchingEntries = entries.Where(e =>
                    (fromTime == null || e.Timestamp >= fromTime) &&
                    (e.Message.ToLowerInvariant().Contains(searchLower) ||
                     e.Category.ToLowerInvariant().Contains(searchLower) ||
                     (e.Exception?.ToLowerInvariant().Contains(searchLower) == true)))
                    .Take(maxResults - allEntries.Count);
                
                allEntries.AddRange(matchingEntries);
                
                if (allEntries.Count >= maxResults)
                    break;
            }

            return allEntries.OrderByDescending(e => e.Timestamp).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error searching log entries");
            return new List<LogEntry>();
        }
    }

    public async Task<List<LogFileInfo>> GetAvailableLogFilesAsync()
    {
        try
        {
            var logFiles = new List<LogFileInfo>();
            var logDirectory = Path.GetDirectoryName(_settings.LogFilePath);
            
            if (string.IsNullOrEmpty(logDirectory) || !Directory.Exists(logDirectory))
            {
                _logger.LogWarning("Log directory not found: {LogDirectory}", logDirectory);
                return logFiles;
            }

            // Get log files matching the pattern
            var logFilePattern = Path.GetFileName(_settings.LogFilePath);
            var searchPattern = logFilePattern.Replace("-", "*"); // Convert template to search pattern
            
            var files = Directory.GetFiles(logDirectory, searchPattern)
                .Where(f => Path.GetExtension(f).Equals(".log", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => new FileInfo(f).LastWriteTime);

            foreach (var file in files)
            {
                var fileInfo = new FileInfo(file);
                var logFileInfo = new LogFileInfo
                {
                    FileName = fileInfo.Name,
                    FullPath = fileInfo.FullName,
                    SizeBytes = fileInfo.Length,
                    LastModified = fileInfo.LastWriteTime,
                    Created = fileInfo.CreationTime,
                    EstimatedEntryCount = await EstimateLogEntryCountAsync(fileInfo.FullName)
                };
                
                logFiles.Add(logFileInfo);
            }

            return logFiles;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting available log files");
            return new List<LogFileInfo>();
        }
    }

    public async Task StartMonitoringAsync()
    {
        if (_isMonitoring) return;

        try
        {
            _logger.LogInformation("Starting log file monitoring");
            _isMonitoring = true;

            // Load initial log cache
            await RefreshLogCacheAsync();

            // Set up file watchers
            var logDirectory = Path.GetDirectoryName(_settings.LogFilePath);
            if (!string.IsNullOrEmpty(logDirectory) && Directory.Exists(logDirectory))
            {
                var watcher = new FileSystemWatcher(logDirectory, "*.log")
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };
                
                watcher.Changed += OnLogFileChanged;
                _fileWatchers.Add(watcher);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting log monitoring");
            _isMonitoring = false;
        }
    }

    public Task StopMonitoringAsync()
    {
        if (!_isMonitoring) return Task.CompletedTask;

        _logger.LogInformation("Stopping log file monitoring");
        _isMonitoring = false;

        foreach (var watcher in _fileWatchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        _fileWatchers.Clear();

        return Task.CompletedTask;
    }

    public async Task<bool> ClearLogFilesAsync()
    {
        try
        {
            var logFiles = await GetAvailableLogFilesAsync();
            var clearedCount = 0;

            foreach (var logFile in logFiles)
            {
                try
                {
                    // Create backup before clearing
                    var backupPath = $"{logFile.FullPath}.backup.{DateTime.UtcNow:yyyyMMddHHmmss}";
                    File.Copy(logFile.FullPath, backupPath);
                    
                    // Clear the file
                    File.WriteAllText(logFile.FullPath, string.Empty);
                    clearedCount++;
                    
                    _logger.LogInformation("Cleared log file {FileName}, backup created at {BackupPath}", 
                        logFile.FileName, backupPath);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error clearing log file {FileName}", logFile.FileName);
                }
            }

            // Clear the cache
            lock (_logCacheLock)
            {
                _logCache.Clear();
            }

            _logger.LogInformation("Cleared {ClearedCount} log files", clearedCount);
            return clearedCount > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error clearing log files");
            return false;
        }
    }

    public async Task<bool> ExportLogEntriesAsync(List<LogEntry> entries, string filePath, ExportFormat format)
    {
        try
        {
            await using var writer = new StreamWriter(filePath, false, Encoding.UTF8);

            switch (format)
            {
                case ExportFormat.Text:
                    await ExportAsTextAsync(writer, entries);
                    break;
                case ExportFormat.Csv:
                    await ExportAsCsvAsync(writer, entries);
                    break;
                case ExportFormat.Json:
                    await ExportAsJsonAsync(writer, entries);
                    break;
                case ExportFormat.Html:
                    await ExportAsHtmlAsync(writer, entries);
                    break;
            }

            _logger.LogInformation("Exported {EntryCount} log entries to {FilePath} as {Format}", 
                entries.Count, filePath, format);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting log entries to {FilePath}", filePath);
            return false;
        }
    }

    private async Task<List<LogEntry>> ParseLogFileAsync(string filePath)
    {
        try
        {
            var entries = new List<LogEntry>();
            var lines = await File.ReadAllLinesAsync(filePath);

            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;

                var entry = ParseLogLine(line, filePath);
                if (entry != null)
                {
                    entries.Add(entry);
                }
            }

            return entries;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error parsing log file {FilePath}", filePath);
            return new List<LogEntry>();
        }
    }

    private LogEntry? ParseLogLine(string line, string sourceFile)
    {
        try
        {
            // Try parsing as JSON first (Serilog compact format)
            if (SerilogJsonRegex.IsMatch(line))
            {
                return ParseJsonLogLine(line, sourceFile);
            }

            // Try parsing as structured text format
            var match = SerilogTextRegex.Match(line);
            if (match.Success)
            {
                return ParseTextLogLine(match, sourceFile, line);
            }

            // Fallback: treat as plain text
            return new LogEntry
            {
                Timestamp = DateTime.UtcNow,
                Level = LogLevel.Information,
                Category = "Unknown",
                Message = line,
                SourceFile = Path.GetFileName(sourceFile),
                RawText = line
            };
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error parsing log line: {Line}", line);
            return null;
        }
    }

    private LogEntry? ParseJsonLogLine(string line, string sourceFile)
    {
        try
        {
            var logData = JsonSerializer.Deserialize<Dictionary<string, object>>(line);
            if (logData == null) return null;

            var entry = new LogEntry
            {
                SourceFile = Path.GetFileName(sourceFile),
                RawText = line
            };

            // Parse timestamp
            if (logData.TryGetValue("@t", out var timestampObj))
            {
                if (DateTime.TryParse(timestampObj.ToString(), out var timestamp))
                {
                    entry.Timestamp = timestamp;
                }
            }

            // Parse level
            if (logData.TryGetValue("@l", out var levelObj))
            {
                if (Enum.TryParse<LogLevel>(levelObj.ToString(), true, out var level))
                {
                    entry.Level = level;
                }
            }

            // Parse message
            if (logData.TryGetValue("@mt", out var messageObj))
            {
                entry.Message = messageObj.ToString() ?? "";
            }

            // Parse exception
            if (logData.TryGetValue("@x", out var exceptionObj))
            {
                entry.Exception = exceptionObj.ToString();
            }

            // Parse source context (category)
            if (logData.TryGetValue("SourceContext", out var sourceContextObj))
            {
                entry.Category = sourceContextObj.ToString() ?? "";
            }

            // Add other properties
            foreach (var kvp in logData.Where(x => !x.Key.StartsWith("@") && x.Key != "SourceContext"))
            {
                entry.Properties[kvp.Key] = kvp.Value;
            }

            return entry;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error parsing JSON log line");
            return null;
        }
    }

    private LogEntry ParseTextLogLine(Match match, string sourceFile, string rawLine)
    {
        var timestampStr = match.Groups["timestamp"].Value;
        var levelStr = match.Groups["level"].Value;
        var message = match.Groups["message"].Value;
        var exception = match.Groups["exception"].Value;

        var entry = new LogEntry
        {
            Message = message,
            SourceFile = Path.GetFileName(sourceFile),
            RawText = rawLine
        };

        // Parse timestamp
        if (DateTime.TryParseExact(timestampStr, "yyyy-MM-dd HH:mm:ss.fff", 
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
        {
            entry.Timestamp = timestamp;
        }

        // Parse level
        if (Enum.TryParse<LogLevel>(levelStr, true, out var level))
        {
            entry.Level = level;
        }

        // Set exception if present
        if (!string.IsNullOrWhiteSpace(exception))
        {
            entry.Exception = exception.Trim();
        }

        // Extract category from message if possible
        var categoryMatch = Regex.Match(message, @"^(\w+(?:\.\w+)*):?");
        if (categoryMatch.Success)
        {
            entry.Category = categoryMatch.Groups[1].Value;
        }

        return entry;
    }

    private async Task<int> EstimateLogEntryCountAsync(string filePath)
    {
        try
        {
            var fileInfo = new FileInfo(filePath);
            if (fileInfo.Length == 0) return 0;

            // Sample first 1KB to estimate average line length
            const int sampleSize = 1024;
            var buffer = new byte[Math.Min(sampleSize, fileInfo.Length)];
            
            await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            await stream.ReadAsync(buffer, 0, buffer.Length);
            
            var sampleText = Encoding.UTF8.GetString(buffer);
            var lineCount = sampleText.Count(c => c == '\n');
            
            if (lineCount == 0) return 1;
            
            var avgLineLength = (double)buffer.Length / lineCount;
            return (int)(fileInfo.Length / avgLineLength);
        }
        catch
        {
            return 0;
        }
    }

    private async void OnLogFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!_isMonitoring) return;

        try
        {
            // Debounce file change events
            await Task.Delay(500);
            
            var newEntries = await ParseLogFileAsync(e.FullPath);
            if (!newEntries.Any()) return;

            lock (_logCacheLock)
            {
                // Get entries that weren't in cache
                var lastCacheTimestamp = _logCache.Count > 0 ? _logCache.Max(e => e.Timestamp) : DateTime.MinValue;
                var actualNewEntries = newEntries.Where(e => e.Timestamp > lastCacheTimestamp).ToList();
                
                if (actualNewEntries.Any())
                {
                    _logCache.AddRange(actualNewEntries);
                    
                    // Keep cache size manageable
                    if (_logCache.Count > 10000)
                    {
                        _logCache.RemoveRange(0, _logCache.Count - 5000);
                    }

                    NewLogEntriesDetected?.Invoke(this, new NewLogEntriesEventArgs
                    {
                        NewEntries = actualNewEntries,
                        SourceFile = Path.GetFileName(e.FullPath)
                    });
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error processing log file change for {FilePath}", e.FullPath);
        }
    }

    private async Task RefreshLogCacheAsync()
    {
        try
        {
            var recentEntries = await GetRecentLogEntriesAsync(1000);
            
            lock (_logCacheLock)
            {
                _logCache.Clear();
                _logCache.AddRange(recentEntries);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error refreshing log cache");
        }
    }

    private static async Task ExportAsTextAsync(StreamWriter writer, List<LogEntry> entries)
    {
        foreach (var entry in entries.OrderBy(e => e.Timestamp))
        {
            await writer.WriteLineAsync($"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{entry.LevelText}] {entry.Category}: {entry.Message}");
            if (!string.IsNullOrEmpty(entry.Exception))
            {
                await writer.WriteLineAsync($"    Exception: {entry.Exception}");
            }
        }
    }

    private static async Task ExportAsCsvAsync(StreamWriter writer, List<LogEntry> entries)
    {
        await writer.WriteLineAsync("Timestamp,Level,Category,Message,Exception,SourceFile");
        
        foreach (var entry in entries.OrderBy(e => e.Timestamp))
        {
            var line = $"\"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff}\",\"{entry.LevelText}\",\"{entry.Category}\",\"{entry.Message.Replace("\"", "\"\"")}\",\"{entry.Exception?.Replace("\"", "\"\"") ?? ""}\",\"{entry.SourceFile}\"";
            await writer.WriteLineAsync(line);
        }
    }

    private static async Task ExportAsJsonAsync(StreamWriter writer, List<LogEntry> entries)
    {
        var json = JsonSerializer.Serialize(entries.OrderBy(e => e.Timestamp), new JsonSerializerOptions
        {
            WriteIndented = true
        });
        await writer.WriteAsync(json);
    }

    private static async Task ExportAsHtmlAsync(StreamWriter writer, List<LogEntry> entries)
    {
        await writer.WriteLineAsync("<!DOCTYPE html>");
        await writer.WriteLineAsync("<html><head><title>Log Export</title>");
        await writer.WriteLineAsync("<style>table{border-collapse:collapse;width:100%;} th,td{border:1px solid #ddd;padding:8px;text-align:left;} th{background-color:#f2f2f2;} .error{color:red;} .warning{color:orange;} .info{color:blue;}</style>");
        await writer.WriteLineAsync("</head><body>");
        await writer.WriteLineAsync("<h1>Log Export</h1>");
        await writer.WriteLineAsync("<table>");
        await writer.WriteLineAsync("<tr><th>Timestamp</th><th>Level</th><th>Category</th><th>Message</th><th>Exception</th></tr>");
        
        foreach (var entry in entries.OrderBy(e => e.Timestamp))
        {
            var levelClass = entry.Level switch
            {
                LogLevel.Error or LogLevel.Critical => "error",
                LogLevel.Warning => "warning",
                LogLevel.Information => "info",
                _ => ""
            };
            
            await writer.WriteLineAsync($"<tr class=\"{levelClass}\">");
            await writer.WriteLineAsync($"<td>{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff}</td>");
            await writer.WriteLineAsync($"<td>{entry.LevelText}</td>");
            await writer.WriteLineAsync($"<td>{System.Net.WebUtility.HtmlEncode(entry.Category)}</td>");
            await writer.WriteLineAsync($"<td>{System.Net.WebUtility.HtmlEncode(entry.Message)}</td>");
            await writer.WriteLineAsync($"<td>{System.Net.WebUtility.HtmlEncode(entry.Exception ?? "")}</td>");
            await writer.WriteLineAsync("</tr>");
        }
        
        await writer.WriteLineAsync("</table>");
        await writer.WriteLineAsync("</body></html>");
    }

    public void Dispose()
    {
        foreach (var watcher in _fileWatchers)
        {
            watcher.Dispose();
        }
        _fileWatchers.Clear();
    }
}