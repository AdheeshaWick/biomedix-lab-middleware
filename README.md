# Health Axis Lab Middleware - Production-Grade Windows Solution

## Overview

The Health Axis Lab Middleware is a comprehensive Windows service solution designed to capture test results from laboratory analyzer devices and reliably transmit them to the Biomedix HTTP API. This system implements offline-first principles, pluggable device adapters, and robust error handling.

## Solution Architecture

The solution consists of the following projects:

### Core Projects
- **Biomedix.Middleware.Core** - Shared models, interfaces, and utilities
- **Biomedix.Middleware.Protocols** - ASTM/HL7 protocol parsers with framing and checksums
- **Biomedix.Middleware.Adapters** - Device-specific adapters for lab analyzers
- **Biomedix.Middleware.Service** - Windows Service host with background workers
- **Biomedix.Middleware.Tray** - WPF tray application for configuration and monitoring

### Supporting Projects
- **Biomedix.Middleware.Simulator** - Device simulator CLI for testing
- **Biomedix.Middleware.Tests.Unit** - Unit tests
- **Biomedix.Middleware.Tests.Integration** - Integration tests

## Implemented Components

### ✅ Architecture & Design
- Complete architecture document with mermaid diagrams
- Component and sequence flow diagrams
- Scalability and deployment considerations

### ✅ Solution Structure
- .NET 8 solution with all required projects
- Proper project references and NuGet packages
- MSBuild configuration for Windows deployment

### ✅ Core Models & Interfaces
- `UnifiedLabResult` schema for normalized test results
- `IDeviceAdapter` interface for pluggable device support
- `IProtocolParser` interface for ASTM/HL7 parsing
- `ILabResultQueue` interface for offline-first queuing
- `IBiomedixApiClient` interface for API integration
- `ITestCodeMapper` interface for vendor code mapping
- Complete configuration models with validation

### ✅ Protocol Layer
- **FrameDetector** - Handles STX/ETX boundaries and partial frame assembly
- **ChecksumValidator** - LRC and MLLP checksum verification
- **ASTMParser** - Complete ASTM protocol implementation with record parsing
- **HL7Parser** - Complete HL7 implementation with segment parsing
- **ProtocolParserFactory** - Factory pattern for parser creation

### ✅ Device Adapter Foundation
- **BaseDeviceAdapter** - Common functionality for all device adapters
- Serial and TCP communication support
- Async data reading and processing
- Connection management and error handling
- Protocol integration and message acknowledgment

## Device Models Configuration

The middleware supports three laboratory analyzer models:

### Snibe Maglumi 600 (Immunoassay/Hormones)
- **Protocol**: ASTM
- **Connection**: Serial (COM port) or TCP/IP
- **Specialty**: Immunoassay testing, hormone analysis
- **Default Settings**: 9600 baud, 8 data bits, no parity, 1 stop bit

### Snibe Biossays 240 Plus (Biochemistry)
- **Protocol**: ASTM  
- **Connection**: Serial (COM port) or TCP/IP
- **Specialty**: Clinical chemistry, routine biochemistry
- **Default Settings**: 9600 baud, 8 data bits, no parity, 1 stop bit

### Genrui KT 6600 (Hematology)
- **Protocol**: HL7
- **Connection**: Serial (COM port) or TCP/IP
- **Specialty**: Complete blood count, hematology analysis
- **Default Settings**: 19200 baud, 8 data bits, no parity, 1 stop bit

## Configuration Example

```json
{
  "deviceModel": "Maglumi600",
  "connection": {
    "mode": "Serial",
    "serial": {
      "port": "COM3",
      "baud": 9600,
      "parity": "None",
      "dataBits": 8,
      "stopBits": 1,
      "readTimeoutMs": 5000,
      "writeTimeoutMs": 5000
    }
  },
  "protocol": {
    "type": "ASTM",
    "framing": {
      "stx": 2,
      "etx": 3,
      "eot": 4,
      "ack": 6,
      "nak": 21
    },
    "checksum": "LRC",
    "maxMessageSizeBytes": 65536,
    "messageTimeoutMs": 30000
  },
  "api": {
    "baseUrl": "https://api.biomedix.example.com",
    "apiKey": "your-api-key-here",
    "idempotencyHeader": "Idempotency-Key",
    "timeoutMs": 30000,
    "maxRetries": 3,
    "initialRetryDelayMs": 1000,
    "maxRetryDelayMs": 30000
  },
  "mappingFile": "C:\\ProgramData\\Biomedix\\middleware\\testcode-map.json",
  "logs": {
    "level": "Information",
    "retentionDays": 14,
    "maxFileSizeMB": 100,
    "filePathTemplate": "C:\\ProgramData\\Biomedix\\middleware\\logs\\middleware-.log"
  },
  "updates": {
    "autoUpdate": true,
    "channel": "stable",
    "checkIntervalHours": 24
  }
}
```

