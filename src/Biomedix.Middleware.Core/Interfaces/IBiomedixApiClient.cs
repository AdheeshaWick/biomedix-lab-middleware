using Biomedix.Middleware.Core.Models;

namespace Biomedix.Middleware.Core.Interfaces;

/// <summary>
/// Interface for Biomedix API client
/// </summary>
public interface IBiomedixApiClient
{
    /// <summary>
    /// Submit a lab result to the Biomedix API
    /// </summary>
    /// <param name="result">Lab result to submit</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>API response</returns>
    Task<ApiSubmissionResult> SubmitLabResultAsync(UnifiedLabResult result, CancellationToken cancellationToken = default);

    /// <summary>
    /// Submit multiple lab results in a batch
    /// </summary>
    /// <param name="results">Lab results to submit</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Batch submission results</returns>
    Task<BatchSubmissionResult> SubmitLabResultsBatchAsync(IEnumerable<UnifiedLabResult> results, CancellationToken cancellationToken = default);

    /// <summary>
    /// Test API connectivity and authentication
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Health check result</returns>
    Task<ApiHealthResult> HealthCheckAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Get API status and metrics
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>API status information</returns>
    Task<ApiStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Result of a single API submission
/// </summary>
public class ApiSubmissionResult
{
    /// <summary>
    /// Whether submission was successful
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// HTTP status code
    /// </summary>
    public int StatusCode { get; init; }

    /// <summary>
    /// Response message
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Unique submission ID from API
    /// </summary>
    public string? SubmissionId { get; init; }

    /// <summary>
    /// Whether the error is retryable
    /// </summary>
    public bool IsRetryable { get; init; }

    /// <summary>
    /// Suggested retry delay
    /// </summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>
    /// Response timestamp
    /// </summary>
    public DateTime ResponseAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Request duration
    /// </summary>
    public TimeSpan Duration { get; init; }

    /// <summary>
    /// Exception details if any
    /// </summary>
    public Exception? Exception { get; init; }
}

/// <summary>
/// Result of a batch submission
/// </summary>
public class BatchSubmissionResult
{
    /// <summary>
    /// Overall batch success status
    /// </summary>
    public bool IsSuccess { get; init; }

    /// <summary>
    /// Individual result submissions
    /// </summary>
    public required IReadOnlyList<ApiSubmissionResult> Results { get; init; }

    /// <summary>
    /// Number of successful submissions
    /// </summary>
    public int SuccessCount => Results.Count(r => r.IsSuccess);

    /// <summary>
    /// Number of failed submissions
    /// </summary>
    public int FailureCount => Results.Count(r => !r.IsSuccess);

    /// <summary>
    /// Batch processing duration
    /// </summary>
    public TimeSpan Duration { get; init; }

    /// <summary>
    /// Batch submission ID
    /// </summary>
    public string? BatchId { get; init; }
}

/// <summary>
/// API health check result
/// </summary>
public class ApiHealthResult
{
    /// <summary>
    /// Whether API is healthy
    /// </summary>
    public bool IsHealthy { get; init; }

    /// <summary>
    /// Response time
    /// </summary>
    public TimeSpan ResponseTime { get; init; }

    /// <summary>
    /// API version
    /// </summary>
    public string? Version { get; init; }

    /// <summary>
    /// Health check message
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Check timestamp
    /// </summary>
    public DateTime CheckedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Authentication status
    /// </summary>
    public bool IsAuthenticated { get; init; }
}

/// <summary>
/// API status information
/// </summary>
public class ApiStatusInfo
{
    /// <summary>
    /// API service status
    /// </summary>
    public string? Status { get; init; }

    /// <summary>
    /// Current load percentage
    /// </summary>
    public double? LoadPercentage { get; init; }

    /// <summary>
    /// Rate limit information
    /// </summary>
    public RateLimitInfo? RateLimit { get; init; }

    /// <summary>
    /// Maintenance window information
    /// </summary>
    public MaintenanceInfo? Maintenance { get; init; }

    /// <summary>
    /// Additional status metadata
    /// </summary>
    public Dictionary<string, object>? Metadata { get; init; }
}

/// <summary>
/// Rate limit information
/// </summary>
public class RateLimitInfo
{
    /// <summary>
    /// Requests remaining in current window
    /// </summary>
    public int Remaining { get; init; }

    /// <summary>
    /// Total requests allowed per window
    /// </summary>
    public int Limit { get; init; }

    /// <summary>
    /// When the rate limit window resets
    /// </summary>
    public DateTime ResetAt { get; init; }

    /// <summary>
    /// Rate limit window duration
    /// </summary>
    public TimeSpan WindowDuration { get; init; }
}

/// <summary>
/// Maintenance window information
/// </summary>
public class MaintenanceInfo
{
    /// <summary>
    /// Whether maintenance is currently active
    /// </summary>
    public bool IsActive { get; init; }

    /// <summary>
    /// Maintenance start time
    /// </summary>
    public DateTime? StartAt { get; init; }

    /// <summary>
    /// Maintenance end time
    /// </summary>
    public DateTime? EndAt { get; init; }

    /// <summary>
    /// Maintenance description
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Impact level (Low, Medium, High)
    /// </summary>
    public string? Impact { get; init; }
}