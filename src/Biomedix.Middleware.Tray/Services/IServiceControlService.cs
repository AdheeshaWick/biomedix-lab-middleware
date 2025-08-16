using System.ServiceProcess;

namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Service interface for controlling the middleware Windows service
/// </summary>
public interface IServiceControlService
{
    /// <summary>
    /// Get current service status
    /// </summary>
    Task<ServiceStatus> GetServiceStatusAsync();

    /// <summary>
    /// Start the middleware service
    /// </summary>
    Task<ServiceOperationResult> StartServiceAsync();

    /// <summary>
    /// Stop the middleware service
    /// </summary>
    Task<ServiceOperationResult> StopServiceAsync();

    /// <summary>
    /// Restart the middleware service
    /// </summary>
    Task<ServiceOperationResult> RestartServiceAsync();

    /// <summary>
    /// Install the middleware service
    /// </summary>
    Task<ServiceOperationResult> InstallServiceAsync(string executablePath);

    /// <summary>
    /// Uninstall the middleware service
    /// </summary>
    Task<ServiceOperationResult> UninstallServiceAsync();

    /// <summary>
    /// Check if service is installed
    /// </summary>
    Task<bool> IsServiceInstalledAsync();

    /// <summary>
    /// Get service startup type
    /// </summary>
    Task<ServiceStartMode> GetServiceStartModeAsync();

    /// <summary>
    /// Set service startup type
    /// </summary>
    Task<ServiceOperationResult> SetServiceStartModeAsync(ServiceStartMode startMode);

    /// <summary>
    /// Event raised when service status changes
    /// </summary>
    event EventHandler<ServiceStatusChangedEventArgs>? ServiceStatusChanged;
}

/// <summary>
/// Service status information
/// </summary>
public class ServiceStatus
{
    public bool IsInstalled { get; set; }
    public ServiceControllerStatus Status { get; set; } = ServiceControllerStatus.Stopped;
    public ServiceStartMode StartType { get; set; } = ServiceStartMode.Manual;
    public string DisplayName { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public DateTime? LastStartTime { get; set; }
    public TimeSpan? Uptime { get; set; }
    public string? ExecutablePath { get; set; }
    public string? ErrorMessage { get; set; }

    public bool IsRunning => Status == ServiceControllerStatus.Running;
    public bool IsStopped => Status == ServiceControllerStatus.Stopped;
    public bool IsStarting => Status == ServiceControllerStatus.StartPending;
    public bool IsStopping => Status == ServiceControllerStatus.StopPending;
}

/// <summary>
/// Result of a service operation
/// </summary>
public class ServiceOperationResult
{
    public bool IsSuccess { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? ErrorDetails { get; set; }
    public TimeSpan Duration { get; set; }
    public ServiceControllerStatus? ResultingStatus { get; set; }

    public static ServiceOperationResult Success(string message, TimeSpan duration, ServiceControllerStatus? status = null)
    {
        return new ServiceOperationResult
        {
            IsSuccess = true,
            Message = message,
            Duration = duration,
            ResultingStatus = status
        };
    }

    public static ServiceOperationResult Failure(string message, string? errorDetails = null, TimeSpan duration = default)
    {
        return new ServiceOperationResult
        {
            IsSuccess = false,
            Message = message,
            ErrorDetails = errorDetails,
            Duration = duration
        };
    }
}

/// <summary>
/// Event arguments for service status changes
/// </summary>
public class ServiceStatusChangedEventArgs : EventArgs
{
    public ServiceStatus PreviousStatus { get; set; } = null!;
    public ServiceStatus CurrentStatus { get; set; } = null!;
    public DateTime ChangeTime { get; set; } = DateTime.UtcNow;
}