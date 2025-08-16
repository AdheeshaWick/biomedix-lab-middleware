# Biomedix Lab Middleware - Installer Build Guide

This directory contains all the necessary files and scripts to build professional MSI installers for the Biomedix Lab Middleware system.

## 📋 Prerequisites

### Required Software
- **WiX Toolset v3.11** - [Download from WiX Toolset](https://wixtoolset.org/releases/)
- **.NET 8.0 SDK** - [Download from Microsoft](https://dotnet.microsoft.com/download)
- **PowerShell 5.1+** (Windows PowerShell or PowerShell Core)
- **Visual Studio 2019+** (optional, for MSBuild integration)

### System Requirements
- **Windows 10/11** or **Windows Server 2016+**
- **Administrator privileges** for service installation
- **Minimum 4GB RAM** for build process
- **2GB free disk space** for build artifacts

## 🏗️ Build Process Overview

The installer build process follows these steps:

1. **Prerequisites Check** - Verify required tools are installed
2. **Solution Build** - Compile the complete .NET solution
3. **WiX Compilation** - Convert WiX source to intermediate objects
4. **WiX Linking** - Create final MSI installer
5. **Code Signing** - Sign installer (optional)
6. **Deployment Package** - Create complete deployment bundle

## 🚀 Quick Start

### Automated Build (Recommended)

```powershell
# Build Release installer
.\build-installer.ps1 -Configuration Release

# Build both Debug and Release
.\build-installer.ps1 -Configuration All

# Build with code signing
.\build-installer.ps1 -Configuration Release -Sign

# Custom output path
.\build-installer.ps1 -Configuration Release -OutputPath "C:\Installers"
```

### Manual Build

```powershell
# 1. Build the solution
dotnet build Biomedix.Middleware.sln --configuration Release

# 2. Use WiX tools directly
& "C:\Program Files (x86)\WiX Toolset v3.11\bin\candle.exe" -ext WixNetFxExtension -ext WixUtilExtension setup.wxs -out setup.wixobj

& "C:\Program Files (x86)\WiX Toolset v3.11\bin\light.exe" -ext WixNetFxExtension -ext WixUtilExtension -ext WixUIExtension setup.wixobj -out BiomedixLabMiddleware.msi
```

## 📁 File Structure

```
installer/
├── setup.wxs                 # Main WiX installer definition
├── build-installer.ps1       # Automated build script
├── ci-build.yml             # GitHub Actions CI/CD pipeline
├── README.md                # This documentation
├── output/                  # Generated installers (created during build)
│   ├── Debug/
│   │   ├── BiomedixLabMiddleware-Debug.msi
│   │   └── deployment/
│   └── Release/
│       ├── BiomedixLabMiddleware-Release.msi
│       └── deployment/
└── wix-output/              # WiX intermediate files (created during build)
    ├── Debug/
    └── Release/
```

## ⚙️ Build Script Parameters

| Parameter | Description | Default | Options |
|-----------|-------------|---------|---------|
| `-Configuration` | Build configuration | `Release` | `Debug`, `Release`, `All` |
| `-Platform` | Target platform | `x64` | `x64`, `x86`, `AnyCPU` |
| `-Sign` | Code sign installer | `false` | Switch parameter |
| `-OutputPath` | Output directory | `.\installer\output` | Any valid path |
| `-Version` | Product version | `1.0.0.0` | Semantic version |
| `-Clean` | Clean previous builds | `false` | Switch parameter |
| `-Verbose` | Enable verbose output | `false` | Switch parameter |

## 🔧 Configuration Options

### WiX Installer Features

The installer includes these components:

- **Service Component** - Windows service executable and configuration
- **Tray Application** - Configuration and monitoring tool
- **Configuration Files** - Default settings and templates
- **Documentation** - User guides and technical documentation
- **Start Menu Shortcuts** - Easy access to applications
- **Desktop Shortcut** - Quick launch option

### Installation Options

- **Per-Machine Installation** - Installs for all users
- **Automatic Service Registration** - Service starts automatically
- **Prerequisites Check** - .NET Framework 4.8+ validation
- **Upgrade Support** - Handles version upgrades gracefully
- **Silent Installation** - Supports unattended deployment

## 🚀 CI/CD Integration

### GitHub Actions

The `ci-build.yml` file provides automated CI/CD:

- **Automatic Builds** - Triggers on push/PR to main/develop
- **Matrix Builds** - Builds Debug and Release configurations
- **Artifact Upload** - Stores installers for download
- **Release Creation** - Automatically creates GitHub releases
- **Quality Checks** - Validates installer integrity

### Azure DevOps

To use with Azure DevOps, create a pipeline using the PowerShell script:

```yaml
steps:
- task: PowerShell@2
  inputs:
    filePath: 'installer/build-installer.ps1'
    arguments: '-Configuration Release -Platform x64'
```

## 📦 Deployment Packages

Each build creates a complete deployment package containing:

- **MSI Installer** - Main installation package
- **Configuration Templates** - Default configuration files
- **Sample Files** - Example configurations and test data
- **Documentation** - User and technical documentation
- **Install Scripts** - Automated installation/uninstallation
- **Deployment Guide** - Step-by-step deployment instructions

## 🔐 Code Signing

### Automatic Signing

The build script automatically detects and uses available code signing certificates:

```powershell
# Build with automatic signing
.\build-installer.ps1 -Configuration Release -Sign
```

### Manual Signing

To manually sign an installer:

```powershell
# Get available certificates
Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert

# Sign installer
Set-AuthenticodeSignature -FilePath "BiomedixLabMiddleware.msi" -Certificate $cert -TimestampServer "http://timestamp.digicert.com"
```

## 🧪 Testing Installers

### Validation Commands

```powershell
# Validate MSI structure
msiexec /l*v validation.log /i BiomedixLabMiddleware.msi /qn

# Check installer properties
msiexec /a BiomedixLabMiddleware.msi /qn

# Test silent installation
msiexec /i BiomedixLabMiddleware.msi /quiet /norestart
```

### Test Scenarios

1. **Fresh Installation** - Install on clean system
2. **Upgrade Installation** - Install over existing version
3. **Silent Installation** - Unattended deployment
4. **Service Verification** - Confirm service starts correctly
5. **Uninstallation** - Complete removal of all components

## 🐛 Troubleshooting

### Common Issues

#### WiX Toolset Not Found
```
Error: WiX Toolset is required to build the installer
```
**Solution**: Install WiX Toolset v3.11 from the official website

#### Build Failures
```
Error: MSBuild failed with exit code 1
```
**Solution**: Check solution builds correctly with `dotnet build`

#### Permission Errors
```
Error: Access denied during installation
```
**Solution**: Run installer as Administrator

#### Service Installation Failures
```
Error: Service installation failed
```
**Solution**: Ensure Windows Service Control Manager is running

### Debug Mode

Enable verbose output for troubleshooting:

```powershell
.\build-installer.ps1 -Configuration Release -Verbose
```

### Log Files

Build logs are available in:
- **WiX Output**: `installer\wix-output\`
- **Build Artifacts**: `installer\output\`
- **CI/CD Logs**: GitHub Actions/Azure DevOps logs

## 📚 Additional Resources

- [WiX Toolset Documentation](https://wixtoolset.org/documentation/)
- [Windows Installer Reference](https://docs.microsoft.com/en-us/windows/win32/msi/)
- [.NET Deployment Guide](https://docs.microsoft.com/en-us/dotnet/core/deploying/)
- [PowerShell Scripting Guide](https://docs.microsoft.com/en-us/powershell/)

## 🤝 Support

For installer build issues:

1. **Check Prerequisites** - Ensure all required tools are installed
2. **Review Logs** - Check build output and error messages
3. **Validate Solution** - Confirm .NET solution builds successfully
4. **Check Permissions** - Ensure running with appropriate privileges
5. **Contact Support** - Reach out to the development team

---

**Note**: This installer is designed for production deployment. Always test in a controlled environment before deploying to production systems. 