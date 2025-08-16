using System.IO;
using System.IO.Ports;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using Biomedix.Middleware.Core.Constants;
using Biomedix.Middleware.Core.Models.Configuration;
using Biomedix.Middleware.Core.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biomedix.Middleware.Tray.Services;

/// <summary>
/// Implementation of configuration service for middleware management
/// </summary>
public class ConfigurationService : IConfigurationService
{
    private readonly ILogger<ConfigurationService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TrayApplicationSettings _settings;
    private readonly object _configLock = new();
    private MiddlewareConfiguration? _currentConfiguration;
    private readonly FileSystemWatcher? _configWatcher;

    public event EventHandler<ConfigurationChangedEventArgs>? ConfigurationChanged;

    public ConfigurationService(
        ILogger<ConfigurationService> logger,
        IHttpClientFactory httpClientFactory,
        IOptions<TrayApplicationSettings> settings)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _settings = settings.Value ?? throw new ArgumentNullException(nameof(settings));

        // Set up file watcher for configuration changes
        if (File.Exists(_settings.ConfigurationFilePath))
        {
            try
            {
                var directory = Path.GetDirectoryName(_settings.ConfigurationFilePath);
                var fileName = Path.GetFileName(_settings.ConfigurationFilePath);
                
                if (!string.IsNullOrEmpty(directory) && !string.IsNullOrEmpty(fileName))
                {
                    _configWatcher = new FileSystemWatcher(directory, fileName)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                        EnableRaisingEvents = true
                    };
                    _configWatcher.Changed += OnConfigurationFileChanged;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to set up configuration file watcher");
            }
        }
    }

    public async Task<MiddlewareConfiguration?> LoadConfigurationAsync()
    {
        try
        {
            if (!File.Exists(_settings.ConfigurationFilePath))
            {
                _logger.LogWarning("Configuration file not found at {FilePath}", _settings.ConfigurationFilePath);
                return null;
            }

            var json = await File.ReadAllTextAsync(_settings.ConfigurationFilePath);
            var configuration = JsonSerializer.Deserialize<MiddlewareConfiguration>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip
            });

            lock (_configLock)
            {
                _currentConfiguration = configuration;
            }

            _logger.LogInformation("Configuration loaded successfully from {FilePath}", _settings.ConfigurationFilePath);
            return configuration;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load configuration from {FilePath}", _settings.ConfigurationFilePath);
            return null;
        }
    }

    public async Task<bool> SaveConfigurationAsync(MiddlewareConfiguration configuration)
    {
        try
        {
            // Ensure directory exists
            var directory = Path.GetDirectoryName(_settings.ConfigurationFilePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Create backup of existing configuration
            if (File.Exists(_settings.ConfigurationFilePath))
            {
                var backupPath = $"{_settings.ConfigurationFilePath}.backup.{DateTime.UtcNow:yyyyMMddHHmmss}";
                File.Copy(_settings.ConfigurationFilePath, backupPath);
                _logger.LogDebug("Created configuration backup at {BackupPath}", backupPath);
            }

            // Serialize and save configuration
            var json = JsonSerializer.Serialize(configuration, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            await File.WriteAllTextAsync(_settings.ConfigurationFilePath, json);

            lock (_configLock)
            {
                var oldConfiguration = _currentConfiguration;
                _currentConfiguration = configuration;
                
                // Raise configuration changed event
                ConfigurationChanged?.Invoke(this, new ConfigurationChangedEventArgs
                {
                    OldConfiguration = oldConfiguration,
                    NewConfiguration = configuration,
                    ChangeReason = "Manual save via tray application"
                });
            }

            _logger.LogInformation("Configuration saved successfully to {FilePath}", _settings.ConfigurationFilePath);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save configuration to {FilePath}", _settings.ConfigurationFilePath);
            return false;
        }
    }

    public async Task<ConfigurationValidationResult> ValidateConfigurationAsync(MiddlewareConfiguration configuration)
    {
        var result = new ConfigurationValidationResult();

        await Task.Run(() =>
        {
            try
            {
                // Use the core validation utility
                var coreValidation = ConfigurationValidator.Validate(configuration);
                
                result.IsValid = coreValidation.IsValid;
                result.Errors.AddRange(coreValidation.GetErrorMessages());
                result.Warnings.AddRange(coreValidation.GetWarningMessages());

                // Additional tray-specific validations
                ValidateDeviceModel(configuration, result);
                ValidateConnectionSettings(configuration, result);
                ValidateApiSettings(configuration, result);
                ValidateFilePermissions(configuration, result);

                _logger.LogDebug("Configuration validation completed: {IsValid}, {ErrorCount} errors, {WarningCount} warnings",
                    result.IsValid, result.Errors.Count, result.Warnings.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during configuration validation");
                result.Errors.Add($"Validation error: {ex.Message}");
                result.IsValid = false;
            }
        });

        return result;
    }

    public async Task<DeviceConnectionTestResult> TestDeviceConnectionAsync(MiddlewareConfiguration configuration)
    {
        var result = new DeviceConnectionTestResult();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            _logger.LogDebug("Testing device connection for {DeviceModel}", configuration.DeviceModel);

            if (configuration.Connection.Mode.Equals(ConnectionModes.Serial, StringComparison.OrdinalIgnoreCase))
            {
                result = await TestSerialConnectionAsync(configuration.Connection.Serial!);
            }
            else if (configuration.Connection.Mode.Equals(ConnectionModes.Tcp, StringComparison.OrdinalIgnoreCase))
            {
                result = await TestTcpConnectionAsync(configuration.Connection.Tcp!);
            }
            else
            {
                result.Message = $"Unsupported connection mode: {configuration.Connection.Mode}";
            }

            result.ResponseTime = stopwatch.Elapsed;
            result.Details["DeviceModel"] = configuration.DeviceModel;
            result.Details["ConnectionMode"] = configuration.Connection.Mode;

            _logger.LogInformation("Device connection test completed: {IsSuccessful} in {ResponseTime}ms",
                result.IsSuccessful, result.ResponseTime.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing device connection");
            result.IsSuccessful = false;
            result.Message = $"Connection test failed: {ex.Message}";
            result.ResponseTime = stopwatch.Elapsed;
        }

        return result;
    }

    public async Task<ApiConnectionTestResult> TestApiConnectionAsync(MiddlewareConfiguration configuration)
    {
        var result = new ApiConnectionTestResult();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            _logger.LogDebug("Testing API connection to {BaseUrl}", configuration.Api.BaseUrl);

            using var httpClient = _httpClientFactory.CreateClient();
            httpClient.BaseAddress = new Uri(configuration.Api.BaseUrl);
            httpClient.DefaultRequestHeaders.Authorization = 
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", configuration.Api.ApiKey);
            httpClient.Timeout = TimeSpan.FromMilliseconds(configuration.Api.TimeoutMs);

            var response = await httpClient.GetAsync("health");
            result.StatusCode = (int)response.StatusCode;
            result.IsSuccessful = response.IsSuccessStatusCode;
            result.IsAuthenticated = response.StatusCode != System.Net.HttpStatusCode.Unauthorized;

            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                if (!string.IsNullOrEmpty(content))
                {
                    try
                    {
                        var healthData = JsonSerializer.Deserialize<Dictionary<string, object>>(content);
                        if (healthData?.TryGetValue("version", out var versionObj) == true)
                        {
                            result.Version = versionObj.ToString();
                        }
                    }
                    catch (JsonException)
                    {
                        // Ignore JSON parsing errors
                    }
                }
                result.Message = "API connection successful";
            }
            else
            {
                result.Message = $"API returned {response.StatusCode}: {response.ReasonPhrase}";
            }

            result.ResponseTime = stopwatch.Elapsed;

            _logger.LogInformation("API connection test completed: {IsSuccessful} ({StatusCode}) in {ResponseTime}ms",
                result.IsSuccessful, result.StatusCode, result.ResponseTime.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing API connection");
            result.IsSuccessful = false;
            result.Message = $"API test failed: {ex.Message}";
            result.ResponseTime = stopwatch.Elapsed;
        }

        return result;
    }

    public async Task<string[]> GetAvailableComPortsAsync()
    {
        return await Task.Run(() =>
        {
            try
            {
                return SerialPort.GetPortNames();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to get available COM ports");
                return Array.Empty<string>();
            }
        });
    }

    public string[] GetSupportedDeviceModels()
    {
        return DeviceModels.All.ToArray();
    }

    public MiddlewareConfiguration CreateDefaultConfiguration()
    {
        return new MiddlewareConfiguration
        {
            DeviceModel = DeviceModels.Maglumi600,
            Connection = new ConnectionConfiguration
            {
                Mode = ConnectionModes.Serial,
                Serial = new SerialConfiguration
                {
                    Port = "COM3",
                    Baud = 9600,
                    Parity = "None",
                    DataBits = 8,
                    StopBits = 1,
                    ReadTimeoutMs = 5000,
                    WriteTimeoutMs = 5000
                }
            },
            Protocol = new ProtocolConfiguration
            {
                Type = "ASTM",
                Framing = new FramingConfiguration
                {
                    STX = 2,
                    ETX = 3,
                    EOT = 4,
                    ACK = 6,
                    NAK = 21,
                    LF = 10,
                    CR = 13
                },
                Checksum = "LRC",
                MaxMessageSizeBytes = 65536,
                MessageTimeoutMs = 30000
            },
            Api = new ApiConfiguration
            {
                BaseUrl = "https://api.biomedix.example.com",
                ApiKey = "bmx_your_api_key_here",
                IdempotencyHeader = "Idempotency-Key",
                TimeoutMs = 30000,
                MaxRetries = 3,
                InitialRetryDelayMs = 1000,
                MaxRetryDelayMs = 30000,
                CircuitBreakerThreshold = 5,
                CircuitBreakerTimeoutMs = 60000
            },
            MappingFile = @"C:\ProgramData\Biomedix\middleware\testcode-map.json",
            Logs = new LogConfiguration
            {
                Level = "Information",
                RetentionDays = 14,
                MaxFileSizeMB = 100,
                FilePathTemplate = @"C:\ProgramData\Biomedix\middleware\logs\middleware-.log",
                IncludeSensitiveData = false
            }
        };
    }

    private async Task<DeviceConnectionTestResult> TestSerialConnectionAsync(SerialConfiguration serialConfig)
    {
        var result = new DeviceConnectionTestResult();

        try
        {
            // Check if port exists
            var availablePorts = await GetAvailableComPortsAsync();
            if (!availablePorts.Contains(serialConfig.Port, StringComparer.OrdinalIgnoreCase))
            {
                result.Message = $"COM port {serialConfig.Port} is not available";
                return result;
            }

            // Try to open and immediately close the port
            using var serialPort = new SerialPort
            {
                PortName = serialConfig.Port,
                BaudRate = serialConfig.Baud,
                Parity = Enum.Parse<Parity>(serialConfig.Parity),
                DataBits = serialConfig.DataBits,
                StopBits = Enum.Parse<StopBits>(serialConfig.StopBits.ToString()),
                ReadTimeout = 1000,
                WriteTimeout = 1000
            };

            serialPort.Open();
            await Task.Delay(100); // Brief test
            serialPort.Close();

            result.IsSuccessful = true;
            result.Message = $"Serial port {serialConfig.Port} opened successfully";
            result.Details["BaudRate"] = serialConfig.Baud;
            result.Details["Parity"] = serialConfig.Parity;
        }
        catch (Exception ex)
        {
            result.Message = $"Serial port test failed: {ex.Message}";
        }

        return result;
    }

    private async Task<DeviceConnectionTestResult> TestTcpConnectionAsync(TcpConfiguration tcpConfig)
    {
        var result = new DeviceConnectionTestResult();

        try
        {
            // Test network connectivity
            using var ping = new Ping();
            var pingReply = await ping.SendPingAsync(tcpConfig.Host, 5000);
            
            if (pingReply.Status != IPStatus.Success)
            {
                result.Message = $"Cannot ping host {tcpConfig.Host}: {pingReply.Status}";
                return result;
            }

            // Test TCP port connectivity
            using var tcpClient = new System.Net.Sockets.TcpClient();
            await tcpClient.ConnectAsync(tcpConfig.Host, tcpConfig.Port);
            
            result.IsSuccessful = true;
            result.Message = $"TCP connection to {tcpConfig.Host}:{tcpConfig.Port} successful";
            result.Details["Host"] = tcpConfig.Host;
            result.Details["Port"] = tcpConfig.Port;
            result.Details["PingTime"] = pingReply.RoundtripTime;
        }
        catch (Exception ex)
        {
            result.Message = $"TCP connection test failed: {ex.Message}";
        }

        return result;
    }

    private void ValidateDeviceModel(MiddlewareConfiguration config, ConfigurationValidationResult result)
    {
        if (!DeviceModels.IsSupported(config.DeviceModel))
        {
            result.Errors.Add($"Unsupported device model: {config.DeviceModel}");
        }
    }

    private void ValidateConnectionSettings(MiddlewareConfiguration config, ConfigurationValidationResult result)
    {
        if (config.Connection.Mode.Equals(ConnectionModes.Serial, StringComparison.OrdinalIgnoreCase))
        {
            if (config.Connection.Serial == null)
            {
                result.Errors.Add("Serial configuration is required for serial connection mode");
            }
        }
        else if (config.Connection.Mode.Equals(ConnectionModes.Tcp, StringComparison.OrdinalIgnoreCase))
        {
            if (config.Connection.Tcp == null)
            {
                result.Errors.Add("TCP configuration is required for TCP connection mode");
            }
        }
    }

    private void ValidateApiSettings(MiddlewareConfiguration config, ConfigurationValidationResult result)
    {
        if (!Uri.TryCreate(config.Api.BaseUrl, UriKind.Absolute, out _))
        {
            result.Errors.Add("Invalid API base URL format");
        }

        if (string.IsNullOrWhiteSpace(config.Api.ApiKey))
        {
            result.Errors.Add("API key is required");
        }
        else if (!config.Api.ApiKey.StartsWith("bmx_"))
        {
            result.Warnings.Add("API key should start with 'bmx_' prefix");
        }
    }

    private void ValidateFilePermissions(MiddlewareConfiguration config, ConfigurationValidationResult result)
    {
        // Check mapping file
        if (!string.IsNullOrEmpty(config.MappingFile))
        {
            var mappingDir = Path.GetDirectoryName(config.MappingFile);
            if (!string.IsNullOrEmpty(mappingDir) && !Directory.Exists(mappingDir))
            {
                result.Warnings.Add($"Mapping file directory does not exist: {mappingDir}");
            }
        }

        // Check logs directory
        if (config.Logs?.FilePathTemplate != null)
        {
            var logsDir = Path.GetDirectoryName(config.Logs.FilePathTemplate);
            if (!string.IsNullOrEmpty(logsDir) && !Directory.Exists(logsDir))
            {
                result.Warnings.Add($"Logs directory does not exist: {logsDir}");
            }
        }
    }

    private async void OnConfigurationFileChanged(object sender, FileSystemEventArgs e)
    {
        try
        {
            // Debounce file system events
            await Task.Delay(500);
            
            var newConfiguration = await LoadConfigurationAsync();
            if (newConfiguration != null)
            {
                _logger.LogInformation("Configuration file changed and reloaded");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling configuration file change");
        }
    }

    public void Dispose()
    {
        _configWatcher?.Dispose();
    }
}