using System.Text;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models.Configuration;
using Biomedix.Middleware.Protocols.Common;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Protocols.ASTM;

/// <summary>
/// Parser for ASTM (American Society for Testing and Materials) protocol messages
/// </summary>
public class ASTMParser : IProtocolParser
{
    private readonly ILogger<ASTMParser> _logger;
    private readonly FrameDetector _frameDetector;
    private ProtocolConfiguration? _configuration;
    private readonly Queue<ParsedMessage> _pendingMessages = new();
    private readonly Dictionary<int, List<ParsedMessage>> _batchMessages = new();

    public string ProtocolType => "ASTM";

    public ASTMParser(ILogger<ASTMParser> logger)
    {
        _logger = logger;
        _frameDetector = new FrameDetector(
            logger.CreateLogger<FrameDetector>(),
            new FramingConfiguration(), // Will be updated in Initialize
            65536);

        _frameDetector.FrameDetected += OnFrameDetected;
        _frameDetector.FrameError += OnFrameError;
    }

    public void Initialize(ProtocolConfiguration configuration)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger.LogInformation("ASTM parser initialized with checksum type: {ChecksumType}", configuration.Checksum);
    }

    public IEnumerable<ParsedMessage> ProcessBytes(ReadOnlySpan<byte> data)
    {
        _frameDetector.ProcessBytes(data);

        // Return any pending complete messages
        var messages = new List<ParsedMessage>();
        while (_pendingMessages.TryDequeue(out var message))
        {
            messages.Add(message);
        }

        return messages;
    }

    public bool ValidateChecksum(ReadOnlySpan<byte> message)
    {
        if (_configuration?.Checksum?.Equals("None", StringComparison.OrdinalIgnoreCase) == true)
            return true;

        return ChecksumValidator.ValidateASTMLRC(message);
    }

    public byte[] GenerateAcknowledgment(ParsedMessage message, bool isPositive)
    {
        var ackByte = isPositive ? _configuration?.Framing.Ack ?? 0x06 : _configuration?.Framing.Nak ?? 0x15;
        return new[] { ackByte };
    }

    public bool IsCompleteResult(ParsedMessage message)
    {
        if (message.MessageType == "L")
        {
            // L records indicate end of transmission
            return true;
        }

        // Check if this is a result record with all required data
        if (message.MessageType == "R" && message.Content.ContainsKey("TestCode") && message.Content.ContainsKey("Result"))
        {
            return true;
        }

        return false;
    }

    public void Reset()
    {
        _frameDetector.Reset();
        _pendingMessages.Clear();
        _batchMessages.Clear();
        _logger.LogDebug("ASTM parser reset");
    }

    private void OnFrameDetected(object? sender, FrameDetectedEventArgs e)
    {
        try
        {
            var isValid = ValidateChecksum(e.FrameData);
            if (!isValid)
            {
                _logger.LogWarning("Invalid checksum in ASTM frame");
                return;
            }

            var messageContent = ChecksumValidator.ExtractASTMMessage(e.FrameData);
            var parsedMessage = ParseASTMMessage(messageContent, e.FrameData, isValid);
            
            if (parsedMessage != null)
            {
                _pendingMessages.Enqueue(parsedMessage);
                _logger.LogDebug("Parsed ASTM {MessageType} message", parsedMessage.MessageType);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error parsing ASTM frame");
        }
    }

    private void OnFrameError(object? sender, FrameErrorEventArgs e)
    {
        _logger.LogWarning("ASTM frame error: {ErrorType} - {Message}", e.ErrorType, e.Message);
    }

    private ParsedMessage? ParseASTMMessage(byte[] messageContent, byte[] rawFrame, bool checksumValid)
    {
        var messageString = Encoding.ASCII.GetString(messageContent);
        
        if (messageString.Length < 2)
            return null;

        // ASTM messages start with frame number and record type
        var frameNumber = messageString[0];
        var recordType = messageString[1];

        var content = new Dictionary<string, object>
        {
            ["FrameNumber"] = frameNumber,
            ["RecordType"] = recordType.ToString(),
            ["RawMessage"] = messageString
        };

        // Parse based on record type
        var fields = messageString.Split('|');
        
        switch (recordType)
        {
            case 'H': // Header record
                ParseHeaderRecord(fields, content);
                break;
                
            case 'P': // Patient record
                ParsePatientRecord(fields, content);
                break;
                
            case 'O': // Order record
                ParseOrderRecord(fields, content);
                break;
                
            case 'R': // Result record
                ParseResultRecord(fields, content);
                break;
                
            case 'C': // Comment record
                ParseCommentRecord(fields, content);
                break;
                
            case 'L': // Termination record
                ParseTerminationRecord(fields, content);
                break;
                
            default:
                _logger.LogWarning("Unknown ASTM record type: {RecordType}", recordType);
                content["Unknown"] = true;
                break;
        }

        return new ParsedMessage
        {
            MessageType = recordType.ToString(),
            RawBytes = rawFrame,
            Content = content,
            SequenceNumber = char.IsDigit(frameNumber) ? frameNumber - '0' : null,
            ChecksumValid = checksumValid,
            IsFinalMessage = recordType == 'L',
            Metadata = new Dictionary<string, object>
            {
                ["Protocol"] = "ASTM",
                ["FrameNumber"] = frameNumber,
                ["MessageLength"] = messageContent.Length
            }
        };
    }

    private static void ParseHeaderRecord(string[] fields, Dictionary<string, object> content)
    {
        // H|COMPONENT^1.2.3^LAB^1.0|
        if (fields.Length > 1) content["SendingApplication"] = fields[1];
        if (fields.Length > 2) content["SendingFacility"] = fields[2];
        if (fields.Length > 3) content["ProcessingId"] = fields[3];
        if (fields.Length > 4) content["VersionId"] = fields[4];
        if (fields.Length > 13) content["Timestamp"] = fields[13];
    }

    private static void ParsePatientRecord(string[] fields, Dictionary<string, object> content)
    {
        // P|1||PATIENT_ID||LAST^FIRST||YYYYMMDD|SEX|
        if (fields.Length > 1) content["SequenceNumber"] = fields[1];
        if (fields.Length > 2) content["PracticeAssignedPatientId"] = fields[2];
        if (fields.Length > 3) content["PatientId"] = fields[3];
        if (fields.Length > 5) content["PatientName"] = fields[5];
        if (fields.Length > 7) content["BirthDate"] = fields[7];
        if (fields.Length > 8) content["Sex"] = fields[8];
    }

    private static void ParseOrderRecord(string[] fields, Dictionary<string, object> content)
    {
        // O|1|SAMPLE_ID|^TEST_CODE|R|YYYYMMDDHHMMSS|
        if (fields.Length > 1) content["SequenceNumber"] = fields[1];
        if (fields.Length > 2) content["SpecimenId"] = fields[2];
        if (fields.Length > 3)
        {
            var testInfo = fields[3].Split('^');
            if (testInfo.Length > 1) content["TestCode"] = testInfo[1];
        }
        if (fields.Length > 4) content["Priority"] = fields[4];
        if (fields.Length > 6) content["OrderDateTime"] = fields[6];
        if (fields.Length > 11) content["SpecimenType"] = fields[11];
    }

    private static void ParseResultRecord(string[] fields, Dictionary<string, object> content)
    {
        // R|1|^TEST_CODE|RESULT_VALUE|UNITS|REFERENCE_RANGE|FLAGS|YYYYMMDDHHMMSS|INSTRUMENT|OPERATOR|
        if (fields.Length > 1) content["SequenceNumber"] = fields[1];
        if (fields.Length > 2)
        {
            var testInfo = fields[2].Split('^');
            if (testInfo.Length > 1) content["TestCode"] = testInfo[1];
            if (testInfo.Length > 2) content["TestName"] = testInfo[2];
        }
        if (fields.Length > 3) content["Result"] = fields[3];
        if (fields.Length > 4) content["Units"] = fields[4];
        if (fields.Length > 5) content["ReferenceRange"] = fields[5];
        if (fields.Length > 6) content["Flags"] = fields[6];
        if (fields.Length > 12) content["ResultDateTime"] = fields[12];
        if (fields.Length > 13) content["InstrumentId"] = fields[13];
        if (fields.Length > 14) content["OperatorId"] = fields[14];
    }

    private static void ParseCommentRecord(string[] fields, Dictionary<string, object> content)
    {
        // C|1|I|COMMENT_TEXT|
        if (fields.Length > 1) content["SequenceNumber"] = fields[1];
        if (fields.Length > 2) content["CommentSource"] = fields[2];
        if (fields.Length > 3) content["CommentText"] = fields[3];
        if (fields.Length > 4) content["CommentType"] = fields[4];
    }

    private static void ParseTerminationRecord(string[] fields, Dictionary<string, object> content)
    {
        // L|1|N|
        if (fields.Length > 1) content["SequenceNumber"] = fields[1];
        if (fields.Length > 2) content["TerminationCode"] = fields[2];
        content["IsEndOfTransmission"] = true;
    }

    /// <summary>
    /// Parse ASTM timestamp to DateTime
    /// </summary>
    /// <param name="astmTimestamp">ASTM timestamp string (YYYYMMDDHHMMSS)</param>
    /// <returns>Parsed DateTime or null if invalid</returns>
    public static DateTime? ParseASTMTimestamp(string? astmTimestamp)
    {
        if (string.IsNullOrWhiteSpace(astmTimestamp))
            return null;

        // Remove any non-digit characters
        var digits = new string(astmTimestamp.Where(char.IsDigit).ToArray());

        return digits.Length switch
        {
            8 => DateTime.TryParseExact(digits, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var date8) ? date8 : null,
            12 => DateTime.TryParseExact(digits, "yyyyMMddHHmm", null, System.Globalization.DateTimeStyles.None, out var date12) ? date12 : null,
            14 => DateTime.TryParseExact(digits, "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.None, out var date14) ? date14 : null,
            _ => null
        };
    }

    /// <summary>
    /// Format DateTime to ASTM timestamp
    /// </summary>
    /// <param name="dateTime">DateTime to format</param>
    /// <returns>ASTM timestamp string</returns>
    public static string FormatASTMTimestamp(DateTime dateTime)
    {
        return dateTime.ToString("yyyyMMddHHmmss");
    }
}