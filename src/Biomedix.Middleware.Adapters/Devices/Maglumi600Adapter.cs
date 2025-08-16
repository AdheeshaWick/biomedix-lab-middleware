using System.Text;
using Biomedix.Middleware.Adapters.Common;
using Biomedix.Middleware.Core.Constants;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models;
using Biomedix.Middleware.Core.Models.Configuration;
using Biomedix.Middleware.Protocols.ASTM;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Adapters.Devices;

/// <summary>
/// Device adapter for Snibe Maglumi 600 Immunoassay Analyzer
/// </summary>
public class Maglumi600Adapter : BaseDeviceAdapter
{
    public override string DeviceModel => DeviceModels.Maglumi600;

    public Maglumi600Adapter(
        ILogger<Maglumi600Adapter> logger,
        IProtocolParserFactory protocolParserFactory,
        ITestCodeMapper testCodeMapper)
        : base(logger, protocolParserFactory, testCodeMapper)
    {
    }

    protected override async Task ValidateDeviceConfigurationAsync(MiddlewareConfiguration configuration, CancellationToken cancellationToken)
    {
        // Validate protocol type
        if (!configuration.Protocol.Type.Equals("ASTM", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Maglumi 600 requires ASTM protocol, but {configuration.Protocol.Type} is configured");
        }

        // Validate checksum type
        if (!configuration.Protocol.Checksum.Equals("LRC", StringComparison.OrdinalIgnoreCase) &&
            !configuration.Protocol.Checksum.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Maglumi 600 supports LRC or None checksum, but {configuration.Protocol.Checksum} is configured");
        }

        // Validate serial settings for typical Maglumi configuration
        if (configuration.Connection.Mode.Equals(ConnectionModes.Serial, StringComparison.OrdinalIgnoreCase))
        {
            var serial = configuration.Connection.Serial;
            if (serial != null)
            {
                // Recommend standard settings but don't enforce
                if (serial.Baud != 9600)
                {
                    _logger.LogWarning("Maglumi 600 typically uses 9600 baud, but {ConfiguredBaud} is configured", serial.Baud);
                }

                if (!serial.Parity.Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Maglumi 600 typically uses no parity, but {ConfiguredParity} is configured", serial.Parity);
                }
            }
        }

        await Task.CompletedTask;
    }

    protected override UnifiedLabResult? ConvertToUnifiedResult(ParsedMessage message)
    {
        try
        {
            // Only process Result (R) records
            if (message.MessageType != "R")
                return null;

            // Extract required fields from ASTM result record
            var content = message.Content;
            
            if (!content.TryGetValue("TestCode", out var testCodeObj) || testCodeObj == null)
            {
                _logger.LogWarning("ASTM result record missing TestCode");
                return null;
            }

            if (!content.TryGetValue("Result", out var resultObj) || resultObj == null)
            {
                _logger.LogWarning("ASTM result record missing Result value");
                return null;
            }

            var vendorTestCode = testCodeObj.ToString()!;
            var resultValue = resultObj.ToString()!;

            // Map vendor test code to Biomedix canonical code
            var testMapping = _testCodeMapper.MapTestCode(DeviceModel, vendorTestCode);

            // Extract other fields with defaults
            var testName = testMapping.TestName;
            var units = content.GetValueOrDefault("Units")?.ToString();
            var referenceRange = content.GetValueOrDefault("ReferenceRange")?.ToString();
            var flags = content.GetValueOrDefault("Flags")?.ToString() ?? ResultFlags.Normal;
            var specimenId = content.GetValueOrDefault("SpecimenId")?.ToString();
            var patientId = ExtractPatientIdFromMessage(message);
            var operatorId = content.GetValueOrDefault("OperatorId")?.ToString();
            var instrumentId = content.GetValueOrDefault("InstrumentId")?.ToString();

            // Parse timestamps
            var runDateTime = ParseTimestamp(content.GetValueOrDefault("ResultDateTime")?.ToString()) ?? DateTime.UtcNow;
            var receivedDateTime = DateTime.UtcNow;

            // Determine specimen type based on test code or default to serum
            var specimenType = DetermineSpecimenType(vendorTestCode);

            // Create unified lab result
            var labResult = new UnifiedLabResult
            {
                SampleId = specimenId ?? $"UNK-{DateTime.UtcNow:yyyyMMddHHmmss}",
                PatientId = patientId,
                TestCode = testMapping.BiomedixCode,
                TestName = testName,
                ResultValue = resultValue,
                Units = units ?? testMapping.StandardUnits,
                ReferenceRange = referenceRange ?? testMapping.ReferenceRange,
                Flags = NormalizeResultFlags(flags),
                DeviceId = DeviceId,
                DeviceModel = DeviceModels.GetDisplayName(DeviceModel),
                RunDateTime = runDateTime,
                ReceivedDateTime = receivedDateTime,
                OperatorId = operatorId,
                SpecimenType = specimenType,
                ChecksumValid = message.ChecksumValid,
                RawPayload = Convert.ToBase64String(message.RawBytes)
            };

            _logger.LogDebug("Converted Maglumi 600 result: {TestCode} = {Result} {Units}", 
                testMapping.BiomedixCode, resultValue, units);

            return labResult;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error converting Maglumi 600 ASTM message to unified result");
            return null;
        }
    }

    protected override Dictionary<string, object>? GetExtendedStatusInfo()
    {
        return new Dictionary<string, object>
        {
            ["DeviceType"] = "Immunoassay Analyzer",
            ["Manufacturer"] = "Snibe",
            ["Model"] = "Maglumi 600",
            ["Category"] = "Endocrinology/Immunology",
            ["Protocol"] = "ASTM",
            ["SupportedTests"] = new[]
            {
                "TSH", "FT4", "FT3", "T4", "T3",
                "LH", "FSH", "Prolactin", "Progesterone",
                "Testosterone", "Estradiol", "BHCG",
                "Cortisol", "Insulin", "PSA"
            },
            ["ConnectionType"] = _configuration?.Connection.Mode ?? "Unknown",
            ["LastCalibration"] = null, // Could be extracted from device if available
            ["QualityControl"] = null,  // Could be extracted from device if available
            ["ReagentStatus"] = null    // Could be extracted from device if available
        };
    }

    private string? ExtractPatientIdFromMessage(ParsedMessage message)
    {
        // Try to extract patient ID from the message metadata or content
        if (message.Metadata?.TryGetValue("PatientId", out var patientIdObj) == true)
        {
            return patientIdObj?.ToString();
        }

        // Could also look for patient ID in related P (Patient) records if batched
        return null;
    }

    private DateTime? ParseTimestamp(string? timestampString)
    {
        if (string.IsNullOrWhiteSpace(timestampString))
            return null;

        // Use ASTM parser utility
        return ASTMParser.ParseASTMTimestamp(timestampString);
    }

    private string DetermineSpecimenType(string testCode)
    {
        // Map test codes to typical specimen types for immunoassay
        return testCode.ToUpperInvariant() switch
        {
            "TSH" or "FT4" or "FT3" or "T4" or "T3" => "Serum",
            "LH" or "FSH" or "PROLACTIN" => "Serum",
            "TESTOSTERONE" or "ESTRADIOL" => "Serum",
            "PROGESTERONE" => "Serum",
            "CORTISOL" => "Serum",
            "INSULIN" => "Serum",
            "BHCG" or "HCG" => "Serum",
            "PSA" => "Serum",
            _ => "Serum" // Default for immunoassay tests
        };
    }

    private string NormalizeResultFlags(string? flags)
    {
        if (string.IsNullOrWhiteSpace(flags))
            return ResultFlags.Normal;

        return flags.ToUpperInvariant() switch
        {
            "N" or "NORMAL" => ResultFlags.Normal,
            "H" or "HIGH" => ResultFlags.High,
            "L" or "LOW" => ResultFlags.Low,
            "HH" or "VERY HIGH" => ResultFlags.VeryHigh,
            "LL" or "VERY LOW" => ResultFlags.VeryLow,
            "A" or "ABNORMAL" => ResultFlags.Abnormal,
            "C" or "CRITICAL" or "CRIT" => ResultFlags.Critical,
            "P" or "PANIC" => ResultFlags.Panic,
            _ => flags // Pass through unknown flags
        };
    }

    /// <summary>
    /// Maglumi 600 specific method to handle QC (Quality Control) results
    /// </summary>
    private bool IsQualityControlSample(ParsedMessage message)
    {
        var content = message.Content;
        
        // Check if sample ID indicates QC
        if (content.TryGetValue("SpecimenId", out var specimenObj))
        {
            var specimenId = specimenObj?.ToString()?.ToUpperInvariant();
            if (!string.IsNullOrEmpty(specimenId) &&
                (specimenId.Contains("QC") || specimenId.Contains("CONTROL") || 
                 specimenId.StartsWith("C") || specimenId.Contains("CAL")))
            {
                return true;
            }
        }

        // Check patient name for QC indicators
        if (content.TryGetValue("PatientName", out var patientObj))
        {
            var patientName = patientObj?.ToString()?.ToUpperInvariant();
            if (!string.IsNullOrEmpty(patientName) &&
                (patientName.Contains("CONTROL") || patientName.Contains("QC") || 
                 patientName.Contains("CALIBRATOR")))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Handle Maglumi 600 specific error conditions
    /// </summary>
    private bool HasDeviceError(ParsedMessage message)
    {
        var content = message.Content;
        
        // Check for error flags in result
        if (content.TryGetValue("Result", out var resultObj))
        {
            var result = resultObj?.ToString()?.ToUpperInvariant();
            if (!string.IsNullOrEmpty(result))
            {
                var errorIndicators = new[] { "ERROR", "ERR", "INVALID", "FAIL", "***", "---", "???" };
                if (errorIndicators.Any(error => result.Contains(error)))
                {
                    return true;
                }
            }
        }

        // Check for error comments
        if (content.TryGetValue("CommentText", out var commentObj))
        {
            var comment = commentObj?.ToString()?.ToUpperInvariant();
            if (!string.IsNullOrEmpty(comment) && comment.Contains("ERROR"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validate result value for Maglumi 600 specific ranges
    /// </summary>
    private bool IsResultValueValid(string testCode, string resultValue)
    {
        if (string.IsNullOrWhiteSpace(resultValue))
            return false;

        // Try to parse numeric values for validation
        if (!double.TryParse(resultValue, out var numericValue))
        {
            // Non-numeric results might be valid (e.g., "Positive", "Negative")
            var validTextResults = new[] { "POSITIVE", "NEGATIVE", "DETECTED", "NOT DETECTED", "REACTIVE", "NON-REACTIVE" };
            return validTextResults.Contains(resultValue.ToUpperInvariant());
        }

        // Sanity check for obviously invalid values
        if (numericValue < 0 || numericValue > 1000000)
        {
            _logger.LogWarning("Potentially invalid result value for {TestCode}: {ResultValue}", testCode, resultValue);
            return false;
        }

        return true;
    }
}