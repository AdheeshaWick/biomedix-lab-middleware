using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Biomedix.Middleware.Tray.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Toolkit.Mvvm.Input;

namespace Biomedix.Middleware.Tray.ViewModels;

/// <summary>
/// Main view model for the dashboard window
/// </summary>
public class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly ILogger<MainViewModel> _logger;
    private readonly IServiceControlService _serviceControlService;
    private readonly IStatusMonitoringService _statusMonitoringService;
    private readonly IConfigurationService _configurationService;
    private readonly Timer _refreshTimer;

    private ServiceStatus? _serviceStatus;
    private SystemStatus? _systemStatus;
    private DeviceStatus? _deviceStatus;
    private QueueStatus? _queueStatus;
    private ApiStatus? _apiStatus;
    private bool _isLoading = true;
    private bool _disposed = false;

    public MainViewModel(
        ILogger<MainViewModel> logger,
        IServiceControlService serviceControlService,
        IStatusMonitoringService statusMonitoringService,
        IConfigurationService configurationService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _serviceControlService = serviceControlService ?? throw new ArgumentNullException(nameof(serviceControlService));
        _statusMonitoringService = statusMonitoringService ?? throw new ArgumentNullException(nameof(statusMonitoringService));
        _configurationService = configurationService ?? throw new ArgumentNullException(nameof(configurationService));

        // Initialize collections
        SystemAlerts = new ObservableCollection<SystemAlert>();
        RecentLogEntries = new ObservableCollection<LogEntry>();

        // Initialize commands
        StartServiceCommand = new AsyncRelayCommand(StartServiceAsync, () => CanStartService);
        StopServiceCommand = new AsyncRelayCommand(StopServiceAsync, () => CanStopService);
        RestartServiceCommand = new AsyncRelayCommand(RestartServiceAsync, () => CanRestartService);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        OpenConfigurationCommand = new RelayCommand(OpenConfiguration);
        OpenStatusCommand = new RelayCommand(OpenStatus);
        OpenLogsCommand = new RelayCommand(OpenLogs);
        TestDeviceConnectionCommand = new AsyncRelayCommand(TestDeviceConnectionAsync);
        TestApiConnectionCommand = new AsyncRelayCommand(TestApiConnectionAsync);

        // Set up event handlers
        _serviceControlService.ServiceStatusChanged += OnServiceStatusChanged;
        _statusMonitoringService.SystemStatusChanged += OnSystemStatusChanged;
        _statusMonitoringService.DeviceStatusChanged += OnDeviceStatusChanged;
        _statusMonitoringService.QueueStatusChanged += OnQueueStatusChanged;

        // Set up refresh timer
        _refreshTimer = new Timer(async _ => await RefreshAsync(), null, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    #region Properties

    public ServiceStatus? ServiceStatus
    {
        get => _serviceStatus;
        private set => SetProperty(ref _serviceStatus, value);
    }

    public SystemStatus? SystemStatus
    {
        get => _systemStatus;
        private set => SetProperty(ref _systemStatus, value);
    }

    public DeviceStatus? DeviceStatus
    {
        get => _deviceStatus;
        private set => SetProperty(ref _deviceStatus, value);
    }

    public QueueStatus? QueueStatus
    {
        get => _queueStatus;
        private set => SetProperty(ref _queueStatus, value);
    }

    public ApiStatus? ApiStatus
    {
        get => _apiStatus;
        private set => SetProperty(ref _apiStatus, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public ObservableCollection<SystemAlert> SystemAlerts { get; }
    public ObservableCollection<LogEntry> RecentLogEntries { get; }

    // Computed properties
    public bool IsServiceInstalled => ServiceStatus?.IsInstalled == true;
    public bool IsServiceRunning => ServiceStatus?.IsRunning == true;
    public bool IsSystemHealthy => SystemStatus?.IsHealthy == true;
    public bool HasSystemWarnings => SystemStatus?.HasWarnings == true;
    public bool HasSystemErrors => SystemStatus?.HasErrors == true;
    public bool IsDeviceConnected => DeviceStatus?.IsConnected == true;
    public bool IsDeviceReading => DeviceStatus?.IsReading == true;
    public bool IsApiHealthy => ApiStatus?.IsHealthy == true;
    public bool HasQueueBacklog => QueueStatus?.HasBacklog == true;

    public string SystemHealthText => SystemStatus?.Summary ?? "Unknown";
    public string ServiceStatusText => ServiceStatus?.Status.ToString() ?? "Unknown";
    public string DeviceConnectionText => DeviceStatus?.ConnectionState.ToString() ?? "Unknown";
    public string QueueSummaryText => QueueStatus != null 
        ? $"{QueueStatus.PendingCount} pending, {QueueStatus.DeliveredCount} delivered, {QueueStatus.FailedCount} failed"
        : "No data";

    public bool CanStartService => IsServiceInstalled && !IsServiceRunning;
    public bool CanStopService => IsServiceInstalled && IsServiceRunning;
    public bool CanRestartService => IsServiceInstalled;

    #endregion

    #region Commands

    public IAsyncRelayCommand StartServiceCommand { get; }
    public IAsyncRelayCommand StopServiceCommand { get; }
    public IAsyncRelayCommand RestartServiceCommand { get; }
    public IAsyncRelayCommand RefreshCommand { get; }
    public IRelayCommand OpenConfigurationCommand { get; }
    public IRelayCommand OpenStatusCommand { get; }
    public IRelayCommand OpenLogsCommand { get; }
    public IAsyncRelayCommand TestDeviceConnectionCommand { get; }
    public IAsyncRelayCommand TestApiConnectionCommand { get; }

    #endregion

    #region Command Implementations

    private async Task StartServiceAsync()
    {
        try
        {
            _logger.LogInformation("Starting service from main dashboard");
            var result = await _serviceControlService.StartServiceAsync();
            
            if (!result.IsSuccess)
            {
                // Show error message to user
                _logger.LogError("Failed to start service: {Message}", result.Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting service from dashboard");
        }
    }

    private async Task StopServiceAsync()
    {
        try
        {
            _logger.LogInformation("Stopping service from main dashboard");
            var result = await _serviceControlService.StopServiceAsync();
            
            if (!result.IsSuccess)
            {
                _logger.LogError("Failed to stop service: {Message}", result.Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping service from dashboard");
        }
    }

    private async Task RestartServiceAsync()
    {
        try
        {
            _logger.LogInformation("Restarting service from main dashboard");
            var result = await _serviceControlService.RestartServiceAsync();
            
            if (!result.IsSuccess)
            {
                _logger.LogError("Failed to restart service: {Message}", result.Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error restarting service from dashboard");
        }
    }

    private async Task RefreshAsync()
    {
        try
        {
            IsLoading = true;

            // Refresh all status information
            var serviceTask = _serviceControlService.GetServiceStatusAsync();
            var systemTask = _statusMonitoringService.GetSystemStatusAsync();
            var deviceTask = _statusMonitoringService.GetDeviceStatusAsync();
            var queueTask = _statusMonitoringService.GetQueueStatusAsync();
            var apiTask = _statusMonitoringService.GetApiStatusAsync();

            await Task.WhenAll(serviceTask, systemTask, deviceTask, queueTask, apiTask);

            ServiceStatus = await serviceTask;
            SystemStatus = await systemTask;
            DeviceStatus = await deviceTask;
            QueueStatus = await queueTask;
            ApiStatus = await apiTask;

            // Update alerts
            UpdateSystemAlerts();

            // Notify command availability changes
            StartServiceCommand.NotifyCanExecuteChanged();
            StopServiceCommand.NotifyCanExecuteChanged();
            RestartServiceCommand.NotifyCanExecuteChanged();

            // Notify computed property changes
            OnPropertyChanged(nameof(IsServiceInstalled));
            OnPropertyChanged(nameof(IsServiceRunning));
            OnPropertyChanged(nameof(IsSystemHealthy));
            OnPropertyChanged(nameof(HasSystemWarnings));
            OnPropertyChanged(nameof(HasSystemErrors));
            OnPropertyChanged(nameof(IsDeviceConnected));
            OnPropertyChanged(nameof(IsDeviceReading));
            OnPropertyChanged(nameof(IsApiHealthy));
            OnPropertyChanged(nameof(HasQueueBacklog));
            OnPropertyChanged(nameof(SystemHealthText));
            OnPropertyChanged(nameof(ServiceStatusText));
            OnPropertyChanged(nameof(DeviceConnectionText));
            OnPropertyChanged(nameof(QueueSummaryText));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error refreshing dashboard data");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OpenConfiguration()
    {
        try
        {
            // This will be handled by the main window or navigation service
            ConfigurationRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening configuration");
        }
    }

    private void OpenStatus()
    {
        try
        {
            StatusRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening status");
        }
    }

    private void OpenLogs()
    {
        try
        {
            LogsRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening logs");
        }
    }

    private async Task TestDeviceConnectionAsync()
    {
        try
        {
            _logger.LogInformation("Testing device connection from dashboard");
            
            var configuration = await _configurationService.LoadConfigurationAsync();
            if (configuration == null)
            {
                _logger.LogWarning("No configuration available for device connection test");
                return;
            }

            var result = await _configurationService.TestDeviceConnectionAsync(configuration);
            
            // Show result to user (this could be improved with a proper notification system)
            _logger.LogInformation("Device connection test result: {IsSuccessful} - {Message}", 
                result.IsSuccessful, result.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing device connection");
        }
    }

    private async Task TestApiConnectionAsync()
    {
        try
        {
            _logger.LogInformation("Testing API connection from dashboard");
            
            var configuration = await _configurationService.LoadConfigurationAsync();
            if (configuration == null)
            {
                _logger.LogWarning("No configuration available for API connection test");
                return;
            }

            var result = await _configurationService.TestApiConnectionAsync(configuration);
            
            _logger.LogInformation("API connection test result: {IsSuccessful} - {Message}", 
                result.IsSuccessful, result.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing API connection");
        }
    }

    #endregion

    #region Event Handlers

    private void OnServiceStatusChanged(object? sender, ServiceStatusChangedEventArgs e)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            ServiceStatus = e.CurrentStatus;
            
            StartServiceCommand.NotifyCanExecuteChanged();
            StopServiceCommand.NotifyCanExecuteChanged();
            RestartServiceCommand.NotifyCanExecuteChanged();
            
            OnPropertyChanged(nameof(IsServiceInstalled));
            OnPropertyChanged(nameof(IsServiceRunning));
            OnPropertyChanged(nameof(ServiceStatusText));
            OnPropertyChanged(nameof(CanStartService));
            OnPropertyChanged(nameof(CanStopService));
            OnPropertyChanged(nameof(CanRestartService));
        });
    }

    private void OnSystemStatusChanged(object? sender, SystemStatusChangedEventArgs e)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            SystemStatus = e.CurrentStatus;
            UpdateSystemAlerts();
            
            OnPropertyChanged(nameof(IsSystemHealthy));
            OnPropertyChanged(nameof(HasSystemWarnings));
            OnPropertyChanged(nameof(HasSystemErrors));
            OnPropertyChanged(nameof(SystemHealthText));
        });
    }

    private void OnDeviceStatusChanged(object? sender, DeviceStatusChangedEventArgs e)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            DeviceStatus = e.CurrentStatus;
            
            OnPropertyChanged(nameof(IsDeviceConnected));
            OnPropertyChanged(nameof(IsDeviceReading));
            OnPropertyChanged(nameof(DeviceConnectionText));
        });
    }

    private void OnQueueStatusChanged(object? sender, QueueStatusChangedEventArgs e)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            QueueStatus = e.CurrentStatus;
            
            OnPropertyChanged(nameof(HasQueueBacklog));
            OnPropertyChanged(nameof(QueueSummaryText));
        });
    }

    #endregion

    #region Helper Methods

    private void UpdateSystemAlerts()
    {
        if (SystemStatus?.Alerts == null) return;

        SystemAlerts.Clear();
        foreach (var alert in SystemStatus.Alerts.OrderByDescending(a => a.CreatedAt))
        {
            SystemAlerts.Add(alert);
        }
    }

    #endregion

    #region Events

    public event EventHandler? ConfigurationRequested;
    public event EventHandler? StatusRequested;
    public event EventHandler? LogsRequested;

    #endregion

    #region INotifyPropertyChanged

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    #endregion

    #region IDisposable

    public void Dispose()
    {
        if (_disposed) return;

        try
        {
            _refreshTimer?.Dispose();
            
            _serviceControlService.ServiceStatusChanged -= OnServiceStatusChanged;
            _statusMonitoringService.SystemStatusChanged -= OnSystemStatusChanged;
            _statusMonitoringService.DeviceStatusChanged -= OnDeviceStatusChanged;
            _statusMonitoringService.QueueStatusChanged -= OnQueueStatusChanged;
            
            _disposed = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error disposing MainViewModel");
        }
    }

    #endregion
}