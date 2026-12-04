[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [switch]$SkipTests,
    [string]$OutputDir = "artifacts\release"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Invoke-CheckedCommand {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [Parameter(Mandatory = $true)]
        [string]$StepName
    )

    Write-Host ""
    Write-Host "==> $StepName" -ForegroundColor Cyan
    Write-Host "    $FilePath $($Arguments -join ' ')" -ForegroundColor DarkGray

    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$StepName failed with exit code $LASTEXITCODE."
    }
}

function Format-FileSize {
    param([long]$Bytes)

    if ($Bytes -ge 1GB) {
        return "{0:N2} GB" -f ($Bytes / 1GB)
    }
    if ($Bytes -ge 1MB) {
        return "{0:N2} MB" -f ($Bytes / 1MB)
    }
    if ($Bytes -ge 1KB) {
        return "{0:N2} KB" -f ($Bytes / 1KB)
    }
    return "$Bytes B"
}

if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
    throw "Version '$Version' must be a numeric semantic version such as '1.0.0' (required by Windows Installer MSI)."
}

$repoRoot = (Resolve-Path (Split-Path -Parent $PSScriptRoot)).Path
$solutionPath = Join-Path $repoRoot "CyberLaunch.sln"
$appProjectPath = Join-Path $repoRoot "src\CyberLaunch.App\CyberLaunch.App.csproj"
$installerProjectPath = Join-Path $repoRoot "installer\CyberLaunch.Installer\CyberLaunch.Installer.wixproj"

if ([System.IO.Path]::IsPathRooted($OutputDir)) {
    $resolvedOutputDir = $OutputDir
} else {
    $resolvedOutputDir = Join-Path $repoRoot $OutputDir
}

$stagingRoot = Join-Path $repoRoot "artifacts\_staging"
$stagingPublishDir = Join-Path $stagingRoot "win-x64"

$msiFileName = "CyberLaunch-$Version-win-x64.msi"
$zipFileName = "CyberLaunch-$Version-win-x64-portable.zip"
$sumsFileName = "SHA256SUMS.txt"

$msiOutputPath = Join-Path $resolvedOutputDir $msiFileName
$zipOutputPath = Join-Path $resolvedOutputDir $zipFileName
$sumsOutputPath = Join-Path $resolvedOutputDir $sumsFileName

Write-Host "Cyber Launch Release Build" -ForegroundColor Green
Write-Host "  Version:    $Version"
Write-Host "  Repo Root:  $repoRoot"
Write-Host "  Output Dir: $resolvedOutputDir"
Write-Host "  Skip Tests: $SkipTests"

# Step 1: Build solution and optionally run unit tests
Invoke-CheckedCommand -FilePath "dotnet" -Arguments @("build", $solutionPath, "-c", "Release") -StepName "1/6 Build solution (Release)"

if (-not $SkipTests) {
    Invoke-CheckedCommand -FilePath "dotnet" -Arguments @("test", $solutionPath, "-c", "Release", "--no-build") -StepName "2/6 Run unit tests (Release)"
} else {
    Write-Host ""
    Write-Host "==> 2/6 Skipping unit tests (-SkipTests)" -ForegroundColor Yellow
}

# Step 2: Clean staging directory and publish self-contained win-x64 app
if (Test-Path $stagingPublishDir) {
    Remove-Item -LiteralPath $stagingPublishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $stagingPublishDir -Force | Out-Null

$assemblyVersion = if ($Version -match '^\d+\.\d+\.\d+$') { "$Version.0" } else { $Version }

Invoke-CheckedCommand -FilePath "dotnet" -Arguments @(
    "publish",
    $appProjectPath,
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishReadyToRun=false",
    "-p:Version=$Version",
    "-p:AssemblyVersion=$assemblyVersion",
    "-p:FileVersion=$assemblyVersion",
    "-o", $stagingPublishDir
) -StepName "3/6 Publish self-contained win-x64 binary"

$fullStagingPublishDir = (Resolve-Path $stagingPublishDir).Path
$expectedExe = Join-Path $fullStagingPublishDir "CyberLaunch.App.exe"
if (-not (Test-Path -LiteralPath $expectedExe)) {
    throw "Published executable not found at '$expectedExe'."
}

# Step 3: Build WiX MSI installer
Invoke-CheckedCommand -FilePath "dotnet" -Arguments @(
    "build",
    $installerProjectPath,
    "-c", "Release",
    "-p:PublishDir=$fullStagingPublishDir",
    "-p:AppVersion=$Version"
) -StepName "4/6 Build native Windows MSI installer"

$builtMsiPath = Join-Path $repoRoot "installer\CyberLaunch.Installer\bin\Release\CyberLaunch.msi"
if (-not (Test-Path -LiteralPath $builtMsiPath)) {
    $msiCandidate = Get-ChildItem -Path (Join-Path $repoRoot "installer\CyberLaunch.Installer\bin") -Filter "CyberLaunch.msi" -Recurse -File |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if ($null -eq $msiCandidate) {
        throw "Built MSI file was not found under installer\CyberLaunch.Installer\bin."
    }
    $builtMsiPath = $msiCandidate.FullName
}

# Step 4: Copy MSI to output directory
if (-not (Test-Path -LiteralPath $resolvedOutputDir)) {
    New-Item -ItemType Directory -Path $resolvedOutputDir -Force | Out-Null
}

Write-Host ""
Write-Host "==> 5/6 Package MSI and portable ZIP" -ForegroundColor Cyan
Copy-Item -LiteralPath $builtMsiPath -Destination $msiOutputPath -Force

# Step 5: Zip staging publish directory into portable archive
if (Test-Path -LiteralPath $zipOutputPath) {
    Remove-Item -LiteralPath $zipOutputPath -Force
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $fullStagingPublishDir,
    $zipOutputPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false
)

# Clean temporary staging directory after packaging
if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}

# Step 6: Compute SHA-256 hashes and write SHA256SUMS.txt
Write-Host ""
Write-Host "==> 6/6 Compute SHA-256 checksums" -ForegroundColor Cyan

$releaseFiles = @($msiOutputPath, $zipOutputPath)
$checksumLines = New-Object System.Collections.Generic.List[string]
foreach ($filePath in $releaseFiles) {
    $hash = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $name = [System.IO.Path]::GetFileName($filePath)
    $checksumLines.Add("$hash  $name")
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines($sumsOutputPath, $checksumLines, $utf8NoBom)

# Step 7: Print release summary
Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host " Cyber Launch v$Version release artifacts ready" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green

foreach ($artifactPath in @($msiOutputPath, $zipOutputPath, $sumsOutputPath)) {
    $item = Get-Item -LiteralPath $artifactPath
    $sizeStr = Format-FileSize -Bytes $item.Length
    Write-Host ("  {0,-44} {1,10}" -f $item.Name, $sizeStr)
}

Write-Host ""
Write-Host "SHA-256 Checksums ($sumsOutputPath):" -ForegroundColor DarkCyan
foreach ($line in $checksumLines) {
    Write-Host "  $line"
}
Write-Host ""
