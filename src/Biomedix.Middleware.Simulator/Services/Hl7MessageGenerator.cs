namespace Biomedix.Middleware.Simulator.Services;

public interface IHl7MessageGenerator
{
    Task<List<string>> GenerateMessagesAsync(string deviceModel, int sampleCount);
}

public class Hl7MessageGenerator : IHl7MessageGenerator
{
    private readonly Random _random = new();

    public async Task<List<string>> GenerateMessagesAsync(string deviceModel, int sampleCount)
    {
        var messages = new List<string>();

        for (int i = 0; i < sampleCount; i++)
        {
            var sampleId = $"H{DateTime.Now:yyyyMMdd}{i + 1:D4}";
            var controlId = $"CBC{i + 1:D6}";
            var timestamp = DateTime.Now.AddMinutes(-i * 10).ToString("yyyyMMddHHmmss");
            
            var hl7Message = GenerateHL7CBCMessage(sampleId, controlId, timestamp, i + 1);
            messages.Add(hl7Message);
        }

        await Task.CompletedTask;
        return messages;
    }

    private string GenerateHL7CBCMessage(string sampleId, string controlId, string timestamp, int patientNumber)
    {
        var segments = new List<string>();

        // MSH - Message Header
        segments.Add($"MSH|^~\\&|KT6600|GENRUI|LAB|HOSPITAL|{timestamp}||ORU^R01^ORU_R01|{controlId}|P|2.5");

        // PID - Patient Identification
        var patientName = GeneratePatientName(patientNumber);
        var birthDate = GenerateBirthDate();
        var gender = _random.NextDouble() < 0.5 ? "M" : "F";
        segments.Add($"PID|1||{sampleId}||{patientName}||{birthDate}|{gender}|||123 Main St^Cityville^ST^12345||555-1234");

        // OBR - Observation Request
        segments.Add($"OBR|1|{controlId}|{sampleId}|CBC^Complete Blood Count^L|||{timestamp}|||||||{timestamp}||||||F|||||||");

        // Generate CBC results
        var cbcResults = GenerateCBCResults(gender);
        
        var setId = 1;
        foreach (var result in cbcResults)
        {
            var flag = DetermineFlag(result.TestCode, result.Value, result.ReferenceRange);
            segments.Add($"OBX|{setId}|NM|{result.TestCode}^{result.TestName}^L||{result.Value}|{result.Units}|{result.ReferenceRange}|{flag}|||F|||{timestamp}");
            setId++;
        }

        // Add comments for abnormal results if any
        var abnormalResults = cbcResults.Where(r => DetermineFlag(r.TestCode, r.Value, r.ReferenceRange) != "N").ToList();
        if (abnormalResults.Any())
        {
            var comment = GenerateComment(abnormalResults);
            if (!string.IsNullOrEmpty(comment))
            {
                segments.Add($"NTE|1|L|{comment}");
            }
        }

        return string.Join("\r", segments);
    }

