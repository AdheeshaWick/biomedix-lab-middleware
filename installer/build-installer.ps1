#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Build script for Biomedix Lab Middleware MSI installer
    
.DESCRIPTION
    This script builds the complete solution and creates an MSI installer
    using WiX Toolset. It handles dependency resolution, signing, and
    creates both debug and release installers.
    
.PARAMETER Configuration
    Build configuration (Debug, Release, or All)
    
.PARAMETER Platform
    Target platform (x64, x86, or AnyCPU)
    
.PARAMETER Sign
    Whether to sign the installer (requires certificate)
    
.PARAMETER OutputPath
    Output directory for the installer
    
.EXAMPLE
    .\build-installer.ps1 -Configuration Release -Platform x64
    
.EXAMPLE
    .\build-installer.ps1 -Configuration All -Sign -OutputPath "C:\Installers"
#>

param(
    [Parameter(Mandatory = $false)]
    [ValidateSet("Debug", "Release", "All")]
    [string]$Configuration = "Release",
    
    [Parameter(Mandatory = $false)]
    [ValidateSet("x64", "x86", "AnyCPU")]
    [string]$Platform = "x64",
    
    [Parameter(Mandatory = $false)]
    [switch]$Sign,
    
    [Parameter(Mandatory = $false)]
    [string]$OutputPath = ".\installer\output",
    
    [Parameter(Mandatory = $false)]
    [string]$Version = "1.0.0.0",
    
    [Parameter(Mandatory = $false)]
    [switch]$Clean,
    
    [Parameter(Mandatory = $false)]
    [switch]$Verbose
)

# Set error action preference
$ErrorActionPreference = "Stop"

# Enable verbose output if requested
if ($Verbose) {
    $VerbosePreference = "Continue"
}

# Script configuration
$ScriptName = "Build-Installer"
$SolutionFile = "Biomedix.Middleware.sln"
$WiXProjectFile = "installer\setup.wxs"
$WiXOutputDir = "installer\wix-output"
$InstallerName = "BiomedixLabMiddleware"

# Colors for output
$Colors = @{
    Info = "Cyan"
    Success = "Green"
    Warning = "Yellow"
    Error = "Red"
}

function Write-ColorOutput {
    param(
        [string]$Message,
        [string]$Color = "White"
    )
    Write-Host "[$ScriptName] $Message" -ForegroundColor $Colors[$Color]
}

function Write-Info { param([string]$Message) Write-ColorOutput $Message "Info" }
function Write-Success { param([string]$Message) Write-ColorOutput $Message "Success" }
function Write-Warning { param([string]$Message) Write-ColorOutput $Message "Warning" }
function Write-Error { param([string]$Message) Write-ColorOutput $Message "Error" }

# Check prerequisites
function Test-Prerequisites {
    Write-Info "Checking prerequisites..."
    
    # Check if .NET SDK is available
    try {
        $dotnetVersion = dotnet --version
        Write-Success ".NET SDK version: $dotnetVersion"
    }
    catch {
        throw ".NET SDK is not installed or not in PATH"
    }
    
    # Check if WiX Toolset is available
    try {
        $wixVersion = & "C:\Program Files (x86)\WiX Toolset v3.11\bin\candle.exe" -? 2>&1 | Select-String "Windows Installer XML"
        if ($wixVersion) {
            Write-Success "WiX Toolset v3.11 found"
        }
    }
    catch {
        Write-Warning "WiX Toolset v3.11 not found in default location"
        Write-Info "Please install WiX Toolset v3.11 from: https://wixtoolset.org/releases/"
        throw "WiX Toolset is required to build the installer"
    }
    
    # Check if MSBuild is available
    try {
        $msbuildPath = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
        if ($msbuildPath) {
            $msbuildExe = Join-Path $msbuildPath "MSBuild\Current\Bin\MSBuild.exe"
            if (Test-Path $msbuildExe) {
                Write-Success "MSBuild found at: $msbuildExe"
                $script:MSBuildExe = $msbuildExe
            }
        }
    }
    catch {
        Write-Warning "MSBuild not found, will use dotnet build instead"
        $script:MSBuildExe = $null
    }
}

