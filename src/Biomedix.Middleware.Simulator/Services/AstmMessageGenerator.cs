namespace Biomedix.Middleware.Simulator.Services;

public interface IAstmMessageGenerator
{
    Task<List<string>> GenerateMessagesAsync(string deviceModel, int sampleCount);
}

public class AstmMessageGenerator : IAstmMessageGenerator
{
    private readonly Random _random = new();

    public async Task<List<string>> GenerateMessagesAsync(string deviceModel, int sampleCount)
    {
        var messages = new List<string>();

        for (int i = 0; i < sampleCount; i++)
        {
            var sampleId = $"SIM{DateTime.Now:yyyyMMdd}{i + 1:D4}";
            var timestamp = DateTime.Now.AddMinutes(-i * 5).ToString("yyyyMMddHHmmss");
            
            // Add header
            messages.Add($"H|\\^&|||{deviceModel}^1.0^SIM||||||||{timestamp}||");
            
            // Add patient
            messages.Add($"P|1||{sampleId}||SIM^PATIENT^{i + 1}||19800101|U|||||||||||||||||||");
            
            // Add order
            var testCodes = GetTestCodesForDevice(deviceModel);
            var testCode = testCodes[_random.Next(testCodes.Length)];
            messages.Add($"O|1|{sampleId}|^{testCode.Code}^{testCode.Name}|R|{timestamp}||||||||Serum|||||||||");
            
            // Add result
            var result = GenerateResult(testCode);
            messages.Add($"R|1|^{testCode.Code}^{testCode.Name}|{result.Value}|{result.Units}|{result.ReferenceRange}|{result.Flag}||F||{deviceModel}|{timestamp}|SIM01|");
            
            // Add termination
            messages.Add("L|1|N|");
        }

        await Task.CompletedTask;
        return messages;
    }

    private TestCodeInfo[] GetTestCodesForDevice(string deviceModel)
    {
        return deviceModel switch
        {
            "Maglumi600" => new[]
            {
                new TestCodeInfo("TSH", "Thyroid Stimulating Hormone", "mIU/L", "0.27-4.2"),
                new TestCodeInfo("FT4", "Free Thyroxine", "ng/dL", "0.93-1.70"),
                new TestCodeInfo("FT3", "Free Triiodothyronine", "pg/mL", "2.00-4.40"),
                new TestCodeInfo("LH", "Luteinizing Hormone", "mIU/mL", "2.4-12.6"),
                new TestCodeInfo("FSH", "Follicle Stimulating Hormone", "mIU/mL", "3.5-12.5"),
                new TestCodeInfo("PROG", "Progesterone", "ng/mL", "0.2-25.0"),
                new TestCodeInfo("BHCG", "Beta HCG", "mIU/mL", "<5.0")
            },
            "Biossays240Plus" => new[]
            {
                new TestCodeInfo("GLU", "Glucose", "mg/dL", "70-100"),
                new TestCodeInfo("BUN", "Blood Urea Nitrogen", "mg/dL", "7-20"),
                new TestCodeInfo("CREA", "Creatinine", "mg/dL", "0.6-1.2"),
                new TestCodeInfo("ALT", "Alanine Aminotransferase", "U/L", "7-56"),
                new TestCodeInfo("AST", "Aspartate Aminotransferase", "U/L", "10-40"),
                new TestCodeInfo("TBIL", "Total Bilirubin", "mg/dL", "0.3-1.2"),
                new TestCodeInfo("CHOL", "Total Cholesterol", "mg/dL", "<200"),
                new TestCodeInfo("HDL", "HDL Cholesterol", "mg/dL", ">40"),
                new TestCodeInfo("TG", "Triglycerides", "mg/dL", "<150")
            },
            _ => new[]
            {
                new TestCodeInfo("TEST", "Generic Test", "units", "0-100")
            }
        };
    }

    private ResultInfo GenerateResult(TestCodeInfo testCode)
    {
        var value = GenerateValue(testCode);
        var flag = DetermineFlag(testCode, value);
        
        return new ResultInfo
        {
            Value = value.ToString("F2"),
            Units = testCode.Units,
            ReferenceRange = testCode.ReferenceRange,
            Flag = flag
        };
    }

    private double GenerateValue(TestCodeInfo testCode)
    {
        // Generate values that are mostly normal with some abnormal ones
        var isAbnormal = _random.Next(0, 100) < 20; // 20% chance of abnormal
        
        return testCode.Code switch
        {
            "TSH" => isAbnormal ? 
                (_random.NextDouble() < 0.5 ? _random.NextDouble() * 0.25 : 5.0 + _random.NextDouble() * 15.0) :
                0.27 + _random.NextDouble() * (4.2 - 0.27),
                
            "FT4" => isAbnormal ?
                (_random.NextDouble() < 0.5 ? _random.NextDouble() * 0.9 : 1.8 + _random.NextDouble() * 2.0) :
                0.93 + _random.NextDouble() * (1.70 - 0.93),
                
            "FT3" => isAbnormal ?
                (_random.NextDouble() < 0.5 ? _random.NextDouble() * 1.9 : 4.5 + _random.NextDouble() * 3.0) :
                2.0 + _random.NextDouble() * (4.4 - 2.0),
                
            "GLU" => isAbnormal ?
                (_random.NextDouble() < 0.5 ? 40 + _random.NextDouble() * 25 : 110 + _random.NextDouble() * 200) :
                70 + _random.NextDouble() * 30,
                
            "BUN" => isAbnormal ?
                (_random.NextDouble() < 0.5 ? _random.NextDouble() * 6 : 25 + _random.NextDouble() * 75) :
                7 + _random.NextDouble() * 13,
                
            "CREA" => isAbnormal ?
                (_random.NextDouble() < 0.5 ? _random.NextDouble() * 0.5 : 1.5 + _random.NextDouble() * 8.0) :
                0.6 + _random.NextDouble() * 0.6,
                
            "ALT" => isAbnormal ?
                60 + _random.NextDouble() * 400 :
                7 + _random.NextDouble() * 49,
                
            "AST" => isAbnormal ?
                50 + _random.NextDouble() * 300 :
                10 + _random.NextDouble() * 30,
                
            "CHOL" => isAbnormal ?
                210 + _random.NextDouble() * 190 :
                120 + _random.NextDouble() * 80,
                
            _ => 50 + _random.NextDouble() * 100
        };
    }

    private string DetermineFlag(TestCodeInfo testCode, double value)
    {
        return testCode.Code switch
        {
            "TSH" => value < 0.27 ? "L" : (value > 4.2 ? "H" : "N"),
            "FT4" => value < 0.93 ? "L" : (value > 1.70 ? "H" : "N"),
            "FT3" => value < 2.0 ? "L" : (value > 4.4 ? "H" : "N"),
            "GLU" => value < 70 ? "L" : (value > 100 ? "H" : "N"),
            "BUN" => value < 7 ? "L" : (value > 20 ? "H" : "N"),
            "CREA" => value < 0.6 ? "L" : (value > 1.2 ? "H" : "N"),
            "ALT" => value < 7 ? "L" : (value > 56 ? "H" : "N"),
            "AST" => value < 10 ? "L" : (value > 40 ? "H" : "N"),
            "CHOL" => value > 200 ? "H" : "N",
            _ => "N"
        };
    }
}

public record TestCodeInfo(string Code, string Name, string Units, string ReferenceRange);

public record ResultInfo
{
    public required string Value { get; init; }
    public required string Units { get; init; }
    public required string ReferenceRange { get; init; }
    public required string Flag { get; init; }
}