    private List<CBCResult> GenerateCBCResults(string gender)
    {
        var results = new List<CBCResult>();
        
        // Generate correlated CBC values (some parameters depend on others)
        var isAnemic = _random.NextDouble() < 0.15; // 15% chance of anemia
        var hasInfection = _random.NextDouble() < 0.10; // 10% chance of infection pattern
        var hasThrombocytopenia = _random.NextDouble() < 0.08; // 8% chance of low platelets

        // WBC
        var wbc = hasInfection ? 
            12.0 + _random.NextDouble() * 8.0 : // Elevated WBC
            4.5 + _random.NextDouble() * 6.5;   // Normal range
        results.Add(new CBCResult("WBC", "White Blood Cell Count", wbc, "10*3/uL", "4.5-11.0"));

        // RBC
        var rbc = isAnemic ?
            2.5 + _random.NextDouble() * 1.5 : // Low RBC
            gender == "M" ? 4.7 + _random.NextDouble() * 1.1 : 4.2 + _random.NextDouble() * 1.2;
        results.Add(new CBCResult("RBC", "Red Blood Cell Count", rbc, "10*6/uL", "4.20-5.40"));

        // HGB (correlated with RBC)
        var hgb = isAnemic ?
            7.0 + _random.NextDouble() * 4.0 : // Low Hgb
            gender == "M" ? 13.5 + _random.NextDouble() * 4.5 : 12.0 + _random.NextDouble() * 6.0;
        results.Add(new CBCResult("HGB", "Hemoglobin", hgb, "g/dL", "12.0-18.0"));

        // HCT (correlated with RBC and HGB)
        var hct = isAnemic ?
            21.0 + _random.NextDouble() * 12.0 : // Low Hct
            gender == "M" ? 40.0 + _random.NextDouble() * 12.0 : 37.0 + _random.NextDouble() * 15.0;
        results.Add(new CBCResult("HCT", "Hematocrit", hct, "%", "37.0-52.0"));

        // MCV
        var mcv = isAnemic && _random.NextDouble() < 0.6 ?
            65.0 + _random.NextDouble() * 15.0 : // Microcytic if anemic
            80.0 + _random.NextDouble() * 20.0;  // Normal
        results.Add(new CBCResult("MCV", "Mean Corpuscular Volume", mcv, "fL", "80.0-100.0"));

        // MCH (correlated with MCV)
        var mch = mcv < 80 ?
            20.0 + _random.NextDouble() * 6.0 : // Low if microcytic
            26.0 + _random.NextDouble() * 8.0;  // Normal
        results.Add(new CBCResult("MCH", "Mean Corpuscular Hemoglobin", mch, "pg", "26.0-34.0"));

        // MCHC
        var mchc = 31.0 + _random.NextDouble() * 6.0;
        results.Add(new CBCResult("MCHC", "Mean Corpuscular Hemoglobin Concentration", mchc, "g/dL", "31.0-37.0"));

        // PLT
        var plt = hasThrombocytopenia ?
            50 + _random.NextDouble() * 100 : // Low platelets
            150 + _random.NextDouble() * 300; // Normal
        results.Add(new CBCResult("PLT", "Platelet Count", plt, "10*3/uL", "150-450"));

        // RDW (higher if anemic)
        var rdw = isAnemic ?
            15.0 + _random.NextDouble() * 8.0 : // Elevated
            11.5 + _random.NextDouble() * 3.0;  // Normal
        results.Add(new CBCResult("RDW", "Red Cell Distribution Width", rdw, "%", "11.5-14.5"));

        // MPV
        var mpv = 7.0 + _random.NextDouble() * 4.0;
        results.Add(new CBCResult("MPV", "Mean Platelet Volume", mpv, "fL", "7.0-11.0"));

        // Add differential counts if infection suspected
        if (hasInfection)
        {
            results.Add(new CBCResult("NEUT", "Neutrophils", 75.0 + _random.NextDouble() * 15.0, "%", "50.0-70.0"));
            results.Add(new CBCResult("LYMPH", "Lymphocytes", 10.0 + _random.NextDouble() * 15.0, "%", "20.0-40.0"));
            results.Add(new CBCResult("MONO", "Monocytes", 2.0 + _random.NextDouble() * 8.0, "%", "2.0-8.0"));
            results.Add(new CBCResult("EOS", "Eosinophils", 1.0 + _random.NextDouble() * 3.0, "%", "1.0-4.0"));
            results.Add(new CBCResult("BASO", "Basophils", 0.5 + _random.NextDouble() * 1.0, "%", "0.5-1.0"));
        }
        else
        {
            // Normal differential
            results.Add(new CBCResult("NEUT", "Neutrophils", 50.0 + _random.NextDouble() * 20.0, "%", "50.0-70.0"));
            results.Add(new CBCResult("LYMPH", "Lymphocytes", 20.0 + _random.NextDouble() * 20.0, "%", "20.0-40.0"));
            results.Add(new CBCResult("MONO", "Monocytes", 2.0 + _random.NextDouble() * 6.0, "%", "2.0-8.0"));
            results.Add(new CBCResult("EOS", "Eosinophils", 1.0 + _random.NextDouble() * 3.0, "%", "1.0-4.0"));
            results.Add(new CBCResult("BASO", "Basophils", 0.5 + _random.NextDouble() * 0.5, "%", "0.5-1.0"));
        }

        return results;
    }