# Clean previous builds
function Clear-PreviousBuilds {
    if ($Clean) {
        Write-Info "Cleaning previous builds..."
        
        $cleanPaths = @(
            ".\src\**\bin",
            ".\src\**\obj",
            ".\installer\output",
            ".\installer\wix-output"
        )
        
        foreach ($path in $cleanPaths) {
            if (Test-Path $path) {
                Remove-Item $path -Recurse -Force -ErrorAction SilentlyContinue
                Write-Info "Cleaned: $path"
            }
        }
    }
}

# Build the solution
function Build-Solution {
    param([string]$Config)
    
    Write-Info "Building solution in $Config configuration..."
    
    if ($MSBuildExe) {
        # Use MSBuild for better WiX integration
        $buildArgs = @(
            $SolutionFile,
            "/p:Configuration=$Config",
            "/p:Platform=$Platform",
            "/p:Version=$Version",
            "/p:AssemblyVersion=$Version",
            "/p:FileVersion=$Version",
            "/p:ProductVersion=$Version",
            "/t:Restore,Build",
            "/m",
            "/v:minimal"
        )
        
        & $MSBuildExe $buildArgs
        if ($LASTEXITCODE -ne 0) {
            throw "MSBuild failed with exit code $LASTEXITCODE"
        }
    }
    else {
        # Use dotnet build
        $buildArgs = @(
            "build",
            $SolutionFile,
            "--configuration", $Config,
            "--no-restore"
        )
        
        dotnet $buildArgs
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed with exit code $LASTEXITCODE"
        }
    }
    
    Write-Success "Solution built successfully in $Config configuration"
}

# Create WiX project file
function Create-WiXProject {
    param([string]$Config)
    
    Write-Info "Creating WiX project file for $Config configuration..."
    
    $wixProjectContent = @"
<?xml version="1.0" encoding="utf-8"?>
<Project ToolsVersion="4.0" DefaultTargets="Build" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <PropertyGroup>
    <Configuration Condition=" '`$(Configuration)' == '' ">Debug</Configuration>
    <Platform Condition=" '`$(Platform)' == '' ">x64</Platform>
    <ProductVersion>3.10</ProductVersion>
    <ProjectGuid>{A1B2C3D4-E5F6-7890-ABCD-EF1234567890}</ProjectGuid>
    <SchemaVersion>2.0</SchemaVersion>
    <OutputName>BiomedixLabMiddleware</OutputName>
    <OutputType>Package</OutputType>
    <WixTargetsPath Condition=" '`$(WixTargetsPath)' == '' ">`$(MSBuildExtensionsPath)\Microsoft\WiX\v3.x\Wix.targets</WixTargetsPath>
  </PropertyGroup>
  
  <PropertyGroup Condition=" '`$(Configuration)|`$(Platform)' == '$Config|x64' ">
    <OutputPath>installer\wix-output\</OutputPath>
    <IntermediateOutputPath>installer\wix-output\obj\</IntermediateOutputPath>
    <DefineConstants>Configuration=$Config;Platform=x64</DefineConstants>
  </PropertyGroup>
  
  <ItemGroup>
    <Compile Include="setup.wxs" />
  </ItemGroup>
  
  <ItemGroup>
    <ProjectReference Include="..\src\Biomedix.Middleware.Service\Biomedix.Middleware.Service.csproj">
      <Name>Biomedix.Middleware.Service</Name>
      <Project>{B2C3D4E5-F6G7-8901-BCDE-F23456789012}</Project>
      <Private>True</Private>
      <ReferenceOutputAssembly>False</ReferenceOutputAssembly>
      <CopyLocalSatelliteAssemblies>False</CopyLocalSatelliteAssemblies>
    </ProjectReference>
    <ProjectReference Include="..\src\Biomedix.Middleware.Tray\Biomedix.Middleware.Tray.csproj">
      <Name>Biomedix.Middleware.Tray</Name>
      <Project>{C3D4E5F6-G7H8-9012-CDEF-345678901234}</Project>
      <Private>True</Private>
      <ReferenceOutputAssembly>False</ReferenceOutputAssembly>
      <CopyLocalSatelliteAssemblies>False</CopyLocalSatelliteAssemblies>
    </ProjectReference>
  </ItemGroup>
  
  <Import Project="`$(WixTargetsPath)" />
</Project>
"@
    
    $wixProjectPath = "installer\BiomedixLabMiddleware.wixproj"
    $wixProjectContent | Out-File -FilePath $wixProjectPath -Encoding UTF8
    Write-Success "WiX project file created: $wixProjectPath"
}

