using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Service for managing the system tray icon and context menu
/// </summary>
public class TrayIconService : IDisposable
{
    private readonly ILogger<TrayIconService> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly TrayApplicationSettings _settings;
    private readonly IServiceControlService _serviceControlService;
    private readonly IStatusMonitoringService _statusMonitoringService;
    
    private TaskbarIcon? _trayIcon;
    private ContextMenu? _contextMenu;
    private bool _disposed = false;

    public TrayIconService(
        ILogger<TrayIconService> logger,
        IServiceProvider serviceProvider,
        IOptions<TrayApplicationSettings> settings,
        IServiceControlService serviceControlService,
        IStatusMonitoringService statusMonitoringService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _settings = settings.Value ?? throw new ArgumentNullException(nameof(settings));
        _serviceControlService = serviceControlService ?? throw new ArgumentNullException(nameof(serviceControlService));
        _statusMonitoringService = statusMonitoringService ?? throw new ArgumentNullException(nameof(statusMonitoringService));
    }

    public void Initialize()
    {
        try
        {
            _logger.LogInformation("Initializing system tray icon");

            // Create context menu
            _contextMenu = CreateContextMenu();

            // Create tray icon
            _trayIcon = new TaskbarIcon
            {
                Icon = GetTrayIcon(),
                ToolTipText = $"{_settings.ServiceDisplayName} - Initializing...",
                ContextMenu = _contextMenu
            };

            // Set up event handlers
            _trayIcon.TrayLeftMouseDown += OnTrayIconClicked;
            _trayIcon.TrayRightMouseDown += OnTrayIconRightClicked;

            // Subscribe to status changes
            _serviceControlService.ServiceStatusChanged += OnServiceStatusChanged;
            _statusMonitoringService.SystemStatusChanged += OnSystemStatusChanged;

            // Start status monitoring
            _ = Task.Run(async () =>
            {
                await _statusMonitoringService.StartMonitoringAsync();
                await UpdateTrayIconAsync();
            });

            _logger.LogInformation("System tray icon initialized successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error initializing system tray icon");
            throw;
        }
    }

    private ContextMenu CreateContextMenu()
    {
        var contextMenu = new ContextMenu();

        // Open Dashboard
        var openDashboardItem = new MenuItem
        {
            Header = "Open Dashboard",
            FontWeight = FontWeights.Bold
        };
        openDashboardItem.Click += (s, e) => OpenDashboard();
        contextMenu.Items.Add(openDashboardItem);

        contextMenu.Items.Add(new Separator());

        // Service Control
        var serviceHeader = new MenuItem { Header = "Service Control", IsEnabled = false };
        contextMenu.Items.Add(serviceHeader);

        var startServiceItem = new MenuItem { Header = "Start Service" };
        startServiceItem.Click += async (s, e) => await StartServiceAsync();
        contextMenu.Items.Add(startServiceItem);

        var stopServiceItem = new MenuItem { Header = "Stop Service" };
        stopServiceItem.Click += async (s, e) => await StopServiceAsync();
        contextMenu.Items.Add(stopServiceItem);

        var restartServiceItem = new MenuItem { Header = "Restart Service" };
        restartServiceItem.Click += async (s, e) => await RestartServiceAsync();
        contextMenu.Items.Add(restartServiceItem);

        contextMenu.Items.Add(new Separator());

        // Configuration
        var configItem = new MenuItem { Header = "Configuration..." };
        configItem.Click += (s, e) => OpenConfiguration();
        contextMenu.Items.Add(configItem);

        // Status
        var statusItem = new MenuItem { Header = "Status..." };
        statusItem.Click += (s, e) => OpenStatus();
        contextMenu.Items.Add(statusItem);

        // Logs
        var logsItem = new MenuItem { Header = "View Logs..." };
        logsItem.Click += (s, e) => OpenLogs();
        contextMenu.Items.Add(logsItem);

        contextMenu.Items.Add(new Separator());

        // About
        var aboutItem = new MenuItem { Header = "About..." };
        aboutItem.Click += (s, e) => ShowAbout();
        contextMenu.Items.Add(aboutItem);

        // Exit
        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (s, e) => ExitApplication();
        contextMenu.Items.Add(exitItem);

        return contextMenu;
    }

