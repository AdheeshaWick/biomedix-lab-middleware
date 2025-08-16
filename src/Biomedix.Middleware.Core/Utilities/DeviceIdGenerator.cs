using System.Management;
using System.Security.Cryptography;
using System.Text;

namespace Biomedix.Middleware.Core.Utilities;

/// <summary>
/// Utility for generating unique device identifiers
/// </summary>
public static class DeviceIdGenerator
{
    /// <summary>
    /// Generate a unique device ID for the current PC and device model
    /// </summary>
    /// <param name="deviceModel">Device model name</param>
    /// <returns>Unique device identifier</returns>
    public static string GenerateDeviceId(string deviceModel)
    {
        try
        {
            var components = new List<string>();

            // Get machine name
            components.Add(Environment.MachineName);

            // Get processor ID
            var processorId = GetProcessorId();
            if (!string.IsNullOrEmpty(processorId))
            {
                components.Add(processorId);
            }

            // Get motherboard serial number
            var motherboardSerial = GetMotherboardSerial();
            if (!string.IsNullOrEmpty(motherboardSerial))
            {
                components.Add(motherboardSerial);
            }

            // Get BIOS serial number
            var biosSerial = GetBiosSerial();
            if (!string.IsNullOrEmpty(biosSerial))
            {
                components.Add(biosSerial);
            }

            // Combine components with device model
            var baseString = $"{deviceModel}-{string.Join("-", components)}";

            // Generate hash for shorter, more manageable ID
            using var sha256 = SHA256.Create();
            var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(baseString));
            var hashString = Convert.ToHexString(hashBytes)[..16]; // Take first 16 characters

            return $"{deviceModel}-{hashString}";
        }
        catch (Exception)
        {
            // Fallback to machine name and timestamp if WMI fails
            var fallbackId = $"{deviceModel}-{Environment.MachineName}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            using var sha256 = SHA256.Create();
            var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(fallbackId));
            var hashString = Convert.ToHexString(hashBytes)[..16];
            return $"{deviceModel}-{hashString}";
        }
    }

    /// <summary>
    /// Validate device ID format
    /// </summary>
    /// <param name="deviceId">Device ID to validate</param>
    /// <returns>True if valid format</returns>
    public static bool IsValidDeviceId(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return false;

        // Should be in format: DeviceModel-HashString
        var parts = deviceId.Split('-');
        return parts.Length >= 2 && parts[0].Length > 0 && parts[1].Length > 0;
    }

    /// <summary>
    /// Extract device model from device ID
    /// </summary>
    /// <param name="deviceId">Device ID</param>
    /// <returns>Device model or null if invalid</returns>
    public static string? ExtractDeviceModel(string deviceId)
    {
        if (!IsValidDeviceId(deviceId))
            return null;

        var hyphenIndex = deviceId.IndexOf('-');
        return hyphenIndex > 0 ? deviceId[..hyphenIndex] : null;
    }

    private static string? GetProcessorId()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT ProcessorId FROM Win32_Processor");
            using var collection = searcher.Get();
            
            foreach (ManagementObject obj in collection)
            {
                var processorId = obj["ProcessorId"]?.ToString();
                if (!string.IsNullOrEmpty(processorId))
                {
                    return processorId;
                }
            }
        }
        catch
        {
            // Ignore WMI errors
        }

        return null;
    }

    private static string? GetMotherboardSerial()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BaseBoard");
            using var collection = searcher.Get();
            
            foreach (ManagementObject obj in collection)
            {
                var serial = obj["SerialNumber"]?.ToString();
                if (!string.IsNullOrEmpty(serial) && serial != "To be filled by O.E.M.")
                {
                    return serial;
                }
            }
        }
        catch
        {
            // Ignore WMI errors
        }

        return null;
    }

    private static string? GetBiosSerial()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BIOS");
            using var collection = searcher.Get();
            
            foreach (ManagementObject obj in collection)
            {
                var serial = obj["SerialNumber"]?.ToString();
                if (!string.IsNullOrEmpty(serial))
                {
                    return serial;
                }
            }
        }
        catch
        {
            // Ignore WMI errors
        }

        return null;
    }
}