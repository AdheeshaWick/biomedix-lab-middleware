using System.Text;

namespace Biomedix.Middleware.Protocols.Common;

/// <summary>
/// Utilities for validating and generating checksums for protocol messages
/// </summary>
public static class ChecksumValidator
{
    /// <summary>
    /// Calculate ASTM LRC (Longitudinal Redundancy Check) checksum
    /// </summary>
    /// <param name="data">Data to calculate checksum for (excluding STX, ETX, and checksum itself)</param>
    /// <returns>LRC checksum byte</returns>
    public static byte CalculateLRC(ReadOnlySpan<byte> data)
    {
        byte lrc = 0;
        foreach (var b in data)
        {
            lrc ^= b;
        }
        return lrc;
    }

    /// <summary>
    /// Validate ASTM message with LRC checksum
    /// </summary>
    /// <param name="frame">Complete frame including STX, message, ETX, and checksum</param>
    /// <returns>True if checksum is valid</returns>
    public static bool ValidateASTMLRC(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4) // STX + content + ETX + checksum
            return false;

        const byte STX = 0x02;
        const byte ETX = 0x03;

        if (frame[0] != STX)
            return false;

        // Find ETX
        var etxIndex = -1;
        for (var i = 1; i < frame.Length; i++)
        {
            if (frame[i] == ETX)
            {
                etxIndex = i;
                break;
            }
        }

        if (etxIndex == -1 || etxIndex + 1 >= frame.Length)
            return false;

        // Extract message content (between STX and ETX, including ETX)
        var messageContent = frame.Slice(1, etxIndex); // From after STX to before ETX
        var providedChecksum = frame[etxIndex + 1];

        // Calculate expected checksum (include ETX in calculation)
        var dataWithETX = new byte[messageContent.Length + 1];
        messageContent.CopyTo(dataWithETX);
        dataWithETX[^1] = ETX;

        var calculatedChecksum = CalculateLRC(dataWithETX);

