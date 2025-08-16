using Biomedix.Middleware.Core.Models.Configuration;

namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Service interface for managing middleware configuration
/// </summary>
public interface IConfigurationService
{
    /// <summary>
    /// Load configuration from file
    /// </summary>
    Task<MiddlewareConfiguration?> LoadConfigurationAsync();

    /// <summary>
    /// Save configuration to file
    /// </summary>
    Task<bool> SaveConfigurationAsync(MiddlewareConfiguration configuration);

    /// <summary>
    /// Validate configuration settings
    /// </summary>
    Task<ConfigurationValidationResult> ValidateConfigurationAsync(MiddlewareConfiguration configuration);

    /// <summary>
    /// Test device connection with given configuration
    /// </summary>
    Task<DeviceConnectionTestResult> TestDeviceConnectionAsync(MiddlewareConfiguration configuration);

    /// <summary>
    /// Test API connectivity with given configuration
    /// </summary>
    Task<ApiConnectionTestResult> TestApiConnectionAsync(MiddlewareConfiguration configuration);

    /// <summary>
    /// Get available COM ports
    /// </summary>
    Task<string[]> GetAvailableComPortsAsync();

    /// <summary>
    /// Get supported device models
    /// </summary>
    string[] GetSupportedDeviceModels();

    /// <summary>
    /// Create default configuration template
    /// </summary>
    MiddlewareConfiguration CreateDefaultConfiguration();

    /// <summary>
    /// Event raised when configuration changes
    /// </summary>
    event EventHandler<ConfigurationChangedEventArgs>? ConfigurationChanged;
}

/// <summary>
/// Result of configuration validation
/// </summary>
public class ConfigurationValidationResult
{
    public bool IsValid { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();

    public bool HasErrors => Errors.Any();
    public bool HasWarnings => Warnings.Any();
}

/// <summary>
/// Result of device connection test
/// </summary>
public class DeviceConnectionTestResult
{
    public bool IsSuccessful { get; set; }
    public string Message { get; set; } = string.Empty;
    public TimeSpan ResponseTime { get; set; }
    public Dictionary<string, object> Details { get; set; } = new();
}

/// <summary>
/// Result of API connection test
/// </summary>
public class ApiConnectionTestResult
{
    public bool IsSuccessful { get; set; }
    public string Message { get; set; } = string.Empty;
    public TimeSpan ResponseTime { get; set; }
    public int StatusCode { get; set; }
    public string? Version { get; set; }
    public bool IsAuthenticated { get; set; }
}

/// <summary>
/// Event arguments for configuration changes
/// </summary>
public class ConfigurationChangedEventArgs : EventArgs
{
    public MiddlewareConfiguration? OldConfiguration { get; set; }
    public MiddlewareConfiguration NewConfiguration { get; set; } = null!;
    public string ChangeReason { get; set; } = string.Empty;
}