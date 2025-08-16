using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models;
using Biomedix.Middleware.Core.Models.Configuration;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.CircuitBreaker;
using Polly.Extensions.Http;

namespace Biomedix.Middleware.Service.Api;

/// <summary>
/// Implementation of Biomedix API client with retry logic and circuit breaker
/// </summary>
public class BiomedixApiClient : IBiomedixApiClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<BiomedixApiClient> _logger;
    private readonly ApiConfiguration _config;
    private readonly IAsyncPolicy<HttpResponseMessage> _retryPolicy;
    private bool _disposed = false;

    public BiomedixApiClient(HttpClient httpClient, ILogger<BiomedixApiClient> logger, ApiConfiguration config)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _config = config ?? throw new ArgumentNullException(nameof(config));

        ConfigureHttpClient();
        _retryPolicy = CreateRetryPolicy();
    }

    public async Task<ApiSubmissionResult> SubmitLabResultAsync(UnifiedLabResult result, CancellationToken cancellationToken = default)
    {
        if (result == null)
            throw new ArgumentNullException(nameof(result));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        
        try
        {
            _logger.LogDebug("Submitting lab result for sample {SampleId}, test {TestCode}", result.SampleId, result.TestCode);

            var requestContent = CreateRequestContent(result);
            var request = new HttpRequestMessage(HttpMethod.Post, "ingest/lab-result")
            {
                Content = requestContent
            };

            // Add idempotency header
            request.Headers.Add(_config.IdempotencyHeader, result.IdempotencyKey);

            var response = await _retryPolicy.ExecuteAsync(async () =>
            {
                var requestClone = await CloneRequestAsync(request);
                return await _httpClient.SendAsync(requestClone, cancellationToken);
            });

            stopwatch.Stop();

            return await ProcessResponseAsync(response, stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Error submitting lab result for sample {SampleId}", result.SampleId);

            return new ApiSubmissionResult
            {
                IsSuccess = false,
                StatusCode = 0,
                Message = ex.Message,
                IsRetryable = IsRetryableException(ex),
                Duration = stopwatch.Elapsed,
                Exception = ex
            };
        }
    }

    public async Task<BatchSubmissionResult> SubmitLabResultsBatchAsync(IEnumerable<UnifiedLabResult> results, CancellationToken cancellationToken = default)
    {
        if (results == null)
            throw new ArgumentNullException(nameof(results));

        var resultsList = results.ToList();
        if (!resultsList.Any())
            throw new ArgumentException("Results collection cannot be empty", nameof(results));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var individualResults = new List<ApiSubmissionResult>();
        var batchId = Guid.NewGuid().ToString();

        _logger.LogDebug("Submitting batch of {Count} lab results with batch ID {BatchId}", resultsList.Count, batchId);

        try
        {
            // For now, submit individually - could be enhanced to support true batch API
            foreach (var result in resultsList)
            {
                var individualResult = await SubmitLabResultAsync(result, cancellationToken);
                individualResults.Add(individualResult);

                // Short delay between submissions to avoid overwhelming the API
                if (resultsList.Count > 1)
                {
                    await Task.Delay(100, cancellationToken);
                }
            }

            stopwatch.Stop();

            var successCount = individualResults.Count(r => r.IsSuccess);
            var isOverallSuccess = successCount == resultsList.Count;

            _logger.LogInformation("Batch submission completed: {SuccessCount}/{TotalCount} successful in {Duration}ms",
                successCount, resultsList.Count, stopwatch.ElapsedMilliseconds);

            return new BatchSubmissionResult
            {
                IsSuccess = isOverallSuccess,
                Results = individualResults.AsReadOnly(),
                Duration = stopwatch.Elapsed,
                BatchId = batchId
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Error in batch submission with batch ID {BatchId}", batchId);

            // Add error result for any remaining items
            while (individualResults.Count < resultsList.Count)
            {
                individualResults.Add(new ApiSubmissionResult
                {
                    IsSuccess = false,
                    StatusCode = 0,
                    Message = $"Batch error: {ex.Message}",
                    IsRetryable = IsRetryableException(ex),
                    Duration = TimeSpan.Zero,
                    Exception = ex
                });
            }

            return new BatchSubmissionResult
            {
                IsSuccess = false,
                Results = individualResults.AsReadOnly(),
                Duration = stopwatch.Elapsed,
                BatchId = batchId
            };
        }
    }

    public async Task<ApiHealthResult> HealthCheckAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            _logger.LogDebug("Performing API health check");

            var response = await _httpClient.GetAsync("health", cancellationToken);
            stopwatch.Stop();

            var isHealthy = response.IsSuccessStatusCode;
            string? message = null;
            string? version = null;

            if (response.Content != null)
            {
                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                if (!string.IsNullOrEmpty(content))
                {
                    try
                    {
                        var healthData = JsonSerializer.Deserialize<Dictionary<string, object>>(content);
                        if (healthData != null)
                        {
                            message = healthData.GetValueOrDefault("message")?.ToString();
                            version = healthData.GetValueOrDefault("version")?.ToString();
                        }
                    }
                    catch (JsonException)
                    {
                        message = content;
                    }
                }
            }

            var result = new ApiHealthResult
            {
                IsHealthy = isHealthy,
                ResponseTime = stopwatch.Elapsed,
                Version = version,
                Message = message ?? (isHealthy ? "API is healthy" : "API health check failed"),
                IsAuthenticated = response.StatusCode != HttpStatusCode.Unauthorized
            };

            _logger.LogDebug("Health check completed: {IsHealthy} in {ResponseTime}ms", isHealthy, stopwatch.ElapsedMilliseconds);
            return result;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "Health check failed");

            return new ApiHealthResult
            {
                IsHealthy = false,
                ResponseTime = stopwatch.Elapsed,
                Message = $"Health check error: {ex.Message}",
                IsAuthenticated = false
            };
        }
    }

    public async Task<ApiStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogDebug("Getting API status information");

            var response = await _httpClient.GetAsync("status", cancellationToken);
            
            if (!response.IsSuccessStatusCode)
            {
                return new ApiStatusInfo
                {
                    Status = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
                };
            }

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrEmpty(content))
            {
                return new ApiStatusInfo { Status = "No status information available" };
            }

            var statusData = JsonSerializer.Deserialize<Dictionary<string, object>>(content);
            if (statusData == null)
            {
                return new ApiStatusInfo { Status = "Unable to parse status information" };
            }

            var rateLimitInfo = ExtractRateLimitInfo(response.Headers);
            var maintenanceInfo = ExtractMaintenanceInfo(statusData);

            return new ApiStatusInfo
            {
                Status = statusData.GetValueOrDefault("status")?.ToString() ?? "Unknown",
                LoadPercentage = GetDoubleValue(statusData, "loadPercentage"),
                RateLimit = rateLimitInfo,
                Maintenance = maintenanceInfo,
                Metadata = statusData
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get API status");
            return new ApiStatusInfo
            {
                Status = $"Error: {ex.Message}"
            };
        }
    }

    private void ConfigureHttpClient()
    {
        _httpClient.BaseAddress = new Uri(_config.BaseUrl);
        _httpClient.Timeout = TimeSpan.FromMilliseconds(_config.TimeoutMs);
        
        // Add authentication header
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _config.ApiKey);
        
        // Add standard headers
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "Biomedix-Middleware/1.0");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private IAsyncPolicy<HttpResponseMessage> CreateRetryPolicy()
    {
        // Retry policy with exponential backoff
        var retryPolicy = Policy
            .HandleResult<HttpResponseMessage>(r => !r.IsSuccessStatusCode && IsRetryableStatusCode(r.StatusCode))
            .Or<HttpRequestException>()
            .Or<TaskCanceledException>()
            .WaitAndRetryAsync(
                retryCount: _config.MaxRetries,
                sleepDurationProvider: retryAttempt => CalculateDelay(retryAttempt),
                onRetry: (outcome, timespan, retryCount, context) =>
                {
                    _logger.LogWarning("API request failed (attempt {RetryCount}/{MaxRetries}), retrying in {Delay}ms: {Error}",
                        retryCount, _config.MaxRetries, timespan.TotalMilliseconds,
                        outcome.Exception?.Message ?? outcome.Result?.ReasonPhrase);
                });

        // Circuit breaker policy
        var circuitBreakerPolicy = Policy
            .HandleResult<HttpResponseMessage>(r => !r.IsSuccessStatusCode)
            .Or<HttpRequestException>()
            .CircuitBreakerAsync(
                handledEventsAllowedBeforeBreaking: _config.CircuitBreakerThreshold,
                durationOfBreak: TimeSpan.FromMilliseconds(_config.CircuitBreakerTimeoutMs),
                onBreak: (result, duration) =>
                {
                    _logger.LogError("Circuit breaker opened for {Duration}ms after {Threshold} failures",
                        duration.TotalMilliseconds, _config.CircuitBreakerThreshold);
                },
                onReset: () =>
                {
                    _logger.LogInformation("Circuit breaker reset");
                });

        // Combine policies
        return Policy.WrapAsync(retryPolicy, circuitBreakerPolicy);
    }

    private TimeSpan CalculateDelay(int retryAttempt)
    {
        var baseDelay = TimeSpan.FromMilliseconds(_config.InitialRetryDelayMs);
        var exponentialDelay = TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * Math.Pow(2, retryAttempt - 1));
        var maxDelay = TimeSpan.FromMilliseconds(_config.MaxRetryDelayMs);
        
        // Add jitter to prevent thundering herd
        var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1000));
        
        return TimeSpan.FromMilliseconds(Math.Min(exponentialDelay.TotalMilliseconds + jitter.TotalMilliseconds, maxDelay.TotalMilliseconds));
    }

    private static bool IsRetryableStatusCode(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.RequestTimeout => true,
            HttpStatusCode.TooManyRequests => true,
            HttpStatusCode.InternalServerError => true,
            HttpStatusCode.BadGateway => true,
            HttpStatusCode.ServiceUnavailable => true,
            HttpStatusCode.GatewayTimeout => true,
            _ => false
        };
    }

    private static bool IsRetryableException(Exception ex)
    {
        return ex switch
        {
            HttpRequestException => true,
            TaskCanceledException => true,
            BrokenCircuitException => false, // Don't retry circuit breaker failures
            _ => false
        };
    }

    private static StringContent CreateRequestContent(UnifiedLabResult result)
    {
        var apiRequest = new
        {
            device_id = result.DeviceId,
            device_model = result.DeviceModel,
            sample_id = result.SampleId,
            patient_id = result.PatientId,
            test_code = result.TestCode,
            test_name = result.TestName,
            result_value = result.ResultValue,
            units = result.Units,
            reference_range = result.ReferenceRange,
            flags = result.Flags,
            run_datetime = result.RunDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            received_datetime = result.ReceivedDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            operator_id = result.OperatorId,
            specimen_type = result.SpecimenType,
            checksum_valid = result.ChecksumValid,
            raw_payload = result.RawPayload
        };

        var json = JsonSerializer.Serialize(apiRequest, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
        });

        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private async Task<HttpRequestMessage> CloneRequestAsync(HttpRequestMessage original)
    {
        var clone = new HttpRequestMessage(original.Method, original.RequestUri);
        
        // Copy headers
        foreach (var header in original.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        // Copy content
        if (original.Content != null)
        {
            var contentBytes = await original.Content.ReadAsByteArrayAsync();
            clone.Content = new ByteArrayContent(contentBytes);
            
            // Copy content headers
            foreach (var header in original.Content.Headers)
            {
                clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        return clone;
    }

    private async Task<ApiSubmissionResult> ProcessResponseAsync(HttpResponseMessage response, TimeSpan duration)
    {
        var isSuccess = response.IsSuccessStatusCode;
        string? message = null;
        string? submissionId = null;
        TimeSpan? retryAfter = null;

        if (response.Content != null)
        {
            var content = await response.Content.ReadAsStringAsync();
            if (!string.IsNullOrEmpty(content))
            {
                try
                {
                    var responseData = JsonSerializer.Deserialize<Dictionary<string, object>>(content);
                    if (responseData != null)
                    {
                        message = responseData.GetValueOrDefault("message")?.ToString();
                        submissionId = responseData.GetValueOrDefault("submission_id")?.ToString()
                                     ?? responseData.GetValueOrDefault("id")?.ToString();
                    }
                }
                catch (JsonException)
                {
                    message = content;
                }
            }
        }

        // Check for Retry-After header
        if (response.Headers.RetryAfter != null)
        {
            if (response.Headers.RetryAfter.Delta.HasValue)
            {
                retryAfter = response.Headers.RetryAfter.Delta.Value;
            }
            else if (response.Headers.RetryAfter.Date.HasValue)
            {
                retryAfter = response.Headers.RetryAfter.Date.Value - DateTimeOffset.UtcNow;
            }
        }

        var result = new ApiSubmissionResult
        {
            IsSuccess = isSuccess,
            StatusCode = (int)response.StatusCode,
            Message = message ?? response.ReasonPhrase,
            SubmissionId = submissionId,
            IsRetryable = !isSuccess && IsRetryableStatusCode(response.StatusCode),
            RetryAfter = retryAfter,
            Duration = duration
        };

        if (isSuccess)
        {
            _logger.LogDebug("API submission successful: {StatusCode} in {Duration}ms, ID: {SubmissionId}",
                result.StatusCode, duration.TotalMilliseconds, submissionId);
        }
        else
        {
            _logger.LogWarning("API submission failed: {StatusCode} {Message} in {Duration}ms",
                result.StatusCode, result.Message, duration.TotalMilliseconds);
        }

        return result;
    }

    private static RateLimitInfo? ExtractRateLimitInfo(HttpResponseHeaders headers)
    {
        if (headers.TryGetValues("X-RateLimit-Limit", out var limitValues) &&
            headers.TryGetValues("X-RateLimit-Remaining", out var remainingValues) &&
            headers.TryGetValues("X-RateLimit-Reset", out var resetValues))
        {
            if (int.TryParse(limitValues.First(), out var limit) &&
                int.TryParse(remainingValues.First(), out var remaining) &&
                long.TryParse(resetValues.First(), out var resetTimestamp))
            {
                return new RateLimitInfo
                {
                    Limit = limit,
                    Remaining = remaining,
                    ResetAt = DateTimeOffset.FromUnixTimeSeconds(resetTimestamp).DateTime,
                    WindowDuration = TimeSpan.FromHours(1) // Default assumption
                };
            }
        }

        return null;
    }

    private static MaintenanceInfo? ExtractMaintenanceInfo(Dictionary<string, object> statusData)
    {
        if (statusData.TryGetValue("maintenance", out var maintenanceObj) &&
            maintenanceObj is JsonElement maintenanceElement)
        {
            try
            {
                var maintenance = JsonSerializer.Deserialize<Dictionary<string, object>>(maintenanceElement.GetRawText());
                if (maintenance != null)
                {
                    return new MaintenanceInfo
                    {
                        IsActive = GetBoolValue(maintenance, "active"),
                        StartAt = GetDateTimeValue(maintenance, "start_at"),
                        EndAt = GetDateTimeValue(maintenance, "end_at"),
                        Description = maintenance.GetValueOrDefault("description")?.ToString(),
                        Impact = maintenance.GetValueOrDefault("impact")?.ToString()
                    };
                }
            }
            catch (JsonException)
            {
                // Ignore parsing errors
            }
        }

        return null;
    }

    private static double? GetDoubleValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetDouble(out var doubleValue))
            {
                return doubleValue;
            }
            if (double.TryParse(value.ToString(), out var parsedValue))
            {
                return parsedValue;
            }
        }
        return null;
    }

    private static bool GetBoolValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetBoolean(out var boolValue))
            {
                return boolValue;
            }
            if (bool.TryParse(value.ToString(), out var parsedValue))
            {
                return parsedValue;
            }
        }
        return false;
    }

    private static DateTime? GetDateTimeValue(Dictionary<string, object> data, string key)
    {
        if (data.TryGetValue(key, out var value))
        {
            if (value is JsonElement element && element.TryGetDateTime(out var dateTime))
            {
                return dateTime;
            }
            if (DateTime.TryParse(value.ToString(), out var parsedValue))
            {
                return parsedValue;
            }
        }
        return null;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _httpClient?.Dispose();
            _disposed = true;
        }
    }
}