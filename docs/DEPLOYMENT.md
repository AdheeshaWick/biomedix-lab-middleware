# Biomedix Lab Middleware - Deployment Guide

## Prerequisites

### System Requirements
- **Operating System**: Windows 10 Professional or Windows Server 2019+
- **Runtime**: .NET 8 Desktop Runtime (x64)
- **Memory**: 1GB RAM minimum, 2GB recommended
- **Storage**: 500MB for application, 2GB for logs and queue storage
- **Network**: Outbound HTTPS (port 443) for API communication

### Hardware Requirements
- **Serial Connection**: Available COM port or USB-to-Serial adapter
- **TCP Connection**: Network connectivity to device IP address
- **Device Compatibility**: One of the supported analyzers:
  - Snibe Maglumi 600 (Immunoassay)
  - Snibe Biossays 240 Plus (Biochemistry)
  - Genrui KT 6600 (Hematology)

## Installation Process

### Step 1: Download and Install .NET Runtime

1. Download .NET 8 Desktop Runtime from Microsoft:
   ```
   https://dotnet.microsoft.com/download/dotnet/8.0
   ```

2. Run the installer with administrator privileges
3. Verify installation by opening Command Prompt and running:
   ```cmd
   dotnet --info
   ```

### Step 2: Install Biomedix Middleware

1. Download the latest installer: `BiomedixMiddleware_v1.0.0.msi`
2. Right-click the installer and select "Run as administrator"
3. Follow the installation wizard:
   - Accept the license agreement
   - Choose installation directory (default: `C:\Program Files\Biomedix\Middleware`)
   - Select components:
     - ✅ Core Service (required)
     - ✅ Tray Application (recommended)
     - ✅ Configuration Wizard (recommended)
     - ⬜ Device Simulator (optional, for testing)

4. Complete the installation

### Step 3: Initial Configuration

#### Option A: Configuration Wizard (Recommended)

1. Launch the Configuration Wizard from Start Menu:
   ```
   Start → Biomedix → Configuration Wizard
   ```

2. **Device Selection**:
   - Select your analyzer model from the dropdown
   - Enter a descriptive name for this installation

3. **Connection Settings**:
   - **Serial Connection**:
     - Select COM port from available ports
     - Set baud rate (use device default or consult manual)
     - Configure data bits, parity, and stop bits
   - **TCP Connection**:
     - Enter device IP address
     - Set port number (usually 5001 for lab instruments)
     - Test connectivity

4. **API Configuration**:
   - Enter Biomedix API base URL
   - Input your API key (provided by Biomedix)
   - Test API connectivity and authentication

5. **Advanced Settings** (Optional):
   - Adjust protocol timeouts
   - Configure logging level
   - Set queue retention policies
   - Enable auto-updates

6. **Validation and Testing**:
   - Run connection tests
   - Validate configuration
   - Save settings

#### Option B: Manual Configuration

1. Navigate to configuration directory:
   ```
   C:\ProgramData\Biomedix\middleware\
   ```

2. Edit `settings.json` using the sample configuration:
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
         "stopBits": 1
       }
     },
     "protocol": {
       "type": "ASTM",
       "checksum": "LRC"
     },
     "api": {
       "baseUrl": "https://api.biomedix.yourlab.com",
       "apiKey": "your-api-key-here"
     }
   }
   ```

3. Copy test code mappings:
   ```cmd
   copy "samples\testcode-mapping-sample.json" "C:\ProgramData\Biomedix\middleware\testcode-map.json"
   ```

### Step 4: Service Configuration

1. Open Windows Services console:
   ```
   Start → Run → services.msc
   ```

2. Locate "Biomedix Lab Middleware" service
3. Right-click and select "Properties"
4. Configure service settings:
   - **Startup Type**: Automatic (Delayed Start)
   - **Log On**: Local System (default) or dedicated service account
   - **Recovery**: Restart the service on failure

5. Start the service:
   ```cmd
   net start BiomedixMiddleware
   ```

### Step 5: Verification

1. **Check Service Status**:
   - Service should be running in Services console
   - Event Viewer should show startup messages

2. **Launch Tray Application**:
   ```
   Start → Biomedix → Middleware Monitor
   ```

3. **Verify Indicators**:
   - 🟢 Device: Connected and reading
   - 🟢 Queue: Processing normally
   - 🟢 API: Connected and authenticated

4. **Test with Sample Data** (if simulator installed):
   ```cmd
   cd "C:\Program Files\Biomedix\Middleware\Simulator"
   BiomedixSimulator.exe astm -p COM3 -f samples\maglumi600-sample.astm
   ```

## Device-Specific Configuration

### Snibe Maglumi 600 (Immunoassay)

**Default Settings**:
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
      "stopBits": 1
    }
  },
  "protocol": {
    "type": "ASTM",
    "checksum": "LRC"
  }
}
```

