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
/// Device adapter for Snibe Biossays 240 Plus Clinical Chemistry Analyzer
/// </summary>
public class Biossays240PlusAdapter : BaseDeviceAdapter
{
    public override string DeviceModel => DeviceModels.Biossays240Plus;

    public Biossays240PlusAdapter(
        ILogger<Biossays240PlusAdapter> logger,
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
            throw new InvalidOperationException($"Biossays 240 Plus requires ASTM protocol, but {configuration.Protocol.Type} is configured");
        }

        // Validate checksum type
        if (!configuration.Protocol.Checksum.Equals("LRC", StringComparison.OrdinalIgnoreCase) &&
            !configuration.Protocol.Checksum.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Biossays 240 Plus supports LRC or None checksum, but {configuration.Protocol.Checksum} is configured");
        }

        // Validate serial settings for typical Biossays configuration
        if (configuration.Connection.Mode.Equals(ConnectionModes.Serial, StringComparison.OrdinalIgnoreCase))
        {
            var serial = configuration.Connection.Serial;
            if (serial != null)
            {
                // Recommend standard settings but don't enforce
                if (serial.Baud != 9600 && serial.Baud != 19200)
                {
                    _logger.LogWarning("Biossays 240 Plus typically uses 9600 or 19200 baud, but {ConfiguredBaud} is configured", serial.Baud);
                }

                if (!serial.Parity.Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Biossays 240 Plus typically uses no parity, but {ConfiguredParity} is configured", serial.Parity);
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

            // Validate result value for chemistry analyzer
            if (!IsResultValueValid(vendorTestCode, resultValue))
            {
                _logger.LogWarning("Invalid result value for chemistry test {TestCode}: {Result}", vendorTestCode, resultValue);
                return null;
            }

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

            // Determine specimen type based on test code
            var specimenType = DetermineSpecimenType(vendorTestCode);

            // Normalize units for chemistry tests
            units = NormalizeUnits(vendorTestCode, units ?? testMapping.StandardUnits);

            // Apply chemistry-specific result processing
            resultValue = ProcessChemistryResult(vendorTestCode, resultValue);
            flags = NormalizeResultFlags(flags);

            // Create unified lab result
            var labResult = new UnifiedLabResult
            {
                SampleId = specimenId ?? $"CHEM-{DateTime.UtcNow:yyyyMMddHHmmss}",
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
                OperatorId = operatorId,
                SpecimenType = specimenType,
                ChecksumValid = message.ChecksumValid,
                RawPayload = Convert.ToBase64String(message.RawBytes)
            };

            _logger.LogDebug("Converted Biossays 240 Plus result: {TestCode} = {Result} {Units}", 
                testMapping.BiomedixCode, resultValue, units);

            return labResult;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error converting Biossays 240 Plus ASTM message to unified result");
            return null;
        }
    }

    protected override Dictionary<string, object>? GetExtendedStatusInfo()
    {
        return new Dictionary<string, object>
        {
            ["DeviceType"] = "Clinical Chemistry Analyzer",
            ["Manufacturer"] = "Snibe",
            ["Model"] = "Biossays 240 Plus",
            ["Category"] = "Clinical Chemistry",
            ["Protocol"] = "ASTM",
            ["SupportedTests"] = new[]
            {
                "Glucose", "BUN", "Creatinine", "Uric Acid",
                "Total Protein", "Albumin", "Total Bilirubin",
                "ALT", "AST", "ALP", "GGT", "LDH",
                "Cholesterol", "HDL", "LDL", "Triglycerides",
                "Sodium", "Potassium", "Chloride", "CO2",
                "Calcium", "Phosphorus", "Magnesium"
            },
            ["ConnectionType"] = _configuration?.Connection.Mode ?? "Unknown",
            ["Throughput"] = "240 tests/hour",
            ["SampleVolume"] = "2-35 μL",
            ["ReagentPositions"] = 25,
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

        return null;
    }

    private DateTime? ParseTimestamp(string? timestampString)
    {
        if (string.IsNullOrWhiteSpace(timestampString))
            return null;

        return ASTMParser.ParseASTMTimestamp(timestampString);
    }

    private string DetermineSpecimenType(string testCode)
    {
        // Map test codes to typical specimen types for chemistry
        return testCode.ToUpperInvariant() switch
        {
            "GLU" or "GLUCOSE" => "Plasma",
            "BUN" or "UREA" => "Serum",
            "CREA" or "CREATININE" => "Serum",
            "URIC" or "UA" => "Serum",
            "TP" or "TOTAL PROTEIN" => "Serum",
            "ALB" or "ALBUMIN" => "Serum",
            "TBIL" or "TOTAL BILIRUBIN" => "Serum",
            "ALT" or "SGPT" => "Serum",
            "AST" or "SGOT" => "Serum",
            "ALP" or "ALKP" => "Serum",
            "GGT" or "GGTP" => "Serum",
            "LDH" => "Serum",
            "CHOL" or "CHOLESTEROL" => "Serum",
            "HDL" or "HDL-C" => "Serum",
            "LDL" or "LDL-C" => "Serum",
            "TG" or "TRIGLYCERIDES" => "Serum",
            "NA" or "SODIUM" => "Serum",
            "K" or "POTASSIUM" => "Serum",
            "CL" or "CHLORIDE" => "Serum",
            "CO2" => "Serum",
            "CA" or "CALCIUM" => "Serum",
            "PHOS" or "PHOSPHORUS" => "Serum",
            "MG" or "MAGNESIUM" => "Serum",
            _ => "Serum" // Default for chemistry tests
        };
    }

    private string NormalizeUnits(string testCode, string? units)
    {
        if (string.IsNullOrWhiteSpace(units))
            return "";

        // Standardize common chemistry units
        return testCode.ToUpperInvariant() switch
        {
            "GLU" or "GLUCOSE" => "mg/dL",
            "BUN" => "mg/dL",
            "CREA" or "CREATININE" => "mg/dL",
            "URIC" => "mg/dL",
            "TP" => "g/dL",
            "ALB" => "g/dL",
            "TBIL" => "mg/dL",
            "ALT" or "AST" or "ALP" or "GGT" or "LDH" => "U/L",
            "CHOL" or "HDL" or "LDL" or "TG" => "mg/dL",
            "NA" or "K" or "CL" => "mmol/L",
            "CO2" => "mmol/L",
            "CA" => "mg/dL",
            "PHOS" => "mg/dL",
            "MG" => "mg/dL",
            _ => units // Keep original units if not standardized
        };
    }

    private string ProcessChemistryResult(string testCode, string resultValue)
    {
        // Handle specific chemistry result processing
        if (string.IsNullOrWhiteSpace(resultValue))
            return resultValue;

        // Round numeric values to appropriate precision for chemistry tests
        if (double.TryParse(resultValue, out var numericValue))
        {
            var precision = GetDecimalPrecision(testCode);
            return Math.Round(numericValue, precision).ToString($"F{precision}");
        }

        return resultValue;
    }

    private int GetDecimalPrecision(string testCode)
    {
        // Define appropriate decimal precision for chemistry tests
        return testCode.ToUpperInvariant() switch
        {
            "GLU" or "BUN" or "CREA" or "URIC" => 1,
            "TP" or "ALB" => 1,
            "TBIL" => 2,
            "ALT" or "AST" or "ALP" or "GGT" or "LDH" => 0,
            "CHOL" or "HDL" or "LDL" or "TG" => 0,
            "NA" or "K" or "CL" or "CO2" => 1,
            "CA" or "PHOS" or "MG" => 1,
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
            // Non-numeric results are generally not valid for chemistry tests
            _logger.LogWarning("Non-numeric result for chemistry test {TestCode}: {ResultValue}", testCode, resultValue);
            return false;
        }

        // Sanity check for obviously invalid values based on test type
        var isValid = testCode.ToUpperInvariant() switch
        {
            "GLU" or "GLUCOSE" => numericValue >= 0 && numericValue <= 1000,
            "BUN" => numericValue >= 0 && numericValue <= 200,
            "CREA" or "CREATININE" => numericValue >= 0 && numericValue <= 30,
            "URIC" => numericValue >= 0 && numericValue <= 20,
            "TP" => numericValue >= 0 && numericValue <= 15,
            "ALB" => numericValue >= 0 && numericValue <= 10,
            "TBIL" => numericValue >= 0 && numericValue <= 50,
            "ALT" or "AST" => numericValue >= 0 && numericValue <= 5000,
            "ALP" or "GGT" or "LDH" => numericValue >= 0 && numericValue <= 10000,
            "CHOL" or "HDL" or "LDL" => numericValue >= 0 && numericValue <= 1000,
            "TG" => numericValue >= 0 && numericValue <= 5000,
            "NA" => numericValue >= 100 && numericValue <= 200,
            "K" => numericValue >= 1 && numericValue <= 10,
            "CL" => numericValue >= 50 && numericValue <= 150,
            "CO2" => numericValue >= 5 && numericValue <= 50,
            "CA" => numericValue >= 5 && numericValue <= 15,
            "PHOS" => numericValue >= 1 && numericValue <= 10,
            "MG" => numericValue >= 1 && numericValue <= 5,
            _ => numericValue >= 0 && numericValue <= 100000 // General range
        };

        if (!isValid)
        {
            _logger.LogWarning("Potentially invalid result value for {TestCode}: {ResultValue}", testCode, resultValue);
        }

        return isValid;
    }

    /// <summary>
    /// Check if this is a calculated result (e.g., LDL calculated from other lipid values)
    /// </summary>
    private bool IsCalculatedResult(string testCode)
    {
        var calculatedTests = new[] { "LDL", "LDL-C", "EGFR", "BUN/CREA", "A/G RATIO" };
        return calculatedTests.Contains(testCode.ToUpperInvariant());
    }

    /// <summary>
    /// Determine if result requires dilution factor consideration
    /// </summary>
    private bool RequiresDilution(string testCode, double resultValue)
    {
        return testCode.ToUpperInvariant() switch
        {
            "GLU" when resultValue > 600 => true,
            "CHOL" when resultValue > 500 => true,
            "TG" when resultValue > 1000 => true,
            "ALT" or "AST" when resultValue > 1000 => true,
            _ => false
        };
    }
}