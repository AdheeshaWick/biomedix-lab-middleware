using Biomedix.Middleware.Core.Models;
using Biomedix.Middleware.Core.Models.Configuration;

namespace Biomedix.Middleware.Core.Interfaces;

/// <summary>
/// Interface for device-specific adapters that handle communication with laboratory analyzers
/// </summary>
public interface IDeviceAdapter : IAsyncDisposable
{
    /// <summary>
    /// Device model name (e.g., "Maglumi 600")
    /// </summary>
    string DeviceModel { get; }

    /// <summary>
    /// Unique device identifier for this PC/device combination
    /// </summary>
    string DeviceId { get; }

    /// <summary>
    /// Current connection status
    /// </summary>
    DeviceConnectionStatus Status { get; }

    /// <summary>
    /// Last error message if any
    /// </summary>
    string? LastError { get; }

    /// <summary>
    /// Event fired when a complete lab result is received and parsed
    /// </summary>
    event EventHandler<LabResultReceivedEventArgs>? ResultReceived;

    /// <summary>
    /// Event fired when connection status changes
    /// </summary>
    event EventHandler<DeviceConnectionStatusChangedEventArgs>? StatusChanged;

    /// <summary>
    /// Event fired when an error occurs
    /// </summary>
    event EventHandler<DeviceErrorEventArgs>? ErrorOccurred;

    /// <summary>
    /// Initialize the adapter with configuration
    /// </summary>
    /// <param name="configuration">Device and connection configuration</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task InitializeAsync(MiddlewareConfiguration configuration, CancellationToken cancellationToken = default);

    /// <summary>
    /// Open connection to the device
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    Task OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Start reading data from the device
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    Task StartReadingAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stop reading data from the device
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    Task StopReadingAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Close connection to the device
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    Task CloseAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Test connection to the device
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>True if connection test successful</returns>
    Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Get device status information
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Device status information</returns>
    Task<DeviceStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Device connection status enumeration
/// </summary>
public enum DeviceConnectionStatus
{
    /// <summary>
    /// Not initialized
    /// </summary>
    NotInitialized,

    /// <summary>
    /// Disconnected
    /// </summary>
    Disconnected,

    /// <summary>
    /// Connecting
    /// </summary>
    Connecting,

    /// <summary>
    /// Connected but not reading
    /// </summary>
    Connected,

    /// <summary>
    /// Connected and actively reading data
    /// </summary>
    Reading,

    /// <summary>
    /// Error state
    /// </summary>
    Error,

    /// <summary>
    /// Disposing
    /// </summary>
    Disposing
}

/// <summary>
/// Event arguments for lab result received
/// </summary>
public class LabResultReceivedEventArgs : EventArgs
{
    /// <summary>
    /// The received and parsed lab result
    /// </summary>
    public required UnifiedLabResult Result { get; init; }

    /// <summary>
    /// Raw message bytes for debugging
    /// </summary>
    public required byte[] RawMessage { get; init; }

    /// <summary>
    /// Whether message checksum was valid
    /// </summary>
    public bool ChecksumValid { get; init; }

    /// <summary>
    /// Timestamp when message was received
    /// </summary>
    public DateTime ReceivedAt { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Event arguments for connection status changes
/// </summary>
public class DeviceConnectionStatusChangedEventArgs : EventArgs
{
    /// <summary>
    /// Previous status
    /// </summary>
    public DeviceConnectionStatus PreviousStatus { get; init; }

    /// <summary>
    /// Current status
    /// </summary>
    public DeviceConnectionStatus CurrentStatus { get; init; }

    /// <summary>
    /// Timestamp of status change
    /// </summary>
    public DateTime ChangedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Optional error message if status change was due to error
    /// </summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Event arguments for device errors
/// </summary>
public class DeviceErrorEventArgs : EventArgs
{
    /// <summary>
    /// Error message
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Exception if any
    /// </summary>
    public Exception? Exception { get; init; }

    /// <summary>
    /// Error severity
    /// </summary>
    public DeviceErrorSeverity Severity { get; init; }

    /// <summary>
    /// Timestamp when error occurred
    /// </summary>
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Device error severity levels
/// </summary>
public enum DeviceErrorSeverity
{
    /// <summary>
    /// Warning - operation can continue
    /// </summary>
    Warning,

    /// <summary>
    /// Error - current operation failed but can retry
    /// </summary>
    Error,

    /// <summary>
    /// Critical - device connection lost or corrupted
    /// </summary>
    Critical
}

/// <summary>
/// Device status information
/// </summary>
public class DeviceStatusInfo
{
    /// <summary>
    /// Current connection status
    /// </summary>
    public DeviceConnectionStatus Status { get; init; }

    /// <summary>
    /// Last successful communication timestamp
    /// </summary>
    public DateTime? LastCommunication { get; init; }

    /// <summary>
    /// Total messages received
    /// </summary>
    public long TotalMessagesReceived { get; init; }

    /// <summary>
    /// Total messages with checksum errors
    /// </summary>
    public long TotalChecksumErrors { get; init; }

    /// <summary>
    /// Total connection errors
    /// </summary>
    public long TotalConnectionErrors { get; init; }

    /// <summary>
    /// Current error message if any
    /// </summary>
    public string? CurrentError { get; init; }

    /// <summary>
    /// Device-specific status information
    /// </summary>
    public Dictionary<string, object>? ExtendedInfo { get; init; }
}