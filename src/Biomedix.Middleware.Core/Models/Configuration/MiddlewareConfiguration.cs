using System.ComponentModel.DataAnnotations;

namespace Biomedix.Middleware.Core.Models.Configuration;

/// <summary>
/// Root configuration for the middleware service
/// </summary>
public class MiddlewareConfiguration
{
    /// <summary>
    /// Device model type (Maglumi600, Biossays240Plus, GenruiKT6600)
    /// </summary>
    [Required]
    public required string DeviceModel { get; set; }

    /// <summary>
    /// Connection configuration
    /// </summary>
    [Required]
    public required ConnectionConfiguration Connection { get; set; }

    /// <summary>
    /// Protocol configuration
    /// </summary>
    [Required]
    public required ProtocolConfiguration Protocol { get; set; }

    /// <summary>
    /// API configuration
    /// </summary>
    [Required]
    public required ApiConfiguration Api { get; set; }

    /// <summary>
    /// Path to test code mapping file
    /// </summary>
    [Required]
    public required string MappingFile { get; set; }

    /// <summary>
    /// Logging configuration
    /// </summary>
    [Required]
    public required LoggingConfiguration Logs { get; set; }

    /// <summary>
    /// Update configuration
    /// </summary>
    [Required]
    public required UpdateConfiguration Updates { get; set; }
}

/// <summary>
/// Connection configuration for serial or TCP communication
/// </summary>
public class ConnectionConfiguration
{
    /// <summary>
    /// Connection mode (Serial or Tcp)
    /// </summary>
    [Required]
    public required string Mode { get; set; }

    /// <summary>
    /// Serial port configuration
    /// </summary>
    public SerialConfiguration? Serial { get; set; }

    /// <summary>
    /// TCP configuration
    /// </summary>
    public TcpConfiguration? Tcp { get; set; }
}

/// <summary>
/// Serial port configuration
/// </summary>
public class SerialConfiguration
{
    /// <summary>
    /// COM port name (e.g., "COM3")
    /// </summary>
    [Required]
    public required string Port { get; set; }

    /// <summary>
    /// Baud rate (e.g., 9600, 19200, 38400)
    /// </summary>
    [Range(300, 115200)]
    public int Baud { get; set; } = 9600;

    /// <summary>
    /// Parity setting (None, Even, Odd, Mark, Space)
    /// </summary>
    public string Parity { get; set; } = "None";

    /// <summary>
    /// Data bits (5, 6, 7, 8)
    /// </summary>
    [Range(5, 8)]
    public int DataBits { get; set; } = 8;

    /// <summary>
    /// Stop bits (1, 1.5, 2)
    /// </summary>
    public int StopBits { get; set; } = 1;

    /// <summary>
    /// Read timeout in milliseconds
    /// </summary>
    [Range(100, 30000)]
    public int ReadTimeoutMs { get; set; } = 5000;

    /// <summary>
    /// Write timeout in milliseconds
    /// </summary>
    [Range(100, 30000)]
    public int WriteTimeoutMs { get; set; } = 5000;
}

/// <summary>
/// TCP connection configuration
/// </summary>
public class TcpConfiguration
{
    /// <summary>
    /// Host IP address or hostname
    /// </summary>
    [Required]
    public required string Host { get; set; }

    /// <summary>
    /// TCP port number
    /// </summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 5001;

    /// <summary>
    /// Connection timeout in milliseconds
    /// </summary>
    [Range(1000, 60000)]
    public int ConnectTimeoutMs { get; set; } = 10000;

    /// <summary>
    /// Read timeout in milliseconds
    /// </summary>
    [Range(100, 30000)]
    public int ReadTimeoutMs { get; set; } = 5000;

    /// <summary>
    /// Send/receive buffer size
    /// </summary>
    [Range(1024, 65536)]
    public int BufferSize { get; set; } = 4096;
}

/// <summary>
/// Protocol configuration for ASTM/HL7 parsing
/// </summary>
public class ProtocolConfiguration
{
    /// <summary>
    /// Protocol type (ASTM or HL7)
    /// </summary>
    [Required]
    public required string Type { get; set; }

    /// <summary>
    /// Framing configuration
    /// </summary>
    [Required]
    public required FramingConfiguration Framing { get; set; }

    /// <summary>
    /// Checksum type (LRC, MLLP, None)
    /// </summary>
    [Required]
    public required string Checksum { get; set; }

