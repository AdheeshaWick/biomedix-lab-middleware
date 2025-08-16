# Health Axis Lab Middleware - Architecture Document

## Overview

The Health Axis Lab Middleware is a production-grade Windows service that captures test results from laboratory analyzer devices and reliably transmits them to the Biomedix HTTP API. The system is designed with offline-first principles, pluggable device adapters, and robust error handling.

## High-Level Architecture

### Component Architecture

```mermaid
graph TB
    subgraph "Lab PC Environment"
        subgraph "Analyzer Devices"
            MAG[Snibe Maglumi 600<br/>Immunoassay]
            BIO[Snibe Biossays 240 Plus<br/>Biochemistry]
            GEN[Genrui KT 6600<br/>Hematology]
        end
        
        subgraph "Middleware Components"
            WS[Windows Service<br/>Host]
            TA[Tray Application<br/>UI/Config]
            
            subgraph "Core Engine"
                DM[Device Manager]
                PA[Protocol Adapters]
                QM[Queue Manager]
                AC[API Client]
            end
            
            subgraph "Data Layer"
                DB[(SQLite Queue<br/>results.db)]
                CF[Config Files<br/>settings.json]
                LF[Log Files<br/>Structured JSON]
            end
        end
    end
    
    subgraph "External Services"
        API[Biomedix HTTP API<br/>Lab Results Ingestion]
    end
    
    MAG -.->|Serial/TCP| DM
    BIO -.->|Serial/TCP| DM
    GEN -.->|Serial/TCP| DM
    
    DM --> PA
    PA --> QM
    QM --> DB
    QM --> AC
    AC --> API
    
    WS --> DM
    TA --> WS
    TA --> CF
    
    style WS fill:#e1f5fe
    style TA fill:#f3e5f5
    style DB fill:#fff3e0
    style API fill:#e8f5e8
```

### Sequence Flow - Result Processing

```mermaid
sequenceDiagram
    participant Device as Analyzer Device
    participant Adapter as Device Adapter
    participant Parser as Protocol Parser
    participant Queue as SQLite Queue
    participant Worker as Upload Worker
    participant API as Biomedix API
    
    Note over Device,API: Normal Flow - Test Result Processing
    
    Device->>+Adapter: Raw bytes (Serial/TCP)
    Adapter->>+Parser: Frame detection & validation
    Parser->>Parser: Checksum validation
    Parser->>Device: ACK/NAK response
    
    alt Complete Result Detected
        Parser->>+Adapter: Parsed ASTM/HL7 message
        Adapter->>Adapter: Map to Unified Schema
        Adapter->>+Queue: Store with idempotency key
        Queue-->>-Adapter: Persisted successfully
        
        Queue->>+Worker: New result available
        Worker->>+API: POST /ingest/lab-result
        Note right of API: Idempotency-Key header
        
        alt API Success (2xx)
            API-->>-Worker: 200 OK
            Worker->>Queue: Mark as delivered
        else API Error (4xx/5xx)
            API-->>Worker: Error response
            Worker->>Worker: Exponential backoff
            Worker->>Queue: Increment retry count
        end
    else Partial/Incomplete Result
        Parser-->>-Adapter: Buffer incomplete data
        Note right of Adapter: Wait for completion marker
    end
```

### Data Flow Architecture

```mermaid
graph LR
    subgraph "Input Layer"
        D1[Device Data<br/>ASTM/HL7]
        D2[Serial/TCP<br/>Communication]
    end
    
    subgraph "Processing Layer"
        F1[Frame Detection<br/>STX/ETX]
        F2[Protocol Parsing<br/>Records & Fields]
        F3[Schema Mapping<br/>Vendor → Unified]
        F4[Validation<br/>Checksums & Rules]
    end
    
    subgraph "Persistence Layer"
        Q1[Local Queue<br/>SQLite]
        Q2[Idempotency<br/>Deduplication]
    end
    
    subgraph "Output Layer"
        A1[HTTP Client<br/>Retry Logic]
        A2[API Integration<br/>Biomedix]
    end
    
    D1 --> D2
    D2 --> F1
    F1 --> F2
    F2 --> F3
    F3 --> F4
    F4 --> Q1
    Q1 --> Q2
    Q2 --> A1
    A1 --> A2
    
    style F1 fill:#ffe0b2
    style F2 fill:#ffe0b2
    style Q1 fill:#e1f5fe
    style A1 fill:#e8f5e8
```

## Core Design Principles

### 1. Offline-First Architecture
- **Local SQLite Queue**: All results are persisted locally before API transmission
- **Graceful Degradation**: System continues collecting results during network outages
- **Backlog Processing**: Automatic drain of queued results when connectivity resumes
- **Idempotency**: Prevents duplicate submissions during retries

