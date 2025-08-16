using Biomedix.Middleware.Core.Models;

namespace Biomedix.Middleware.Core.Interfaces;

/// <summary>
/// Interface for persistent queue of lab results awaiting upload
/// </summary>
public interface ILabResultQueue
{
    /// <summary>
    /// Event fired when new results are enqueued
    /// </summary>
    event EventHandler<LabResultEnqueuedEventArgs>? ResultEnqueued;

    /// <summary>
    /// Enqueue a lab result for upload
    /// </summary>
    /// <param name="result">Lab result to enqueue</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Queue item ID</returns>
    Task<long> EnqueueAsync(UnifiedLabResult result, CancellationToken cancellationToken = default);

    /// <summary>
    /// Get next batch of results to upload
    /// </summary>
    /// <param name="batchSize">Maximum number of results to return</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Collection of queued results</returns>
    Task<IEnumerable<QueuedLabResult>> GetNextBatchAsync(int batchSize = 10, CancellationToken cancellationToken = default);

    /// <summary>
    /// Mark a result as successfully uploaded
    /// </summary>
    /// <param name="queueId">Queue item ID</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task MarkAsDeliveredAsync(long queueId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Mark a result upload as failed and increment retry count
    /// </summary>
    /// <param name="queueId">Queue item ID</param>
    /// <param name="errorMessage">Error message</param>
    /// <param name="nextRetryAt">When to retry next</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task MarkAsFailedAsync(long queueId, string errorMessage, DateTime? nextRetryAt = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Get queue statistics
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Queue statistics</returns>
    Task<QueueStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Clean up old delivered/failed results beyond retention period
    /// </summary>
    /// <param name="retentionDays">Number of days to retain completed results</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Number of results cleaned up</returns>
    Task<int> CleanupOldResultsAsync(int retentionDays = 30, CancellationToken cancellationToken = default);

    /// <summary>
    /// Check if a result already exists in the queue (idempotency check)
    /// </summary>
    /// <param name="idempotencyKey">Unique idempotency key</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>True if result already exists</returns>
    Task<bool> ExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default);
}

/// <summary>
/// Represents a lab result in the upload queue
/// </summary>
public class QueuedLabResult
{
    /// <summary>
    /// Queue item ID
    /// </summary>
    public long QueueId { get; init; }

    /// <summary>
    /// Lab result data
    /// </summary>
    public required UnifiedLabResult Result { get; init; }

    /// <summary>
    /// When the result was enqueued
    /// </summary>
    public DateTime EnqueuedAt { get; init; }

    /// <summary>
    /// Current upload status
    /// </summary>
    public QueueItemStatus Status { get; init; }

    /// <summary>
    /// Number of upload attempts
    /// </summary>
    public int RetryCount { get; init; }

    /// <summary>
    /// Maximum number of retries allowed
    /// </summary>
    public int MaxRetries { get; init; } = 5;

    /// <summary>
    /// When to retry upload (if applicable)
    /// </summary>
    public DateTime? NextRetryAt { get; init; }

    /// <summary>
    /// Last error message (if any)
    /// </summary>
    public string? LastError { get; init; }

    /// <summary>
    /// When the result was last attempted to upload
    /// </summary>
    public DateTime? LastAttemptAt { get; init; }

    /// <summary>
    /// When the result was successfully delivered
    /// </summary>
    public DateTime? DeliveredAt { get; init; }
}

/// <summary>
/// Queue item status enumeration
/// </summary>
public enum QueueItemStatus
{
    /// <summary>
    /// Waiting to be uploaded
    /// </summary>
    Pending,

    /// <summary>
    /// Currently being uploaded
    /// </summary>
    InProgress,

    /// <summary>
    /// Failed upload, waiting for retry
    /// </summary>
    Retrying,

    /// <summary>
    /// Successfully delivered
    /// </summary>
    Delivered,

    /// <summary>
    /// Failed permanently (max retries exceeded)
    /// </summary>
    Failed
}

/// <summary>
/// Queue statistics
/// </summary>
public class QueueStatistics
{
    /// <summary>
    /// Total items pending upload
    /// </summary>
    public int PendingCount { get; init; }

    /// <summary>
    /// Total items in progress
    /// </summary>
    public int InProgressCount { get; init; }

    /// <summary>
    /// Total items waiting for retry
    /// </summary>
    public int RetryingCount { get; init; }

    /// <summary>
    /// Total items delivered successfully
    /// </summary>
    public int DeliveredCount { get; init; }

    /// <summary>
    /// Total items failed permanently
    /// </summary>
    public int FailedCount { get; init; }

    /// <summary>
    /// Oldest pending item timestamp
    /// </summary>
    public DateTime? OldestPendingAt { get; init; }

    /// <summary>
    /// Average retry count for failed items
    /// </summary>
    public double AverageRetryCount { get; init; }

    /// <summary>
    /// Total queue size
    /// </summary>
    public int TotalCount => PendingCount + InProgressCount + RetryingCount + DeliveredCount + FailedCount;
}

/// <summary>
/// Event arguments for result enqueued
/// </summary>
public class LabResultEnqueuedEventArgs : EventArgs
{
    /// <summary>
    /// Queue item ID
    /// </summary>
    public long QueueId { get; init; }

    /// <summary>
    /// Enqueued result
    /// </summary>
    public required UnifiedLabResult Result { get; init; }

    /// <summary>
    /// Whether this was a duplicate (idempotency check failed)
    /// </summary>
    public bool WasDuplicate { get; init; }
}