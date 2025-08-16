using System.IO.Ports;
using System.Net.Sockets;
using System.Threading.Channels;
using Biomedix.Middleware.Core.Constants;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models;
using Biomedix.Middleware.Core.Models.Configuration;
using Biomedix.Middleware.Core.Utilities;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Adapters.Common;

/// <summary>
/// Base implementation for device adapters with common functionality
/// </summary>
public abstract class BaseDeviceAdapter : IDeviceAdapter
{
    protected readonly ILogger _logger;
    protected readonly IProtocolParserFactory _protocolParserFactory;
    protected readonly ITestCodeMapper _testCodeMapper;
    
    protected MiddlewareConfiguration? _configuration;
    protected IProtocolParser? _protocolParser;
    protected SerialPort? _serialPort;
    protected TcpClient? _tcpClient;
    protected NetworkStream? _networkStream;
    protected CancellationTokenSource? _cancellationTokenSource;
    protected Task? _readingTask;
    
    protected readonly Channel<byte[]> _dataChannel;
    protected readonly ChannelWriter<byte[]> _dataWriter;
    protected readonly ChannelReader<byte[]> _dataReader;

    // Statistics
    protected long _totalMessagesReceived;
    protected long _totalChecksumErrors;
    protected long _totalConnectionErrors;
    protected DateTime? _lastCommunication;
    protected string? _lastError;

    public abstract string DeviceModel { get; }
    public string DeviceId { get; private set; } = string.Empty;
    public DeviceConnectionStatus Status { get; protected set; } = DeviceConnectionStatus.NotInitialized;
    public string? LastError => _lastError;

    public event EventHandler<LabResultReceivedEventArgs>? ResultReceived;
    public event EventHandler<DeviceConnectionStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<DeviceErrorEventArgs>? ErrorOccurred;

    protected BaseDeviceAdapter(
        ILogger logger,
        IProtocolParserFactory protocolParserFactory,
        ITestCodeMapper testCodeMapper)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _protocolParserFactory = protocolParserFactory ?? throw new ArgumentNullException(nameof(protocolParserFactory));
        _testCodeMapper = testCodeMapper ?? throw new ArgumentNullException(nameof(testCodeMapper));

