using System.Text;
using Biomedix.Middleware.Adapters.Common;
using Biomedix.Middleware.Core.Constants;
using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Core.Models;
using Biomedix.Middleware.Core.Models.Configuration;
using Biomedix.Middleware.Protocols.HL7;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Adapters.Devices;

/// <summary>
/// Device adapter for Genrui KT 6600 Hematology Analyzer
/// </summary>
public class GenruiKT6600Adapter : BaseDeviceAdapter
{
    public override string DeviceModel => DeviceModels.GenruiKT6600;

    public GenruiKT6600Adapter(
        ILogger<GenruiKT6600Adapter> logger,
        IProtocolParserFactory protocolParserFactory,
        ITestCodeMapper testCodeMapper)
        : base(logger, protocolParserFactory, testCodeMapper)
    {
    }

    protected override async Task ValidateDeviceConfigurationAsync(MiddlewareConfiguration configuration, CancellationToken cancellationToken)
    {
        // Validate protocol type
        if (!configuration.Protocol.Type.Equals("HL7", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Genrui KT 6600 requires HL7 protocol, but {configuration.Protocol.Type} is configured");
        }

        // Validate checksum type
        if (!configuration.Protocol.Checksum.Equals("MLLP", StringComparison.OrdinalIgnoreCase) &&
            !configuration.Protocol.Checksum.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Genrui KT 6600 supports MLLP or None checksum, but {configuration.Protocol.Checksum} is configured");
        }

        // Validate serial settings for typical KT 6600 configuration
        if (configuration.Connection.Mode.Equals(ConnectionModes.Serial, StringComparison.OrdinalIgnoreCase))
        {
            var serial = configuration.Connection.Serial;
            if (serial != null)
            {
                // Recommend standard settings but don't enforce
                if (serial.Baud != 19200 && serial.Baud != 9600)
                {
                    _logger.LogWarning("Genrui KT 6600 typically uses 19200 or 9600 baud, but {ConfiguredBaud} is configured", serial.Baud);
                }

                if (!serial.Parity.Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Genrui KT 6600 typically uses no parity, but {ConfiguredParity} is configured", serial.Parity);
                }
            }
        }

        await Task.CompletedTask;
    }

    protected override UnifiedLabResult? ConvertToUnifiedResult(ParsedMessage message)
    {
        try
        {
            // Only process ORU (Observational Result) messages with OBX segments
            if (!message.MessageType.StartsWith("ORU") || !message.Content.ContainsKey("OBXSegments"))
                return null;

            // Extract OBX segments containing actual results
            if (!message.Content.TryGetValue("OBXSegments", out var obxSegmentsObj) ||
                obxSegmentsObj is not List<Dictionary<string, object>> obxSegments ||
                !obxSegments.Any())
            {
                _logger.LogWarning("HL7 ORU message missing OBX segments");
                return null;
            }

            var results = new List<UnifiedLabResult>();

            // Extract common information from message
            var content = message.Content;
            var patientId = content.GetValueOrDefault("PatientId")?.ToString();
            var specimenId = content.GetValueOrDefault("PlacerOrderNumber")?.ToString() ??
                            content.GetValueOrDefault("FillerOrderNumber")?.ToString();
            var runDateTime = ParseTimestamp(content.GetValueOrDefault("ObservationDateTime")?.ToString()) ?? DateTime.UtcNow;
            var receivedDateTime = DateTime.UtcNow;

            // Process each OBX segment as a separate result
            foreach (var obxSegment in obxSegments)
            {
                var labResult = ConvertOBXToLabResult(obxSegment, patientId, specimenId, runDateTime, receivedDateTime, message);
                if (labResult != null)
                {
                    results.Add(labResult);
                }
            }

            // For this implementation, return the first result
            // In a full implementation, you might want to batch process all results
            return results.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error converting Genrui KT 6600 HL7 message to unified result");
            return null;
        }
    }

    private UnifiedLabResult? ConvertOBXToLabResult(
        Dictionary<string, object> obxSegment,
        string? patientId,
        string? specimenId,
        DateTime runDateTime,
        DateTime receivedDateTime,
        ParsedMessage originalMessage)
    {
        try
        {
            if (!obxSegment.TryGetValue("TestCode", out var testCodeObj) || testCodeObj == null)
            {
                _logger.LogWarning("OBX segment missing TestCode");
                return null;
            }

            if (!obxSegment.TryGetValue("ObservationValue", out var resultObj) || resultObj == null)
            {
                _logger.LogWarning("OBX segment missing ObservationValue");
                return null;
            }

            var vendorTestCode = testCodeObj.ToString()!;
            var resultValue = resultObj.ToString()!;

            // Validate result value for hematology analyzer
            if (!IsResultValueValid(vendorTestCode, resultValue))
            {
                _logger.LogWarning("Invalid result value for hematology test {TestCode}: {Result}", vendorTestCode, resultValue);
                return null;
            }

            // Map vendor test code to Biomedix canonical code
            var testMapping = _testCodeMapper.MapTestCode(DeviceModel, vendorTestCode);

            // Extract other fields with defaults
            var testName = testMapping.TestName;
            var units = obxSegment.GetValueOrDefault("Units")?.ToString();
            var referenceRange = obxSegment.GetValueOrDefault("ReferenceRange")?.ToString();
            var flags = obxSegment.GetValueOrDefault("AbnormalFlags")?.ToString() ?? ResultFlags.Normal;

            // Determine specimen type (whole blood for hematology)
            var specimenType = DetermineSpecimenType(vendorTestCode);

            // Normalize units and result format for hematology tests
            units = NormalizeUnits(vendorTestCode, units ?? testMapping.StandardUnits);
            resultValue = ProcessHematologyResult(vendorTestCode, resultValue);
            flags = NormalizeResultFlags(flags);

            // Create unified lab result
            var labResult = new UnifiedLabResult
            {
                SampleId = specimenId ?? $"HEMA-{DateTime.UtcNow:yyyyMMddHHmmss}",
                PatientId = patientId,
                TestCode = testMapping.BiomedixCode,
                TestName = testName,
                ResultValue = resultValue,
                Units = units,
                ReferenceRange = referenceRange ?? testMapping.ReferenceRange,
                Flags = flags,
                DeviceId = DeviceId,
                DeviceModel = DeviceModels.GetDisplayName(DeviceModel),
                RunDateTime = runDateTime,
                ReceivedDateTime = receivedDateTime,
                OperatorId = null, // Not typically provided in hematology HL7
                SpecimenType = specimenType,
                ChecksumValid = originalMessage.ChecksumValid,
                RawPayload = Convert.ToBase64String(originalMessage.RawBytes)
            };

            _logger.LogDebug("Converted Genrui KT 6600 result: {TestCode} = {Result} {Units}", 
                testMapping.BiomedixCode, resultValue, units);

            return labResult;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error converting OBX segment to lab result");
            return null;
        }
    }

    protected override Dictionary<string, object>? GetExtendedStatusInfo()
    {
        return new Dictionary<string, object>
        {
            ["DeviceType"] = "Hematology Analyzer",
            ["Manufacturer"] = "Genrui",
            ["Model"] = "KT 6600",
            ["Category"] = "Hematology",
            ["Protocol"] = "HL7",
            ["SupportedTests"] = new[]
            {
                "WBC", "RBC", "HGB", "HCT", "MCV", "MCH", "MCHC",
                "PLT", "RDW", "MPV", "PCT", "PDW",
                "NEUT%", "LYMPH%", "MONO%", "EOS%", "BASO%",
                "NEUT#", "LYMPH#", "MONO#", "EOS#", "BASO#"
            },
            ["ConnectionType"] = _configuration?.Connection.Mode ?? "Unknown",
            ["Throughput"] = "60 samples/hour",
            ["SampleVolume"] = "20 μL",
            ["Parameters"] = "22-part differential",
            ["Methodology"] = "Flow cytometry + VCS technology",
            ["LastCalibration"] = null, // Could be extracted from device if available
            ["QualityControl"] = null,  // Could be extracted from device if available
            ["ReagentStatus"] = null    // Could be extracted from device if available
        };
    }

    private DateTime? ParseTimestamp(string? timestampString)
    {
        if (string.IsNullOrWhiteSpace(timestampString))
            return null;

        return HL7Parser.ParseHL7Timestamp(timestampString);
    }

    private string DetermineSpecimenType(string testCode)
    {
        // Hematology tests typically use whole blood
        return testCode.ToUpperInvariant() switch
        {
            // CBC parameters use EDTA whole blood
            "WBC" or "RBC" or "HGB" or "HCT" => "Whole Blood (EDTA)",
            "MCV" or "MCH" or "MCHC" => "Whole Blood (EDTA)",
            "PLT" or "RDW" or "MPV" or "PCT" or "PDW" => "Whole Blood (EDTA)",
            
            // Differential counts
            _ when testCode.Contains("NEUT") => "Whole Blood (EDTA)",
            _ when testCode.Contains("LYMPH") => "Whole Blood (EDTA)",
            _ when testCode.Contains("MONO") => "Whole Blood (EDTA)",
            _ when testCode.Contains("EOS") => "Whole Blood (EDTA)",
            _ when testCode.Contains("BASO") => "Whole Blood (EDTA)",
            
            _ => "Whole Blood (EDTA)" // Default for hematology
        };
    }

    private string NormalizeUnits(string testCode, string? units)
    {
        if (string.IsNullOrWhiteSpace(units))
            return "";

        // Standardize common hematology units
        return testCode.ToUpperInvariant() switch
        {
            "WBC" => "10*3/uL",
            "RBC" => "10*6/uL",
            "HGB" => "g/dL",
            "HCT" => "%",
            "MCV" => "fL",
            "MCH" => "pg",
            "MCHC" => "g/dL",
            "PLT" => "10*3/uL",
            "RDW" => "%",
            "MPV" => "fL",
            "PCT" => "%",
            "PDW" => "fL",
            _ when testCode.EndsWith("%") => "%",
            _ when testCode.EndsWith("#") => "10*3/uL",
            _ => units // Keep original units if not standardized
        };
    }

    private string ProcessHematologyResult(string testCode, string resultValue)
    {
        if (string.IsNullOrWhiteSpace(resultValue))
            return resultValue;

        // Round numeric values to appropriate precision for hematology tests
        if (double.TryParse(resultValue, out var numericValue))
        {
            var precision = GetDecimalPrecision(testCode);
            return Math.Round(numericValue, precision).ToString($"F{precision}");
        }

        return resultValue;
    }

    private int GetDecimalPrecision(string testCode)
    {
        // Define appropriate decimal precision for hematology tests
        return testCode.ToUpperInvariant() switch
        {
            "WBC" => 1,
            "RBC" => 2,
            "HGB" => 1,
            "HCT" => 1,
            "MCV" => 1,
            "MCH" => 1,
            "MCHC" => 1,
            "PLT" => 0,
            "RDW" => 1,
            "MPV" => 1,
            "PCT" => 3,
            "PDW" => 1,
            _ when testCode.EndsWith("%") => 1,
            _ when testCode.EndsWith("#") => 1,
            _ => 2 // Default precision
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

    private bool IsResultValueValid(string testCode, string resultValue)
    {
        if (string.IsNullOrWhiteSpace(resultValue))
            return false;

        // Check for error conditions
        var errorIndicators = new[] { "ERROR", "ERR", "INVALID", "FAIL", "***", "---", "???", "NULL" };
        if (errorIndicators.Any(error => resultValue.ToUpperInvariant().Contains(error)))
        {
            return false;
        }

        // Try to parse numeric values for validation
        if (!double.TryParse(resultValue, out var numericValue))
        {
            // Non-numeric results are generally not valid for hematology tests
            _logger.LogWarning("Non-numeric result for hematology test {TestCode}: {ResultValue}", testCode, resultValue);
            return false;
        }

        // Sanity check for obviously invalid values based on test type
        var isValid = testCode.ToUpperInvariant() switch
        {
            "WBC" => numericValue >= 0.1 && numericValue <= 500,
            "RBC" => numericValue >= 1.0 && numericValue <= 10.0,
            "HGB" => numericValue >= 3.0 && numericValue <= 25.0,
            "HCT" => numericValue >= 10.0 && numericValue <= 70.0,
            "MCV" => numericValue >= 50.0 && numericValue <= 150.0,
            "MCH" => numericValue >= 15.0 && numericValue <= 50.0,
            "MCHC" => numericValue >= 25.0 && numericValue <= 40.0,
            "PLT" => numericValue >= 10 && numericValue <= 2000,
            "RDW" => numericValue >= 8.0 && numericValue <= 25.0,
            "MPV" => numericValue >= 5.0 && numericValue <= 20.0,
            "PCT" => numericValue >= 0.1 && numericValue <= 2.0,
            "PDW" => numericValue >= 8.0 && numericValue <= 25.0,
            _ when testCode.EndsWith("%") => numericValue >= 0 && numericValue <= 100,
            _ when testCode.EndsWith("#") => numericValue >= 0 && numericValue <= 50,
            _ => numericValue >= 0 && numericValue <= 10000 // General range
        };

        if (!isValid)
        {
            _logger.LogWarning("Potentially invalid result value for {TestCode}: {ResultValue}", testCode, resultValue);
        }

        return isValid;
    }

    /// <summary>
    /// Check if this is a morphology flag result (e.g., immature granulocytes, blasts)
    /// </summary>
    private bool IsMorphologyFlag(string testCode)
    {
        var morphologyFlags = new[] 
        { 
            "IG", "IMMATURE GRAN", "BLAST", "ATYP LYMPH", "VARIANT LYMPH",
            "NRBC", "NUCLEATED RBC", "PLATELET CLUMPS", "GIANT PLT"
        };
        
        return morphologyFlags.Any(flag => testCode.ToUpperInvariant().Contains(flag));
    }

    /// <summary>
    /// Determine if result indicates potential instrument flag or alert
    /// </summary>
    private bool HasInstrumentFlag(Dictionary<string, object> obxSegment)
    {
        // Check for instrument flags in HL7 OBX segments
        if (obxSegment.TryGetValue("ObservationResultStatus", out var statusObj))
        {
            var status = statusObj?.ToString()?.ToUpperInvariant();
            if (!string.IsNullOrEmpty(status) && (status.Contains("FLAG") || status.Contains("ALERT")))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Extract instrument-specific quality information
    /// </summary>
    private Dictionary<string, object> ExtractQualityMetrics(ParsedMessage message)
    {
        var qualityMetrics = new Dictionary<string, object>();

        // Look for comments that might contain quality information
        if (message.Content.TryGetValue("Comments", out var commentsObj) &&
            commentsObj is List<string> comments)
        {
            foreach (var comment in comments)
            {
                if (comment.ToUpperInvariant().Contains("CV"))
                {
                    qualityMetrics["CoefficientOfVariation"] = comment;
                }
                else if (comment.ToUpperInvariant().Contains("CARRYOVER"))
                {
                    qualityMetrics["CarryoverDetected"] = true;
                }
                else if (comment.ToUpperInvariant().Contains("CLOT"))
                {
                    qualityMetrics["ClotDetected"] = true;
                }
            }
        }

        return qualityMetrics;
    }

    /// <summary>
    /// Check if sample requires manual review based on hematology criteria
    /// </summary>
    private bool RequiresManualReview(Dictionary<string, object> obxSegment, string testCode, double resultValue)
    {
        // Define criteria that typically require manual review in hematology
        return testCode.ToUpperInvariant() switch
        {
            "WBC" when resultValue < 1.0 || resultValue > 50.0 => true,
            "PLT" when resultValue < 50 || resultValue > 1000 => true,
            "HGB" when resultValue < 5.0 || resultValue > 20.0 => true,
            _ when testCode.Contains("BLAST") && resultValue > 0 => true,
            _ when testCode.Contains("ATYP") && resultValue > 5.0 => true,
            _ when testCode.Contains("NRBC") && resultValue > 0 => true,
            _ => false
        };
    }
}