    /// <summary>
    /// Maximum message size in bytes
    /// </summary>
    [Range(1024, 1048576)]
    public int MaxMessageSizeBytes { get; set; } = 65536;

    /// <summary>
    /// Message completion timeout in milliseconds
    /// </summary>
    [Range(1000, 300000)]
    public int MessageTimeoutMs { get; set; } = 30000;
}

/// <summary>
/// Message framing configuration
/// </summary>
public class FramingConfiguration
{
    /// <summary>
    /// Start of text character (STX)
    /// </summary>
    public byte Stx { get; set; } = 0x02;

    /// <summary>
    /// End of text character (ETX)
    /// </summary>
    public byte Etx { get; set; } = 0x03;

    /// <summary>
    /// End of transmission character (EOT)
    /// </summary>
    public byte Eot { get; set; } = 0x04;

    /// <summary>
    /// Acknowledgment character (ACK)
    /// </summary>
    public byte Ack { get; set; } = 0x06;

    /// <summary>
    /// Negative acknowledgment character (NAK)
    /// </summary>
    public byte Nak { get; set; } = 0x15;

    /// <summary>
    /// Line feed character for HL7 MLLP
    /// </summary>
    public byte Lf { get; set; } = 0x0A;

    /// <summary>
    /// Carriage return character for HL7 MLLP
    /// </summary>
    public byte Cr { get; set; } = 0x0D;
}

/// <summary>
/// API configuration for Biomedix integration
/// </summary>
public class ApiConfiguration
{
    /// <summary>
    /// Base URL for the Biomedix API
    /// </summary>
    [Required]
    [Url]
    public required string BaseUrl { get; set; }

    /// <summary>
    /// API key for authentication
    /// </summary>
    [Required]
    public required string ApiKey { get; set; }

    /// <summary>
    /// Idempotency header name
    /// </summary>
    [Required]
    public required string IdempotencyHeader { get; set; } = "Idempotency-Key";

    /// <summary>
    /// Request timeout in milliseconds
    /// </summary>
    [Range(5000, 300000)]
    public int TimeoutMs { get; set; } = 30000;

    /// <summary>
    /// Maximum retry attempts
    /// </summary>
    [Range(0, 10)]
    public int MaxRetries { get; set; } = 3;

    /// <summary>
    /// Initial retry delay in milliseconds
    /// </summary>
    [Range(100, 60000)]
    public int InitialRetryDelayMs { get; set; } = 1000;

    /// <summary>
    /// Maximum retry delay in milliseconds
    /// </summary>
    [Range(1000, 300000)]
    public int MaxRetryDelayMs { get; set; } = 30000;

    /// <summary>
    /// Circuit breaker failure threshold
    /// </summary>
    [Range(1, 100)]
    public int CircuitBreakerThreshold { get; set; } = 5;

    /// <summary>
    /// Circuit breaker timeout in milliseconds
    /// </summary>
    [Range(10000, 600000)]
    public int CircuitBreakerTimeoutMs { get; set; } = 60000;
}

/// <summary>
/// Logging configuration
/// </summary>
public class LoggingConfiguration
{
    /// <summary>
    /// Log level (Verbose, Debug, Information, Warning, Error, Fatal)
    /// </summary>
    [Required]
    public required string Level { get; set; } = "Information";

    /// <summary>
    /// Log file retention in days
    /// </summary>
    [Range(1, 365)]
    public int RetentionDays { get; set; } = 14;

    /// <summary>
    /// Maximum log file size in MB
    /// </summary>
    [Range(1, 1000)]
    public int MaxFileSizeMB { get; set; } = 100;

    /// <summary>
    /// Log file path template
    /// </summary>
    public string FilePathTemplate { get; set; } = @"C:\ProgramData\Biomedix\middleware\logs\middleware-.log";

    /// <summary>
    /// Whether to include sensitive data in logs (for debugging only)
    /// </summary>
    public bool IncludeSensitiveData { get; set; } = false;
}

/// <summary>
/// Auto-update configuration
/// </summary>
public class UpdateConfiguration
{
    /// <summary>
    /// Whether auto-updates are enabled
    /// </summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>
    /// Update channel (stable, beta, dev)
    /// </summary>
    [Required]
    public required string Channel { get; set; } = "stable";

    /// <summary>
    /// Update check interval in hours
    /// </summary>
    [Range(1, 168)]
    public int CheckIntervalHours { get; set; } = 24;

    /// <summary>
    /// Update server URL
    /// </summary>
    [Url]
    public string? UpdateUrl { get; set; }
}