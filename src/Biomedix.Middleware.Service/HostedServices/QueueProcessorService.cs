using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biomedix.Middleware.Service.HostedServices;

/// <summary>
/// Background service that processes queued lab results and uploads them to the Biomedix API
/// </summary>
public class QueueProcessorService : BackgroundService
{
    private readonly ILogger<QueueProcessorService> _logger;
    private readonly ILabResultQueue _labResultQueue;
    private readonly IBiomedixApiClient _apiClient;
    private readonly IOptionsMonitor<MiddlewareConfiguration> _configurationMonitor;
    
    private readonly SemaphoreSlim _processingLock = new(1, 1);
    private readonly Timer _cleanupTimer;
    private readonly Timer _statisticsTimer;
    
    private MiddlewareConfiguration _currentConfiguration;
    private int _batchSize = 10;
    private TimeSpan _processingInterval = TimeSpan.FromSeconds(30);
    private DateTime _lastApiHealthCheck = DateTime.MinValue;
    private bool _isApiHealthy = true;

    public QueueProcessorService(
        ILogger<QueueProcessorService> logger,
        ILabResultQueue labResultQueue,
        IBiomedixApiClient apiClient,
        IOptionsMonitor<MiddlewareConfiguration> configurationMonitor)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _labResultQueue = labResultQueue ?? throw new ArgumentNullException(nameof(labResultQueue));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _configurationMonitor = configurationMonitor ?? throw new ArgumentNullException(nameof(configurationMonitor));
        
        _currentConfiguration = _configurationMonitor.CurrentValue;
        
        // Subscribe to configuration changes
        _configurationMonitor.OnChange(OnConfigurationChanged);
        
