using System.ComponentModel.DataAnnotations;

namespace Biomedix.Middleware.Core.Models;

/// <summary>
/// Unified schema for laboratory test results from all supported devices
/// </summary>
public record UnifiedLabResult
{
    /// <summary>
    /// Unique sample identifier from the device
    /// </summary>
    [Required]
    public required string SampleId { get; init; }

    /// <summary>
    /// Patient identifier (optional, may not be provided by all devices)
    /// </summary>
    public string? PatientId { get; init; }

    /// <summary>
    /// Canonical test code in Biomedix system
    /// </summary>
    [Required]
    public required string TestCode { get; init; }

    /// <summary>
    /// Human-readable test name
    /// </summary>
    [Required]
    public required string TestName { get; init; }

    /// <summary>
    /// Numeric or text result value
    /// </summary>
    [Required]
    public required string ResultValue { get; init; }

    /// <summary>
    /// Units of measurement (e.g., mg/dL, mIU/L)
    /// </summary>
    public string? Units { get; init; }

    /// <summary>
    /// Reference range (e.g., "0.27-4.2", "&lt;10", "&gt;100")
    /// </summary>
    public string? ReferenceRange { get; init; }

    /// <summary>
    /// Result flags (N=Normal, H=High, L=Low, CRIT=Critical, etc.)
    /// </summary>
    public string? Flags { get; init; }

    /// <summary>
    /// Unique identifier for the device/PC combination
    /// </summary>
    [Required]
    public required string DeviceId { get; init; }

    /// <summary>
    /// Device model name (e.g., "Maglumi 600", "Biossays 240 Plus")
    /// </summary>
    [Required]
    public required string DeviceModel { get; init; }

    /// <summary>
    /// When the test was run on the device (ISO-8601 UTC)
    /// </summary>
    [Required]
    public required DateTime RunDateTime { get; init; }

    /// <summary>
    /// When the result was received by middleware (ISO-8601 UTC)
    /// </summary>
    [Required]
    public required DateTime ReceivedDateTime { get; init; }

    /// <summary>
    /// Operator identifier who performed the test (if available)
    /// </summary>
    public string? OperatorId { get; init; }

    /// <summary>
    /// Specimen type (e.g., "Serum", "Plasma", "Whole Blood")
    /// </summary>
    public string? SpecimenType { get; init; }

    /// <summary>
    /// Whether the message checksum was valid
    /// </summary>
    public bool ChecksumValid { get; init; }

    /// <summary>
    /// Base64-encoded raw message payload for troubleshooting
    /// </summary>
    [Required]
    public required string RawPayload { get; init; }

    /// <summary>
    /// Computed idempotency key for duplicate detection
    /// </summary>
    public string IdempotencyKey => $"{DeviceId}:{SampleId}:{TestCode}:{RunDateTime:yyyy-MM-ddTHH:mm:ssZ}";
}