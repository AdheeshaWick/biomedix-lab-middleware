using Biomedix.Middleware.Adapters;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models.Configuration;
using Biomedix.Middleware.Core.Services;
using Biomedix.Middleware.Core.Utilities;
using Biomedix.Middleware.Protocols;
using Biomedix.Middleware.Service.Api;
using Biomedix.Middleware.Service.Data;
using Biomedix.Middleware.Service.HostedServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Biomedix.Middleware.Service;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Configure early logging
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.EventLog("Biomedix Middleware", manageEventSource: true)
            .CreateBootstrapLogger();

        try
        {
            Log.Information("Starting Biomedix Lab Middleware Service");

            var builder = CreateHostBuilder(args);
            var host = builder.Build();

            // Ensure database and configuration directories exist
            await EnsureDirectoriesExistAsync();

            // Validate configuration
            await ValidateConfigurationAsync(host.Services);

            await host.RunAsync();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Biomedix Lab Middleware Service terminated unexpectedly");
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }

    public static IHostBuilder CreateHostBuilder(string[] args) =>
        Host.CreateDefaultBuilder(args)
            .UseWindowsService(options =>
            {
                options.ServiceName = "BiomedixMiddleware";
            })
            .ConfigureAppConfiguration((context, config) =>
            {
                var env = context.HostingEnvironment;

                // Load configuration from multiple sources
                config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                      .AddJsonFile($"appsettings.{env.EnvironmentName}.json", optional: true, reloadOnChange: true)
                      .AddJsonFile(@"C:\ProgramData\Biomedix\middleware\settings.json", optional: true, reloadOnChange: true)
                      .AddEnvironmentVariables("BIOMEDIX_")
                      .AddCommandLine(args);
            })
            .ConfigureServices((context, services) =>
            {
                ConfigureServices(services, context.Configuration);
            })
            .UseSerilog((context, services, configuration) =>
            {
                var logConfig = context.Configuration.GetSection("Logs");
                var logLevel = Enum.TryParse<LogEventLevel>(logConfig.GetValue<string>("Level"), out var level) 
                    ? level 
                    : LogEventLevel.Information;

                var logPath = logConfig.GetValue<string>("FilePathTemplate") ?? 
                             @"C:\ProgramData\Biomedix\middleware\logs\middleware-.log";

                configuration
                    .MinimumLevel.Is(logLevel)
                    .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
                    .MinimumLevel.Override("System", LogEventLevel.Warning)
                    .Enrich.FromLogContext()
                    .Enrich.WithProperty("ServiceName", "BiomedixMiddleware")
                    .WriteTo.Console(new CompactJsonFormatter())
                    .WriteTo.File(
                        new CompactJsonFormatter(),
                        logPath,
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: logConfig.GetValue<int>("RetentionDays", 14),
                        fileSizeLimitBytes: logConfig.GetValue<long>("MaxFileSizeMB", 100) * 1024 * 1024)
                    .WriteTo.EventLog(
                        "Biomedix Middleware",
                        restrictedToMinimumLevel: LogEventLevel.Warning,
                        manageEventSource: true);
            });

    private static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        // Configuration
        services.Configure<MiddlewareConfiguration>(configuration);
        var middlewareConfig = configuration.Get<MiddlewareConfiguration>();
        
        if (middlewareConfig == null)
            throw new InvalidOperationException("Middleware configuration is missing or invalid");

        // Validate configuration
        var validationResult = ConfigurationValidator.Validate(middlewareConfig);
        if (!validationResult.IsValid)
        {
            var errors = string.Join(Environment.NewLine, validationResult.GetErrorMessages());
            throw new InvalidOperationException($"Configuration validation failed:\n{errors}");
        }

        // Core services
        services.AddProtocolServices();
        services.AddDeviceAdapters();

        // Test code mapper
        services.AddSingleton<ITestCodeMapper, TestCodeMapper>();

        // Database and queue
        var databasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Biomedix", "middleware", "results.db");
        
        services.AddSingleton<ILabResultQueue>(serviceProvider =>
        {
            var logger = serviceProvider.GetRequiredService<ILogger<SqliteLabResultQueue>>();
            return new SqliteLabResultQueue(logger, databasePath);
        });

        // API client
        services.AddHttpClient<IBiomedixApiClient, BiomedixApiClient>((serviceProvider, httpClient) =>
        {
            var logger = serviceProvider.GetRequiredService<ILogger<BiomedixApiClient>>();
            var config = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<MiddlewareConfiguration>>();
            return new BiomedixApiClient(httpClient, logger, config.Value.Api);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true // For development only
        });

        // Device adapter (singleton for this service instance)
        services.AddDeviceAdapter(middlewareConfig.DeviceModel);

        // Background services
        services.AddHostedService<DeviceMonitorService>();
        services.AddHostedService<QueueProcessorService>();

        // Health checks (optional)
        services.AddHealthChecks()
            .AddCheck<DeviceHealthCheck>("device")
            .AddCheck<ApiHealthCheck>("api")
            .AddCheck<QueueHealthCheck>("queue");

        Log.Information("Services configured for device model: {DeviceModel}", middlewareConfig.DeviceModel);
    }

    private static async Task EnsureDirectoriesExistAsync()
    {
        var baseDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Biomedix", "middleware");

        var directories = new[]
        {
            baseDirectory,
            Path.Combine(baseDirectory, "logs"),
            Path.Combine(baseDirectory, "backup")
        };

        foreach (var directory in directories)
        {
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
                Log.Information("Created directory: {Directory}", directory);
            }
        }

        await Task.CompletedTask;
    }

    private static async Task ValidateConfigurationAsync(IServiceProvider services)
    {
        try
        {
            // Validate test code mappings if file exists
            var testCodeMapper = services.GetRequiredService<ITestCodeMapper>();
            var configuration = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MiddlewareConfiguration>>();
            
            var mappingFile = configuration.Value.MappingFile;
            if (!string.IsNullOrEmpty(mappingFile) && File.Exists(mappingFile))
            {
                await testCodeMapper.LoadMappingsAsync(mappingFile);
                Log.Information("Test code mappings loaded successfully from {MappingFile}", mappingFile);
            }
            else
            {
                Log.Warning("Test code mapping file not found at {MappingFile}, using pass-through mapping", mappingFile);
            }

            // Test device adapter creation
            var deviceAdapterFactory = services.GetRequiredService<IDeviceAdapterFactory>();
            var deviceAdapter = deviceAdapterFactory.CreateAdapter(configuration.Value.DeviceModel);
            Log.Information("Device adapter validation successful: {DeviceModel}", configuration.Value.DeviceModel);

            // Test API client
            var apiClient = services.GetRequiredService<IBiomedixApiClient>();
            var healthResult = await apiClient.HealthCheckAsync();
            if (healthResult.IsHealthy)
            {
                Log.Information("API connectivity validated successfully");
            }
            else
            {
                Log.Warning("API health check failed: {Message}", healthResult.Message);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Configuration validation failed");
            throw;
        }
    }
}