# Build WiX installer
function Build-WiXInstaller {
    param([string]$Config)
    
    Write-Info "Building WiX installer for $Config configuration..."
    
    # Set WiX paths
    $wixBinPath = "C:\Program Files (x86)\WiX Toolset v3.11\bin"
    $candleExe = Join-Path $wixBinPath "candle.exe"
    $lightExe = Join-Path $wixBinPath "light.exe"
    
    # Create output directories
    $wixOutputPath = "installer\wix-output\$Config"
    $objPath = "installer\wix-output\obj\$Config"
    New-Item -ItemType Directory -Path $wixOutputPath -Force | Out-Null
    New-Item -ItemType Directory -Path $objPath -Force | Out-Null
    
    # Compile WiX source
    Write-Info "Compiling WiX source..."
    $candleArgs = @(
        "-ext", "WixNetFxExtension",
        "-ext", "WixUtilExtension",
        "-dConfiguration=$Config",
        "-dPlatform=$Platform",
        "-dVersion=$Version",
        "-out", "$objPath\setup.wixobj",
        "setup.wxs"
    )
    
    & $candleExe $candleArgs
    if ($LASTEXITCODE -ne 0) {
        throw "WiX compilation failed with exit code $LASTEXITCODE"
    }
    
    # Link WiX objects
    Write-Info "Linking WiX objects..."
    $lightArgs = @(
        "-ext", "WixNetFxExtension",
        "-ext", "WixUtilExtension",
        "-ext", "WixUIExtension",
        "-cultures:en-us",
        "-out", "$wixOutputPath\$InstallerName-$Config.msi",
        "$objPath\setup.wixobj"
    )
    
    & $lightExe $lightArgs
    if ($LASTEXITCODE -ne 0) {
        throw "WiX linking failed with exit code $LASTEXITCODE"
    }
    
    Write-Success "WiX installer built successfully: $wixOutputPath\$InstallerName-$Config.msi"
    
    # Copy to final output
    $finalOutputPath = Join-Path $OutputPath $Config
    New-Item -ItemType Directory -Path $finalOutputPath -Force | Out-Null
    
    $installerPath = "$wixOutputPath\$InstallerName-$Config.msi"
    $finalInstallerPath = Join-Path $finalOutputPath "$InstallerName-$Config.msi"
    
    Copy-Item $installerPath $finalInstallerPath -Force
    Write-Success "Installer copied to: $finalInstallerPath"
    
    return $finalInstallerPath
}

# Sign installer if requested
function Sign-Installer {
    param([string]$InstallerPath)
    
    if (-not $Sign) {
        Write-Info "Skipping code signing (not requested)"
        return
    }
    
    Write-Info "Signing installer..."
    
    # Check for code signing certificate
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue | Select-Object -First 1
    
    if (-not $cert) {
        Write-Warning "No code signing certificate found, skipping signing"
        return
    }
    
    try {
        Set-AuthenticodeSignature -FilePath $InstallerPath -Certificate $cert -TimestampServer "http://timestamp.digicert.com"
        Write-Success "Installer signed successfully with certificate: $($cert.Subject)"
    }
    catch {
        Write-Warning "Failed to sign installer: $($_.Exception.Message)"
    }
}