        // Setup timers for periodic tasks
        _cleanupTimer = new Timer(async _ => await PerformCleanupAsync(), null, TimeSpan.FromHours(1), TimeSpan.FromHours(6));
        _statisticsTimer = new Timer(async _ => await LogStatisticsAsync(), null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Queue Processor Service starting");

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessQueueBatchAsync(stoppingToken);
                    await Task.Delay(_processingInterval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    // Expected when cancellation is requested
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in queue processing loop");
                    await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Queue Processor Service cancellation requested");
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Fatal error in Queue Processor Service");
            throw;
        }
        finally
        {
            await CleanupAsync();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Queue Processor Service stopping");
        
        // Process any remaining items in the queue before stopping
        try
        {
            await ProcessQueueBatchAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error processing final queue batch during shutdown");
        }

        await base.StopAsync(cancellationToken);
        _logger.LogInformation("Queue Processor Service stopped");
    }

    private async Task ProcessQueueBatchAsync(CancellationToken cancellationToken)
    {
        await _processingLock.WaitAsync(cancellationToken);
        try
        {
            // Check API health periodically
            await CheckApiHealthAsync(cancellationToken);
            
            if (!_isApiHealthy)
            {
                _logger.LogDebug("Skipping queue processing due to API health issues");
                return;
            }

            // Get next batch of items to process
            var queuedItems = await _labResultQueue.GetNextBatchAsync(_batchSize, cancellationToken);
            var itemsList = queuedItems.ToList();
            
            if (!itemsList.Any())
            {
                _logger.LogTrace("No items in queue to process");
                return;
            }

            _logger.LogDebug("Processing batch of {Count} queued lab results", itemsList.Count);

            foreach (var queuedItem in itemsList)
            {
                if (cancellationToken.IsCancellationRequested)
                    break;

                await ProcessQueueItemAsync(queuedItem, cancellationToken);
                
                // Small delay between items to avoid overwhelming the API
                await Task.Delay(100, cancellationToken);
            }

            _logger.LogDebug("Completed processing batch of {Count} items", itemsList.Count);
        }
        finally
        {
            _processingLock.Release();
        }
    }

    private async Task ProcessQueueItemAsync(QueuedLabResult queuedItem, CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogDebug("Processing queue item {QueueId}: {TestCode} for sample {SampleId}",
                queuedItem.QueueId, queuedItem.Result.TestCode, queuedItem.Result.SampleId);

            var result = await _apiClient.SubmitLabResultAsync(queuedItem.Result, cancellationToken);
            
            if (result.IsSuccess)
            {
                await _labResultQueue.MarkAsDeliveredAsync(queuedItem.QueueId, cancellationToken);
                
                _logger.LogInformation("Successfully submitted lab result {QueueId}: {TestCode} for sample {SampleId} (ID: {SubmissionId})",
                    queuedItem.QueueId, queuedItem.Result.TestCode, queuedItem.Result.SampleId, result.SubmissionId);
            }
            else
            {
                await HandleSubmissionFailureAsync(queuedItem, result, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing queue item {QueueId}", queuedItem.QueueId);
            
            var errorMessage = $"Processing error: {ex.Message}";
            var nextRetryAt = CalculateNextRetryTime(queuedItem.RetryCount + 1);
            
            await _labResultQueue.MarkAsFailedAsync(queuedItem.QueueId, errorMessage, nextRetryAt, cancellationToken);
        }
    }

    private async Task HandleSubmissionFailureAsync(QueuedLabResult queuedItem, ApiSubmissionResult result, CancellationToken cancellationToken)
    {
        var nextRetryAt = result.IsRetryable ? CalculateNextRetryTime(queuedItem.RetryCount + 1) : null;
        
        if (result.RetryAfter.HasValue)
        {
            nextRetryAt = DateTime.UtcNow.Add(result.RetryAfter.Value);
        }

        var errorMessage = $"API error {result.StatusCode}: {result.Message}";
        await _labResultQueue.MarkAsFailedAsync(queuedItem.QueueId, errorMessage, nextRetryAt, cancellationToken);

        var logLevel = result.IsRetryable ? LogLevel.Warning : LogLevel.Error;
        _logger.Log(logLevel, "Failed to submit lab result {QueueId}: {ErrorMessage} (retryable: {IsRetryable})",
            queuedItem.QueueId, errorMessage, result.IsRetryable);

        // If we got a rate limit response, adjust processing interval
        if (result.StatusCode == 429) // Too Many Requests
        {
            _processingInterval = TimeSpan.FromMinutes(5);
            _logger.LogWarning("Rate limited by API, increasing processing interval to {ProcessingInterval}",
                _processingInterval);
        }
    }

    private DateTime CalculateNextRetryTime(int retryCount)
    {
        // Exponential backoff with jitter
        var baseDelay = TimeSpan.FromMinutes(1);
        var exponentialDelay = TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * Math.Pow(2, retryCount - 1));
        var maxDelay = TimeSpan.FromHours(4);
        
        var delay = TimeSpan.FromMilliseconds(Math.Min(exponentialDelay.TotalMilliseconds, maxDelay.TotalMilliseconds));
        
        // Add jitter (±25%)
        var jitterPercent = (Random.Shared.NextDouble() - 0.5) * 0.5; // -25% to +25%
        var jitter = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * jitterPercent);
        
        return DateTime.UtcNow.Add(delay).Add(jitter);
    }