// Health check implementations
public class DeviceHealthCheck : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    private readonly IDeviceAdapter _deviceAdapter;

    public DeviceHealthCheck(IDeviceAdapter deviceAdapter)
    {
        _deviceAdapter = deviceAdapter;
    }

    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var status = await _deviceAdapter.GetStatusAsync(cancellationToken);
            var isHealthy = _deviceAdapter.Status == Core.Interfaces.DeviceConnectionStatus.Reading ||
                           _deviceAdapter.Status == Core.Interfaces.DeviceConnectionStatus.Connected;

            var data = new Dictionary<string, object>
            {
                ["Status"] = _deviceAdapter.Status.ToString(),
                ["LastCommunication"] = status.LastCommunication?.ToString() ?? "Never",
                ["TotalMessages"] = status.TotalMessagesReceived,
                ["ChecksumErrors"] = status.TotalChecksumErrors,
                ["ConnectionErrors"] = status.TotalConnectionErrors
            };

            return isHealthy
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("Device is connected and working", data)
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"Device status: {_deviceAdapter.Status}", data: data);
        }
        catch (Exception ex)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"Device health check failed: {ex.Message}");
        }
    }
}

public class ApiHealthCheck : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    private readonly IBiomedixApiClient _apiClient;

    public ApiHealthCheck(IBiomedixApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var healthResult = await _apiClient.HealthCheckAsync(cancellationToken);
            
            var data = new Dictionary<string, object>
            {
                ["ResponseTime"] = healthResult.ResponseTime.TotalMilliseconds,
                ["Version"] = healthResult.Version ?? "Unknown",
                ["IsAuthenticated"] = healthResult.IsAuthenticated
            };

            return healthResult.IsHealthy
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy($"API is healthy: {healthResult.Message}", data)
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"API is unhealthy: {healthResult.Message}", data: data);
        }
        catch (Exception ex)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"API health check failed: {ex.Message}");
        }
    }
}

public class QueueHealthCheck : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    private readonly ILabResultQueue _queue;

    public QueueHealthCheck(ILabResultQueue queue)
    {
        _queue = queue;
    }

    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var statistics = await _queue.GetStatisticsAsync(cancellationToken);
            
            var data = new Dictionary<string, object>
            {
                ["PendingCount"] = statistics.PendingCount,
                ["InProgressCount"] = statistics.InProgressCount,
                ["RetryingCount"] = statistics.RetryingCount,
                ["DeliveredCount"] = statistics.DeliveredCount,
                ["FailedCount"] = statistics.FailedCount,
                ["TotalCount"] = statistics.TotalCount
            };

            // Consider unhealthy if too many items are stuck
            var isHealthy = statistics.PendingCount < 1000 && statistics.RetryingCount < 100;
            
            return isHealthy
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("Queue is processing normally", data)
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Degraded($"Queue has {statistics.PendingCount} pending and {statistics.RetryingCount} retrying items", data);
        }
        catch (Exception ex)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy($"Queue health check failed: {ex.Message}");
        }
    }
}