### 2. Pluggable Device Adapters
- **IDeviceAdapter Interface**: Clean abstraction for device-specific implementations
- **Protocol Agnostic**: Supports both ASTM and HL7 message formats
- **Connection Flexibility**: Serial (COM) and TCP modes with configurable parameters
- **Hot-Swappable**: Configuration changes don't require service restart

### 3. Robust Communication
- **Frame Detection**: Proper STX/ETX boundary detection for message integrity
- **Checksum Validation**: LRC and MLLP checksum verification
- **ACK/NAK Protocol**: Proper acknowledgment handling per device requirements
- **Connection Recovery**: Automatic reconnection on communication failures

### 4. Security & Compliance
- **Minimal PHI Logging**: Structured logs exclude patient identifiable information
- **Secure Configuration**: Settings stored in protected %ProgramData% location
- **TLS Enforcement**: HTTPS API communication with certificate validation
- **Access Control**: Service runs with minimal required privileges

## Project Structure

```
Biomedix.Middleware/
├── src/
│   ├── Biomedix.Middleware.Core/           # Shared models, interfaces, utilities
│   ├── Biomedix.Middleware.Protocols/      # ASTM/HL7 parsers and framers
│   ├── Biomedix.Middleware.Adapters/       # Device-specific adapters
│   ├── Biomedix.Middleware.Service/        # Windows Service host
│   ├── Biomedix.Middleware.Tray/          # WPF tray application
│   └── Biomedix.Middleware.Simulator/      # Device simulator CLI
├── tests/
│   ├── Biomedix.Middleware.Tests.Unit/     # Unit tests
│   └── Biomedix.Middleware.Tests.Integration/ # Integration tests
├── samples/
│   ├── astm-samples/                       # Sample ASTM messages
│   └── hl7-samples/                        # Sample HL7 messages
├── installer/
│   ├── setup.wxs                          # WiX installer definition
│   └── build-installer.ps1                # Build automation
└── docs/
    ├── DEPLOYMENT.md                       # Installation guide
    └── TROUBLESHOOTING.md                  # Common issues & solutions
```

## Key Components

### 1. Device Adapters
Each device adapter implements `IDeviceAdapter` with device-specific protocol handling:

- **Maglumi600Adapter**: ASTM-based immunoassay analyzer
- **Biossays240PlusAdapter**: ASTM-based biochemistry analyzer  
- **GenruiKT6600Adapter**: HL7-based hematology analyzer

### 2. Protocol Layer
- **AstmParser**: Frame detection, checksum validation, record parsing
- **Hl7Parser**: MLLP framing, segment parsing, message validation
- **FrameDetector**: Handles STX/ETX boundaries and partial frame assembly
- **ChecksumValidator**: LRC and MLLP checksum verification

### 3. Queue Management
- **SqliteQueue**: Persistent storage with auto-migrations
- **UploadWorker**: Background service for API transmission
- **IdempotencyManager**: Duplicate detection and retry tracking

### 4. Configuration System
- **ConfigurationManager**: Settings validation and hot-reload
- **DeviceProfileManager**: Pre-configured device templates
- **MappingManager**: Test code translation tables

## Scalability Considerations

### Performance
- **Async I/O**: Non-blocking communication with devices and API
- **Bounded Channels**: Memory-efficient message buffering
- **Connection Pooling**: Reusable HTTP connections for API calls
- **Batch Processing**: Configurable batch sizes for API efficiency

### Monitoring
- **Structured Logging**: JSON logs with correlation IDs via Serilog
- **Health Endpoints**: Local HTTP endpoint for system status
- **Performance Counters**: Windows Performance Counter integration
- **Alerting Integration**: Event Log entries for critical errors

### Maintenance
- **Auto-Updates**: Squirrel-based silent update mechanism
- **Configuration Validation**: Schema validation with helpful error messages
- **Diagnostic Tools**: Built-in connectivity testing and device simulation
- **Log Rotation**: Automatic cleanup with configurable retention

## Deployment Strategy

### Installation Flow
1. **MSI Package**: Single-click installation with elevation prompts
2. **Service Registration**: Automatic Windows Service installation
3. **Configuration Wizard**: First-run setup for device and API settings
4. **Validation**: Connection testing before service activation
5. **Monitoring Setup**: Tray application optional installation

### Update Process
1. **Background Checks**: Periodic update availability checks
2. **Silent Download**: Non-disruptive update package retrieval
3. **Staged Deployment**: Apply updates during low-activity periods
4. **Rollback Capability**: Previous version restoration on failure
5. **Notification**: User notification of successful updates

This architecture ensures reliable, maintainable, and scalable laboratory data integration while meeting all compliance and operational requirements.y