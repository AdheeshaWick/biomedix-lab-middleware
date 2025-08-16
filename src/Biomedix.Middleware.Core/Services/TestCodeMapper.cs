using System.Text.Json;
using Biomedix.Middleware.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Core.Services;

/// <summary>
/// Implementation of test code mapper that loads mappings from JSON file
/// </summary>
public class TestCodeMapper : ITestCodeMapper
{
    private readonly ILogger<TestCodeMapper> _logger;
    private readonly object _lock = new();
    private string? _mappingFilePath;
    private TestCodeMappingConfiguration? _mappingConfiguration;
    private DateTime _lastLoadTime = DateTime.MinValue;

    public TestCodeMapper(ILogger<TestCodeMapper> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public TestCodeMapping MapTestCode(string deviceModel, string vendorCode)
    {
        if (string.IsNullOrWhiteSpace(deviceModel))
            throw new ArgumentException("Device model cannot be null or empty", nameof(deviceModel));

        if (string.IsNullOrWhiteSpace(vendorCode))
            throw new ArgumentException("Vendor code cannot be null or empty", nameof(vendorCode));

        lock (_lock)
        {
            // Ensure mappings are loaded
            if (_mappingConfiguration == null)
            {
                _logger.LogWarning("Test code mappings not loaded, using pass-through mapping");
                return CreatePassThroughMapping(vendorCode);
            }

            // Find device-specific mappings
            var deviceMappings = _mappingConfiguration.Devices
                .FirstOrDefault(d => d.DeviceModel.Equals(deviceModel, StringComparison.OrdinalIgnoreCase));

            if (deviceMappings == null)
            {
                _logger.LogWarning("No mappings found for device model {DeviceModel}, using pass-through", deviceModel);
                return CreatePassThroughMapping(vendorCode);
            }

            // Find specific test code mapping
            var mapping = deviceMappings.Mappings
                .FirstOrDefault(m => m.VendorCode.Equals(vendorCode, StringComparison.OrdinalIgnoreCase) && m.IsActive);

            if (mapping == null)
            {
                if (deviceMappings.AllowPassThrough)
                {
                    _logger.LogDebug("No mapping found for {DeviceModel} test code {VendorCode}, using pass-through", deviceModel, vendorCode);
                    return CreatePassThroughMapping(vendorCode, deviceMappings.DefaultCategory);
                }
                else
                {
                    _logger.LogWarning("No mapping found for {DeviceModel} test code {VendorCode} and pass-through is disabled", deviceModel, vendorCode);
                    return CreateUnmappedResult(vendorCode);
                }
            }

            _logger.LogDebug("Mapped {DeviceModel} code {VendorCode} to {BiomedixCode}", deviceModel, vendorCode, mapping.BiomedixCode);
            return mapping;
        }
    }

    public async Task LoadMappingsAsync(string mappingFilePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mappingFilePath))
            throw new ArgumentException("Mapping file path cannot be null or empty", nameof(mappingFilePath));

        if (!File.Exists(mappingFilePath))
            throw new FileNotFoundException($"Mapping file not found: {mappingFilePath}");

        try
        {
            _logger.LogInformation("Loading test code mappings from {FilePath}", mappingFilePath);

            var jsonContent = await File.ReadAllTextAsync(mappingFilePath, cancellationToken);
            var configuration = JsonSerializer.Deserialize<TestCodeMappingConfiguration>(jsonContent, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip
            });

            if (configuration == null)
                throw new InvalidOperationException("Failed to deserialize mapping configuration");

            lock (_lock)
            {
                _mappingFilePath = mappingFilePath;
                _mappingConfiguration = configuration;
                _lastLoadTime = DateTime.UtcNow;
            }

            var totalMappings = configuration.Devices.Sum(d => d.Mappings.Count);
            _logger.LogInformation("Loaded {DeviceCount} device configurations with {MappingCount} total test code mappings",
                configuration.Devices.Count, totalMappings);

