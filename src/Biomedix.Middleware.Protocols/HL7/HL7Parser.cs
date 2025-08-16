using System.Text;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models.Configuration;
using Biomedix.Middleware.Protocols.Common;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Protocols.HL7;

/// <summary>
/// Parser for HL7 (Health Level 7) protocol messages
/// </summary>
public class HL7Parser : IProtocolParser
{
    private readonly ILogger<HL7Parser> _logger;
    private readonly FrameDetector _frameDetector;
    private ProtocolConfiguration? _configuration;
    private readonly Queue<ParsedMessage> _pendingMessages = new();

    public string ProtocolType => "HL7";

    // HL7 standard delimiters
    private const char FieldSeparator = '|';
    private const char ComponentSeparator = '^';
    private const char RepetitionSeparator = '~';
    private const char EscapeCharacter = '\\';
    private const char SubComponentSeparator = '&';

    public HL7Parser(ILogger<HL7Parser> logger)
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
        _logger.LogInformation("HL7 parser initialized with checksum type: {ChecksumType}", configuration.Checksum);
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
        // HL7 MLLP doesn't use checksums, just validate framing
        return ChecksumValidator.ValidateHL7MLLP(message);
    }

    public byte[] GenerateAcknowledgment(ParsedMessage message, bool isPositive)
    {
        // Generate HL7 ACK message
        var controlId = message.Content.GetValueOrDefault("ControlId", "00000")?.ToString() ?? "00000";
        var processingId = "P"; // Production
        var versionId = "2.5";

        var timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var ackCode = isPositive ? "AA" : "AE"; // Application Accept / Application Error
        var textMessage = isPositive ? "Message accepted" : "Message rejected";

        var ackMessage = $"MSH|^~\\&|LAB|MIDDLEWARE|SENDER|DEVICE|{timestamp}||ACK^R01^ACK|{controlId}|{processingId}|{versionId}\r" +
                        $"MSA|{ackCode}|{controlId}|{textMessage}\r";

        return ChecksumValidator.GenerateHL7MLLPFrame(ackMessage);
    }

    public bool IsCompleteResult(ParsedMessage message)
    {
        // Check if this is an ORU (Observational Result) message with OBX segments
        if (message.MessageType.StartsWith("ORU") && message.Content.ContainsKey("OBXSegments"))
        {
            return true;
        }

        return false;
    }

    public void Reset()
    {
        _frameDetector.Reset();
        _pendingMessages.Clear();
        _logger.LogDebug("HL7 parser reset");
    }

    private void OnFrameDetected(object? sender, FrameDetectedEventArgs e)
    {
        try
        {
            var isValid = ValidateChecksum(e.FrameData);
            if (!isValid)
            {
                _logger.LogWarning("Invalid HL7 MLLP framing");
                return;
            }

            var messageContent = ChecksumValidator.ExtractHL7Message(e.FrameData);
            var parsedMessage = ParseHL7Message(messageContent, e.FrameData, isValid);
            
            if (parsedMessage != null)
            {
                _pendingMessages.Enqueue(parsedMessage);
                _logger.LogDebug("Parsed HL7 {MessageType} message", parsedMessage.MessageType);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error parsing HL7 frame");
        }
    }

    private void OnFrameError(object? sender, FrameErrorEventArgs e)
    {
        _logger.LogWarning("HL7 frame error: {ErrorType} - {Message}", e.ErrorType, e.Message);
    }

    private ParsedMessage? ParseHL7Message(byte[] messageContent, byte[] rawFrame, bool checksumValid)
    {
        var messageString = Encoding.ASCII.GetString(messageContent);
        var segments = messageString.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        if (segments.Length == 0)
            return null;

        var content = new Dictionary<string, object>
        {
            ["RawMessage"] = messageString,
            ["SegmentCount"] = segments.Length
        };

        string messageType = "Unknown";
        string? controlId = null;

        // Parse each segment
        foreach (var segment in segments)
        {
            var segmentType = segment.Length >= 3 ? segment[..3] : segment;
            
            switch (segmentType)
            {
                case "MSH":
                    ParseMSHSegment(segment, content);
                    messageType = content.GetValueOrDefault("MessageType")?.ToString() ?? "Unknown";
                    controlId = content.GetValueOrDefault("ControlId")?.ToString();
                    break;
                    
                case "PID":
                    ParsePIDSegment(segment, content);
                    break;
                    
                case "OBR":
                    ParseOBRSegment(segment, content);
                    break;
                    
                case "OBX":
                    ParseOBXSegment(segment, content);
                    break;
                    
                case "NTE":
                    ParseNTESegment(segment, content);
                    break;
                    
                default:
                    // Store unknown segments
                    if (!content.ContainsKey("UnknownSegments"))
                        content["UnknownSegments"] = new List<string>();
                    ((List<string>)content["UnknownSegments"]).Add(segment);
                    break;
            }
        }

        return new ParsedMessage
        {
            MessageType = messageType,
            RawBytes = rawFrame,
            Content = content,
            SequenceNumber = null, // HL7 doesn't use frame sequence numbers like ASTM
            ChecksumValid = checksumValid,
            IsFinalMessage = true, // Each HL7 message is complete
            Metadata = new Dictionary<string, object>
            {
                ["Protocol"] = "HL7",
                ["MessageLength"] = messageContent.Length,
                ["ControlId"] = controlId ?? "Unknown",
                ["SegmentCount"] = segments.Length
            }
        };
    }

    private static void ParseMSHSegment(string segment, Dictionary<string, object> content)
    {
        // MSH|^~\&|SENDING_APP|SENDING_FACILITY|RECEIVING_APP|RECEIVING_FACILITY|TIMESTAMP||MSG_TYPE|CONTROL_ID|PROCESSING_ID|VERSION_ID
        var fields = segment.Split(FieldSeparator);
        
        if (fields.Length > 2) content["SendingApplication"] = fields[2];
        if (fields.Length > 3) content["SendingFacility"] = fields[3];
        if (fields.Length > 4) content["ReceivingApplication"] = fields[4];
        if (fields.Length > 5) content["ReceivingFacility"] = fields[5];
        if (fields.Length > 6) content["Timestamp"] = fields[6];
        if (fields.Length > 8) 
        {
            var messageType = fields[8];
            content["MessageType"] = messageType;
            
            // Parse message type components (MSG_TYPE^EVENT_TYPE^MSG_STRUCTURE)
            var msgComponents = messageType.Split(ComponentSeparator);
            if (msgComponents.Length > 0) content["MessageCode"] = msgComponents[0];
            if (msgComponents.Length > 1) content["EventType"] = msgComponents[1];
            if (msgComponents.Length > 2) content["MessageStructure"] = msgComponents[2];
        }
        if (fields.Length > 9) content["ControlId"] = fields[9];
        if (fields.Length > 10) content["ProcessingId"] = fields[10];
        if (fields.Length > 11) content["VersionId"] = fields[11];
    }

    private static void ParsePIDSegment(string segment, Dictionary<string, object> content)
    {
        // PID|1||PATIENT_ID||LAST^FIRST^MIDDLE||YYYYMMDD|SEX
        var fields = segment.Split(FieldSeparator);
        
        if (fields.Length > 1) content["SetId"] = fields[1];
        if (fields.Length > 3) content["PatientId"] = fields[3];
        if (fields.Length > 5) 
        {
            var patientName = fields[5];
            content["PatientName"] = patientName;
            
            var nameComponents = patientName.Split(ComponentSeparator);
            if (nameComponents.Length > 0) content["LastName"] = nameComponents[0];
            if (nameComponents.Length > 1) content["FirstName"] = nameComponents[1];
            if (nameComponents.Length > 2) content["MiddleName"] = nameComponents[2];
        }
        if (fields.Length > 7) content["BirthDate"] = fields[7];
        if (fields.Length > 8) content["Sex"] = fields[8];
    }

    private static void ParseOBRSegment(string segment, Dictionary<string, object> content)
    {
        // OBR|1|ORDER_ID|FILLER_ORDER_ID|UNIVERSAL_SERVICE_ID|PRIORITY|OBSERVATION_DATE_TIME
        var fields = segment.Split(FieldSeparator);
        
        if (fields.Length > 1) content["SetId"] = fields[1];
        if (fields.Length > 2) content["PlacerOrderNumber"] = fields[2];
        if (fields.Length > 3) content["FillerOrderNumber"] = fields[3];
        if (fields.Length > 4) 
        {
            var serviceId = fields[4];
            content["UniversalServiceId"] = serviceId;
            
            var serviceComponents = serviceId.Split(ComponentSeparator);
            if (serviceComponents.Length > 0) content["ServiceCode"] = serviceComponents[0];
            if (serviceComponents.Length > 1) content["ServiceName"] = serviceComponents[1];
        }
        if (fields.Length > 5) content["Priority"] = fields[5];
        if (fields.Length > 7) content["ObservationDateTime"] = fields[7];
        if (fields.Length > 14) content["SpecimenReceivedDateTime"] = fields[14];
        if (fields.Length > 15) content["SpecimenSource"] = fields[15];
    }

    private static void ParseOBXSegment(string segment, Dictionary<string, object> content)
    {
        // OBX|1|DATA_TYPE|OBSERVATION_ID|SUB_ID|OBSERVATION_VALUE|UNITS|REFERENCE_RANGE|ABNORMAL_FLAGS|PROBABILITY|NATURE_OF_ABNORMAL_TEST|OBSERVATION_RESULT_STATUS|EFFECTIVE_DATE
        var fields = segment.Split(FieldSeparator);
        
        // Store multiple OBX segments
        if (!content.ContainsKey("OBXSegments"))
            content["OBXSegments"] = new List<Dictionary<string, object>>();
        
        var obxData = new Dictionary<string, object>();
        
        if (fields.Length > 1) obxData["SetId"] = fields[1];
        if (fields.Length > 2) obxData["ValueType"] = fields[2];
        if (fields.Length > 3) 
        {
            var observationId = fields[3];
            obxData["ObservationId"] = observationId;
            
            var obsComponents = observationId.Split(ComponentSeparator);
            if (obsComponents.Length > 0) obxData["TestCode"] = obsComponents[0];
            if (obsComponents.Length > 1) obxData["TestName"] = obsComponents[1];
        }
        if (fields.Length > 4) obxData["SubId"] = fields[4];
        if (fields.Length > 5) obxData["ObservationValue"] = fields[5];
        if (fields.Length > 6) obxData["Units"] = fields[6];
        if (fields.Length > 7) obxData["ReferenceRange"] = fields[7];
        if (fields.Length > 8) obxData["AbnormalFlags"] = fields[8];
        if (fields.Length > 11) obxData["ObservationResultStatus"] = fields[11];
        if (fields.Length > 14) obxData["EffectiveDateTime"] = fields[14];
        
        ((List<Dictionary<string, object>>)content["OBXSegments"]).Add(obxData);
    }

    private static void ParseNTESegment(string segment, Dictionary<string, object> content)
    {
        // NTE|1|L|COMMENT_TEXT
        var fields = segment.Split(FieldSeparator);
        
        if (!content.ContainsKey("Comments"))
            content["Comments"] = new List<string>();
        
        if (fields.Length > 3)
            ((List<string>)content["Comments"]).Add(fields[3]);
    }

    /// <summary>
    /// Parse HL7 timestamp to DateTime
    /// </summary>
    /// <param name="hl7Timestamp">HL7 timestamp string (YYYYMMDDHHMMSS or variations)</param>
    /// <returns>Parsed DateTime or null if invalid</returns>
    public static DateTime? ParseHL7Timestamp(string? hl7Timestamp)
    {
        if (string.IsNullOrWhiteSpace(hl7Timestamp))
            return null;

        // Remove any non-digit characters
        var digits = new string(hl7Timestamp.Where(char.IsDigit).ToArray());

        return digits.Length switch
        {
            8 => DateTime.TryParseExact(digits, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var date8) ? date8 : null,
            10 => DateTime.TryParseExact(digits, "yyyyMMddHH", null, System.Globalization.DateTimeStyles.None, out var date10) ? date10 : null,
            12 => DateTime.TryParseExact(digits, "yyyyMMddHHmm", null, System.Globalization.DateTimeStyles.None, out var date12) ? date12 : null,
            14 => DateTime.TryParseExact(digits, "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.None, out var date14) ? date14 : null,
            _ => null
        };
    }

    /// <summary>
    /// Format DateTime to HL7 timestamp
    /// </summary>
    /// <param name="dateTime">DateTime to format</param>
    /// <returns>HL7 timestamp string</returns>
    public static string FormatHL7Timestamp(DateTime dateTime)
    {
        return dateTime.ToString("yyyyMMddHHmmss");
    }

    /// <summary>
    /// Escape HL7 special characters
    /// </summary>
    /// <param name="text">Text to escape</param>
    /// <returns>Escaped text</returns>
    public static string EscapeHL7Text(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        return text
            .Replace("\\", "\\E\\")  // Escape character
            .Replace("|", "\\F\\")   // Field separator
            .Replace("^", "\\S\\")   // Component separator
            .Replace("&", "\\T\\")   // Sub-component separator
            .Replace("~", "\\R\\")   // Repetition separator
            .Replace("\r", "\\X0D\\") // Carriage return
            .Replace("\n", "\\X0A\\"); // Line feed
    }

    /// <summary>
    /// Unescape HL7 special characters
    /// </summary>
    /// <param name="text">Text to unescape</param>
    /// <returns>Unescaped text</returns>
    public static string UnescapeHL7Text(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        return text
            .Replace("\\F\\", "|")    // Field separator
            .Replace("\\S\\", "^")    // Component separator
            .Replace("\\T\\", "&")    // Sub-component separator
            .Replace("\\R\\", "~")    // Repetition separator
            .Replace("\\X0D\\", "\r") // Carriage return
            .Replace("\\X0A\\", "\n") // Line feed
            .Replace("\\E\\", "\\");  // Escape character (must be last)
    }
}