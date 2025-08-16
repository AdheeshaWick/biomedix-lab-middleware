using Biomedix.Middleware.Protocols.Common;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Simulator.Services;

public interface IDeviceSimulator
{
    Task RunAsync(SimulationOptions options, CancellationToken cancellationToken);
    Task ListSamplesAsync();
    Task ValidateSampleFileAsync(string filePath);
}

public class DeviceSimulator : IDeviceSimulator
{
    private readonly ILogger<DeviceSimulator> _logger;
    private readonly IAstmMessageGenerator _astmGenerator;
    private readonly IHl7MessageGenerator _hl7Generator;
    private readonly INetworkService _networkService;

    public DeviceSimulator(
        ILogger<DeviceSimulator> logger,
        IAstmMessageGenerator astmGenerator,
        IHl7MessageGenerator hl7Generator,
        INetworkService networkService)
    {
        _logger = logger;
        _astmGenerator = astmGenerator;
        _hl7Generator = hl7Generator;
        _networkService = networkService;
    }

    public async Task RunAsync(SimulationOptions options, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting {Protocol} device simulation on port {Port}", options.Protocol, options.Port);
        
        try
        {
            // Load or generate messages
            var messages = await LoadOrGenerateMessagesAsync(options);
            if (!messages.Any())
            {
                _logger.LogError("No messages to simulate");
                return;
            }

            _logger.LogInformation("Loaded {Count} messages for simulation", messages.Count);

            // Connect to output port
            await _networkService.ConnectAsync(options.Port, cancellationToken);
            _logger.LogInformation("Connected to {Port}", options.Port);

            var messageIndex = 0;
            var loopCount = 0;

            do
            {
                if (options.Loop && loopCount > 0)
                {
                    _logger.LogInformation("Starting loop iteration {LoopCount}", loopCount + 1);
                }

                for (int i = 0; i < messages.Count && !cancellationToken.IsCancellationRequested; i++)
                {
                    var message = messages[i];
                    
                    // Add some randomization if requested
                    if (options.Randomize)
                    {
                        message = RandomizeMessage(message, options.Protocol);
                    }

                    // Send message
                    await SendMessageAsync(message, options.Protocol, messageIndex++);
                    
                    // Wait before next message
                    var delay = options.Randomize 
                        ? Random.Shared.Next(options.DelayMs / 2, options.DelayMs * 2)
                        : options.DelayMs;
                    
                    _logger.LogDebug("Waiting {Delay}ms before next message", delay);
                    await Task.Delay(delay, cancellationToken);
                }

                loopCount++;
                
                if (options.Loop && !cancellationToken.IsCancellationRequested)
                {
                    _logger.LogInformation("Completed loop iteration {LoopCount}, continuing...", loopCount);
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken); // Brief pause between loops
                }
                
            } while (options.Loop && !cancellationToken.IsCancellationRequested);

            _logger.LogInformation("Device simulation completed. Sent {MessageCount} messages in {LoopCount} loop(s)", 
                messageIndex, loopCount);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Device simulation cancelled");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during device simulation");
            throw;
        }
        finally
        {
            await _networkService.DisconnectAsync();
        }
    }

    public async Task ListSamplesAsync()
    {
        _logger.LogInformation("Available sample files:");

        var currentDir = Directory.GetCurrentDirectory();
        var sampleDirs = new[]
        {
            Path.Combine(currentDir, "samples"),
            Path.Combine(currentDir, "..", "..", "samples"),
            Path.Combine(currentDir, "..", "..", "..", "samples")
        };

        var foundFiles = false;

        foreach (var sampleDir in sampleDirs.Where(Directory.Exists))
        {
            var astmFiles = Directory.GetFiles(Path.Combine(sampleDir, "astm-samples"), "*.astm")
                .Concat(Directory.GetFiles(Path.Combine(sampleDir, "astm-samples"), "*.txt"));
            
            var hl7Files = Directory.GetFiles(Path.Combine(sampleDir, "hl7-samples"), "*.hl7")
                .Concat(Directory.GetFiles(Path.Combine(sampleDir, "hl7-samples"), "*.txt"));

            if (astmFiles.Any())
            {
                Console.WriteLine("\nASTM Sample Files:");
                foreach (var file in astmFiles)
                {
                    var info = new FileInfo(file);
                    Console.WriteLine($"  {Path.GetFileName(file)} ({info.Length} bytes, {info.LastWriteTime:yyyy-MM-dd})");
                }
                foundFiles = true;
            }

            if (hl7Files.Any())
            {
                Console.WriteLine("\nHL7 Sample Files:");
                foreach (var file in hl7Files)
                {
                    var info = new FileInfo(file);
                    Console.WriteLine($"  {Path.GetFileName(file)} ({info.Length} bytes, {info.LastWriteTime:yyyy-MM-dd})");
                }
                foundFiles = true;
            }
        }

        if (!foundFiles)
        {
            Console.WriteLine("No sample files found. Expected directories:");
            foreach (var dir in sampleDirs)
            {
                Console.WriteLine($"  {dir}");
            }
        }

        await Task.CompletedTask;
    }

    public async Task ValidateSampleFileAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            _logger.LogError("Sample file not found: {FilePath}", filePath);
            return;
        }

        try
        {
            var content = await File.ReadAllTextAsync(filePath);
            var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => !line.TrimStart().StartsWith("#"))
                .ToArray();

            _logger.LogInformation("Validating sample file: {FilePath}", filePath);
            _logger.LogInformation("File contains {LineCount} non-comment lines", lines.Length);

            var protocol = DetectProtocol(lines);
            _logger.LogInformation("Detected protocol: {Protocol}", protocol);

            var messageCount = 0;
            var errorCount = 0;

            if (protocol == "ASTM")
            {
                foreach (var line in lines)
                {
                    try
                    {
                        var frame = ChecksumValidator.GenerateASTMFrame(line.Trim());
                        var isValid = ChecksumValidator.ValidateASTMLRC(frame);
                        
                        if (isValid)
                        {
                            messageCount++;
                            _logger.LogDebug("Valid ASTM message: {Message}", line.Trim()[..Math.Min(50, line.Length)]);
                        }
                        else
                        {
                            errorCount++;
                            _logger.LogWarning("Invalid ASTM message: {Message}", line.Trim()[..Math.Min(50, line.Length)]);
                        }
                    }
                    catch (Exception ex)
                    {
                        errorCount++;
                        _logger.LogError("Error validating ASTM message: {Error}", ex.Message);
                    }
                }
            }
            else if (protocol == "HL7")
            {
                foreach (var line in lines)
                {
                    try
                    {
                        var frame = ChecksumValidator.GenerateHL7MLLPFrame(line.Trim());
                        var isValid = ChecksumValidator.ValidateHL7MLLP(frame);
                        
                        if (isValid)
                        {
                            messageCount++;
                            _logger.LogDebug("Valid HL7 message: {Message}", line.Trim()[..Math.Min(50, line.Length)]);
                        }
                        else
                        {
                            errorCount++;
                            _logger.LogWarning("Invalid HL7 message: {Message}", line.Trim()[..Math.Min(50, line.Length)]);
                        }
                    }
                    catch (Exception ex)
                    {
                        errorCount++;
                        _logger.LogError("Error validating HL7 message: {Error}", ex.Message);
                    }
                }
            }
            else
            {
                _logger.LogError("Unable to detect protocol from sample file");
                return;
            }

            _logger.LogInformation("Validation completed: {ValidCount} valid messages, {ErrorCount} errors", 
                messageCount, errorCount);
            
            if (errorCount == 0)
            {
                Console.WriteLine("✅ Sample file is valid and ready for simulation");
            }
            else
            {
                Console.WriteLine("⚠️  Sample file has validation errors - simulation may not work correctly");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error validating sample file");
        }
    }

    private async Task<List<string>> LoadOrGenerateMessagesAsync(SimulationOptions options)
    {
        if (!string.IsNullOrEmpty(options.SampleFile))
        {
            return await LoadSampleFileAsync(options.SampleFile);
        }

        return options.Protocol.ToUpperInvariant() switch
        {
            "ASTM" => await _astmGenerator.GenerateMessagesAsync(options.DeviceModel, options.SampleCount),
            "HL7" => await _hl7Generator.GenerateMessagesAsync(options.DeviceModel, options.SampleCount),
            _ => throw new ArgumentException($"Unsupported protocol: {options.Protocol}")
        };
    }

    private async Task<List<string>> LoadSampleFileAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Sample file not found: {filePath}");
        }

        var content = await File.ReadAllTextAsync(filePath);
        var messages = content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.TrimStart().StartsWith("#") && !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Trim())
            .ToList();

        _logger.LogInformation("Loaded {MessageCount} messages from {FilePath}", messages.Count, filePath);
        return messages;
    }

    private async Task SendMessageAsync(string message, string protocol, int messageIndex)
    {
        try
        {
            byte[] frame;

            if (protocol.Equals("ASTM", StringComparison.OrdinalIgnoreCase))
            {
                frame = ChecksumValidator.GenerateASTMFrame(message);
                _logger.LogDebug("Sending ASTM message {Index}: {Message}", messageIndex, message[..Math.Min(50, message.Length)]);
            }
            else if (protocol.Equals("HL7", StringComparison.OrdinalIgnoreCase))
            {
                frame = ChecksumValidator.GenerateHL7MLLPFrame(message);
                _logger.LogDebug("Sending HL7 message {Index}: {Message}", messageIndex, message[..Math.Min(50, message.Length)]);
            }
            else
            {
                throw new ArgumentException($"Unsupported protocol: {protocol}");
            }

            await _networkService.SendAsync(frame);
            _logger.LogInformation("Sent message {Index} ({Length} bytes)", messageIndex, frame.Length);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending message {Index}", messageIndex);
            throw;
        }
    }

    private string RandomizeMessage(string message, string protocol)
    {
        // Basic randomization - can be enhanced based on protocol
        if (protocol.Equals("ASTM", StringComparison.OrdinalIgnoreCase))
        {
            return RandomizeASTMMessage(message);
        }
        else if (protocol.Equals("HL7", StringComparison.OrdinalIgnoreCase))
        {
            return RandomizeHL7Message(message);
        }

        return message;
    }

    private string RandomizeASTMMessage(string message)
    {
        // Randomize sample ID and timestamp in ASTM messages
        var parts = message.Split('|');
        if (parts.Length > 2 && parts[0].EndsWith('R')) // Result record
        {
            // Randomize sample ID (if present)
            if (parts.Length > 2)
            {
                parts[2] = $"SIM{Random.Shared.Next(1000, 9999)}";
            }
            
            // Update timestamp to current time
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 14 && parts[i].All(char.IsDigit))
                {
                    parts[i] = DateTime.Now.ToString("yyyyMMddHHmmss");
                    break;
                }
            }
        }

        return string.Join("|", parts);
    }

    private string RandomizeHL7Message(string message)
    {
        // Basic HL7 randomization
        if (message.StartsWith("MSH"))
        {
            var segments = message.Split('\r');
            for (int i = 0; i < segments.Length; i++)
            {
                if (segments[i].StartsWith("MSH"))
                {
                    var fields = segments[i].Split('|');
                    if (fields.Length > 9)
                    {
                        // Randomize control ID
                        fields[9] = $"SIM{Random.Shared.Next(100000, 999999)}";
                    }
                    if (fields.Length > 6)
                    {
                        // Update timestamp
                        fields[6] = DateTime.Now.ToString("yyyyMMddHHmmss");
                    }
                    segments[i] = string.Join("|", fields);
                }
            }
            return string.Join("\r", segments);
        }

        return message;
    }

    private string DetectProtocol(string[] lines)
    {
        foreach (var line in lines.Take(5)) // Check first few lines
        {
            if (line.StartsWith("MSH") || line.Contains("^~\\&"))
            {
                return "HL7";
            }
            if (line.Contains('|') && (line.Contains('H') || line.Contains('R') || line.Contains('P')))
            {
                return "ASTM";
            }
        }

        return "Unknown";
    }
}