## Remaining Implementation Tasks

### 1. Complete Device Adapters

Create specific implementations for each device:

```csharp
// src/Biomedix.Middleware.Adapters/Devices/Maglumi600Adapter.cs
public class Maglumi600Adapter : BaseDeviceAdapter
{
    public override string DeviceModel => DeviceModels.Maglumi600;

    protected override async Task ValidateDeviceConfigurationAsync(MiddlewareConfiguration configuration, CancellationToken cancellationToken)
    {
        // Validate device-specific settings
        if (!configuration.Protocol.Type.Equals("ASTM", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Maglumi 600 requires ASTM protocol");
    }

    protected override UnifiedLabResult? ConvertToUnifiedResult(ParsedMessage message)
    {
        // Convert ASTM result records to unified schema
        // Map vendor test codes to Biomedix codes
        // Handle device-specific data formats
    }

    protected override Dictionary<string, object>? GetExtendedStatusInfo()
    {
        return new Dictionary<string, object>
        {
            ["DeviceType"] = "Immunoassay Analyzer",
            ["Manufacturer"] = "Snibe",
            ["Model"] = "Maglumi 600"
        };
    }
}
```

### 2. SQLite Queue Implementation

```csharp
// src/Biomedix.Middleware.Service/Data/SqliteLabResultQueue.cs
public class SqliteLabResultQueue : ILabResultQueue
{
    private readonly string _connectionString;
    private readonly ILogger<SqliteLabResultQueue> _logger;

    public async Task<long> EnqueueAsync(UnifiedLabResult result, CancellationToken cancellationToken = default)
    {
        // Insert with idempotency check
        // Handle duplicate detection
        // Return queue ID
    }

    public async Task<IEnumerable<QueuedLabResult>> GetNextBatchAsync(int batchSize = 10, CancellationToken cancellationToken = default)
    {
        // Return pending/retry items
        // Order by priority and enqueue time
        // Mark as in-progress
    }

    // Additional queue methods...
}
```

### 3. Biomedix API Client

```csharp
// src/Biomedix.Middleware.Service/Api/BiomedixApiClient.cs
public class BiomedixApiClient : IBiomedixApiClient
{
    private readonly HttpClient _httpClient;
    private readonly ApiConfiguration _config;
    private readonly ILogger<BiomedixApiClient> _logger;

    public async Task<ApiSubmissionResult> SubmitLabResultAsync(UnifiedLabResult result, CancellationToken cancellationToken = default)
    {
        // Implement idempotent HTTP POST
        // Add retry logic with exponential backoff
        // Handle rate limiting and circuit breaking
    }

    // Additional API methods...
}
```

### 4. Windows Service Host

```csharp
// src/Biomedix.Middleware.Service/Program.cs
public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        
        builder.Services.AddWindowsService(options =>
        {
            options.ServiceName = "Biomedix Lab Middleware";
        });

        // Configure services
        builder.Services.AddSingleton<IDeviceAdapter, DeviceAdapterFactory>();
        builder.Services.AddSingleton<ILabResultQueue, SqliteLabResultQueue>();
        builder.Services.AddSingleton<IBiomedixApiClient, BiomedixApiClient>();
        builder.Services.AddHostedService<DeviceMonitorService>();
        builder.Services.AddHostedService<QueueProcessorService>();

        var host = builder.Build();
        await host.RunAsync();
    }
}
```

### 5. WPF Tray Application

```csharp
// src/Biomedix.Middleware.Tray/MainWindow.xaml.cs
public partial class MainWindow : Window
{
    private readonly ConfigurationService _configService;
    private readonly ServiceController _serviceController;

    public MainWindow()
    {
        InitializeComponent();
        // Initialize configuration wizard
        // Setup device testing
        // Implement status monitoring
    }

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        // Test device connectivity
        // Validate configuration
        // Show results to user
    }
}
```

### 6. Device Simulator

