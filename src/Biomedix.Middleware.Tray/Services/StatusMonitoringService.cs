using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Implementation of status monitoring service
/// </summary>
public class StatusMonitoringService : IStatusMonitoringService, IDisposable
{
    private readonly ILogger<StatusMonitoringService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TrayApplicationSettings _settings;
    private readonly Timer? _monitoringTimer;
    private readonly object _statusLock = new();
    
    private SystemStatus? _lastSystemStatus;
    private DeviceStatus? _lastDeviceStatus;
    private QueueStatus? _lastQueueStatus;
    private bool _isMonitoring = false;

    public event EventHandler<SystemStatusChangedEventArgs>? SystemStatusChanged;
    public event EventHandler<DeviceStatusChangedEventArgs>? DeviceStatusChanged;
    public event EventHandler<QueueStatusChangedEventArgs>? QueueStatusChanged;

    public StatusMonitoringService(
        ILogger<StatusMonitoringService> logger,
        IHttpClientFactory httpClientFactory,
        IOptions<TrayApplicationSettings> settings)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _settings = settings.Value ?? throw new ArgumentNullException(nameof(settings));

        // Set up monitoring timer
        _monitoringTimer = new Timer(async _ => await UpdateStatusAsync(),
            null, Timeout.Infinite, Timeout.Infinite);
    }

    public async Task<SystemStatus> GetSystemStatusAsync()
    {
        try
        {
            var systemStatus = new SystemStatus();
            var alerts = new List<SystemAlert>();

            // Get component statuses
            var deviceStatus = await GetDeviceStatusAsync();
            var queueStatus = await GetQueueStatusAsync();
            var apiStatus = await GetApiStatusAsync();
            var performance = await GetPerformanceMetricsAsync();

            // Determine overall health level
            var healthLevel = SystemHealthLevel.Healthy;
            var summaryParts = new List<string>();

            // Check device status
            if (!deviceStatus.IsConnected)
            {
                healthLevel = SystemHealthLevel.Error;
                summaryParts.Add("Device disconnected");
                alerts.Add(new SystemAlert
                {
                    Level = AlertLevel.Error,
                    Category = "Device",
                    Title = "Device Connection Lost",
                    Message = $"Device {deviceStatus.DeviceModel} is not connected"
                });
            }
            else if (!deviceStatus.HasRecentActivity)
            {
                healthLevel = SystemHealthLevel.Warning;
                summaryParts.Add("No recent device activity");
                alerts.Add(new SystemAlert
                {
                    Level = AlertLevel.Warning,
                    Category = "Device",
                    Title = "No Recent Activity",
                    Message = "No communication from device in the last 5 minutes"
                });
            }

            // Check queue status
            if (queueStatus.HasBacklog)
            {
                if (healthLevel < SystemHealthLevel.Warning)
                    healthLevel = SystemHealthLevel.Warning;
                
                summaryParts.Add($"Queue backlog: {queueStatus.PendingCount} pending");
                alerts.Add(new SystemAlert
                {
                    Level = AlertLevel.Warning,
                    Category = "Queue",
                    Title = "Queue Backlog",
                    Message = $"{queueStatus.PendingCount} items pending, {queueStatus.RetryingCount} retrying"
                });
            }

            if (!queueStatus.IsHealthy)
            {
                if (healthLevel < SystemHealthLevel.Error)
                    healthLevel = SystemHealthLevel.Error;
                
                summaryParts.Add("High queue failure rate");
                alerts.Add(new SystemAlert
                {
                    Level = AlertLevel.Error,
                    Category = "Queue",
                    Title = "High Failure Rate",
                    Message = $"{queueStatus.FailedCount} failed items out of {queueStatus.TotalCount} total"
                });
            }

            // Check API status
            if (!apiStatus.IsHealthy)
            {
                if (healthLevel < SystemHealthLevel.Error)
                    healthLevel = SystemHealthLevel.Error;
                
                summaryParts.Add("API connectivity issues");
                alerts.Add(new SystemAlert
                {
                    Level = AlertLevel.Error,
                    Category = "API",
                    Title = "API Connectivity Issues",
                    Message = apiStatus.LastError ?? "API is not responding properly"
                });
            }

            // Check performance
            if (performance.CpuUsagePercent > 80)
            {
                if (healthLevel < SystemHealthLevel.Warning)
                    healthLevel = SystemHealthLevel.Warning;
                
                alerts.Add(new SystemAlert
                {
                    Level = AlertLevel.Warning,
                    Category = "Performance",
                    Title = "High CPU Usage",
                    Message = $"CPU usage is {performance.CpuUsagePercent:F1}%"
                });
            }

            if (performance.MemoryUsageMB > 500)
            {
                if (healthLevel < SystemHealthLevel.Warning)
                    healthLevel = SystemHealthLevel.Warning;
                
                alerts.Add(new SystemAlert
                {
                    Level = AlertLevel.Warning,
                    Category = "Performance",
                    Title = "High Memory Usage",
                    Message = $"Memory usage is {performance.MemoryUsageMB} MB"
                });
            }

            // Build summary
            var summary = summaryParts.Any() 
                ? string.Join(", ", summaryParts)
                : healthLevel switch
                {
                    SystemHealthLevel.Healthy => "All systems operational",
                    SystemHealthLevel.Warning => "Minor issues detected",
                    SystemHealthLevel.Error => "Issues require attention",
                    SystemHealthLevel.Critical => "Critical issues detected",
                    _ => "Status unknown"
                };

            systemStatus.HealthLevel = healthLevel;
            systemStatus.Summary = summary;
            systemStatus.Alerts = alerts;
            systemStatus.Metrics = new Dictionary<string, object>
            {
                ["DeviceConnected"] = deviceStatus.IsConnected,
                ["QueuePending"] = queueStatus.PendingCount,
                ["QueueFailed"] = queueStatus.FailedCount,
                ["ApiSuccessRate"] = apiStatus.SuccessRate,
                ["CpuUsage"] = performance.CpuUsagePercent,
                ["MemoryUsage"] = performance.MemoryUsageMB,
                ["Uptime"] = performance.ProcessUptime.TotalHours
            };

            return systemStatus;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting system status");
            return new SystemStatus
            {
                HealthLevel = SystemHealthLevel.Error,
                Summary = $"Error retrieving status: {ex.Message}",
                Alerts = new List<SystemAlert>
                {
                    new SystemAlert
                    {
                        Level = AlertLevel.Error,
                        Category = "System",
                        Title = "Status Monitoring Error",
                        Message = ex.Message
                    }
                }
            };
        }
    }

    public async Task<DeviceStatus> GetDeviceStatusAsync()
    {
        try
        {
            var httpClient = _httpClientFactory.CreateClient("MiddlewareService");
            var response = await httpClient.GetAsync("status/device");
            
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var statusData = JsonSerializer.Deserialize<Dictionary<string, object>>(content);
                
                if (statusData != null)
                {
                    return new DeviceStatus
                    {
                        DeviceModel = GetStringValue(statusData, "deviceModel", "Unknown"),
                        ConnectionState = Enum.TryParse<DeviceConnectionState>(GetStringValue(statusData, "status"), out var state) 
                            ? state : DeviceConnectionState.Unknown,
                        ConnectionDetails = GetStringValue(statusData, "connectionDetails", ""),
                        LastCommunication = GetDateTimeValue(statusData, "lastCommunication"),
                        TotalMessagesReceived = GetLongValue(statusData, "totalMessagesReceived"),
                        TotalChecksumErrors = GetLongValue(statusData, "totalChecksumErrors"),
                        TotalConnectionErrors = GetLongValue(statusData, "totalConnectionErrors"),
                        Uptime = GetTimeSpanValue(statusData, "uptime"),
                        ExtendedInfo = statusData
                    };
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error getting device status from service API");
        }

        // Return default status if service is not available
        return new DeviceStatus
        {
            DeviceModel = "Unknown",
            ConnectionState = DeviceConnectionState.Unknown,
            ConnectionDetails = "Service not available"
        };
    }

    public async Task<QueueStatus> GetQueueStatusAsync()
    {
        try
        {
            var httpClient = _httpClientFactory.CreateClient("MiddlewareService");
            var response = await httpClient.GetAsync("status/queue");
            
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var statusData = JsonSerializer.Deserialize<Dictionary<string, object>>(content);
                
                if (statusData != null)
                {
                    return new QueueStatus
                    {
                        PendingCount = GetIntValue(statusData, "pendingCount"),
                        InProgressCount = GetIntValue(statusData, "inProgressCount"),
                        RetryingCount = GetIntValue(statusData, "retryingCount"),
                        DeliveredCount = GetIntValue(statusData, "deliveredCount"),
                        FailedCount = GetIntValue(statusData, "failedCount"),
                        OldestPendingAt = GetDateTimeValue(statusData, "oldestPendingAt"),
                        AverageRetryCount = GetDoubleValue(statusData, "averageRetryCount"),
                        ProcessingRate = GetDoubleValue(statusData, "processingRate"),
                        AverageProcessingTime = GetTimeSpanValue(statusData, "averageProcessingTime")
                    };
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error getting queue status from service API");
        }

        // Return default status if service is not available
        return new QueueStatus();
    }

    public async Task<ApiStatus> GetApiStatusAsync()
    {
        try
        {
            var httpClient = _httpClientFactory.CreateClient("MiddlewareService");
            var response = await httpClient.GetAsync("status/api");
            
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var statusData = JsonSerializer.Deserialize<Dictionary<string, object>>(content);
                
                if (statusData != null)
                {
                    return new ApiStatus
                    {
                        IsConnected = GetBoolValue(statusData, "isConnected"),
                        BaseUrl = GetStringValue(statusData, "baseUrl", ""),
                        LastResponseTime = GetTimeSpanValue(statusData, "lastResponseTime"),
                        LastSuccessfulCall = GetDateTimeValue(statusData, "lastSuccessfulCall"),
                        LastFailedCall = GetDateTimeValue(statusData, "lastFailedCall"),
                        LastError = GetStringValue(statusData, "lastError"),
                        SuccessCount = GetIntValue(statusData, "successCount"),
                        ErrorCount = GetIntValue(statusData, "errorCount")
                    };
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error getting API status from service API");
        }

        // Return default status if service is not available
        return new ApiStatus
        {
            BaseUrl = "Service not available"
        };
    }

    public async Task<PerformanceMetrics> GetPerformanceMetricsAsync()
    {
        return await Task.Run(() =>
        {
            try
            {
                var currentProcess = Process.GetCurrentProcess();
                
                return new PerformanceMetrics
                {
                    CpuUsagePercent = GetCpuUsage(currentProcess),
                    MemoryUsageBytes = currentProcess.WorkingSet64,
                    ThreadCount = currentProcess.Threads.Count,
                    ProcessUptime = DateTime.Now - currentProcess.StartTime,
                    DiskUsagePercent = GetDiskUsage()
                };
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Error getting performance metrics");
                return new PerformanceMetrics();
            }
        });
    }

    public async Task StartMonitoringAsync()
    {
        if (_isMonitoring) return;

        _logger.LogInformation("Starting status monitoring");
        _isMonitoring = true;
        
        // Initial update
        await UpdateStatusAsync();
        
        // Start periodic updates
        _monitoringTimer?.Change(TimeSpan.Zero, TimeSpan.FromMilliseconds(_settings.StatusUpdateIntervalMs));
    }

    public Task StopMonitoringAsync()
    {
        if (!_isMonitoring) return Task.CompletedTask;

        _logger.LogInformation("Stopping status monitoring");
        _isMonitoring = false;
        
        _monitoringTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        return Task.CompletedTask;
    }

    private async Task UpdateStatusAsync()
    {
        if (!_isMonitoring) return;

        try
        {
            // Get current statuses
            var currentSystemStatus = await GetSystemStatusAsync();
            var currentDeviceStatus = await GetDeviceStatusAsync();
            var currentQueueStatus = await GetQueueStatusAsync();

            lock (_statusLock)
            {
                // Check for system status changes
                if (_lastSystemStatus == null || HasSystemStatusChanged(_lastSystemStatus, currentSystemStatus))
                {
                    var previous = _lastSystemStatus;
                    _lastSystemStatus = currentSystemStatus;
                    
                    if (previous != null)
                    {
                        SystemStatusChanged?.Invoke(this, new SystemStatusChangedEventArgs
                        {
                            PreviousStatus = previous,
                            CurrentStatus = currentSystemStatus
                        });
                    }
                }

                // Check for device status changes
                if (_lastDeviceStatus == null || HasDeviceStatusChanged(_lastDeviceStatus, currentDeviceStatus))
                {
                    var previous = _lastDeviceStatus;
                    _lastDeviceStatus = currentDeviceStatus;
                    
                    if (previous != null)
                    {
                        DeviceStatusChanged?.Invoke(this, new DeviceStatusChangedEventArgs
                        {
                            PreviousStatus = previous,
                            CurrentStatus = currentDeviceStatus
                        });
                    }
                }

                // Check for significant queue status changes
                if (_lastQueueStatus == null || HasSignificantQueueStatusChange(_lastQueueStatus, currentQueueStatus))
                {
                    var previous = _lastQueueStatus;
                    _lastQueueStatus = currentQueueStatus;
                    
                    if (previous != null)
                    {
                        QueueStatusChanged?.Invoke(this, new QueueStatusChangedEventArgs
                        {
                            PreviousStatus = previous,
                            CurrentStatus = currentQueueStatus
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating status");
        }
    }

    private static bool HasSystemStatusChanged(SystemStatus previous, SystemStatus current)
    {
        return previous.HealthLevel != current.HealthLevel ||
               previous.Alerts.Count != current.Alerts.Count;
    }

    private static bool HasDeviceStatusChanged(DeviceStatus previous, DeviceStatus current)
    {
        return previous.ConnectionState != current.ConnectionState ||
               previous.DeviceModel != current.DeviceModel;
    }

    private static bool HasSignificantQueueStatusChange(QueueStatus previous, QueueStatus current)
    {
        // Consider it significant if pending count changes by more than 10 or any other count changes
        return Math.Abs(previous.PendingCount - current.PendingCount) > 10 ||
               previous.InProgressCount != current.InProgressCount ||
               previous.RetryingCount != current.RetryingCount ||
               previous.FailedCount != current.FailedCount;
    }

    private static double GetCpuUsage(Process process)
    {
        try
        {
            // This is a simplified CPU usage calculation
            // For more accurate CPU usage, you'd need to track over time
            return process.TotalProcessorTime.TotalMilliseconds / Environment.ProcessorCount / 10; // Approximate
        }
        catch
        {
            return 0;
        }
    }

    private static double GetDiskUsage()
    {
        try
        {
            var drive = DriveInfo.GetDrives().FirstOrDefault(d => d.Name == Path.GetPathRoot(Environment.CurrentDirectory));
            if (drive != null && drive.IsReady)
            {
                var usedSpace = drive.TotalSize - drive.AvailableFreeSpace;
                return (double)usedSpace / drive.TotalSize * 100;
            }
        }
        catch
        {
            // Ignore errors
        }
        
        return 0;
    }

    // Helper methods for extracting values from JSON data
    private static string GetStringValue(Dictionary<string, object> data, string key, string defaultValue = "")
    {
        return data.TryGetValue(key, out var value) ? value?.ToString() ?? defaultValue : defaultValue;
    }

    private static int GetIntValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetInt32(out var intValue))
                return intValue;
            if (int.TryParse(value?.ToString(), out var parsedValue))
                return parsedValue;
        }
        return 0;
    }

    private static long GetLongValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetInt64(out var longValue))
                return longValue;
            if (long.TryParse(value?.ToString(), out var parsedValue))
                return parsedValue;
        }
        return 0;
    }

    private static double GetDoubleValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetDouble(out var doubleValue))
                return doubleValue;
            if (double.TryParse(value?.ToString(), out var parsedValue))
                return parsedValue;
        }
        return 0;
    }

    private static bool GetBoolValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetBoolean(out var boolValue))
                return boolValue;
            if (bool.TryParse(value?.ToString(), out var parsedValue))
                return parsedValue;
        }
        return false;
    }

    private static DateTime? GetDateTimeValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetDateTime(out var dateTimeValue))
                return dateTimeValue;
            if (DateTime.TryParse(value?.ToString(), out var parsedValue))
                return parsedValue;
        }
        return null;
    }

    private static TimeSpan? GetTimeSpanValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (TimeSpan.TryParse(value?.ToString(), out var parsedValue))
                return parsedValue;
        }
        return null;
    }

    public void Dispose()
    {
        _monitoringTimer?.Dispose();
    }
}