    private string DetermineFlag(string testCode, double value, string referenceRange)
    {
        // Parse reference range and determine flag
        var parts = referenceRange.Split('-');
        if (parts.Length == 2)
        {
            if (double.TryParse(parts[0], out var low) && double.TryParse(parts[1], out var high))
            {
                if (value < low) return "L";
                if (value > high) return "H";
                return "N";
            }
        }

        // Handle special cases
        if (referenceRange.StartsWith("<"))
        {
            if (double.TryParse(referenceRange[1..], out var maxValue))
            {
                return value > maxValue ? "H" : "N";
            }
        }
        else if (referenceRange.StartsWith(">"))
        {
            if (double.TryParse(referenceRange[1..], out var minValue))
            {
                return value < minValue ? "L" : "N";
            }
        }

        return "N"; // Default to normal if can't parse
    }

    private string GenerateComment(List<CBCResult> abnormalResults)
    {
        var comments = new List<string>();

        foreach (var result in abnormalResults)
        {
            var flag = DetermineFlag(result.TestCode, result.Value, result.ReferenceRange);
            
            switch (result.TestCode)
            {
                case "WBC" when flag == "H":
                    comments.Add("Leukocytosis detected");
                    break;
                case "WBC" when flag == "L":
                    comments.Add("Leukopenia detected");
                    break;
                case "HGB" when flag == "L":
                case "HCT" when flag == "L":
                case "RBC" when flag == "L":
                    if (!comments.Any(c => c.Contains("anemia")))
                        comments.Add("Anemia pattern detected");
                    break;
                case "PLT" when flag == "L":
                    comments.Add("Thrombocytopenia detected");
                    break;
                case "PLT" when flag == "H":
                    comments.Add("Thrombocytosis detected");
                    break;
                case "NEUT" when flag == "H":
                    comments.Add("Neutrophilia - possible bacterial infection");
                    break;
                case "LYMPH" when flag == "H":
                    comments.Add("Lymphocytosis - possible viral infection");
                    break;
                case "RDW" when flag == "H":
                    comments.Add("Increased RDW - anisocytosis");
                    break;
            }
        }

        return comments.FirstOrDefault() ?? "";
    }

    private string GeneratePatientName(int patientNumber)
    {
        var firstNames = new[] { "JOHN", "JANE", "MICHAEL", "SARAH", "DAVID", "EMILY", "ROBERT", "LISA", "JAMES", "MARY" };
        var lastNames = new[] { "SMITH", "JOHNSON", "WILLIAMS", "BROWN", "JONES", "GARCIA", "MILLER", "DAVIS", "RODRIGUEZ", "MARTINEZ" };
        
        var firstName = firstNames[patientNumber % firstNames.Length];
        var lastName = lastNames[(patientNumber / firstNames.Length) % lastNames.Length];
        var middleInitial = (char)('A' + (patientNumber % 26));
        
        return $"{lastName}^{firstName}^{middleInitial}";
    }

    private string GenerateBirthDate()
    {
        var age = _random.Next(18, 85);
        var birthDate = DateTime.Now.AddYears(-age).AddDays(_random.Next(-365, 365));
        return birthDate.ToString("yyyyMMdd");
    }
}

public record CBCResult(string TestCode, string TestName, double Value, string Units, string ReferenceRange);