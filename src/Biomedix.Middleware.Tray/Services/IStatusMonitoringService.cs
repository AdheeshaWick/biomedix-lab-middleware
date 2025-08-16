namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Service interface for monitoring middleware status and statistics
/// </summary>
public interface IStatusMonitoringService
{
    /// <summary>
    /// Get overall system status
    /// </summary>
    Task<SystemStatus> GetSystemStatusAsync();

    /// <summary>
    /// Get device connection status
    /// </summary>
    Task<DeviceStatus> GetDeviceStatusAsync();

    /// <summary>
    /// Get queue statistics
    /// </summary>
    Task<QueueStatus> GetQueueStatusAsync();

    /// <summary>
    /// Get API connectivity status
    /// </summary>
    Task<ApiStatus> GetApiStatusAsync();

    /// <summary>
    /// Get performance metrics
    /// </summary>
    Task<PerformanceMetrics> GetPerformanceMetricsAsync();

    /// <summary>
    /// Start monitoring with automatic updates
    /// </summary>
    Task StartMonitoringAsync();

    /// <summary>
    /// Stop monitoring
    /// </summary>
    Task StopMonitoringAsync();

    /// <summary>
    /// Event raised when system status changes
    /// </summary>
    event EventHandler<SystemStatusChangedEventArgs>? SystemStatusChanged;

    /// <summary>
    /// Event raised when device status changes
    /// </summary>
    event EventHandler<DeviceStatusChangedEventArgs>? DeviceStatusChanged;

    /// <summary>
    /// Event raised when queue status changes significantly
    /// </summary>
    event EventHandler<QueueStatusChangedEventArgs>? QueueStatusChanged;
}

/// <summary>
/// Overall system status
/// </summary>
public class SystemStatus
{
    public SystemHealthLevel HealthLevel { get; set; } = SystemHealthLevel.Unknown;
    public string Summary { get; set; } = string.Empty;
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
    public List<SystemAlert> Alerts { get; set; } = new();
    public Dictionary<string, object> Metrics { get; set; } = new();

    public bool IsHealthy => HealthLevel == SystemHealthLevel.Healthy;
    public bool HasWarnings => HealthLevel == SystemHealthLevel.Warning;
    public bool HasErrors => HealthLevel == SystemHealthLevel.Error;
    public bool IsCritical => HealthLevel == SystemHealthLevel.Critical;
}

/// <summary>
/// Device connection and communication status
/// </summary>
public class DeviceStatus
{
    public string DeviceModel { get; set; } = string.Empty;
    public DeviceConnectionState ConnectionState { get; set; } = DeviceConnectionState.Disconnected;
    public string ConnectionDetails { get; set; } = string.Empty;
    public DateTime? LastCommunication { get; set; }
    public long TotalMessagesReceived { get; set; }
    public long TotalChecksumErrors { get; set; }
    public long TotalConnectionErrors { get; set; }
    public TimeSpan? Uptime { get; set; }
    public Dictionary<string, object> ExtendedInfo { get; set; } = new();

    public bool IsConnected => ConnectionState == DeviceConnectionState.Connected || ConnectionState == DeviceConnectionState.Reading;
    public bool IsReading => ConnectionState == DeviceConnectionState.Reading;
    public bool HasRecentActivity => LastCommunication.HasValue && (DateTime.UtcNow - LastCommunication.Value) < TimeSpan.FromMinutes(5);
}

/// <summary>
/// Queue processing status and statistics
/// </summary>
public class QueueStatus
{
    public int PendingCount { get; set; }
    public int InProgressCount { get; set; }
    public int RetryingCount { get; set; }
    public int DeliveredCount { get; set; }
    public int FailedCount { get; set; }
    public DateTime? OldestPendingAt { get; set; }
    public double AverageRetryCount { get; set; }
    public double ProcessingRate { get; set; } // items per minute
    public TimeSpan? AverageProcessingTime { get; set; }

    public int TotalCount => PendingCount + InProgressCount + RetryingCount + DeliveredCount + FailedCount;
    public bool HasBacklog => PendingCount > 100 || RetryingCount > 50;
    public bool IsHealthy => FailedCount < TotalCount * 0.05; // Less than 5% failure rate
}

/// <summary>
/// API connectivity and performance status
/// </summary>
public class ApiStatus
{
    public bool IsConnected { get; set; }
    public string BaseUrl { get; set; } = string.Empty;
    public TimeSpan? LastResponseTime { get; set; }
    public DateTime? LastSuccessfulCall { get; set; }
    public DateTime? LastFailedCall { get; set; }
    public string? LastError { get; set; }
    public int SuccessCount { get; set; }
    public int ErrorCount { get; set; }
    public double SuccessRate => (SuccessCount + ErrorCount) > 0 ? (double)SuccessCount / (SuccessCount + ErrorCount) : 0;

    public bool IsHealthy => IsConnected && SuccessRate > 0.95;
    public bool HasRecentErrors => LastFailedCall.HasValue && (DateTime.UtcNow - LastFailedCall.Value) < TimeSpan.FromMinutes(10);
}

/// <summary>
/// Performance metrics for the system
/// </summary>
public class PerformanceMetrics
{
    public double CpuUsagePercent { get; set; }
    public long MemoryUsageBytes { get; set; }
    public long MemoryUsageMB => MemoryUsageBytes / (1024 * 1024);
    public double DiskUsagePercent { get; set; }
    public int ThreadCount { get; set; }
    public TimeSpan ProcessUptime { get; set; }
    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// System alert/notification
/// </summary>
public class SystemAlert
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public AlertLevel Level { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsAcknowledged { get; set; }
    public Dictionary<string, object> Data { get; set; } = new();
}

/// <summary>
/// System health levels
/// </summary>
public enum SystemHealthLevel
{
    Unknown,
    Healthy,
    Warning,
    Error,
    Critical
}

/// <summary>
/// Device connection states
/// </summary>
public enum DeviceConnectionState
{
    Unknown,
    Disconnected,
    Connecting,
    Connected,
    Reading,
    Error
}

/// <summary>
/// Alert levels
/// </summary>
public enum AlertLevel
{
    Info,
    Warning,
    Error,
    Critical
}

/// <summary>
/// Event arguments for system status changes
/// </summary>
public class SystemStatusChangedEventArgs : EventArgs
{
    public SystemStatus PreviousStatus { get; set; } = null!;
    public SystemStatus CurrentStatus { get; set; } = null!;
}

/// <summary>
/// Event arguments for device status changes
/// </summary>
public class DeviceStatusChangedEventArgs : EventArgs
{
    public DeviceStatus PreviousStatus { get; set; } = null!;
    public DeviceStatus CurrentStatus { get; set; } = null!;
}

/// <summary>
/// Event arguments for queue status changes
/// </summary>
public class QueueStatusChangedEventArgs : EventArgs
{
    public QueueStatus PreviousStatus { get; set; } = null!;
    public QueueStatus CurrentStatus { get; set; } = null!;
}