            // Log device-specific counts
            foreach (var device in configuration.Devices)
            {
                _logger.LogDebug("Device {DeviceModel}: {MappingCount} mappings loaded",
                    device.DeviceModel, device.Mappings.Count(m => m.IsActive));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load test code mappings from {FilePath}", mappingFilePath);
            throw;
        }
    }

    public async Task ReloadMappingsAsync(CancellationToken cancellationToken = default)
    {
        string? filePath;
        lock (_lock)
        {
            filePath = _mappingFilePath;
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            _logger.LogWarning("Cannot reload mappings: no file path set");
            return;
        }

        await LoadMappingsAsync(filePath, cancellationToken);
    }

    public IEnumerable<TestCodeMapping> GetMappingsForDevice(string deviceModel)
    {
        if (string.IsNullOrWhiteSpace(deviceModel))
            throw new ArgumentException("Device model cannot be null or empty", nameof(deviceModel));

        lock (_lock)
        {
            if (_mappingConfiguration == null)
                return Enumerable.Empty<TestCodeMapping>();

            var deviceMappings = _mappingConfiguration.Devices
                .FirstOrDefault(d => d.DeviceModel.Equals(deviceModel, StringComparison.OrdinalIgnoreCase));

            return deviceMappings?.Mappings.Where(m => m.IsActive).ToList() ?? Enumerable.Empty<TestCodeMapping>();
        }
    }

    public void AddOrUpdateMapping(string deviceModel, TestCodeMapping mapping)
    {
        if (string.IsNullOrWhiteSpace(deviceModel))
            throw new ArgumentException("Device model cannot be null or empty", nameof(deviceModel));

        if (mapping == null)
            throw new ArgumentNullException(nameof(mapping));

        lock (_lock)
        {
            _mappingConfiguration ??= new TestCodeMappingConfiguration
            {
                Devices = new List<DeviceTestCodeMappings>()
            };

            var deviceMappings = _mappingConfiguration.Devices
                .FirstOrDefault(d => d.DeviceModel.Equals(deviceModel, StringComparison.OrdinalIgnoreCase));

            if (deviceMappings == null)
            {
                deviceMappings = new DeviceTestCodeMappings
                {
                    DeviceModel = deviceModel,
                    Mappings = new List<TestCodeMapping>()
                };
                _mappingConfiguration.Devices.Add(deviceMappings);
            }

            // Remove existing mapping with same vendor code
            var existingIndex = deviceMappings.Mappings
                .FindIndex(m => m.VendorCode.Equals(mapping.VendorCode, StringComparison.OrdinalIgnoreCase));

            if (existingIndex >= 0)
            {
                deviceMappings.Mappings[existingIndex] = mapping;
                _logger.LogDebug("Updated mapping for {DeviceModel} vendor code {VendorCode}", deviceModel, mapping.VendorCode);
            }
            else
            {
                deviceMappings.Mappings.Add(mapping);
                _logger.LogDebug("Added new mapping for {DeviceModel} vendor code {VendorCode}", deviceModel, mapping.VendorCode);
            }

            deviceMappings.LastUpdated = DateTime.UtcNow;
            _mappingConfiguration.LastModified = DateTime.UtcNow;
        }
    }

    public async Task SaveMappingsAsync(CancellationToken cancellationToken = default)
    {
        string? filePath;
        TestCodeMappingConfiguration? configuration;

        lock (_lock)
        {
            filePath = _mappingFilePath;
            configuration = _mappingConfiguration;
        }

        if (string.IsNullOrWhiteSpace(filePath))
            throw new InvalidOperationException("Cannot save mappings: no file path set");

        if (configuration == null)
            throw new InvalidOperationException("Cannot save mappings: no configuration loaded");

        try
        {
            _logger.LogInformation("Saving test code mappings to {FilePath}", filePath);

            var jsonContent = JsonSerializer.Serialize(configuration, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            // Create backup of existing file
            if (File.Exists(filePath))
            {
                var backupPath = $"{filePath}.backup.{DateTime.UtcNow:yyyyMMddHHmmss}";
                File.Copy(filePath, backupPath);
                _logger.LogDebug("Created backup at {BackupPath}", backupPath);
            }

            await File.WriteAllTextAsync(filePath, jsonContent, cancellationToken);
            
            lock (_lock)
            {
                _lastLoadTime = DateTime.UtcNow;
            }

            _logger.LogInformation("Successfully saved test code mappings");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save test code mappings to {FilePath}", filePath);
            throw;
        }
    }

    private static TestCodeMapping CreatePassThroughMapping(string vendorCode, string? category = null)
    {
        return new TestCodeMapping
        {
            VendorCode = vendorCode,
            BiomedixCode = vendorCode, // Pass through as-is
            TestName = vendorCode,
            IsMapped = false,
            Category = category ?? "Unknown",
            LastUpdated = DateTime.UtcNow,
            IsActive = true
        };
    }

    private static TestCodeMapping CreateUnmappedResult(string vendorCode)
    {
        return new TestCodeMapping
        {
            VendorCode = vendorCode,
            BiomedixCode = $"UNMAPPED_{vendorCode}",
            TestName = $"Unmapped Test: {vendorCode}",
            IsMapped = false,
            Category = "Unmapped",
            LastUpdated = DateTime.UtcNow,
            IsActive = false
        };
    }

    /// <summary>
    /// Get mapping statistics
    /// </summary>
    /// <returns>Mapping statistics</returns>
    public Dictionary<string, object> GetMappingStatistics()
    {
        lock (_lock)
        {
            if (_mappingConfiguration == null)
            {
                return new Dictionary<string, object>
                {
                    ["IsLoaded"] = false,
                    ["LastLoadTime"] = null,
                    ["DeviceCount"] = 0,
                    ["TotalMappings"] = 0
                };
            }

            var totalMappings = _mappingConfiguration.Devices.Sum(d => d.Mappings.Count);
            var activeMappings = _mappingConfiguration.Devices.Sum(d => d.Mappings.Count(m => m.IsActive));

            return new Dictionary<string, object>
            {
                ["IsLoaded"] = true,
                ["LastLoadTime"] = _lastLoadTime,
                ["FilePath"] = _mappingFilePath,
                ["ConfigurationVersion"] = _mappingConfiguration.Version,
                ["DeviceCount"] = _mappingConfiguration.Devices.Count,
                ["TotalMappings"] = totalMappings,
                ["ActiveMappings"] = activeMappings,
                ["InactiveMappings"] = totalMappings - activeMappings,
                ["DeviceDetails"] = _mappingConfiguration.Devices.Select(d => new
                {
                    d.DeviceModel,
                    d.Manufacturer,
                    TotalMappings = d.Mappings.Count,
                    ActiveMappings = d.Mappings.Count(m => m.IsActive),
                    d.LastUpdated
                }).ToList()
            };
        }
    }

    /// <summary>
    /// Validate mapping configuration
    /// </summary>
    /// <returns>Validation results</returns>
    public List<string> ValidateMappings()
    {
        var issues = new List<string>();

        lock (_lock)
        {
            if (_mappingConfiguration == null)
            {
                issues.Add("No mapping configuration loaded");
                return issues;
            }

            foreach (var device in _mappingConfiguration.Devices)
            {
                // Check for duplicate vendor codes
                var duplicates = device.Mappings
                    .Where(m => m.IsActive)
                    .GroupBy(m => m.VendorCode.ToUpperInvariant())
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key);

                foreach (var duplicate in duplicates)
                {
                    issues.Add($"Device {device.DeviceModel}: Duplicate vendor code '{duplicate}'");
                }

                // Check for missing required fields
                foreach (var mapping in device.Mappings.Where(m => m.IsActive))
                {
                    if (string.IsNullOrWhiteSpace(mapping.VendorCode))
                        issues.Add($"Device {device.DeviceModel}: Mapping missing vendor code");

                    if (string.IsNullOrWhiteSpace(mapping.BiomedixCode))
                        issues.Add($"Device {device.DeviceModel}: Mapping '{mapping.VendorCode}' missing Biomedix code");

                    if (string.IsNullOrWhiteSpace(mapping.TestName))
                        issues.Add($"Device {device.DeviceModel}: Mapping '{mapping.VendorCode}' missing test name");
                }
            }
        }

        return issues;
    }
}