```csharp
// src/Biomedix.Middleware.Simulator/Program.cs
class Program
{
    static async Task Main(string[] args)
    {
        var app = new CommandLineApplication();
        app.Name = "biomedix-simulator";
        app.Description = "Device simulator for testing Biomedix Middleware";

        app.Command("astm", cmd =>
        {
            cmd.Description = "Simulate ASTM device";
            var portOption = cmd.Option("-p|--port", "COM port or TCP port", CommandOptionType.SingleValue);
            var fileOption = cmd.Option("-f|--file", "ASTM sample file", CommandOptionType.SingleValue);
            
            cmd.OnExecute(() => SimulateASTMDevice(portOption.Value(), fileOption.Value()));
        });

        await app.ExecuteAsync(args);
    }
}
```

### 7. Test Code Mapping

```json
// testcode-map.json
{
  "version": "1.0",
  "lastModified": "2025-01-10T00:00:00Z",
  "devices": [
    {
      "deviceModel": "Maglumi600",
      "manufacturer": "Snibe",
      "mappings": [
        {
          "vendorCode": "TSH",
          "biomedixCode": "TSH",
          "testName": "Thyroid Stimulating Hormone",
          "category": "Immunology",
          "standardUnits": "mIU/L",
          "referenceRange": "0.27-4.2"
        }
      ]
    }
  ]
}
```

## Installation & Deployment

### MSI Installer (WiX)

```xml
<!-- installer/setup.wxs -->
<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi">
  <Product Id="*" Name="Biomedix Lab Middleware" Language="1033" Version="1.0.0.0" Manufacturer="Health Axis Lab">
    <Package InstallerVersion="200" Compressed="yes" InstallScope="perMachine" />
    
    <Feature Id="ProductFeature" Title="Biomedix Middleware" Level="1">
      <ComponentGroupRef Id="ProductComponents" />
      <ComponentRef Id="ServiceComponent" />
      <ComponentRef Id="TrayAppComponent" />
    </Feature>
    
    <ServiceInstall Id="BiomedixService" Type="ownProcess" Vital="yes" Name="BiomedixMiddleware" DisplayName="Biomedix Lab Middleware" Description="Laboratory data integration service" Start="auto" Account="LocalSystem" ErrorControl="ignore" Interactive="no">
      <util:ServiceConfig FirstFailureActionType="restart" SecondFailureActionType="restart" ThirdFailureActionType="restart" />
    </ServiceInstall>
  </Product>
</Wix>
```

### Build Script

```powershell
# installer/build-installer.ps1
param(
    [string]$Configuration = "Release",
    [string]$Version = "1.0.0"
)

Write-Host "Building Biomedix Middleware Installer v$Version" -ForegroundColor Green

# Build solution
dotnet build ../Biomedix.Middleware.sln -c $Configuration --no-restore

# Create installer
candle setup.wxs -dConfiguration=$Configuration -dVersion=$Version
light setup.wixobj -o "BiomedixMiddleware_v$Version.msi"

Write-Host "Installer created: BiomedixMiddleware_v$Version.msi" -ForegroundColor Green
```

## Testing Strategy

### Unit Tests

```csharp
// tests/Biomedix.Middleware.Tests.Unit/Protocols/ASTMParserTests.cs
public class ASTMParserTests
{
    [Fact]
    public void ParseResultRecord_ValidASTM_ReturnsCorrectResult()
    {
        // Arrange
        var parser = new ASTMParser(_logger);
        var astmMessage = "1R|1|^TSH|2.14|mIU/L|0.27-4.2|N|20250110064200|MAGLUMI|OP07|";

        // Act
        var result = parser.ParseASTMMessage(Encoding.ASCII.GetBytes(astmMessage));

        // Assert
        Assert.Equal("TSH", result.Content["TestCode"]);
        Assert.Equal("2.14", result.Content["Result"]);
    }
}
```

### Integration Tests

```csharp
// tests/Biomedix.Middleware.Tests.Integration/DeviceAdapterTests.cs
public class DeviceAdapterIntegrationTests : IClassFixture<TestServerFixture>
{
    [Fact]
    public async Task Maglumi600Adapter_ReceiveResult_UploadsToAPI()
    {
        // Arrange
        var adapter = new Maglumi600Adapter(_logger, _parserFactory, _mapper);
        var mockApiServer = new WireMockServer();

        // Act
        await adapter.ProcessSimulatedResult(SampleASTMResults.TSHResult);

        // Assert
        mockApiServer.VerifyReceivedRequest("/ingest/lab-result");
    }
}
```

## Security Considerations

### Data Protection
- Configuration files stored in protected `%ProgramData%` location
- API keys encrypted using Windows DPAPI
- Minimal PHI logging with data sanitization
- TLS 1.2+ enforced for all API communications

### Access Control
- Service runs with minimal required privileges
- File system ACLs limit access to middleware data
- Audit logging for configuration changes
- Secure defaults for all settings