    private void OnTrayIconClicked(object sender, RoutedEventArgs e)
    {
        OpenDashboard();
    }

    private void OnTrayIconRightClicked(object sender, RoutedEventArgs e)
    {
        // Context menu is automatically shown
    }

    private async void OnServiceStatusChanged(object? sender, ServiceStatusChangedEventArgs e)
    {
        await UpdateTrayIconAsync();
        
        if (_settings.ShowBalloonTips)
        {
            var title = "Service Status Changed";
            var message = $"Service is now {e.CurrentStatus.Status}";
            var icon = e.CurrentStatus.IsRunning ? BalloonIcon.Info : BalloonIcon.Warning;
            
            ShowBalloonTip(title, message, icon);
        }
    }

    private async void OnSystemStatusChanged(object? sender, SystemStatusChangedEventArgs e)
    {
        await UpdateTrayIconAsync();
        
        if (_settings.ShowBalloonTips && e.CurrentStatus.HasErrors)
        {
            var title = "System Alert";
            var message = e.CurrentStatus.Summary;
            var icon = e.CurrentStatus.IsCritical ? BalloonIcon.Error : BalloonIcon.Warning;
            
            ShowBalloonTip(title, message, icon);
        }
    }

    private async Task UpdateTrayIconAsync()
    {
        try
        {
            if (_trayIcon == null) return;

            var serviceStatus = await _serviceControlService.GetServiceStatusAsync();
            var systemStatus = await _statusMonitoringService.GetSystemStatusAsync();

            // Update icon
            Application.Current.Dispatcher.Invoke(() =>
            {
                _trayIcon.Icon = GetTrayIcon(serviceStatus, systemStatus);
                _trayIcon.ToolTipText = GetTooltipText(serviceStatus, systemStatus);
            });

            // Update context menu items
            UpdateContextMenuItems(serviceStatus);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating tray icon");
        }
    }

