using Biomedix.Middleware.Core.Models.Configuration;

namespace Biomedix.Middleware.Core.Interfaces;

/// <summary>
/// Interface for protocol-specific parsers (ASTM/HL7)
/// </summary>
public interface IProtocolParser
{
    /// <summary>
    /// Protocol type (ASTM or HL7)
    /// </summary>
    string ProtocolType { get; }

    /// <summary>
    /// Initialize the parser with configuration
    /// </summary>
    /// <param name="configuration">Protocol configuration</param>
    void Initialize(ProtocolConfiguration configuration);

    /// <summary>
    /// Process incoming raw bytes and attempt to extract complete messages
    /// </summary>
    /// <param name="data">Raw bytes from device</param>
    /// <returns>Collection of complete messages, if any</returns>
    IEnumerable<ParsedMessage> ProcessBytes(ReadOnlySpan<byte> data);

    /// <summary>
    /// Validate message checksum
    /// </summary>
    /// <param name="message">Message bytes to validate</param>
    /// <returns>True if checksum is valid</returns>
    bool ValidateChecksum(ReadOnlySpan<byte> message);

    /// <summary>
    /// Generate acknowledgment response for a message
    /// </summary>
    /// <param name="message">Original message</param>
    /// <param name="isPositive">True for ACK, false for NAK</param>
    /// <returns>Acknowledgment bytes to send</returns>
    byte[] GenerateAcknowledgment(ParsedMessage message, bool isPositive);

    /// <summary>
    /// Check if message represents a complete result (not partial)
    /// </summary>
    /// <param name="message">Parsed message to check</param>
    /// <returns>True if message is complete</returns>
    bool IsCompleteResult(ParsedMessage message);

    /// <summary>
    /// Reset parser state (clear any buffered partial messages)
    /// </summary>
    void Reset();
}

/// <summary>
/// Represents a parsed message from the device
/// </summary>
public class ParsedMessage
{
    /// <summary>
    /// Message type identifier
    /// </summary>
    public required string MessageType { get; init; }

    /// <summary>
    /// Raw message bytes
    /// </summary>
    public required byte[] RawBytes { get; init; }

    /// <summary>
    /// Parsed message content as key-value pairs
    /// </summary>
    public required Dictionary<string, object> Content { get; init; }

    /// <summary>
    /// Message sequence number (if applicable)
    /// </summary>
    public int? SequenceNumber { get; init; }

    /// <summary>
    /// Whether message checksum was valid
    /// </summary>
    public bool ChecksumValid { get; init; }

    /// <summary>
    /// Timestamp when message was parsed
    /// </summary>
    public DateTime ParsedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Whether this is the final message in a batch/transmission
    /// </summary>
    public bool IsFinalMessage { get; init; }

    /// <summary>
    /// Protocol-specific metadata
    /// </summary>
    public Dictionary<string, object>? Metadata { get; init; }
}

/// <summary>
/// Protocol parser factory interface
/// </summary>
public interface IProtocolParserFactory
{
    /// <summary>
    /// Create a parser for the specified protocol type
    /// </summary>
    /// <param name="protocolType">Protocol type (ASTM or HL7)</param>
    /// <returns>Protocol parser instance</returns>
    IProtocolParser CreateParser(string protocolType);

    /// <summary>
    /// Get supported protocol types
    /// </summary>
    /// <returns>Collection of supported protocol type names</returns>
    IEnumerable<string> GetSupportedProtocols();
}