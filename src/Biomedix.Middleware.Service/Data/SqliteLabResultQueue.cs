using System.Data;
using System.Text.Json;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Service.Data;

/// <summary>
/// SQLite-based implementation of lab result queue for offline-first operation
/// </summary>
public class SqliteLabResultQueue : ILabResultQueue, IDisposable
{
    private readonly ILogger<SqliteLabResultQueue> _logger;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private bool _disposed = false;

    public event EventHandler<LabResultEnqueuedEventArgs>? ResultEnqueued;

    public SqliteLabResultQueue(ILogger<SqliteLabResultQueue> logger, string databasePath)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("Database path cannot be null or empty", nameof(databasePath));

        // Ensure directory exists
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
            _logger.LogDebug("Created database directory: {Directory}", directory);
        }

        _connectionString = $"Data Source={databasePath};";
        
        // Initialize database schema
        Task.Run(async () => await InitializeDatabaseAsync());
    }

    public async Task<long> EnqueueAsync(UnifiedLabResult result, CancellationToken cancellationToken = default)
    {
        if (result == null)
            throw new ArgumentNullException(nameof(result));

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            // Check for existing result with same idempotency key
            var existingId = await connection.QueryFirstOrDefaultAsync<long?>(
                "SELECT Id FROM QueuedResults WHERE IdempotencyKey = @IdempotencyKey",
                new { IdempotencyKey = result.IdempotencyKey });

            if (existingId.HasValue)
            {
                _logger.LogDebug("Duplicate result detected for idempotency key {IdempotencyKey}, returning existing ID {ExistingId}",
                    result.IdempotencyKey, existingId.Value);
                
                OnResultEnqueued(new LabResultEnqueuedEventArgs
                {
                    QueueId = existingId.Value,
                    Result = result,
                    WasDuplicate = true
                });

                return existingId.Value;
            }

            // Insert new result
            var queueId = await connection.QuerySingleAsync<long>(
                @"INSERT INTO QueuedResults (
                    IdempotencyKey, SampleId, PatientId, TestCode, TestName, ResultValue, Units,
                    ReferenceRange, Flags, DeviceId, DeviceModel, RunDateTime, ReceivedDateTime,
                    OperatorId, SpecimenType, ChecksumValid, RawPayload, ResultJson,
                    Status, EnqueuedAt, RetryCount, MaxRetries
                ) VALUES (
                    @IdempotencyKey, @SampleId, @PatientId, @TestCode, @TestName, @ResultValue, @Units,
                    @ReferenceRange, @Flags, @DeviceId, @DeviceModel, @RunDateTime, @ReceivedDateTime,
                    @OperatorId, @SpecimenType, @ChecksumValid, @RawPayload, @ResultJson,
                    @Status, @EnqueuedAt, @RetryCount, @MaxRetries
                );
                SELECT last_insert_rowid();",
                new
                {
                    IdempotencyKey = result.IdempotencyKey,
                    SampleId = result.SampleId,
                    PatientId = result.PatientId,
                    TestCode = result.TestCode,
                    TestName = result.TestName,
                    ResultValue = result.ResultValue,
                    Units = result.Units,
                    ReferenceRange = result.ReferenceRange,
                    Flags = result.Flags,
                    DeviceId = result.DeviceId,
                    DeviceModel = result.DeviceModel,
                    RunDateTime = result.RunDateTime,
                    ReceivedDateTime = result.ReceivedDateTime,
                    OperatorId = result.OperatorId,
                    SpecimenType = result.SpecimenType,
                    ChecksumValid = result.ChecksumValid,
                    RawPayload = result.RawPayload,
                    ResultJson = JsonSerializer.Serialize(result),
                    Status = QueueItemStatus.Pending.ToString(),
                    EnqueuedAt = DateTime.UtcNow,
                    RetryCount = 0,
                    MaxRetries = 5
                });

            _logger.LogDebug("Enqueued lab result with ID {QueueId}: {TestCode} for sample {SampleId}",
                queueId, result.TestCode, result.SampleId);

            OnResultEnqueued(new LabResultEnqueuedEventArgs
            {
                QueueId = queueId,
                Result = result,
                WasDuplicate = false
            });

            return queueId;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task<IEnumerable<QueuedLabResult>> GetNextBatchAsync(int batchSize = 10, CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
            throw new ArgumentException("Batch size must be greater than zero", nameof(batchSize));

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            // Get pending and retrying items that are ready to process
            var sql = @"
                SELECT * FROM QueuedResults 
                WHERE (Status = @PendingStatus OR 
                       (Status = @RetryingStatus AND (NextRetryAt IS NULL OR NextRetryAt <= @Now)))
                AND RetryCount < MaxRetries
                ORDER BY EnqueuedAt ASC
                LIMIT @BatchSize";

            var queueRows = await connection.QueryAsync(sql, new
            {
                PendingStatus = QueueItemStatus.Pending.ToString(),
                RetryingStatus = QueueItemStatus.Retrying.ToString(),
                Now = DateTime.UtcNow,
                BatchSize = batchSize
            });

            var results = new List<QueuedLabResult>();

            foreach (var row in queueRows)
            {
                try
                {
                    // Mark as in progress
                    await connection.ExecuteAsync(
                        "UPDATE QueuedResults SET Status = @Status, LastAttemptAt = @LastAttemptAt WHERE Id = @Id",
                        new
                        {
                            Status = QueueItemStatus.InProgress.ToString(),
                            LastAttemptAt = DateTime.UtcNow,
                            Id = row.Id
                        });

                    // Deserialize result
                    var labResult = JsonSerializer.Deserialize<UnifiedLabResult>((string)row.ResultJson);
                    if (labResult == null)
                    {
                        _logger.LogError("Failed to deserialize lab result for queue ID {QueueId}", row.Id);
                        continue;
                    }

                    var queuedResult = new QueuedLabResult
                    {
                        QueueId = row.Id,
                        Result = labResult,
                        EnqueuedAt = row.EnqueuedAt,
                        Status = Enum.Parse<QueueItemStatus>((string)row.Status),
                        RetryCount = row.RetryCount,
                        MaxRetries = row.MaxRetries,
                        NextRetryAt = row.NextRetryAt,
                        LastError = row.LastError,
                        LastAttemptAt = row.LastAttemptAt,
                        DeliveredAt = row.DeliveredAt
                    };

                    results.Add(queuedResult);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing queue row {QueueId}", row.Id);
                }
            }

            _logger.LogDebug("Retrieved {Count} items from queue for processing", results.Count);
            return results;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task MarkAsDeliveredAsync(long queueId, CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            var rowsAffected = await connection.ExecuteAsync(
                @"UPDATE QueuedResults 
                  SET Status = @Status, DeliveredAt = @DeliveredAt 
                  WHERE Id = @Id",
                new
                {
                    Status = QueueItemStatus.Delivered.ToString(),
                    DeliveredAt = DateTime.UtcNow,
                    Id = queueId
                });

            if (rowsAffected > 0)
            {
                _logger.LogDebug("Marked queue item {QueueId} as delivered", queueId);
            }
            else
            {
                _logger.LogWarning("No queue item found with ID {QueueId} to mark as delivered", queueId);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task MarkAsFailedAsync(long queueId, string errorMessage, DateTime? nextRetryAt = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(errorMessage))
            throw new ArgumentException("Error message cannot be null or empty", nameof(errorMessage));

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            // Get current retry count
            var currentRetryCount = await connection.QueryFirstOrDefaultAsync<int>(
                "SELECT RetryCount FROM QueuedResults WHERE Id = @Id",
                new { Id = queueId });

            var newRetryCount = currentRetryCount + 1;
            var maxRetries = await connection.QueryFirstOrDefaultAsync<int>(
                "SELECT MaxRetries FROM QueuedResults WHERE Id = @Id",
                new { Id = queueId });

            // Determine new status
            var newStatus = newRetryCount >= maxRetries 
                ? QueueItemStatus.Failed 
                : QueueItemStatus.Retrying;

            var rowsAffected = await connection.ExecuteAsync(
                @"UPDATE QueuedResults 
                  SET Status = @Status, RetryCount = @RetryCount, LastError = @LastError, 
                      NextRetryAt = @NextRetryAt, LastAttemptAt = @LastAttemptAt
                  WHERE Id = @Id",
                new
                {
                    Status = newStatus.ToString(),
                    RetryCount = newRetryCount,
                    LastError = errorMessage,
                    NextRetryAt = nextRetryAt,
                    LastAttemptAt = DateTime.UtcNow,
                    Id = queueId
                });

            if (rowsAffected > 0)
            {
                _logger.LogDebug("Marked queue item {QueueId} as {Status} (retry {RetryCount}/{MaxRetries}): {ErrorMessage}",
                    queueId, newStatus, newRetryCount, maxRetries, errorMessage);
            }
            else
            {
                _logger.LogWarning("No queue item found with ID {QueueId} to mark as failed", queueId);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task<QueueStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var stats = await connection.QueryFirstAsync<dynamic>(
            @"SELECT 
                COUNT(CASE WHEN Status = 'Pending' THEN 1 END) as PendingCount,
                COUNT(CASE WHEN Status = 'InProgress' THEN 1 END) as InProgressCount,
                COUNT(CASE WHEN Status = 'Retrying' THEN 1 END) as RetryingCount,
                COUNT(CASE WHEN Status = 'Delivered' THEN 1 END) as DeliveredCount,
                COUNT(CASE WHEN Status = 'Failed' THEN 1 END) as FailedCount,
                MIN(CASE WHEN Status = 'Pending' THEN EnqueuedAt END) as OldestPendingAt,
                AVG(CASE WHEN Status = 'Failed' THEN CAST(RetryCount as REAL) END) as AverageRetryCount
              FROM QueuedResults");

        return new QueueStatistics
        {
            PendingCount = (int)stats.PendingCount,
            InProgressCount = (int)stats.InProgressCount,
            RetryingCount = (int)stats.RetryingCount,
            DeliveredCount = (int)stats.DeliveredCount,
            FailedCount = (int)stats.FailedCount,
            OldestPendingAt = stats.OldestPendingAt,
            AverageRetryCount = stats.AverageRetryCount ?? 0.0
        };
    }

    public async Task<int> CleanupOldResultsAsync(int retentionDays = 30, CancellationToken cancellationToken = default)
    {
        if (retentionDays <= 0)
            throw new ArgumentException("Retention days must be greater than zero", nameof(retentionDays));

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            var cutoffDate = DateTime.UtcNow.AddDays(-retentionDays);

            var deletedCount = await connection.ExecuteAsync(
                @"DELETE FROM QueuedResults 
                  WHERE (Status = 'Delivered' OR Status = 'Failed') 
                  AND (DeliveredAt < @CutoffDate OR (DeliveredAt IS NULL AND EnqueuedAt < @CutoffDate))",
                new { CutoffDate = cutoffDate });

            if (deletedCount > 0)
            {
                _logger.LogInformation("Cleaned up {DeletedCount} old queue results older than {RetentionDays} days",
                    deletedCount, retentionDays);

                // Vacuum database to reclaim space
                await connection.ExecuteAsync("VACUUM");
            }

            return deletedCount;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task<bool> ExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ArgumentException("Idempotency key cannot be null or empty", nameof(idempotencyKey));

        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var exists = await connection.QueryFirstOrDefaultAsync<bool>(
            "SELECT 1 FROM QueuedResults WHERE IdempotencyKey = @IdempotencyKey LIMIT 1",
            new { IdempotencyKey = idempotencyKey });

        return exists;
    }

    private async Task InitializeDatabaseAsync()
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            // Create table if it doesn't exist
            await connection.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS QueuedResults (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    IdempotencyKey TEXT NOT NULL UNIQUE,
                    SampleId TEXT NOT NULL,
                    PatientId TEXT,
                    TestCode TEXT NOT NULL,
                    TestName TEXT NOT NULL,
                    ResultValue TEXT NOT NULL,
                    Units TEXT,
                    ReferenceRange TEXT,
                    Flags TEXT,
                    DeviceId TEXT NOT NULL,
                    DeviceModel TEXT NOT NULL,
                    RunDateTime TEXT NOT NULL,
                    ReceivedDateTime TEXT NOT NULL,
                    OperatorId TEXT,
                    SpecimenType TEXT,
                    ChecksumValid INTEGER NOT NULL,
                    RawPayload TEXT NOT NULL,
                    ResultJson TEXT NOT NULL,
                    Status TEXT NOT NULL,
                    EnqueuedAt TEXT NOT NULL,
                    RetryCount INTEGER NOT NULL DEFAULT 0,
                    MaxRetries INTEGER NOT NULL DEFAULT 5,
                    NextRetryAt TEXT,
                    LastError TEXT,
                    LastAttemptAt TEXT,
                    DeliveredAt TEXT
                )");

            // Create indexes for performance
            await connection.ExecuteAsync("CREATE INDEX IF NOT EXISTS idx_idempotency_key ON QueuedResults(IdempotencyKey)");
            await connection.ExecuteAsync("CREATE INDEX IF NOT EXISTS idx_status_enqueued ON QueuedResults(Status, EnqueuedAt)");
            await connection.ExecuteAsync("CREATE INDEX IF NOT EXISTS idx_next_retry ON QueuedResults(NextRetryAt)");
            await connection.ExecuteAsync("CREATE INDEX IF NOT EXISTS idx_device_id ON QueuedResults(DeviceId)");

            _logger.LogDebug("SQLite database initialized successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize SQLite database");
            throw;
        }
    }

    private void OnResultEnqueued(LabResultEnqueuedEventArgs e)
    {
        ResultEnqueued?.Invoke(this, e);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _semaphore?.Dispose();
            _disposed = true;
        }
    }
}