    private void UpdateContextMenuItems(ServiceStatus serviceStatus)
    {
        if (_contextMenu == null) return;

        Application.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                // Find service control items (indices 3, 4, 5)
                if (_contextMenu.Items.Count > 5)
                {
                    var startItem = (MenuItem)_contextMenu.Items[3];
                    var stopItem = (MenuItem)_contextMenu.Items[4];
                    var restartItem = (MenuItem)_contextMenu.Items[5];

                    startItem.IsEnabled = serviceStatus.IsInstalled && serviceStatus.IsStopped;
                    stopItem.IsEnabled = serviceStatus.IsInstalled && serviceStatus.IsRunning;
                    restartItem.IsEnabled = serviceStatus.IsInstalled;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Error updating context menu items");
            }
        });
    }

    private System.Drawing.Icon GetTrayIcon(ServiceStatus? serviceStatus = null, SystemStatus? systemStatus = null)
    {
        try
        {
            // Load icon based on current status
            var iconName = "biomedix.ico"; // Default icon

            if (serviceStatus != null)
            {
                if (!serviceStatus.IsInstalled)
                    iconName = "biomedix-disabled.ico";
                else if (!serviceStatus.IsRunning)
                    iconName = "biomedix-stopped.ico";
                else if (systemStatus?.HasErrors == true)
                    iconName = "biomedix-error.ico";
                else if (systemStatus?.HasWarnings == true)
                    iconName = "biomedix-warning.ico";
                else
                    iconName = "biomedix-running.ico";
            }

            // Load icon from resources or use default
            var assembly = System.Reflection.Assembly.GetExecutingAssembly();
            var resourceName = $"Biomedix.Middleware.Tray.Resources.{iconName}";
            
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream != null)
            {
                return new System.Drawing.Icon(stream);
            }

            // Fallback to default system icon
            return SystemIcons.Application;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error loading tray icon, using default");
            return SystemIcons.Application;
        }
    }

    private static string GetTooltipText(ServiceStatus serviceStatus, SystemStatus systemStatus)
    {
        var statusText = new System.Text.StringBuilder();
        statusText.AppendLine($"Biomedix Lab Middleware");
        
        if (!serviceStatus.IsInstalled)
        {
            statusText.AppendLine("Service: Not Installed");
        }
        else
        {
            statusText.AppendLine($"Service: {serviceStatus.Status}");
            
            if (serviceStatus.IsRunning)
            {
                statusText.AppendLine($"Status: {systemStatus.Summary}");
                
                if (serviceStatus.Uptime.HasValue)
                {
                    var uptime = serviceStatus.Uptime.Value;
                    if (uptime.TotalDays >= 1)
                        statusText.AppendLine($"Uptime: {uptime.Days}d {uptime.Hours}h {uptime.Minutes}m");
                    else if (uptime.TotalHours >= 1)
                        statusText.AppendLine($"Uptime: {uptime.Hours}h {uptime.Minutes}m");
                    else
                        statusText.AppendLine($"Uptime: {uptime.Minutes}m");
                }
            }
        }

        return statusText.ToString().Trim();
    }

    private void ShowBalloonTip(string title, string message, BalloonIcon icon)
    {
        try
        {
            _trayIcon?.ShowBalloonTip(title, message, icon);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error showing balloon tip");
        }
    }

    private void OpenDashboard()
    {
        try
        {
            var app = (App)Application.Current;
            app.ShowMainWindow();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening dashboard");
        }
    }

    private void OpenConfiguration()
    {
        try
        {
            var configWindow = _serviceProvider.GetRequiredService<Views.ConfigurationWindow>();
            configWindow.Show();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening configuration window");
        }
    }

    private void OpenStatus()
    {
        try
        {
            var statusWindow = _serviceProvider.GetRequiredService<Views.StatusWindow>();
            statusWindow.Show();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening status window");
        }
    }

    private void OpenLogs()
    {
        try
        {
            var logWindow = _serviceProvider.GetRequiredService<Views.LogViewerWindow>();
            logWindow.Show();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening log viewer window");
        }
    }

    private async Task StartServiceAsync()
    {
        try
        {
            ShowBalloonTip("Starting Service", "Starting Biomedix Lab Middleware service...", BalloonIcon.Info);
            
            var result = await _serviceControlService.StartServiceAsync();
            
            var icon = result.IsSuccess ? BalloonIcon.Info : BalloonIcon.Error;
            ShowBalloonTip("Service Start", result.Message, icon);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting service");
            ShowBalloonTip("Service Start Error", $"Failed to start service: {ex.Message}", BalloonIcon.Error);
        }
    }

    private async Task StopServiceAsync()
    {
        try
        {
            ShowBalloonTip("Stopping Service", "Stopping Biomedix Lab Middleware service...", BalloonIcon.Info);
            
            var result = await _serviceControlService.StopServiceAsync();
            
            var icon = result.IsSuccess ? BalloonIcon.Info : BalloonIcon.Error;
            ShowBalloonTip("Service Stop", result.Message, icon);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping service");
            ShowBalloonTip("Service Stop Error", $"Failed to stop service: {ex.Message}", BalloonIcon.Error);
        }
    }

    private async Task RestartServiceAsync()
    {
        try
        {
            ShowBalloonTip("Restarting Service", "Restarting Biomedix Lab Middleware service...", BalloonIcon.Info);
            
            var result = await _serviceControlService.RestartServiceAsync();
            
            var icon = result.IsSuccess ? BalloonIcon.Info : BalloonIcon.Error;
            ShowBalloonTip("Service Restart", result.Message, icon);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error restarting service");
            ShowBalloonTip("Service Restart Error", $"Failed to restart service: {ex.Message}", BalloonIcon.Error);
        }
    }

    private void ShowAbout()
    {
        try
        {
            var aboutText = $"""
                Biomedix Lab Middleware Configuration Tool
                Version 1.0.0
                
                Health Axis Technologies
                
                This application provides configuration and monitoring
                capabilities for the Biomedix Lab Middleware service.
                
                For support, please contact: support@healthaxis.tech
                """;

            MessageBox.Show(aboutText, "About Biomedix Lab Middleware", 
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error showing about dialog");
        }
    }

    private void ExitApplication()
    {
        try
        {
            var app = (App)Application.Current;
            app.ExitApplication();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exiting application");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        try
        {
            _trayIcon?.Dispose();
            _serviceControlService.ServiceStatusChanged -= OnServiceStatusChanged;
            _statusMonitoringService.SystemStatusChanged -= OnSystemStatusChanged;
            
            _disposed = true;
            _logger.LogInformation("Tray icon service disposed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error disposing tray icon service");
        }
    }
}