## Monitoring & Observability

### Structured Logging
```json
{
  "timestamp": "2025-01-10T06:42:05.123Z",
  "level": "Information",
  "message": "Lab result processed successfully",
  "deviceId": "Maglumi600-A1B2C3D4",
  "sampleId": "A24-0009123",
  "testCode": "TSH",
  "duration": "00:00:00.045"
}
```

### Performance Counters
- Messages processed per minute
- Queue depth and age
- API response times
- Connection failure rate

### Health Endpoints
```csharp
// Local health check endpoint
app.MapGet("/health", () => new
{
    Status = "Healthy",
    DeviceConnection = deviceAdapter.Status.ToString(),
    QueueDepth = queue.GetPendingCount(),
    LastMessageTime = deviceAdapter.LastCommunication,
    APIConnectivity = apiClient.IsHealthy
});
```

## Troubleshooting Guide

### Common Issues

#### COM Port Access Denied
- **Cause**: Port already in use by another application
- **Solution**: Check `Device Manager`, restart middleware service
- **Prevention**: Configure port locking detection

#### Checksum Validation Failures
- **Cause**: Electrical interference, wrong framing settings
- **Solution**: Verify cable connections, adjust protocol settings
- **Diagnostics**: Enable verbose logging, use simulator to test

#### API Authentication Errors
- **Cause**: Invalid or expired API key
- **Solution**: Update API key in configuration, restart service
- **Monitoring**: Set up API key expiration alerts

#### Queue Backup
- **Cause**: Extended network outage, API server issues
- **Solution**: Monitor queue statistics, implement manual queue drain
- **Prevention**: Configure queue size limits and alerts

## Development Environment

### Prerequisites
- Visual Studio 2022 or VS Code with C# Dev Kit
- .NET 8 SDK
- Windows 10/11 or Windows Server 2019+
- SQL Server Express or SQLite for development

### Getting Started

1. **Clone and restore packages**:
   ```bash
   git clone <repository-url>
   cd biomedix-middleware
   dotnet restore
   ```

2. **Configure development settings**:
   ```json
   // appsettings.Development.json
   {
     "deviceModel": "Simulator",
     "connection": { "mode": "Tcp", "tcp": { "host": "localhost", "port": 5001 } },
     "api": { "baseUrl": "https://localhost:5000", "apiKey": "dev-key" }
   }
   ```

3. **Run services**:
   ```bash
   # Start middleware service
   dotnet run --project src/Biomedix.Middleware.Service

   # Start device simulator
   dotnet run --project src/Biomedix.Middleware.Simulator -- astm -p 5001 -f samples/maglumi-results.astm

   # Launch tray app
   dotnet run --project src/Biomedix.Middleware.Tray
   ```

## Production Deployment

### System Requirements
- **OS**: Windows 10/11 Professional or Windows Server 2019+
- **Runtime**: .NET 8 Desktop Runtime
- **Memory**: 512MB RAM minimum, 1GB recommended
- **Storage**: 100MB for application, 1GB for logs and queue
- **Network**: Outbound HTTPS (443) for API communication

### Installation Steps

1. **Download and run installer**: `BiomedixMiddleware_v1.0.0.msi`
2. **Run configuration wizard**: Start menu → Biomedix → Configuration Wizard
3. **Select device model and connection settings**
4. **Configure API endpoint and authentication**
5. **Test connectivity** to device and API
6. **Start service**: Services console → Biomedix Lab Middleware → Start
7. **Verify operation**: Check tray application for green status indicators

### Maintenance

#### Daily Tasks
- Check tray application status indicators
- Review queue depth for any backlog
- Verify last message received timestamp

#### Weekly Tasks
- Review log files for errors or warnings
- Check disk space usage
- Verify API connectivity and authentication

#### Monthly Tasks
- Update middleware if new version available
- Review and clean old log files
- Backup configuration and test code mappings
- Review system performance metrics

## Support & Documentation

### Log Locations
- **Application Logs**: `C:\ProgramData\Biomedix\middleware\logs\`
- **Windows Event Log**: Applications and Services → Biomedix Middleware
- **Configuration**: `C:\ProgramData\Biomedix\middleware\settings.json`

### API Reference
- **Endpoint**: `POST /ingest/lab-result`
- **Authentication**: Bearer token or API key header
- **Idempotency**: Required for duplicate prevention
- **Rate Limits**: 1000 requests per minute per API key

This README provides a comprehensive foundation for completing the Biomedix Lab Middleware implementation. The architecture and core components are fully designed and partially implemented, with clear guidance for completing the remaining features.