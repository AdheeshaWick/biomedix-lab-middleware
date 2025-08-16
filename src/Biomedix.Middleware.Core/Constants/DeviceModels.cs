namespace Biomedix.Middleware.Core.Constants;

/// <summary>
/// Supported device model constants
/// </summary>
public static class DeviceModels
{
    /// <summary>
    /// Snibe Maglumi 600 (Immunoassay/Hormones)
    /// </summary>
    public const string Maglumi600 = "Maglumi600";

    /// <summary>
    /// Snibe Biossays 240 Plus (Biochemistry)
    /// </summary>
    public const string Biossays240Plus = "Biossays240Plus";

    /// <summary>
    /// Genrui KT 6600 (Hematology)
    /// </summary>
    public const string GenruiKT6600 = "GenruiKT6600";

    /// <summary>
    /// Get all supported device models
    /// </summary>
    public static readonly string[] All = {
        Maglumi600,
        Biossays240Plus,
        GenruiKT6600
    };

    /// <summary>
    /// Get display names for device models
    /// </summary>
    public static readonly Dictionary<string, string> DisplayNames = new()
    {
        { Maglumi600, "Snibe Maglumi 600" },
        { Biossays240Plus, "Snibe Biossays 240 Plus" },
        { GenruiKT6600, "Genrui KT 6600" }
    };

    /// <summary>
    /// Get device categories
    /// </summary>
    public static readonly Dictionary<string, string> Categories = new()
    {
        { Maglumi600, "Immunoassay" },
        { Biossays240Plus, "Biochemistry" },
        { GenruiKT6600, "Hematology" }
    };

    /// <summary>
    /// Get default protocol types for devices
    /// </summary>
    public static readonly Dictionary<string, string> DefaultProtocols = new()
    {
        { Maglumi600, ProtocolTypes.ASTM },
        { Biossays240Plus, ProtocolTypes.ASTM },
        { GenruiKT6600, ProtocolTypes.HL7 }
    };

    /// <summary>
    /// Check if device model is supported
    /// </summary>
    /// <param name="deviceModel">Device model to check</param>
    /// <returns>True if supported</returns>
    public static bool IsSupported(string deviceModel)
    {
        return All.Contains(deviceModel, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Get display name for device model
    /// </summary>
    /// <param name="deviceModel">Device model</param>
    /// <returns>Display name or the original model if not found</returns>
    public static string GetDisplayName(string deviceModel)
    {
        return DisplayNames.GetValueOrDefault(deviceModel, deviceModel);
    }

    /// <summary>
    /// Get category for device model
    /// </summary>
    /// <param name="deviceModel">Device model</param>
    /// <returns>Category or "Unknown" if not found</returns>
    public static string GetCategory(string deviceModel)
    {
        return Categories.GetValueOrDefault(deviceModel, "Unknown");
    }

    /// <summary>
    /// Get default protocol for device model
    /// </summary>
    /// <param name="deviceModel">Device model</param>
    /// <returns>Default protocol type</returns>
    public static string GetDefaultProtocol(string deviceModel)
    {
        return DefaultProtocols.GetValueOrDefault(deviceModel, ProtocolTypes.ASTM);
    }
}

/// <summary>
/// Protocol type constants
/// </summary>
public static class ProtocolTypes
{
    /// <summary>
    /// ASTM protocol
    /// </summary>
    public const string ASTM = "ASTM";

    /// <summary>
    /// HL7 protocol
    /// </summary>
    public const string HL7 = "HL7";

    /// <summary>
    /// All supported protocol types
    /// </summary>
    public static readonly string[] All = { ASTM, HL7 };

    /// <summary>
    /// Check if protocol type is supported
    /// </summary>
    /// <param name="protocolType">Protocol type to check</param>
    /// <returns>True if supported</returns>
    public static bool IsSupported(string protocolType)
    {
        return All.Contains(protocolType, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Connection mode constants
/// </summary>
public static class ConnectionModes
{
    /// <summary>
    /// Serial (COM port) connection
    /// </summary>
    public const string Serial = "Serial";

    /// <summary>
    /// TCP/IP connection
    /// </summary>
    public const string Tcp = "Tcp";

    /// <summary>
    /// All supported connection modes
    /// </summary>
    public static readonly string[] All = { Serial, Tcp };

    /// <summary>
    /// Check if connection mode is supported
    /// </summary>
    /// <param name="mode">Connection mode to check</param>
    /// <returns>True if supported</returns>
    public static bool IsSupported(string mode)
    {
        return All.Contains(mode, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Checksum type constants
/// </summary>
public static class ChecksumTypes
{
    /// <summary>
    /// Longitudinal Redundancy Check (ASTM)
    /// </summary>
    public const string LRC = "LRC";

    /// <summary>
    /// Minimal Lower Layer Protocol (HL7)
    /// </summary>
    public const string MLLP = "MLLP";

    /// <summary>
    /// No checksum validation
    /// </summary>
    public const string None = "None";

    /// <summary>
    /// All supported checksum types
    /// </summary>
    public static readonly string[] All = { LRC, MLLP, None };

    /// <summary>
    /// Check if checksum type is supported
    /// </summary>
    /// <param name="checksumType">Checksum type to check</param>
    /// <returns>True if supported</returns>
    public static bool IsSupported(string checksumType)
    {
        return All.Contains(checksumType, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Standard test result flags
/// </summary>
public static class ResultFlags
{
    /// <summary>
    /// Normal result
    /// </summary>
    public const string Normal = "N";

    /// <summary>
    /// High result
    /// </summary>
    public const string High = "H";

    /// <summary>
    /// Low result
    /// </summary>
    public const string Low = "L";

    /// <summary>
    /// Critical result
    /// </summary>
    public const string Critical = "CRIT";

    /// <summary>
    /// Abnormal result (non-specific)
    /// </summary>
    public const string Abnormal = "A";

    /// <summary>
    /// Very high result
    /// </summary>
    public const string VeryHigh = "HH";

    /// <summary>
    /// Very low result
    /// </summary>
    public const string VeryLow = "LL";

    /// <summary>
    /// Panic value
    /// </summary>
    public const string Panic = "P";

    /// <summary>
    /// All standard result flags
    /// </summary>
    public static readonly string[] All = {
        Normal, High, Low, Critical, Abnormal, VeryHigh, VeryLow, Panic
    };
}