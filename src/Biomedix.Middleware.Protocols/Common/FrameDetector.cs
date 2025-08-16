using System.Text;
using Biomedix.Middleware.Core.Models.Configuration;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Protocols.Common;

/// <summary>
/// Detects and extracts message frames from incoming byte streams
/// </summary>
public class FrameDetector
{
    private readonly ILogger<FrameDetector> _logger;
    private readonly FramingConfiguration _config;
    private readonly List<byte> _buffer = new();
    private readonly int _maxBufferSize;

    /// <summary>
    /// Event fired when a complete frame is detected
    /// </summary>
    public event EventHandler<FrameDetectedEventArgs>? FrameDetected;

    /// <summary>
    /// Event fired when an incomplete or corrupted frame is detected
    /// </summary>
    public event EventHandler<FrameErrorEventArgs>? FrameError;

    public FrameDetector(ILogger<FrameDetector> logger, FramingConfiguration config, int maxBufferSize = 65536)
    {
        _logger = logger;
        _config = config;
        _maxBufferSize = maxBufferSize;
    }

    /// <summary>
    /// Process incoming bytes and detect complete frames
    /// </summary>
    /// <param name="data">Raw bytes from device</param>
    public void ProcessBytes(ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            _buffer.Add(b);

            // Prevent buffer overflow
            if (_buffer.Count > _maxBufferSize)
            {
                _logger.LogWarning("Frame buffer overflow, clearing buffer");
                OnFrameError(new FrameErrorEventArgs
                {
                    ErrorType = FrameErrorType.BufferOverflow,
                    Message = "Buffer size exceeded maximum allowed size",
                    PartialData = _buffer.ToArray()
                });
                _buffer.Clear();
                continue;
            }

            // Check for complete frames
            TryExtractFrames();
        }
    }

    /// <summary>
    /// Reset the frame detector and clear any buffered data
    /// </summary>
    public void Reset()
    {
        _buffer.Clear();
        _logger.LogDebug("Frame detector reset");
    }

    /// <summary>
    /// Get current buffer statistics
    /// </summary>
    /// <returns>Buffer statistics</returns>
    public FrameBufferStats GetBufferStats()
    {
        return new FrameBufferStats
        {
            BufferSize = _buffer.Count,
            MaxBufferSize = _maxBufferSize,
            BufferUtilization = (double)_buffer.Count / _maxBufferSize
        };
    }

    private void TryExtractFrames()
    {
        while (true)
        {
            var frame = ExtractNextFrame();
            if (frame == null)
                break;

            OnFrameDetected(new FrameDetectedEventArgs
            {
                FrameData = frame,
                DetectedAt = DateTime.UtcNow
            });
        }
    }

    private byte[]? ExtractNextFrame()
    {
        if (_buffer.Count < 3) // Minimum frame: STX + content + ETX
            return null;

        // Look for STX
        var stxIndex = _buffer.IndexOf(_config.Stx);
        if (stxIndex == -1)
        {
            // No STX found, clear buffer up to last few bytes to avoid missing split STX
            if (_buffer.Count > 10)
            {
                var bytesToRemove = _buffer.Count - 5;
                _buffer.RemoveRange(0, bytesToRemove);
                _logger.LogDebug("Cleared {BytesToRemove} bytes from buffer, no STX found", bytesToRemove);
            }
            return null;
        }

        // Remove any bytes before STX
        if (stxIndex > 0)
        {
            _buffer.RemoveRange(0, stxIndex);
            _logger.LogDebug("Removed {BytesRemoved} bytes before STX", stxIndex);
            stxIndex = 0;
        }

        // Look for ETX after STX
        var etxIndex = -1;
        for (var i = stxIndex + 1; i < _buffer.Count; i++)
        {
            if (_buffer[i] == _config.Etx)
            {
                etxIndex = i;
                break;
            }
        }

        if (etxIndex == -1)
        {
            // ETX not found yet, wait for more data
            return null;
        }

        // Extract frame including potential checksum
        var frameEnd = etxIndex + 1;
        
        // Check if there's a checksum byte after ETX
        if (frameEnd < _buffer.Count)
        {
            // Include checksum in frame
            frameEnd++;
        }

        var frameData = _buffer.GetRange(0, frameEnd).ToArray();
        _buffer.RemoveRange(0, frameEnd);

        _logger.LogDebug("Extracted frame of {FrameLength} bytes", frameData.Length);

        return frameData;
    }

    /// <summary>
    /// Extract frame for HL7 MLLP (different framing)
    /// </summary>
    /// <returns>HL7 message frame or null if incomplete</returns>
    private byte[]? ExtractHL7Frame()
    {
        if (_buffer.Count < 3) // Minimum: <VT> + content + <FS><CR>
            return null;

        // HL7 MLLP format: <VT>message<FS><CR>
        // VT = 0x0B (Vertical Tab), FS = 0x1C (File Separator)
        const byte VT = 0x0B;
        const byte FS = 0x1C;

        var vtIndex = _buffer.IndexOf(VT);
        if (vtIndex == -1)
        {
            // No VT found, clear old data
            if (_buffer.Count > 10)
            {
                var bytesToRemove = _buffer.Count - 5;
                _buffer.RemoveRange(0, bytesToRemove);
            }
            return null;
        }

        // Remove bytes before VT
        if (vtIndex > 0)
        {
            _buffer.RemoveRange(0, vtIndex);
            vtIndex = 0;
        }

        // Look for FS + CR sequence
        for (var i = vtIndex + 1; i < _buffer.Count - 1; i++)
        {
            if (_buffer[i] == FS && _buffer[i + 1] == _config.Cr)
            {
                var frameLength = i + 2;
                var frameData = _buffer.GetRange(0, frameLength).ToArray();
                _buffer.RemoveRange(0, frameLength);

                _logger.LogDebug("Extracted HL7 frame of {FrameLength} bytes", frameData.Length);
                return frameData;
            }
        }

        return null; // Incomplete frame
    }

    private void OnFrameDetected(FrameDetectedEventArgs e)
    {
        FrameDetected?.Invoke(this, e);
    }

    private void OnFrameError(FrameErrorEventArgs e)
    {
        FrameError?.Invoke(this, e);
    }
}