**Device Configuration**:
1. Access device setup menu
2. Navigate to Communication → LIS Settings
3. Configure:
   - Protocol: ASTM
   - Baud Rate: 9600
   - Data Format: 8N1
   - Flow Control: None

### Snibe Biossays 240 Plus (Biochemistry)

**Default Settings**:
```json
{
  "deviceModel": "Biossays240Plus",
  "connection": {
    "mode": "Serial",
    "serial": {
      "port": "COM3",
      "baud": 9600,
      "parity": "None",
      "dataBits": 8,
      "stopBits": 1
    }
  },
  "protocol": {
    "type": "ASTM",
    "checksum": "LRC"
  }
}
```

**Device Configuration**:
1. Access main menu → Setup → Communication
2. Set:
   - Interface: RS232
   - Protocol: ASTM
   - Baud: 9600
   - Auto Transmission: Enabled

### Genrui KT 6600 (Hematology)

**Default Settings**:
```json
{
  "deviceModel": "GenruiKT6600",
  "connection": {
    "mode": "Serial",
    "serial": {
      "port": "COM3",
      "baud": 19200,
      "parity": "None",
      "dataBits": 8,
      "stopBits": 1
    }
  },
  "protocol": {
    "type": "HL7",
    "checksum": "MLLP"
  }
}
```

**Device Configuration**:
1. Menu → Setup → Communication Setup
2. Configure:
   - Protocol: HL7
   - Connection: RS232
   - Baud Rate: 19200
   - Data Bits: 8, No Parity, 1 Stop Bit

## Network Configuration (TCP Mode)

### Device Network Setup

1. **Configure Device IP**:
   - Access device network settings
   - Set static IP address in same subnet as PC
   - Configure subnet mask and gateway

2. **Test Connectivity**:
   ```cmd
   ping [device-ip-address]
   telnet [device-ip-address] [port]
   ```

3. **Firewall Configuration**:
   - Open inbound port for device communication
   - Ensure Windows Firewall allows middleware service

### Example TCP Configuration

```json
{
  "connection": {
    "mode": "Tcp",
    "tcp": {
      "host": "192.168.1.100",
      "port": 5001,
      "connectTimeoutMs": 10000,
      "readTimeoutMs": 5000
    }
  }
}
```

## Security Configuration

### File System Permissions

1. **Program Files** (Read-only for service):
   ```
   C:\Program Files\Biomedix\Middleware\
   ```

2. **Data Directory** (Full control for service):
   ```
   C:\ProgramData\Biomedix\middleware\
   ```

3. **Service Account Permissions**:
   - Log on as a service
   - Access to COM ports
   - Network access for API calls

### API Authentication

1. **Obtain API Key**:
   - Contact Biomedix support
   - Provide lab identification and device serial numbers
   - Receive API key and base URL

2. **Configure Authentication**:
   ```json
   {
     "api": {
       "baseUrl": "https://api.biomedix.yourlab.com",
       "apiKey": "bmx_live_abc123...",
       "idempotencyHeader": "Idempotency-Key"
     }
   }
   ```

3. **Test Authentication**:
   ```cmd
   curl -H "Authorization: Bearer bmx_live_abc123..." ^
        https://api.biomedix.yourlab.com/health
   ```

## Monitoring and Maintenance

### Log File Locations

1. **Application Logs**:
   ```
   C:\ProgramData\Biomedix\middleware\logs\middleware-20250110.log
   ```

2. **Windows Event Log**:
   ```
   Event Viewer → Applications and Services Logs → Biomedix Middleware
   ```

3. **Queue Database**:
   ```
   C:\ProgramData\Biomedix\middleware\results.db
   ```

### Health Check Endpoints

1. **Local Status** (if enabled):
   ```
   http://localhost:8080/health
   ```

2. **Tray Application**:
   - Right-click system tray icon
   - Select "Show Status"

### Regular Maintenance Tasks

#### Daily Checks
- ✅ Service running status
- ✅ Tray application indicators
- ✅ Recent message activity
- ✅ Queue depth normal (<100 items)

#### Weekly Checks
- ✅ Log file review for errors
- ✅ Disk space utilization
- ✅ API connectivity test
- ✅ Device communication test