# Create deployment package
function Create-DeploymentPackage {
    param([string]$Config)
    
    Write-Info "Creating deployment package for $Config configuration..."
    
    $deploymentPath = Join-Path $OutputPath "$Config\deployment"
    New-Item -ItemType Directory -Path $deploymentPath -Force | Out-Null
    
    # Copy installer
    $installerPath = Join-Path $OutputPath $Config "$InstallerName-$Config.msi"
    Copy-Item $installerPath $deploymentPath -Force
    
    # Copy configuration templates
    $configSource = "src\Biomedix.Middleware.Service\appsettings.json"
    if (Test-Path $configSource) {
        Copy-Item $configSource (Join-Path $deploymentPath "appsettings-template.json") -Force
    }
    
    # Copy sample files
    $sampleDir = "samples"
    if (Test-Path $sampleDir) {
        Copy-Item $sampleDir $deploymentPath -Recurse -Force
    }
    
    # Copy documentation
    $docs = @("README.md", "docs\DEPLOYMENT.md", "ARCHITECTURE.md")
    foreach ($doc in $docs) {
        if (Test-Path $doc) {
            Copy-Item $doc $deploymentPath -Force
        }
    }
    
    # Create deployment script
    $deployScript = @"
@echo off
echo Installing Biomedix Lab Middleware...
echo.

REM Check if running as administrator
net session >nul 2>&1
if %errorLevel% neq 0 (
    echo This installer requires administrator privileges.
    echo Please run as administrator and try again.
    pause
    exit /b 1
)

REM Install the service
msiexec /i "$InstallerName-$Config.msi" /quiet /norestart

if %errorLevel% equ 0 (
    echo.
    echo Installation completed successfully!
    echo The Biomedix Lab Middleware service has been installed and started.
    echo.
    echo Next steps:
    echo 1. Configure the service using the tray application
    echo 2. Test device connections
    echo 3. Review the documentation for configuration details
    echo.
) else (
    echo.
    echo Installation failed with error code: %errorLevel%
    echo Please check the Windows Event Log for details.
    echo.
)

pause
"@
    
    $deployScriptPath = Join-Path $deploymentPath "install.bat"
    $deployScript | Out-File -FilePath $deployScriptPath -Encoding ASCII
    
    # Create uninstall script
    $uninstallScript = @"
@echo off
echo Uninstalling Biomedix Lab Middleware...
echo.

REM Check if running as administrator
net session >nul 2>&1
if %errorLevel% neq 0 (
    echo This uninstaller requires administrator privileges.
    echo Please run as administrator and try again.
    pause
    exit /b 1
)

REM Uninstall the service
msiexec /x "$InstallerName-$Config.msi" /quiet

if %errorLevel% equ 0 (
    echo.
    echo Uninstallation completed successfully!
    echo.
) else (
    echo.
    echo Uninstallation failed with error code: %errorLevel%
    echo Please check the Windows Event Log for details.
    echo.
)

pause
"@
    
    $uninstallScriptPath = Join-Path $deploymentPath "uninstall.bat"
    $uninstallScript | Out-File -FilePath $uninstallScriptPath -Encoding ASCII
    
    Write-Success "Deployment package created at: $deploymentPath"
}

# Main execution
try {
    Write-Info "Starting Biomedix Lab Middleware installer build process..."
    Write-Info "Configuration: $Configuration"
    Write-Info "Platform: $Platform"
    Write-Info "Version: $Version"
    Write-Info "Output Path: $OutputPath"
    
    # Check prerequisites
    Test-Prerequisites
    
    # Clean if requested
    Clear-PreviousBuilds
    
    # Create output directory
    New-Item -ItemType Directory -Path $OutputPath -Force | Out-Null
    
    # Build configurations
    $configsToBuild = @()
    if ($Configuration -eq "All") {
        $configsToBuild = @("Debug", "Release")
    }
    else {
        $configsToBuild = @($Configuration)
    }
    
    $builtInstallers = @()
    
    foreach ($config in $configsToBuild) {
        Write-Info "Processing $config configuration..."
        
        # Build solution
        Build-Solution -Config $config
        
        # Create WiX project
        Create-WiXProject -Config $config
        
        # Build installer
        $installerPath = Build-WiXInstaller -Config $config
        
        # Sign installer
        Sign-Installer -InstallerPath $installerPath
        
        # Create deployment package
        Create-DeploymentPackage -Config $config
        
        $builtInstallers += $installerPath
    }
    
    # Summary
    Write-Success "Build process completed successfully!"
    Write-Info "Built installers:"
    foreach ($installer in $builtInstallers) {
        Write-Info "  - $installer"
    }
    
    Write-Info "Deployment packages created in: $OutputPath"
    Write-Info "Ready for distribution!"
    
    # Open output folder
    if (Test-Path $OutputPath) {
        Start-Process "explorer.exe" -ArgumentList $OutputPath
    }
}
catch {
    Write-Error "Build process failed: $($_.Exception.Message)"
    Write-Error "Stack trace: $($_.ScriptStackTrace)"
    exit 1
} 