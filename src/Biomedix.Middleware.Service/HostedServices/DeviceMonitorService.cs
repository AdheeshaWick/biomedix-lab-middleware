using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biomedix.Middleware.Service.HostedServices;

/// <summary>
/// Background service that monitors device connection and processes incoming lab results
/// </summary>
public class DeviceMonitorService : BackgroundService
{
    private readonly ILogger<DeviceMonitorService> _logger;
    private readonly IDeviceAdapter _deviceAdapter;
    private readonly ILabResultQueue _labResultQueue;
    private readonly IOptionsMonitor<MiddlewareConfiguration> _configurationMonitor;
    private readonly SemaphoreSlim _restartSemaphore = new(1, 1);
    
    private MiddlewareConfiguration _currentConfiguration;
    private bool _isInitialized = false;
    private DateTime _lastConnectionAttempt = DateTime.MinValue;
    private readonly TimeSpan _connectionRetryInterval = TimeSpan.FromSeconds(30);

    public DeviceMonitorService(
        ILogger<DeviceMonitorService> logger,
        IDeviceAdapter deviceAdapter,
        ILabResultQueue labResultQueue,
        IOptionsMonitor<MiddlewareConfiguration> configurationMonitor)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _deviceAdapter = deviceAdapter ?? throw new ArgumentNullException(nameof(deviceAdapter));
        _labResultQueue = labResultQueue ?? throw new ArgumentNullException(nameof(labResultQueue));
        _configurationMonitor = configurationMonitor ?? throw new ArgumentNullException(nameof(configurationMonitor));
        
        _currentConfiguration = _configurationMonitor.CurrentValue;
        
        // Subscribe to configuration changes
        _configurationMonitor.OnChange(async config => await OnConfigurationChangedAsync(config));
        
        // Subscribe to device events
        _deviceAdapter.ResultReceived += OnResultReceived;
        _deviceAdapter.StatusChanged += OnStatusChanged;
        _deviceAdapter.ErrorOccurred += OnErrorOccurred;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Device Monitor Service starting");

        try
        {
            await InitializeDeviceAsync(stoppingToken);
            
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await MonitorDeviceConnectionAsync(stoppingToken);
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    // Expected when cancellation is requested
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in device monitoring loop");
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when cancellation is requested
            _logger.LogInformation("Device Monitor Service cancellation requested");
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Fatal error in Device Monitor Service");
            throw;
        }
        finally
        {
            await CleanupAsync();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Device Monitor Service stopping");
        
        try
        {
            await _deviceAdapter.StopReadingAsync(cancellationToken);
            await _deviceAdapter.CloseAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping device adapter");
        }

        await base.StopAsync(cancellationToken);
        _logger.LogInformation("Device Monitor Service stopped");
    }

    private async Task InitializeDeviceAsync(CancellationToken cancellationToken)
    {
        if (_isInitialized)
            return;

        try
        {
            _logger.LogInformation("Initializing device adapter for {DeviceModel}", _currentConfiguration.DeviceModel);
            
            await _deviceAdapter.InitializeAsync(_currentConfiguration, cancellationToken);
            _isInitialized = true;
            
            _logger.LogInformation("Device adapter initialized successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize device adapter");
            throw;
        }
    }

    private async Task MonitorDeviceConnectionAsync(CancellationToken cancellationToken)
    {
        var status = _deviceAdapter.Status;
        var now = DateTime.UtcNow;

        switch (status)
        {
            case Core.Interfaces.DeviceConnectionStatus.NotInitialized:
                await InitializeDeviceAsync(cancellationToken);
                break;

            case Core.Interfaces.DeviceConnectionStatus.Disconnected:
                if (now - _lastConnectionAttempt >= _connectionRetryInterval)
                {
                    await AttemptConnectionAsync(cancellationToken);
                }
                break;

            case Core.Interfaces.DeviceConnectionStatus.Connected:
                // If connected but not reading, start reading
                await _deviceAdapter.StartReadingAsync(cancellationToken);
                break;

            case Core.Interfaces.DeviceConnectionStatus.Error:
                // Wait before attempting to recover from error state
                if (now - _lastConnectionAttempt >= _connectionRetryInterval)
                {
                    await RecoverFromErrorAsync(cancellationToken);
                }
                break;

            case Core.Interfaces.DeviceConnectionStatus.Reading:
                // All good, device is working normally
                await ValidateDeviceHealth(cancellationToken);
                break;
        }
    }