#### Monthly Checks
- ✅ Software updates available
- ✅ Log file cleanup (>30 days)
- ✅ Configuration backup
- ✅ Performance metrics review

### Performance Tuning

1. **Queue Processing**:
   ```json
   {
     "api": {
       "maxRetries": 3,
       "initialRetryDelayMs": 1000,
       "maxRetryDelayMs": 30000
     }
   }
   ```

2. **Memory Optimization**:
   ```json
   {
     "protocol": {
       "maxMessageSizeBytes": 65536,
       "messageTimeoutMs": 30000
     }
   }
   ```

3. **Logging Optimization**:
   ```json
   {
     "logs": {
       "level": "Information",
       "maxFileSizeMB": 100,
       "retentionDays": 14
     }
   }
   ```

## Troubleshooting Common Issues

### Service Won't Start

1. **Check Event Log**:
   ```
   Event Viewer → Windows Logs → Application
   ```

2. **Verify .NET Runtime**:
   ```cmd
   dotnet --info
   ```

3. **Check File Permissions**:
   ```cmd
   icacls "C:\ProgramData\Biomedix\middleware" /grant "NT AUTHORITY\LOCAL SERVICE":(OI)(CI)F
   ```

### Device Connection Issues

1. **Serial Port Problems**:
   - Check Device Manager for COM port conflicts
   - Verify cable connections
   - Test with different baud rates

2. **TCP Connection Problems**:
   - Ping device IP address
   - Check firewall settings
   - Verify device network configuration

### API Communication Failures

1. **Authentication Errors**:
   - Verify API key validity
   - Check base URL configuration
   - Test with curl or Postman

2. **Network Connectivity**:
   - Check internet connection
   - Verify proxy settings
   - Test DNS resolution

### Queue Processing Issues

1. **Check Queue Database**:
   ```cmd
   sqlite3 "C:\ProgramData\Biomedix\middleware\results.db" ".tables"
   ```

2. **Monitor Queue Depth**:
   - Use tray application
   - Check log files for processing errors

3. **Manual Queue Drain**:
   - Stop service
   - Review failed items
   - Restart service

## Backup and Recovery

### Configuration Backup

1. **Create Backup Script**:
   ```batch
   @echo off
   set BACKUP_DIR=C:\Backup\Biomedix\%date:~-4,4%-%date:~-10,2%-%date:~-7,2%
   mkdir "%BACKUP_DIR%"
   
   copy "C:\ProgramData\Biomedix\middleware\settings.json" "%BACKUP_DIR%\"
   copy "C:\ProgramData\Biomedix\middleware\testcode-map.json" "%BACKUP_DIR%\"
   copy "C:\ProgramData\Biomedix\middleware\results.db" "%BACKUP_DIR%\"
   
   echo Backup completed to %BACKUP_DIR%
   ```

2. **Schedule Weekly Backups**:
   - Use Windows Task Scheduler
   - Run as service account
   - Email notifications on failure

### Disaster Recovery

1. **Fresh Installation**:
   - Install middleware on new system
   - Restore configuration files
   - Import queue database

2. **Service Recovery**:
   ```cmd
   sc stop BiomedixMiddleware
   copy backup\settings.json "C:\ProgramData\Biomedix\middleware\"
   copy backup\results.db "C:\ProgramData\Biomedix\middleware\"
   sc start BiomedixMiddleware
   ```

## Support Information

### Log Collection for Support

1. **Gather System Information**:
   ```cmd
   systeminfo > system-info.txt
   msinfo32 /report msinfo.txt
   ```

2. **Export Event Logs**:
   ```cmd
   wevtutil epl Application Application.evtx
   wevtutil epl System System.evtx
   ```

3. **Collect Application Logs**:
   ```cmd
   robocopy "C:\ProgramData\Biomedix\middleware\logs" "support-logs" /s /maxage:7
   ```

### Contact Information

- **Technical Support**: support@biomedix.com
- **Emergency Support**: +1-800-BIOMEDIX
- **Documentation**: https://docs.biomedix.com/middleware
- **Status Page**: https://status.biomedix.com

### Remote Support Access

1. **TeamViewer** (if approved):
   - Install TeamViewer Host
   - Provide ID and password to support

2. **Windows Remote Assistance**:
   - Start → Windows Remote Assistance
   - Create invitation file
   - Send to support team

This deployment guide provides comprehensive instructions for installing, configuring, and maintaining the Biomedix Lab Middleware in production environments.