using System.IO;
using System.Windows;
using Biomedix.Middleware.Tray.Services;
using Biomedix.Middleware.Tray.ViewModels;
using Biomedix.Middleware.Tray.Views;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModernWpf;
using Serilog;

namespace Biomedix.Middleware.Tray;

/// <summary>
/// Main WPF Application class for Biomedix Middleware Tray
/// </summary>
public partial class App : Application
{
    private IHost? _host;
    private MainWindow? _mainWindow;
    private TrayIconService? _trayIconService;

    public static IServiceProvider ServiceProvider { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // Set up theme
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light;
            
            // Configure logging
            ConfigureLogging();

            // Build host and service provider
            _host = CreateHostBuilder(e.Args).Build();
            ServiceProvider = _host.Services;

            // Start the host
            await _host.StartAsync();

            // Initialize tray icon
            _trayIconService = ServiceProvider.GetRequiredService<TrayIconService>();
            _trayIconService.Initialize();

            // Check if we should show main window (not started minimized)
            var shouldShowWindow = !e.Args.Contains("--minimized") && !e.Args.Contains("/minimized");
            
            if (shouldShowWindow)
            {
                ShowMainWindow();
            }

            Log.Information("Biomedix Middleware Tray application started");
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Failed to start Biomedix Middleware Tray application");
            MessageBox.Show($"Failed to start application: {ex.Message}", "Startup Error", 
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            Log.Information("Biomedix Middleware Tray application shutting down");

            _trayIconService?.Dispose();
            
            if (_host != null)
            {
                await _host.StopAsync();
                _host.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error during application shutdown");
        }
        finally
        {
            await Log.CloseAndFlushAsync();
            base.OnExit(e);
        }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow == null)
        {
            _mainWindow = ServiceProvider.GetRequiredService<MainWindow>();
            _mainWindow.Closed += (s, e) => { _mainWindow = null; };
        }

        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public void ExitApplication()
    {
        Shutdown();
    }

    private static IHostBuilder CreateHostBuilder(string[] args)
    {
        return Host.CreateDefaultBuilder(args)
            .UseContentRoot(AppContext.BaseDirectory)
            .ConfigureAppConfiguration((context, config) =>
            {
                config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                      .AddJsonFile($"appsettings.{context.HostingEnvironment.EnvironmentName}.json", optional: true)
                      .AddJsonFile(@"C:\ProgramData\Biomedix\middleware\settings.json", optional: true, reloadOnChange: true)
                      .AddEnvironmentVariables("BIOMEDIX_")
                      .AddCommandLine(args);
            })
            .ConfigureServices((context, services) =>
            {
                ConfigureServices(services, context.Configuration);
            })
            .UseSerilog();
    }

    private static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        // Configuration
        services.Configure<TrayApplicationSettings>(configuration.GetSection("TrayApplication"));

        // Core Services
        services.AddSingleton<IConfigurationService, ConfigurationService>();
        services.AddSingleton<IServiceControlService, ServiceControlService>();
        services.AddSingleton<IStatusMonitoringService, StatusMonitoringService>();
        services.AddSingleton<ILogViewerService, LogViewerService>();
        services.AddSingleton<TrayIconService>();

        // ViewModels
        services.AddTransient<MainViewModel>();
        services.AddTransient<ConfigurationViewModel>();
        services.AddTransient<StatusViewModel>();
        services.AddTransient<LogViewerViewModel>();

        // Views
        services.AddTransient<MainWindow>();
        services.AddTransient<ConfigurationWindow>();
        services.AddTransient<StatusWindow>();
        services.AddTransient<LogViewerWindow>();

        // HTTP Client for API communication
        services.AddHttpClient("MiddlewareService", client =>
        {
            client.BaseAddress = new Uri("http://localhost:5000"); // Default service API endpoint
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddLogging();
    }

    private static void ConfigureLogging()
    {
        var logsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Biomedix", "middleware", "logs");

        Directory.CreateDirectory(logsPath);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.File(
                Path.Combine(logsPath, "tray-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                fileSizeLimitBytes: 10 * 1024 * 1024) // 10MB
            .CreateLogger();
    }
}

/// <summary>
/// Configuration settings for the tray application
/// </summary>
public class TrayApplicationSettings
{
    public string ServiceName { get; set; } = "BiomedixMiddleware";
    public string ServiceDisplayName { get; set; } = "Biomedix Lab Middleware";
    public int StatusUpdateIntervalMs { get; set; } = 5000;
    public int LogRefreshIntervalMs { get; set; } = 2000;
    public string ConfigurationFilePath { get; set; } = @"C:\ProgramData\Biomedix\middleware\settings.json";
    public string LogFilePath { get; set; } = @"C:\ProgramData\Biomedix\middleware\logs\middleware-.log";
    public bool StartMinimized { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool ShowBalloonTips { get; set; } = true;
}