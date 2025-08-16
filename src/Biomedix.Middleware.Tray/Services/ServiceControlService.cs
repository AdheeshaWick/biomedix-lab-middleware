using System.Diagnostics;
using System.Management;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Implementation of service control for managing the middleware Windows service
/// </summary>
public class ServiceControlService : IServiceControlService, IDisposable
{
    private readonly ILogger<ServiceControlService> _logger;
    private readonly TrayApplicationSettings _settings;
    private readonly Timer _statusMonitorTimer;
    private ServiceStatus? _lastKnownStatus;
    private readonly object _statusLock = new();

    public event EventHandler<ServiceStatusChangedEventArgs>? ServiceStatusChanged;

    public ServiceControlService(
        ILogger<ServiceControlService> logger,
        IOptions<TrayApplicationSettings> settings)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settings = settings.Value ?? throw new ArgumentNullException(nameof(settings));

        // Set up periodic status monitoring
        _statusMonitorTimer = new Timer(async _ => await MonitorServiceStatusAsync(),
            null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    public async Task<ServiceStatus> GetServiceStatusAsync()
    {
        try
        {
            var isInstalled = await IsServiceInstalledAsync();
            if (!isInstalled)
            {
                return new ServiceStatus
                {
                    IsInstalled = false,
                    ServiceName = _settings.ServiceName,
                    DisplayName = _settings.ServiceDisplayName,
                    Status = ServiceControllerStatus.Stopped
                };
            }

            using var serviceController = new ServiceController(_settings.ServiceName);
            serviceController.Refresh();

            var status = new ServiceStatus
            {
                IsInstalled = true,
                ServiceName = _settings.ServiceName,
                DisplayName = serviceController.DisplayName,
                Status = serviceController.Status,
                StartType = serviceController.StartType
            };

            // Get additional information using WMI
            await EnrichServiceStatusWithWmiDataAsync(status);

            return status;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting service status");
            return new ServiceStatus
            {
                IsInstalled = false,
                ServiceName = _settings.ServiceName,
                DisplayName = _settings.ServiceDisplayName,
                Status = ServiceControllerStatus.Stopped,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<ServiceOperationResult> StartServiceAsync()
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!await IsServiceInstalledAsync())
            {
                return ServiceOperationResult.Failure("Service is not installed", duration: stopwatch.Elapsed);
            }

            if (!IsRunningAsAdministrator())
            {
                return ServiceOperationResult.Failure("Administrator privileges required to start service", duration: stopwatch.Elapsed);
            }

            using var serviceController = new ServiceController(_settings.ServiceName);
            serviceController.Refresh();

            if (serviceController.Status == ServiceControllerStatus.Running)
            {
                return ServiceOperationResult.Success("Service is already running", stopwatch.Elapsed, ServiceControllerStatus.Running);
            }

            if (serviceController.Status == ServiceControllerStatus.StartPending)
            {
                return ServiceOperationResult.Failure("Service is already starting", duration: stopwatch.Elapsed);
            }

            _logger.LogInformation("Starting service {ServiceName}", _settings.ServiceName);

            serviceController.Start();
            serviceController.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));

            stopwatch.Stop();
            _logger.LogInformation("Service {ServiceName} started successfully in {Duration}ms", 
                _settings.ServiceName, stopwatch.ElapsedMilliseconds);

            return ServiceOperationResult.Success("Service started successfully", stopwatch.Elapsed, ServiceControllerStatus.Running);
        }
        catch (System.TimeoutException)
        {
            stopwatch.Stop();
            var message = "Service start operation timed out after 30 seconds";
            _logger.LogError(message);
            return ServiceOperationResult.Failure(message, duration: stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Error starting service {ServiceName}", _settings.ServiceName);
            return ServiceOperationResult.Failure("Failed to start service", ex.Message, stopwatch.Elapsed);
        }
    }

