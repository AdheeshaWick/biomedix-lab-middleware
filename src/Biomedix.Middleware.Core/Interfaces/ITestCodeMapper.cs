namespace Biomedix.Middleware.Core.Interfaces;

/// <summary>
/// Interface for mapping vendor-specific test codes to Biomedix canonical codes
/// </summary>
public interface ITestCodeMapper
{
    /// <summary>
    /// Map a vendor test code to Biomedix canonical code
    /// </summary>
    /// <param name="deviceModel">Device model name</param>
    /// <param name="vendorCode">Vendor-specific test code</param>
    /// <returns>Mapped test code information</returns>
    TestCodeMapping MapTestCode(string deviceModel, string vendorCode);

    /// <summary>
    /// Load mapping configuration from file
    /// </summary>
    /// <param name="mappingFilePath">Path to mapping configuration file</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task LoadMappingsAsync(string mappingFilePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reload mappings from file
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    Task ReloadMappingsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Get all mappings for a specific device
    /// </summary>
    /// <param name="deviceModel">Device model name</param>
    /// <returns>Collection of test code mappings</returns>
    IEnumerable<TestCodeMapping> GetMappingsForDevice(string deviceModel);

    /// <summary>
    /// Add or update a test code mapping
    /// </summary>
    /// <param name="deviceModel">Device model name</param>
    /// <param name="mapping">Mapping to add or update</param>
    void AddOrUpdateMapping(string deviceModel, TestCodeMapping mapping);

    /// <summary>
    /// Save current mappings to file
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    Task SaveMappingsAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Test code mapping information
/// </summary>
public class TestCodeMapping
{
    /// <summary>
    /// Vendor-specific test code
    /// </summary>
    public required string VendorCode { get; init; }

    /// <summary>
    /// Biomedix canonical test code
    /// </summary>
    public required string BiomedixCode { get; init; }

    /// <summary>
    /// Standard test name
    /// </summary>
    public required string TestName { get; init; }

    /// <summary>
    /// Whether mapping was found (false for pass-through)
    /// </summary>
    public bool IsMapped { get; init; } = true;

    /// <summary>
    /// Test category (e.g., "Chemistry", "Immunology", "Hematology")
    /// </summary>
    public string? Category { get; init; }

    /// <summary>
    /// Standard units of measurement
    /// </summary>
    public string? StandardUnits { get; init; }

    /// <summary>
    /// Reference range information
    /// </summary>
    public string? ReferenceRange { get; init; }

    /// <summary>
    /// Critical value thresholds
    /// </summary>
    public CriticalValueThresholds? CriticalValues { get; init; }

    /// <summary>
    /// Additional mapping metadata
    /// </summary>
    public Dictionary<string, object>? Metadata { get; init; }

    /// <summary>
    /// When mapping was last updated
    /// </summary>
    public DateTime LastUpdated { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Whether mapping is active
    /// </summary>
    public bool IsActive { get; init; } = true;
}

/// <summary>
/// Critical value thresholds for a test
/// </summary>
public class CriticalValueThresholds
{
    /// <summary>
    /// Critical low threshold
    /// </summary>
    public double? CriticalLow { get; init; }

    /// <summary>
    /// Critical high threshold
    /// </summary>
    public double? CriticalHigh { get; init; }

    /// <summary>
    /// Panic low threshold
    /// </summary>
    public double? PanicLow { get; init; }

    /// <summary>
    /// Panic high threshold
    /// </summary>
    public double? PanicHigh { get; init; }

    /// <summary>
    /// Delta check percentage for consecutive results
    /// </summary>
    public double? DeltaCheckPercent { get; init; }
}

/// <summary>
/// Device-specific test code mappings configuration
/// </summary>
public class DeviceTestCodeMappings
{
    /// <summary>
    /// Device model name
    /// </summary>
    public required string DeviceModel { get; init; }

    /// <summary>
    /// Manufacturer name
    /// </summary>
    public string? Manufacturer { get; init; }

    /// <summary>
    /// Mapping version
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    /// When mappings were last updated
    /// </summary>
    public DateTime LastUpdated { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Collection of test code mappings
    /// </summary>
    public required List<TestCodeMapping> Mappings { get; init; } = new();

    /// <summary>
    /// Default pass-through behavior when no mapping found
    /// </summary>
    public bool AllowPassThrough { get; init; } = true;

    /// <summary>
    /// Default test category for unmapped codes
    /// </summary>
    public string? DefaultCategory { get; init; }
}

/// <summary>
/// Complete test code mapping configuration file structure
/// </summary>
public class TestCodeMappingConfiguration
{
    /// <summary>
    /// Configuration version
    /// </summary>
    public string Version { get; init; } = "1.0";

    /// <summary>
    /// When configuration was created
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// When configuration was last modified
    /// </summary>
    public DateTime LastModified { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Device-specific mappings
    /// </summary>
    public required List<DeviceTestCodeMappings> Devices { get; init; } = new();

    /// <summary>
    /// Global configuration settings
    /// </summary>
    public Dictionary<string, object>? GlobalSettings { get; init; }
}