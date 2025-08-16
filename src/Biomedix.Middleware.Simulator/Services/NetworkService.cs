using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Simulator.Services;

public interface INetworkService
{
    Task ConnectAsync(string port, CancellationToken cancellationToken = default);
    Task SendAsync(byte[] data, CancellationToken cancellationToken = default);
    Task DisconnectAsync();
}

public class NetworkService : INetworkService, IDisposable
{
    private readonly ILogger<NetworkService> _logger;
    private SerialPort? _serialPort;
    private TcpListener? _tcpListener;
    private TcpClient? _tcpClient;
    private NetworkStream? _networkStream;
    private bool _isConnected = false;
    private string _connectionMode = "";

    public NetworkService(ILogger<NetworkService> logger)
    {
        _logger = logger;
    }

    public async Task ConnectAsync(string port, CancellationToken cancellationToken = default)
    {
        if (_isConnected)
        {
            await DisconnectAsync();
        }

        if (port.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
        {
            await ConnectSerialAsync(port, cancellationToken);
        }
        else if (int.TryParse(port, out var tcpPort))
        {
            await ConnectTcpAsync(tcpPort, cancellationToken);
        }
        else
        {
            throw new ArgumentException($"Invalid port specification: {port}. Use COMx for serial or port number for TCP.");
        }
    }

    public async Task SendAsync(byte[] data, CancellationToken cancellationToken = default)
    {
        if (!_isConnected)
        {
            throw new InvalidOperationException("Not connected to any port");
        }

        try
        {
            if (_connectionMode == "Serial" && _serialPort?.IsOpen == true)
            {
                _serialPort.Write(data, 0, data.Length);
                _logger.LogDebug("Sent {ByteCount} bytes via serial port", data.Length);
            }
            else if (_connectionMode == "TCP" && _networkStream != null)
            {
                await _networkStream.WriteAsync(data, 0, data.Length, cancellationToken);
                await _networkStream.FlushAsync(cancellationToken);
                _logger.LogDebug("Sent {ByteCount} bytes via TCP", data.Length);
            }
            else
            {
                throw new InvalidOperationException("No active connection available");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending data");
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        try
        {
            if (_serialPort?.IsOpen == true)
            {
                _serialPort.Close();
                _logger.LogInformation("Serial port closed");
            }

            if (_networkStream != null)
            {
                await _networkStream.DisposeAsync();
                _networkStream = null;
            }

            if (_tcpClient != null)
            {
                _tcpClient.Close();
                _tcpClient.Dispose();
                _tcpClient = null;
                _logger.LogInformation("TCP connection closed");
            }

            if (_tcpListener != null)
            {
                _tcpListener.Stop();
                _tcpListener = null;
                _logger.LogInformation("TCP listener stopped");
            }

            _isConnected = false;
            _connectionMode = "";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error during disconnect");
        }
    }

    private async Task ConnectSerialAsync(string portName, CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogInformation("Connecting to serial port {PortName}", portName);

            _serialPort = new SerialPort
            {
                PortName = portName,
                BaudRate = 9600,
                Parity = Parity.None,
                DataBits = 8,
                StopBits = StopBits.One,
                Handshake = Handshake.None,
                ReadTimeout = 5000,
                WriteTimeout = 5000
            };

            _serialPort.Open();

            if (!_serialPort.IsOpen)
            {
                throw new InvalidOperationException($"Failed to open serial port {portName}");
            }

            _isConnected = true;
            _connectionMode = "Serial";
            
            _logger.LogInformation("Connected to serial port {PortName} at {BaudRate} baud", 
                portName, _serialPort.BaudRate);

            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect to serial port {PortName}", portName);
            throw;
        }
    }

    private async Task ConnectTcpAsync(int port, CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogInformation("Starting TCP listener on port {Port}", port);

            _tcpListener = new TcpListener(IPAddress.Any, port);
            _tcpListener.Start();

            _logger.LogInformation("TCP listener started on port {Port}, waiting for connection...", port);

            // Wait for a client to connect
            _tcpClient = await _tcpListener.AcceptTcpClientAsync();
            _networkStream = _tcpClient.GetStream();

            var clientEndpoint = _tcpClient.Client.RemoteEndPoint;
            _logger.LogInformation("TCP client connected from {ClientEndpoint}", clientEndpoint);

            _isConnected = true;
            _connectionMode = "TCP";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start TCP listener on port {Port}", port);
            throw;
        }
    }

    public void Dispose()
    {
        Task.Run(async () => await DisconnectAsync()).Wait();
        _serialPort?.Dispose();
    }
}

/// <summary>
/// Extension methods for network service configuration
/// </summary>
public static class NetworkServiceExtensions
{
    /// <summary>
    /// Configure serial port parameters for specific device types
    /// </summary>
    /// <param name="serialPort">Serial port to configure</param>
    /// <param name="deviceModel">Device model name</param>
    public static void ConfigureForDevice(this SerialPort serialPort, string deviceModel)
    {
        switch (deviceModel)
        {
            case "Maglumi600":
            case "Biossays240Plus":
                serialPort.BaudRate = 9600;
                serialPort.Parity = Parity.None;
                serialPort.DataBits = 8;
                serialPort.StopBits = StopBits.One;
                break;

            case "GenruiKT6600":
                serialPort.BaudRate = 19200;
                serialPort.Parity = Parity.None;
                serialPort.DataBits = 8;
                serialPort.StopBits = StopBits.One;
                break;

            default:
                // Use defaults (9600, 8N1)
                break;
        }
    }

    /// <summary>
    /// Validate port availability before connection
    /// </summary>
    /// <param name="portName">COM port name</param>
    /// <returns>True if port is available</returns>
    public static bool IsSerialPortAvailable(string portName)
    {
        try
        {
            var availablePorts = SerialPort.GetPortNames();
            return availablePorts.Contains(portName, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Check if TCP port is available for listening
    /// </summary>
    /// <param name="port">TCP port number</param>
    /// <returns>True if port is available</returns>
    public static bool IsTcpPortAvailable(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Get list of available COM ports
    /// </summary>
    /// <returns>Array of available COM port names</returns>
    public static string[] GetAvailableSerialPorts()
    {
        try
        {
            return SerialPort.GetPortNames();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}