    public async Task<ServiceOperationResult> StopServiceAsync()
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!await IsServiceInstalledAsync())
            {
                return ServiceOperationResult.Failure("Service is not installed", duration: stopwatch.Elapsed);
            }

            if (!IsRunningAsAdministrator())
            {
                return ServiceOperationResult.Failure("Administrator privileges required to stop service", duration: stopwatch.Elapsed);
            }

            using var serviceController = new ServiceController(_settings.ServiceName);
            serviceController.Refresh();

            if (serviceController.Status == ServiceControllerStatus.Stopped)
            {
                return ServiceOperationResult.Success("Service is already stopped", stopwatch.Elapsed, ServiceControllerStatus.Stopped);
            }

            if (serviceController.Status == ServiceControllerStatus.StopPending)
            {
                return ServiceOperationResult.Failure("Service is already stopping", duration: stopwatch.Elapsed);
            }

            _logger.LogInformation("Stopping service {ServiceName}", _settings.ServiceName);

            serviceController.Stop();
            serviceController.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));

            stopwatch.Stop();
            _logger.LogInformation("Service {ServiceName} stopped successfully in {Duration}ms", 
                _settings.ServiceName, stopwatch.ElapsedMilliseconds);

            return ServiceOperationResult.Success("Service stopped successfully", stopwatch.Elapsed, ServiceControllerStatus.Stopped);
        }
        catch (System.TimeoutException)
        {
            stopwatch.Stop();
            var message = "Service stop operation timed out after 30 seconds";
            _logger.LogError(message);
            return ServiceOperationResult.Failure(message, duration: stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Error stopping service {ServiceName}", _settings.ServiceName);
            return ServiceOperationResult.Failure("Failed to stop service", ex.Message, stopwatch.Elapsed);
        }
    }

    public async Task<ServiceOperationResult> RestartServiceAsync()
    {
        var totalStopwatch = Stopwatch.StartNew();

        try
        {
            _logger.LogInformation("Restarting service {ServiceName}", _settings.ServiceName);

            // Stop the service first
            var stopResult = await StopServiceAsync();
            if (!stopResult.IsSuccess && stopResult.Message != "Service is already stopped")
            {
                return ServiceOperationResult.Failure($"Failed to stop service: {stopResult.Message}", 
                    stopResult.ErrorDetails, totalStopwatch.Elapsed);
            }

            // Wait a moment before starting
            await Task.Delay(2000);

            // Start the service
            var startResult = await StartServiceAsync();
            totalStopwatch.Stop();

            if (startResult.IsSuccess)
            {
                _logger.LogInformation("Service {ServiceName} restarted successfully in {Duration}ms", 
                    _settings.ServiceName, totalStopwatch.ElapsedMilliseconds);
                return ServiceOperationResult.Success("Service restarted successfully", totalStopwatch.Elapsed, ServiceControllerStatus.Running);
            }
            else
            {
                return ServiceOperationResult.Failure($"Failed to start service after stop: {startResult.Message}", 
                    startResult.ErrorDetails, totalStopwatch.Elapsed);
            }
        }
        catch (Exception ex)
        {
            totalStopwatch.Stop();
            _logger.LogError(ex, "Error restarting service {ServiceName}", _settings.ServiceName);
            return ServiceOperationResult.Failure("Failed to restart service", ex.Message, totalStopwatch.Elapsed);
        }
    }

    public async Task<ServiceOperationResult> InstallServiceAsync(string executablePath)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!IsRunningAsAdministrator())
            {
                return ServiceOperationResult.Failure("Administrator privileges required to install service", duration: stopwatch.Elapsed);
            }

            if (await IsServiceInstalledAsync())
            {
                return ServiceOperationResult.Failure("Service is already installed", duration: stopwatch.Elapsed);
            }

            if (!File.Exists(executablePath))
            {
                return ServiceOperationResult.Failure($"Executable not found: {executablePath}", duration: stopwatch.Elapsed);
            }

            _logger.LogInformation("Installing service {ServiceName} from {ExecutablePath}", _settings.ServiceName, executablePath);

            // Use sc.exe to install the service
            var arguments = $"create \"{_settings.ServiceName}\" " +
                          $"binPath=\"{executablePath}\" " +
                          $"DisplayName=\"{_settings.ServiceDisplayName}\" " +
                          $"start=auto " +
                          $"depend=Tcpip";

            var processResult = await RunProcessAsync("sc.exe", arguments);
            stopwatch.Stop();

            if (processResult.ExitCode == 0)
            {
                _logger.LogInformation("Service {ServiceName} installed successfully", _settings.ServiceName);
                return ServiceOperationResult.Success("Service installed successfully", stopwatch.Elapsed);
            }
            else
            {
                var message = $"Service installation failed with exit code {processResult.ExitCode}";
                _logger.LogError("{Message}: {Output}", message, processResult.Output);
                return ServiceOperationResult.Failure(message, processResult.Output, stopwatch.Elapsed);
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Error installing service {ServiceName}", _settings.ServiceName);
            return ServiceOperationResult.Failure("Failed to install service", ex.Message, stopwatch.Elapsed);
        }
    }

    public async Task<ServiceOperationResult> UninstallServiceAsync()
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!IsRunningAsAdministrator())
            {
                return ServiceOperationResult.Failure("Administrator privileges required to uninstall service", duration: stopwatch.Elapsed);
            }

            if (!await IsServiceInstalledAsync())
            {
                return ServiceOperationResult.Success("Service is not installed", stopwatch.Elapsed);
            }

            // Stop the service first if it's running
            var status = await GetServiceStatusAsync();
            if (status.IsRunning)
            {
                var stopResult = await StopServiceAsync();
                if (!stopResult.IsSuccess)
                {
                    return ServiceOperationResult.Failure($"Failed to stop service before uninstall: {stopResult.Message}", 
                        stopResult.ErrorDetails, stopwatch.Elapsed);
                }
            }

            _logger.LogInformation("Uninstalling service {ServiceName}", _settings.ServiceName);

            // Use sc.exe to delete the service
            var processResult = await RunProcessAsync("sc.exe", $"delete \"{_settings.ServiceName}\"");
            stopwatch.Stop();

            if (processResult.ExitCode == 0)
            {
                _logger.LogInformation("Service {ServiceName} uninstalled successfully", _settings.ServiceName);
                return ServiceOperationResult.Success("Service uninstalled successfully", stopwatch.Elapsed);
            }
            else
            {
                var message = $"Service uninstallation failed with exit code {processResult.ExitCode}";
                _logger.LogError("{Message}: {Output}", message, processResult.Output);
                return ServiceOperationResult.Failure(message, processResult.Output, stopwatch.Elapsed);
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Error uninstalling service {ServiceName}", _settings.ServiceName);
            return ServiceOperationResult.Failure("Failed to uninstall service", ex.Message, stopwatch.Elapsed);
        }
    }

    public async Task<bool> IsServiceInstalledAsync()
    {
        try
        {
            return await Task.Run(() =>
            {
                var services = ServiceController.GetServices();
                return services.Any(s => s.ServiceName.Equals(_settings.ServiceName, StringComparison.OrdinalIgnoreCase));
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking if service is installed");
            return false;
        }
    }

    public async Task<ServiceStartMode> GetServiceStartModeAsync()
    {
        try
        {
            if (!await IsServiceInstalledAsync())
            {
                return ServiceStartMode.Manual;
            }

            using var serviceController = new ServiceController(_settings.ServiceName);
            return serviceController.StartType;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting service start mode");
            return ServiceStartMode.Manual;
        }
    }

    public async Task<ServiceOperationResult> SetServiceStartModeAsync(ServiceStartMode startMode)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (!IsRunningAsAdministrator())
            {
                return ServiceOperationResult.Failure("Administrator privileges required to change service start mode", duration: stopwatch.Elapsed);
            }

            if (!await IsServiceInstalledAsync())
            {
                return ServiceOperationResult.Failure("Service is not installed", duration: stopwatch.Elapsed);
            }

            var startModeString = startMode switch
            {
                ServiceStartMode.Automatic => "auto",
                ServiceStartMode.Manual => "demand",
                ServiceStartMode.Disabled => "disabled",
                _ => "demand"
            };

            var processResult = await RunProcessAsync("sc.exe", $"config \"{_settings.ServiceName}\" start={startModeString}");
            stopwatch.Stop();

            if (processResult.ExitCode == 0)
            {
                _logger.LogInformation("Service {ServiceName} start mode changed to {StartMode}", _settings.ServiceName, startMode);
                return ServiceOperationResult.Success($"Service start mode changed to {startMode}", stopwatch.Elapsed);
            }
            else
            {
                var message = $"Failed to change service start mode with exit code {processResult.ExitCode}";
                _logger.LogError("{Message}: {Output}", message, processResult.Output);
                return ServiceOperationResult.Failure(message, processResult.Output, stopwatch.Elapsed);
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Error setting service start mode");
            return ServiceOperationResult.Failure("Failed to set service start mode", ex.Message, stopwatch.Elapsed);
        }
    }

    private async Task MonitorServiceStatusAsync()
    {
        try
        {
            var currentStatus = await GetServiceStatusAsync();
            
            lock (_statusLock)
            {
                if (_lastKnownStatus == null ||
                    _lastKnownStatus.Status != currentStatus.Status ||
                    _lastKnownStatus.IsInstalled != currentStatus.IsInstalled)
                {
                    var previousStatus = _lastKnownStatus;
                    _lastKnownStatus = currentStatus;

                    if (previousStatus != null)
                    {
                        ServiceStatusChanged?.Invoke(this, new ServiceStatusChangedEventArgs
                        {
                            PreviousStatus = previousStatus,
                            CurrentStatus = currentStatus
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error monitoring service status");
        }
    }

    private async Task EnrichServiceStatusWithWmiDataAsync(ServiceStatus status)
    {
        try
        {
            await Task.Run(() =>
            {
                using var searcher = new ManagementObjectSearcher(
                    $"SELECT * FROM Win32_Service WHERE Name = '{_settings.ServiceName}'");
                
                using var results = searcher.Get();
                
                foreach (ManagementObject result in results)
                {
                    status.ExecutablePath = result["PathName"]?.ToString();
                    
                    if (DateTime.TryParse(result["Started"]?.ToString(), out var startTime))
                    {
                        status.LastStartTime = startTime;
                        status.Uptime = DateTime.Now - startTime;
                    }
                    break;
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error enriching service status with WMI data");
        }
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<ProcessResult> RunProcessAsync(string fileName, string arguments)
    {
        var processStartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = processStartInfo };
        process.Start();

        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        
        await process.WaitForExitAsync();

        return new ProcessResult
        {
            ExitCode = process.ExitCode,
            Output = string.IsNullOrEmpty(error) ? output : $"{output}\n{error}"
        };
    }

    public void Dispose()
    {
        _statusMonitorTimer?.Dispose();
    }

    private class ProcessResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; } = string.Empty;
    }
}