        var options = new BoundedChannelOptions(1000)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        };

        _dataChannel = Channel.CreateBounded<byte[]>(options);
        _dataWriter = _dataChannel.Writer;
        _dataReader = _dataChannel.Reader;
    }

    public virtual async Task InitializeAsync(MiddlewareConfiguration configuration, CancellationToken cancellationToken = default)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        
        // Generate device ID
        DeviceId = DeviceIdGenerator.GenerateDeviceId(DeviceModel);
        _logger.LogInformation("Device adapter initialized with ID: {DeviceId}", DeviceId);

        // Create protocol parser
        _protocolParser = _protocolParserFactory.CreateParser(configuration.Protocol.Type);
        _protocolParser.Initialize(configuration.Protocol);

        await ValidateDeviceConfigurationAsync(configuration, cancellationToken);
        
        SetStatus(DeviceConnectionStatus.Disconnected);
    }

    public virtual async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        if (_configuration == null)
            throw new InvalidOperationException("Device adapter must be initialized before opening connection");

        SetStatus(DeviceConnectionStatus.Connecting);

        try
        {
            if (_configuration.Connection.Mode.Equals(ConnectionModes.Serial, StringComparison.OrdinalIgnoreCase))
            {
                await OpenSerialConnectionAsync(cancellationToken);
            }
            else if (_configuration.Connection.Mode.Equals(ConnectionModes.Tcp, StringComparison.OrdinalIgnoreCase))
            {
                await OpenTcpConnectionAsync(cancellationToken);
            }
            else
            {
                throw new NotSupportedException($"Connection mode '{_configuration.Connection.Mode}' is not supported");
            }

            SetStatus(DeviceConnectionStatus.Connected);
            _logger.LogInformation("Successfully connected to device using {ConnectionMode}", _configuration.Connection.Mode);
        }
        catch (Exception ex)
        {
            _totalConnectionErrors++;
            var errorMessage = $"Failed to open connection: {ex.Message}";
            _lastError = errorMessage;
            SetStatus(DeviceConnectionStatus.Error, errorMessage);
            OnErrorOccurred(new DeviceErrorEventArgs
            {
                Message = errorMessage,
                Exception = ex,
                Severity = DeviceErrorSeverity.Critical
            });
            throw;
        }
    }

    public virtual async Task StartReadingAsync(CancellationToken cancellationToken = default)
    {
        if (Status != DeviceConnectionStatus.Connected)
            throw new InvalidOperationException("Device must be connected before starting to read");

        _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        SetStatus(DeviceConnectionStatus.Reading);

        // Start background tasks
        var readTask = Task.Run(() => ReadDataAsync(_cancellationTokenSource.Token), _cancellationTokenSource.Token);
        var processTask = Task.Run(() => ProcessDataAsync(_cancellationTokenSource.Token), _cancellationTokenSource.Token);

        _readingTask = Task.WhenAll(readTask, processTask);
        
        _logger.LogInformation("Started reading data from device");
    }

    public virtual async Task StopReadingAsync(CancellationToken cancellationToken = default)
    {
        if (_cancellationTokenSource != null)
        {
            _cancellationTokenSource.Cancel();
            
            if (_readingTask != null)
            {
                try
                {
                    await _readingTask.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                }
                catch (TimeoutException)
                {
                    _logger.LogWarning("Timeout waiting for reading tasks to complete");
                }
                catch (OperationCanceledException)
                {
                    // Expected when cancellation is requested
                }
            }

            _cancellationTokenSource.Dispose();
            _cancellationTokenSource = null;
        }

        if (Status == DeviceConnectionStatus.Reading)
        {
            SetStatus(DeviceConnectionStatus.Connected);
        }

        _logger.LogInformation("Stopped reading data from device");
    }

    public virtual async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        SetStatus(DeviceConnectionStatus.Disconnected);

        await StopReadingAsync(cancellationToken);

        _serialPort?.Close();
        _serialPort?.Dispose();
        _serialPort = null;

        _networkStream?.Close();
        _networkStream?.Dispose();
        _networkStream = null;

        _tcpClient?.Close();
        _tcpClient?.Dispose();
        _tcpClient = null;

        _dataWriter.TryComplete();

        _logger.LogInformation("Device connection closed");
    }

    public virtual async Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await OpenAsync(cancellationToken);
            await CloseAsync(cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Connection test failed: {Error}", ex.Message);
            return false;
        }
    }

    public virtual Task<DeviceStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var statusInfo = new DeviceStatusInfo
        {
            Status = Status,
            LastCommunication = _lastCommunication,
            TotalMessagesReceived = _totalMessagesReceived,
            TotalChecksumErrors = _totalChecksumErrors,
            TotalConnectionErrors = _totalConnectionErrors,
            CurrentError = _lastError,
            ExtendedInfo = GetExtendedStatusInfo()
        };

        return Task.FromResult(statusInfo);
    }

    public virtual async ValueTask DisposeAsync()
    {
        SetStatus(DeviceConnectionStatus.Disposing);
        
        try
        {
            await CloseAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during device adapter disposal");
        }

        GC.SuppressFinalize(this);
    }

    protected virtual async Task OpenSerialConnectionAsync(CancellationToken cancellationToken)
    {
        if (_configuration?.Connection.Serial == null)
            throw new InvalidOperationException("Serial configuration is required for serial connection");

        var config = _configuration.Connection.Serial;
        
        _serialPort = new SerialPort
        {
            PortName = config.Port,
            BaudRate = config.Baud,
            Parity = Enum.Parse<Parity>(config.Parity, true),
            DataBits = config.DataBits,
            StopBits = (StopBits)config.StopBits,
            ReadTimeout = config.ReadTimeoutMs,
            WriteTimeout = config.WriteTimeoutMs,
            Handshake = Handshake.None,
            DtrEnable = false,
            RtsEnable = false
        };

        _serialPort.Open();
        
        // Verify port is open
        if (!_serialPort.IsOpen)
            throw new InvalidOperationException("Failed to open serial port");

        await Task.CompletedTask; // For consistency with async pattern
    }

    protected virtual async Task OpenTcpConnectionAsync(CancellationToken cancellationToken)
    {
        if (_configuration?.Connection.Tcp == null)
            throw new InvalidOperationException("TCP configuration is required for TCP connection");

        var config = _configuration.Connection.Tcp;
        
        _tcpClient = new TcpClient();
        
        using var timeoutCts = new CancellationTokenSource(config.ConnectTimeoutMs);
        using var combinedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        
        await _tcpClient.ConnectAsync(config.Host, config.Port, combinedCts.Token);
        
        _networkStream = _tcpClient.GetStream();
        _networkStream.ReadTimeout = config.ReadTimeoutMs;
    }

    protected virtual async Task ReadDataAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                int bytesRead = 0;
                
                if (_serialPort?.IsOpen == true)
                {
                    bytesRead = await ReadFromSerialAsync(buffer, cancellationToken);
                }
                else if (_networkStream != null)
                {
                    bytesRead = await ReadFromTcpAsync(buffer, cancellationToken);
                }

                if (bytesRead > 0)
                {
                    var data = new byte[bytesRead];
                    Array.Copy(buffer, data, bytesRead);
                    
                    await _dataWriter.WriteAsync(data, cancellationToken);
                    _lastCommunication = DateTime.UtcNow;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when cancellation is requested
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading data from device");
            OnErrorOccurred(new DeviceErrorEventArgs
            {
                Message = $"Data reading error: {ex.Message}",
                Exception = ex,
                Severity = DeviceErrorSeverity.Error
            });
        }
    }

    protected virtual async Task ProcessDataAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var data in _dataReader.ReadAllAsync(cancellationToken))
            {
                ProcessIncomingData(data);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when cancellation is requested
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing device data");
            OnErrorOccurred(new DeviceErrorEventArgs
            {
                Message = $"Data processing error: {ex.Message}",
                Exception = ex,
                Severity = DeviceErrorSeverity.Error
            });
        }
    }

    protected virtual void ProcessIncomingData(byte[] data)
    {
        if (_protocolParser == null)
            return;

        var messages = _protocolParser.ProcessBytes(data);
        
        foreach (var message in messages)
        {
            _totalMessagesReceived++;
            
            if (!message.ChecksumValid)
            {
                _totalChecksumErrors++;
                _logger.LogWarning("Invalid checksum in message from device");
                
                // Send NAK if protocol supports it
                try
                {
                    var nakResponse = _protocolParser.GenerateAcknowledgment(message, false);
                    SendResponse(nakResponse);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send NAK response");
                }
                continue;
            }

            // Send ACK if protocol supports it
            try
            {
                var ackResponse = _protocolParser.GenerateAcknowledgment(message, true);
                SendResponse(ackResponse);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send ACK response");
            }

            // Process complete results
            if (_protocolParser.IsCompleteResult(message))
            {
                try
                {
                    var labResult = ConvertToUnifiedResult(message);
                    if (labResult != null)
                    {
                        OnResultReceived(new LabResultReceivedEventArgs
                        {
                            Result = labResult,
                            RawMessage = message.RawBytes,
                            ChecksumValid = message.ChecksumValid
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error converting message to lab result");
                    OnErrorOccurred(new DeviceErrorEventArgs
                    {
                        Message = $"Result conversion error: {ex.Message}",
                        Exception = ex,
                        Severity = DeviceErrorSeverity.Warning
                    });
                }
            }
        }
    }

    protected abstract Task ValidateDeviceConfigurationAsync(MiddlewareConfiguration configuration, CancellationToken cancellationToken);
    protected abstract UnifiedLabResult? ConvertToUnifiedResult(ParsedMessage message);
    protected abstract Dictionary<string, object>? GetExtendedStatusInfo();

    private async Task<int> ReadFromSerialAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        if (_serialPort?.IsOpen != true)
            return 0;

        // Serial port doesn't support async reading directly, use a task
        return await Task.Run(() =>
        {
            try
            {
                return _serialPort.Read(buffer, 0, buffer.Length);
            }
            catch (TimeoutException)
            {
                return 0; // No data available
            }
        }, cancellationToken);
    }

    private async Task<int> ReadFromTcpAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        if (_networkStream == null)
            return 0;

        return await _networkStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken);
    }

    private void SendResponse(byte[] response)
    {
        try
        {
            if (_serialPort?.IsOpen == true)
            {
                _serialPort.Write(response, 0, response.Length);
            }
            else if (_networkStream != null)
            {
                _networkStream.Write(response, 0, response.Length);
                _networkStream.Flush();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send response to device");
        }
    }

    protected void SetStatus(DeviceConnectionStatus newStatus, string? errorMessage = null)
    {
        var previousStatus = Status;
        Status = newStatus;
        
        if (!string.IsNullOrEmpty(errorMessage))
        {
            _lastError = errorMessage;
        }

        if (previousStatus != newStatus)
        {
            OnStatusChanged(new DeviceConnectionStatusChangedEventArgs
            {
                PreviousStatus = previousStatus,
                CurrentStatus = newStatus,
                ErrorMessage = errorMessage
            });
        }
    }

    protected virtual void OnResultReceived(LabResultReceivedEventArgs e)
    {
        ResultReceived?.Invoke(this, e);
    }

    protected virtual void OnStatusChanged(DeviceConnectionStatusChangedEventArgs e)
    {
        StatusChanged?.Invoke(this, e);
    }

    protected virtual void OnErrorOccurred(DeviceErrorEventArgs e)
    {
        ErrorOccurred?.Invoke(this, e);
    }
}