/// <summary>
/// Event arguments for frame detection
/// </summary>
public class FrameDetectedEventArgs : EventArgs
{
    /// <summary>
    /// Complete frame data
    /// </summary>
    public required byte[] FrameData { get; init; }

    /// <summary>
    /// When frame was detected
    /// </summary>
    public DateTime DetectedAt { get; init; }

    /// <summary>
    /// Frame content as string (for debugging)
    /// </summary>
    public string FrameContent => Encoding.ASCII.GetString(FrameData.Where(b => b >= 32 && b <= 126).ToArray());
}

/// <summary>
/// Event arguments for frame errors
/// </summary>
public class FrameErrorEventArgs : EventArgs
{
    /// <summary>
    /// Type of frame error
    /// </summary>
    public FrameErrorType ErrorType { get; init; }

    /// <summary>
    /// Error message
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Partial frame data if available
    /// </summary>
    public byte[]? PartialData { get; init; }

    /// <summary>
    /// When error occurred
    /// </summary>
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Types of frame errors
/// </summary>
public enum FrameErrorType
{
    /// <summary>
    /// Buffer overflow
    /// </summary>
    BufferOverflow,

    /// <summary>
    /// Malformed frame
    /// </summary>
    MalformedFrame,

    /// <summary>
    /// Timeout waiting for frame completion
    /// </summary>
    Timeout,

    /// <summary>
    /// Invalid frame length
    /// </summary>
    InvalidLength
}

/// <summary>
/// Frame buffer statistics
/// </summary>
public class FrameBufferStats
{
    /// <summary>
    /// Current buffer size in bytes
    /// </summary>
    public int BufferSize { get; init; }

    /// <summary>
    /// Maximum buffer size
    /// </summary>
    public int MaxBufferSize { get; init; }

    /// <summary>
    /// Buffer utilization (0.0 to 1.0)
    /// </summary>
    public double BufferUtilization { get; init; }

    /// <summary>
    /// Whether buffer is near capacity
    /// </summary>
    public bool IsNearCapacity => BufferUtilization > 0.8;
}