    private async Task AttemptConnectionAsync(CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogDebug("Attempting to connect to device");
            _lastConnectionAttempt = DateTime.UtcNow;
            
            await _deviceAdapter.OpenAsync(cancellationToken);
            _logger.LogInformation("Successfully connected to device");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to connect to device, will retry in {RetryInterval}", _connectionRetryInterval);
        }
    }

    private async Task RecoverFromErrorAsync(CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogInformation("Attempting to recover from device error state");
            _lastConnectionAttempt = DateTime.UtcNow;

            // Stop and close current connection
            await _deviceAdapter.StopReadingAsync(cancellationToken);
            await _deviceAdapter.CloseAsync(cancellationToken);

            // Wait a moment before reconnecting
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);

            // Attempt to reconnect
            await _deviceAdapter.OpenAsync(cancellationToken);
            
            _logger.LogInformation("Successfully recovered from device error");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to recover from device error, will retry in {RetryInterval}", _connectionRetryInterval);
        }
    }

    private async Task ValidateDeviceHealth(CancellationToken cancellationToken)
    {
        try
        {
            var statusInfo = await _deviceAdapter.GetStatusAsync(cancellationToken);
            
            // Check if device hasn't communicated recently
            if (statusInfo.LastCommunication.HasValue)
            {
                var timeSinceLastCommunication = DateTime.UtcNow - statusInfo.LastCommunication.Value;
                if (timeSinceLastCommunication > TimeSpan.FromMinutes(10))
                {
                    _logger.LogWarning("No communication from device for {TimeSinceLastCommunication} minutes", 
                        timeSinceLastCommunication.TotalMinutes);
                }
            }

            // Log statistics periodically
            if (DateTime.UtcNow.Minute % 15 == 0) // Every 15 minutes
            {
                _logger.LogInformation("Device statistics: Messages={Messages}, Checksum Errors={ChecksumErrors}, Connection Errors={ConnectionErrors}",
                    statusInfo.TotalMessagesReceived, statusInfo.TotalChecksumErrors, statusInfo.TotalConnectionErrors);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error validating device health");
        }
    }

    private async Task OnConfigurationChangedAsync(MiddlewareConfiguration newConfiguration)
    {
        await _restartSemaphore.WaitAsync();
        try
        {
            _logger.LogInformation("Configuration changed, restarting device connection");
            
            // Stop current connection
            await _deviceAdapter.StopReadingAsync();
            await _deviceAdapter.CloseAsync();

            // Update configuration
            _currentConfiguration = newConfiguration;

            // Reinitialize with new configuration
            _isInitialized = false;
            await InitializeDeviceAsync(CancellationToken.None);
            
            _logger.LogInformation("Device restarted with new configuration");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying configuration changes");
        }
        finally
        {
            _restartSemaphore.Release();
        }
    }

    private async void OnResultReceived(object? sender, LabResultReceivedEventArgs e)
    {
        try
        {
            _logger.LogDebug("Received lab result: {TestCode} = {ResultValue} for sample {SampleId}",
                e.Result.TestCode, e.Result.ResultValue, e.Result.SampleId);

            // Enqueue result for upload
            var queueId = await _labResultQueue.EnqueueAsync(e.Result);
            
            _logger.LogInformation("Lab result enqueued with ID {QueueId}: {TestCode} for sample {SampleId}",
                queueId, e.Result.TestCode, e.Result.SampleId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing received lab result for sample {SampleId}", e.Result.SampleId);
        }
    }

    private void OnStatusChanged(object? sender, DeviceConnectionStatusChangedEventArgs e)
    {
        _logger.LogInformation("Device status changed from {PreviousStatus} to {CurrentStatus}",
            e.PreviousStatus, e.CurrentStatus);

        if (!string.IsNullOrEmpty(e.ErrorMessage))
        {
            _logger.LogWarning("Status change error: {ErrorMessage}", e.ErrorMessage);
        }
    }

    private void OnErrorOccurred(object? sender, DeviceErrorEventArgs e)
    {
        var logLevel = e.Severity switch
        {
            Core.Interfaces.DeviceErrorSeverity.Warning => LogLevel.Warning,
            Core.Interfaces.DeviceErrorSeverity.Error => LogLevel.Error,
            Core.Interfaces.DeviceErrorSeverity.Critical => LogLevel.Critical,
            _ => LogLevel.Error
        };

        _logger.Log(logLevel, e.Exception, "Device error ({Severity}): {Message}", e.Severity, e.Message);
    }

    private async Task CleanupAsync()
    {
        try
        {
            // Unsubscribe from events
            _deviceAdapter.ResultReceived -= OnResultReceived;
            _deviceAdapter.StatusChanged -= OnStatusChanged;
            _deviceAdapter.ErrorOccurred -= OnErrorOccurred;

            // Dispose device adapter
            await _deviceAdapter.DisposeAsync();
            
            _logger.LogInformation("Device Monitor Service cleanup completed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during Device Monitor Service cleanup");
        }
    }

    /// <summary>
    /// Get current device statistics for monitoring
    /// </summary>
    /// <returns>Device status information</returns>
    public async Task<Core.Interfaces.DeviceStatusInfo> GetDeviceStatusAsync()
    {
        return await _deviceAdapter.GetStatusAsync();
    }

    /// <summary>
    /// Manually trigger device connection test
    /// </summary>
    /// <returns>True if connection test successful</returns>
    public async Task<bool> TestDeviceConnectionAsync()
    {
        try
        {
            _logger.LogInformation("Manual device connection test initiated");
            var result = await _deviceAdapter.TestConnectionAsync();
            _logger.LogInformation("Manual device connection test result: {Result}", result);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during manual device connection test");
            return false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _restartSemaphore?.Dispose();
        }
        base.Dispose(disposing);
    }
}