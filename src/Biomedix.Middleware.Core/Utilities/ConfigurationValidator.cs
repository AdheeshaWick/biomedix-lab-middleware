using System.ComponentModel.DataAnnotations;
using System.IO.Ports;
using System.Net;
using Biomedix.Middleware.Core.Constants;
using Biomedix.Middleware.Core.Models.Configuration;

namespace Biomedix.Middleware.Core.Utilities;

/// <summary>
/// Utility for validating middleware configuration
/// </summary>
public static class ConfigurationValidator
{
    /// <summary>
    /// Validate a complete middleware configuration
    /// </summary>
    /// <param name="configuration">Configuration to validate</param>
    /// <returns>Validation results</returns>
    public static ConfigurationValidationResult Validate(MiddlewareConfiguration configuration)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(configuration);

        // Basic model validation
        var isValid = Validator.TryValidateObject(configuration, context, results, validateAllProperties: true);

        // Custom validation rules
        var customResults = ValidateCustomRules(configuration);
        results.AddRange(customResults);

        return new ConfigurationValidationResult
        {
            IsValid = isValid && !customResults.Any(),
            ValidationResults = results,
            Errors = results.Where(r => r != ValidationResult.Success).ToList(),
            Warnings = new List<string>() // Can be populated with non-critical issues
        };
    }

    /// <summary>
    /// Validate device model configuration
    /// </summary>
    /// <param name="deviceModel">Device model to validate</param>
    /// <returns>Validation errors</returns>
    public static IEnumerable<ValidationResult> ValidateDeviceModel(string deviceModel)
    {
        if (string.IsNullOrWhiteSpace(deviceModel))
        {
            yield return new ValidationResult("Device model is required", new[] { nameof(deviceModel) });
            yield break;
        }

        if (!DeviceModels.IsSupported(deviceModel))
        {
            yield return new ValidationResult(
                $"Unsupported device model '{deviceModel}'. Supported models: {string.Join(", ", DeviceModels.All)}",
                new[] { nameof(deviceModel) });
        }
    }

    /// <summary>
    /// Validate connection configuration
    /// </summary>
    /// <param name="connection">Connection configuration to validate</param>
    /// <returns>Validation errors</returns>
    public static IEnumerable<ValidationResult> ValidateConnection(ConnectionConfiguration connection)
    {
        if (connection == null)
        {
            yield return new ValidationResult("Connection configuration is required");
            yield break;
        }

        if (!ConnectionModes.IsSupported(connection.Mode))
        {
            yield return new ValidationResult(
                $"Unsupported connection mode '{connection.Mode}'. Supported modes: {string.Join(", ", ConnectionModes.All)}",
                new[] { nameof(connection.Mode) });
            yield break;
        }

        if (connection.Mode.Equals(ConnectionModes.Serial, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var error in ValidateSerialConfiguration(connection.Serial))
                yield return error;
        }
        else if (connection.Mode.Equals(ConnectionModes.Tcp, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var error in ValidateTcpConfiguration(connection.Tcp))
                yield return error;
        }
    }

    /// <summary>
    /// Validate serial configuration
    /// </summary>
    /// <param name="serial">Serial configuration to validate</param>
    /// <returns>Validation errors</returns>
    public static IEnumerable<ValidationResult> ValidateSerialConfiguration(SerialConfiguration? serial)
    {
        if (serial == null)
        {
            yield return new ValidationResult("Serial configuration is required when using Serial connection mode");
            yield break;
        }

        // Validate COM port
        if (string.IsNullOrWhiteSpace(serial.Port))
        {
            yield return new ValidationResult("COM port is required", new[] { nameof(serial.Port) });
        }
        else if (!serial.Port.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult("COM port must be in format 'COMx' (e.g., COM1, COM3)", new[] { nameof(serial.Port) });
        }

        // Validate parity
        if (!Enum.TryParse<Parity>(serial.Parity, true, out _))
        {
            var validParities = Enum.GetNames<Parity>();
            yield return new ValidationResult(
                $"Invalid parity '{serial.Parity}'. Valid values: {string.Join(", ", validParities)}",
                new[] { nameof(serial.Parity) });
        }

        // Validate baud rate
        var validBaudRates = new[] { 300, 600, 1200, 2400, 4800, 9600, 14400, 19200, 28800, 38400, 57600, 115200 };
        if (!validBaudRates.Contains(serial.Baud))
        {
            yield return new ValidationResult(
                $"Invalid baud rate {serial.Baud}. Common values: {string.Join(", ", validBaudRates)}",
                new[] { nameof(serial.Baud) });
        }
    }

    /// <summary>
    /// Validate TCP configuration
    /// </summary>
    /// <param name="tcp">TCP configuration to validate</param>
    /// <returns>Validation errors</returns>
    public static IEnumerable<ValidationResult> ValidateTcpConfiguration(TcpConfiguration? tcp)
    {
        if (tcp == null)
        {
            yield return new ValidationResult("TCP configuration is required when using TCP connection mode");
            yield break;
        }

        // Validate host
        if (string.IsNullOrWhiteSpace(tcp.Host))
        {
            yield return new ValidationResult("TCP host is required", new[] { nameof(tcp.Host) });
        }
        else
        {
            // Try to parse as IP address or validate as hostname
            if (!IPAddress.TryParse(tcp.Host, out _) && !IsValidHostname(tcp.Host))
            {
                yield return new ValidationResult(
                    "TCP host must be a valid IP address or hostname",
                    new[] { nameof(tcp.Host) });
            }
        }
    }

    /// <summary>
    /// Validate protocol configuration
    /// </summary>
    /// <param name="protocol">Protocol configuration to validate</param>
    /// <returns>Validation errors</returns>
    public static IEnumerable<ValidationResult> ValidateProtocol(ProtocolConfiguration protocol)
    {
        if (protocol == null)
        {
            yield return new ValidationResult("Protocol configuration is required");
            yield break;
        }

        if (!ProtocolTypes.IsSupported(protocol.Type))
        {
            yield return new ValidationResult(
                $"Unsupported protocol type '{protocol.Type}'. Supported types: {string.Join(", ", ProtocolTypes.All)}",
                new[] { nameof(protocol.Type) });
        }

        if (!ChecksumTypes.IsSupported(protocol.Checksum))
        {
            yield return new ValidationResult(
                $"Unsupported checksum type '{protocol.Checksum}'. Supported types: {string.Join(", ", ChecksumTypes.All)}",
                new[] { nameof(protocol.Checksum) });
        }
    }

    /// <summary>
    /// Validate API configuration
    /// </summary>
    /// <param name="api">API configuration to validate</param>
    /// <returns>Validation errors</returns>
    public static IEnumerable<ValidationResult> ValidateApi(ApiConfiguration api)
    {
        if (api == null)
        {
            yield return new ValidationResult("API configuration is required");
            yield break;
        }

        // Validate base URL
        if (!Uri.TryCreate(api.BaseUrl, UriKind.Absolute, out var uri) || 
            (uri.Scheme != "https" && uri.Scheme != "http"))
        {
            yield return new ValidationResult(
                "API base URL must be a valid HTTP or HTTPS URL",
                new[] { nameof(api.BaseUrl) });
        }

        // Recommend HTTPS for production
        if (uri?.Scheme == "http")
        {
            yield return new ValidationResult(
                "Consider using HTTPS for production environments",
                new[] { nameof(api.BaseUrl) });
        }

        // Validate API key
        if (string.IsNullOrWhiteSpace(api.ApiKey))
        {
            yield return new ValidationResult("API key is required", new[] { nameof(api.ApiKey) });
        }
        else if (api.ApiKey.Length < 16)
        {
            yield return new ValidationResult(
                "API key should be at least 16 characters long",
                new[] { nameof(api.ApiKey) });
        }
    }

    /// <summary>
    /// Test if a COM port is available
    /// </summary>
    /// <param name="portName">COM port name</param>
    /// <returns>True if available</returns>
    public static bool IsComPortAvailable(string portName)
    {
        try
        {
            var availablePorts = SerialPort.GetPortNames();
            return availablePorts.Contains(portName, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Get all available COM ports
    /// </summary>
    /// <returns>Array of available COM port names</returns>
    public static string[] GetAvailableComPorts()
    {
        try
        {
            return SerialPort.GetPortNames();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<ValidationResult> ValidateCustomRules(MiddlewareConfiguration configuration)
    {
        // Validate device model
        foreach (var error in ValidateDeviceModel(configuration.DeviceModel))
            yield return error;

        // Validate connection
        foreach (var error in ValidateConnection(configuration.Connection))
            yield return error;

        // Validate protocol
        foreach (var error in ValidateProtocol(configuration.Protocol))
            yield return error;

        // Validate API
        foreach (var error in ValidateApi(configuration.Api))
            yield return error;

        // Validate mapping file path
        if (!string.IsNullOrWhiteSpace(configuration.MappingFile) && !File.Exists(configuration.MappingFile))
        {
            yield return new ValidationResult(
                $"Mapping file not found: {configuration.MappingFile}",
                new[] { nameof(configuration.MappingFile) });
        }

        // Cross-validation: Check protocol compatibility with device
        var expectedProtocol = DeviceModels.GetDefaultProtocol(configuration.DeviceModel);
        if (!configuration.Protocol.Type.Equals(expectedProtocol, StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                $"Device model '{configuration.DeviceModel}' typically uses {expectedProtocol} protocol, but {configuration.Protocol.Type} is configured. This may cause communication issues.",
                new[] { nameof(configuration.Protocol.Type) });
        }
    }

    private static bool IsValidHostname(string hostname)
    {
        if (string.IsNullOrWhiteSpace(hostname) || hostname.Length > 253)
            return false;

        // Basic hostname validation (simplified)
        return hostname.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-') &&
               !hostname.StartsWith('-') && !hostname.EndsWith('-') &&
               !hostname.StartsWith('.') && !hostname.EndsWith('.');
    }
}

/// <summary>
/// Configuration validation result
/// </summary>
public class ConfigurationValidationResult
{
    /// <summary>
    /// Whether configuration is valid
    /// </summary>
    public bool IsValid { get; init; }

    /// <summary>
    /// All validation results
    /// </summary>
    public required IList<ValidationResult> ValidationResults { get; init; }

    /// <summary>
    /// Validation errors
    /// </summary>
    public required IList<ValidationResult> Errors { get; init; }

    /// <summary>
    /// Validation warnings
    /// </summary>
    public required IList<string> Warnings { get; init; }

    /// <summary>
    /// Get formatted error messages
    /// </summary>
    /// <returns>Error messages as strings</returns>
    public IEnumerable<string> GetErrorMessages()
    {
        return Errors.Select(e => e.ErrorMessage ?? "Unknown validation error");
    }

    /// <summary>
    /// Get summary of validation results
    /// </summary>
    /// <returns>Validation summary</returns>
    public string GetSummary()
    {
        if (IsValid)
        {
            return Warnings.Any() 
                ? $"Configuration is valid with {Warnings.Count} warning(s)"
                : "Configuration is valid";
        }

        return $"Configuration has {Errors.Count} error(s)" +
               (Warnings.Any() ? $" and {Warnings.Count} warning(s)" : "");
    }
}