        return providedChecksum == calculatedChecksum;
    }

    /// <summary>
    /// Generate ASTM frame with LRC checksum
    /// </summary>
    /// <param name="message">Message content (without STX/ETX/checksum)</param>
    /// <returns>Complete frame with STX, message, ETX, and LRC checksum</returns>
    public static byte[] GenerateASTMFrame(string message)
    {
        return GenerateASTMFrame(Encoding.ASCII.GetBytes(message));
    }

    /// <summary>
    /// Generate ASTM frame with LRC checksum
    /// </summary>
    /// <param name="messageBytes">Message content bytes (without STX/ETX/checksum)</param>
    /// <returns>Complete frame with STX, message, ETX, and LRC checksum</returns>
    public static byte[] GenerateASTMFrame(ReadOnlySpan<byte> messageBytes)
    {
        const byte STX = 0x02;
        const byte ETX = 0x03;

        var frame = new byte[messageBytes.Length + 3]; // STX + message + ETX + checksum
        frame[0] = STX;
        messageBytes.CopyTo(frame.AsSpan(1));
        frame[messageBytes.Length + 1] = ETX;

        // Calculate checksum (message + ETX)
        var checksumData = frame.AsSpan(1, messageBytes.Length + 1);
        frame[^1] = CalculateLRC(checksumData);

        return frame;
    }

    /// <summary>
    /// Validate HL7 MLLP message (no checksum, just framing validation)
    /// </summary>
    /// <param name="frame">Complete HL7 MLLP frame</param>
    /// <returns>True if framing is valid</returns>
    public static bool ValidateHL7MLLP(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3) // VT + content + FS + CR minimum
            return false;

        const byte VT = 0x0B; // Vertical Tab (start)
        const byte FS = 0x1C; // File Separator (end)
        const byte CR = 0x0D; // Carriage Return

        // Check start byte
        if (frame[0] != VT)
            return false;

        // Check end bytes (should be FS + CR)
        if (frame.Length < 2 || frame[^2] != FS || frame[^1] != CR)
            return false;

        return true;
    }

    /// <summary>
    /// Generate HL7 MLLP frame
    /// </summary>
    /// <param name="message">HL7 message content</param>
    /// <returns>Complete MLLP frame</returns>
    public static byte[] GenerateHL7MLLPFrame(string message)
    {
        return GenerateHL7MLLPFrame(Encoding.ASCII.GetBytes(message));
    }

    /// <summary>
    /// Generate HL7 MLLP frame
    /// </summary>
    /// <param name="messageBytes">HL7 message content bytes</param>
    /// <returns>Complete MLLP frame</returns>
    public static byte[] GenerateHL7MLLPFrame(ReadOnlySpan<byte> messageBytes)
    {
        const byte VT = 0x0B; // Vertical Tab
        const byte FS = 0x1C; // File Separator
        const byte CR = 0x0D; // Carriage Return

        var frame = new byte[messageBytes.Length + 3]; // VT + message + FS + CR
        frame[0] = VT;
        messageBytes.CopyTo(frame.AsSpan(1));
        frame[^2] = FS;
        frame[^1] = CR;

        return frame;
    }

    /// <summary>
    /// Extract message content from ASTM frame
    /// </summary>
    /// <param name="frame">Complete ASTM frame</param>
    /// <returns>Message content without framing and checksum</returns>
    public static byte[] ExtractASTMMessage(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4)
            return Array.Empty<byte>();

        const byte STX = 0x02;
        const byte ETX = 0x03;

        if (frame[0] != STX)
            return Array.Empty<byte>();

        // Find ETX
        var etxIndex = -1;
        for (var i = 1; i < frame.Length; i++)
        {
            if (frame[i] == ETX)
            {
                etxIndex = i;
                break;
            }
        }

        if (etxIndex == -1)
            return Array.Empty<byte>();

        // Return message content (between STX and ETX)
        return frame.Slice(1, etxIndex - 1).ToArray();
    }

    /// <summary>
    /// Extract message content from HL7 MLLP frame
    /// </summary>
    /// <param name="frame">Complete HL7 MLLP frame</param>
    /// <returns>Message content without framing</returns>
    public static byte[] ExtractHL7Message(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3)
            return Array.Empty<byte>();

        const byte VT = 0x0B;
        const byte FS = 0x1C;
        const byte CR = 0x0D;

        if (frame[0] != VT)
            return Array.Empty<byte>();

        // Check if ends with FS + CR
        if (frame.Length < 3 || frame[^2] != FS || frame[^1] != CR)
            return Array.Empty<byte>();

        // Return message content (between VT and FS+CR)
        return frame.Slice(1, frame.Length - 3).ToArray();
    }

    /// <summary>
    /// Convert byte to ASCII hex representation for checksums
    /// </summary>
    /// <param name="value">Byte value</param>
    /// <returns>Two-character hex string</returns>
    public static string ToHex(byte value)
    {
        return value.ToString("X2");
    }

    /// <summary>
    /// Convert hex string to byte
    /// </summary>
    /// <param name="hex">Two-character hex string</param>
    /// <returns>Byte value</returns>
    public static byte FromHex(string hex)
    {
        if (hex.Length != 2)
            throw new ArgumentException("Hex string must be exactly 2 characters", nameof(hex));

        return Convert.ToByte(hex, 16);
    }

    /// <summary>
    /// Validate frame integrity (basic checks)
    /// </summary>
    /// <param name="frame">Frame to validate</param>
    /// <param name="protocolType">Protocol type (ASTM or HL7)</param>
    /// <returns>Frame validation result</returns>
    public static FrameValidationResult ValidateFrame(ReadOnlySpan<byte> frame, string protocolType)
    {
        var result = new FrameValidationResult();

        if (frame.IsEmpty)
        {
            result.IsValid = false;
            result.ErrorMessage = "Frame is empty";
            return result;
        }

        if (protocolType.Equals("ASTM", StringComparison.OrdinalIgnoreCase))
        {
            result.IsValid = ValidateASTMLRC(frame);
            result.ErrorMessage = result.IsValid ? null : "ASTM LRC checksum validation failed";
            result.ProtocolType = "ASTM";
        }
        else if (protocolType.Equals("HL7", StringComparison.OrdinalIgnoreCase))
        {
            result.IsValid = ValidateHL7MLLP(frame);
            result.ErrorMessage = result.IsValid ? null : "HL7 MLLP framing validation failed";
            result.ProtocolType = "HL7";
        }
        else
        {
            result.IsValid = false;
            result.ErrorMessage = $"Unsupported protocol type: {protocolType}";
        }

        result.FrameLength = frame.Length;
        return result;
    }
}

/// <summary>
/// Frame validation result
/// </summary>
public class FrameValidationResult
{
    /// <summary>
    /// Whether frame is valid
    /// </summary>
    public bool IsValid { get; set; }

    /// <summary>
    /// Error message if validation failed
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Protocol type used for validation
    /// </summary>
    public string? ProtocolType { get; set; }

    /// <summary>
    /// Frame length in bytes
    /// </summary>
    public int FrameLength { get; set; }

    /// <summary>
    /// Validation timestamp
    /// </summary>
    public DateTime ValidatedAt { get; set; } = DateTime.UtcNow;
}