    private async Task CheckApiHealthAsync(CancellationToken cancellationToken)
    {
        // Check API health every 5 minutes
        if (DateTime.UtcNow - _lastApiHealthCheck < TimeSpan.FromMinutes(5))
            return;

        try
        {
            _logger.LogDebug("Checking API health");
            _lastApiHealthCheck = DateTime.UtcNow;
            
            var healthResult = await _apiClient.HealthCheckAsync(cancellationToken);
            
            var wasHealthy = _isApiHealthy;
            _isApiHealthy = healthResult.IsHealthy;
            
            if (!wasHealthy && _isApiHealthy)
            {
                _logger.LogInformation("API is now healthy, resuming queue processing");
                _processingInterval = TimeSpan.FromSeconds(30); // Reset to normal interval
            }
            else if (wasHealthy && !_isApiHealthy)
            {
                _logger.LogWarning("API health check failed, pausing queue processing");
            }

            _logger.LogDebug("API health check completed: {IsHealthy} (response time: {ResponseTime}ms)",
                healthResult.IsHealthy, healthResult.ResponseTime.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error checking API health");
            _isApiHealthy = false;
        }
    }

    private async Task PerformCleanupAsync()
    {
        try
        {
            _logger.LogDebug("Performing queue cleanup");
            
            var retentionDays = _currentConfiguration.Logs?.RetentionDays ?? 30;
            var cleanedCount = await _labResultQueue.CleanupOldResultsAsync(retentionDays);
            
            if (cleanedCount > 0)
            {
                _logger.LogInformation("Cleaned up {CleanedCount} old queue results", cleanedCount);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during queue cleanup");
        }
    }

    private async Task LogStatisticsAsync()
    {
        try
        {
            var statistics = await _labResultQueue.GetStatisticsAsync();
            
            _logger.LogInformation("Queue statistics: Pending={Pending}, InProgress={InProgress}, Retrying={Retrying}, Delivered={Delivered}, Failed={Failed}",
                statistics.PendingCount, statistics.InProgressCount, statistics.RetryingCount,
                statistics.DeliveredCount, statistics.FailedCount);

            if (statistics.OldestPendingAt.HasValue)
            {
                var age = DateTime.UtcNow - statistics.OldestPendingAt.Value;
                if (age > TimeSpan.FromHours(1))
                {
                    _logger.LogWarning("Oldest pending item is {Age} hours old", age.TotalHours);
                }
            }

            if (statistics.FailedCount > 0 && statistics.AverageRetryCount > 3)
            {
                _logger.LogWarning("High average retry count: {AverageRetryCount}", statistics.AverageRetryCount);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error logging queue statistics");
        }
    }

    private void OnConfigurationChanged(MiddlewareConfiguration newConfiguration)
    {
        _logger.LogInformation("Configuration changed, updating queue processor settings");
        _currentConfiguration = newConfiguration;
        
        // Adjust processing parameters based on new configuration
        if (newConfiguration.Api != null)
        {
            _batchSize = Math.Min(newConfiguration.Api.MaxRetries * 2, 20);
        }
    }

    private async Task CleanupAsync()
    {
        try
        {
            _cleanupTimer?.Dispose();
            _statisticsTimer?.Dispose();
            _processingLock?.Dispose();
            
            _logger.LogInformation("Queue Processor Service cleanup completed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during Queue Processor Service cleanup");
        }
        
        await Task.CompletedTask;
    }

    /// <summary>
    /// Get current queue statistics for monitoring
    /// </summary>
    /// <returns>Queue statistics</returns>
    public async Task<QueueStatistics> GetQueueStatisticsAsync()
    {
        return await _labResultQueue.GetStatisticsAsync();
    }

    /// <summary>
    /// Manually trigger queue processing
    /// </summary>
    /// <returns>Number of items processed</returns>
    public async Task<int> ProcessQueueManuallyAsync()
    {
        try
        {
            _logger.LogInformation("Manual queue processing initiated");
            
            var items = await _labResultQueue.GetNextBatchAsync(50);
            var itemsList = items.ToList();
            
            foreach (var item in itemsList)
            {
                await ProcessQueueItemAsync(item, CancellationToken.None);
            }
            
            _logger.LogInformation("Manual queue processing completed: {ProcessedCount} items", itemsList.Count);
            return itemsList.Count;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during manual queue processing");
            return 0;
        }
    }

    /// <summary>
    /// Check current API health status
    /// </summary>
    /// <returns>True if API is healthy</returns>
    public bool IsApiHealthy => _isApiHealthy;

    /// <summary>
    /// Get last API health check time
    /// </summary>
    /// <returns>Last health check timestamp</returns>
    public DateTime LastApiHealthCheck => _lastApiHealthCheck;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _processingLock?.Dispose();
            _cleanupTimer?.Dispose();
            _statisticsTimer?.Dispose();
        }
        base.Dispose(disposing);
    }
}