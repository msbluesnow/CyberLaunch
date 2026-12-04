<#
.SYNOPSIS
    Verifies Cyber Launch idle CPU usage, working set memory, and smoke-cycle startup.
.DESCRIPTION
    Starts CyberLaunch.App.exe --smoke-cycle, waits for SMOKE_CYCLES_DONE in the log,
    settles for 2 seconds, measures TotalProcessorTime delta and WorkingSet64 over
    -IdleSeconds (default 30), and asserts CpuDeltaSeconds < 0.1s (< 0.2% CPU) and
    WorkingSetMiB < 90 MiB.
#>
[CmdletBinding()]
param(
    [string]$ExePath = "",
    [string]$LogPath = (Join-Path $env:LOCALAPPDATA "CyberLaunch\cyberlaunch.log"),
    [int]$IdleSeconds = 30
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Read-LogLinesSafe {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return @()
    }
    $lines = New-Object System.Collections.Generic.List[string]
    $fs = $null
    $sr = $null
    try {
        $fs = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8, $true)
        while (-not $sr.EndOfStream) {
            $lines.Add($sr.ReadLine())
        }
    }
    finally {
        if ($null -ne $sr) { $sr.Dispose() }
        if ($null -ne $fs) { $fs.Dispose() }
    }
    return $lines.ToArray()
}

$repoRoot = Split-Path -Parent $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $releaseCandidate = Join-Path $repoRoot "src\CyberLaunch.App\bin\Release\net8.0-windows\CyberLaunch.App.exe"
    $debugCandidate = Join-Path $repoRoot "src\CyberLaunch.App\bin\Debug\net8.0-windows\CyberLaunch.App.exe"
    if (Test-Path -LiteralPath $releaseCandidate) {
        $ExePath = $releaseCandidate
    }
    elseif (Test-Path -LiteralPath $debugCandidate) {
        $ExePath = $debugCandidate
    }
    else {
        Write-Error "CyberLaunch.App.exe not found in Release ($releaseCandidate) or Debug ($debugCandidate)."
        exit 1
    }
}
elseif (-not (Test-Path -LiteralPath $ExePath)) {
    Write-Error "Specified ExePath does not exist: $ExePath"
    exit 1
}

$ExePath = (Resolve-Path -LiteralPath $ExePath).Path

# Ensure no stray CyberLaunch.App processes are running before test
$existingProcs = @(Get-Process -Name "CyberLaunch.App" -ErrorAction SilentlyContinue)
if ($existingProcs.Count -gt 0) {
    Write-Host "Stopping $($existingProcs.Count) stray CyberLaunch.App process(es)..."
    foreach ($p in $existingProcs) {
        try {
            $null = $p.CloseMainWindow()
            if (-not $p.WaitForExit(1500)) {
                Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
                $p.WaitForExit(2000) | Out-Null
            }
        }
        catch {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        }
    }
    Start-Sleep -Milliseconds 300
}

$initialLines = @(Read-LogLinesSafe -Path $LogPath)
$initialLineCount = $initialLines.Length

$proc = $null
$smokeSeen = $false
$coldStartMs = $null
$cpuStart = 0.0
$cpuEnd = 0.0
$wsStartBytes = 0L
$wsEndBytes = 0L
$failureReason = $null

try {
    $exeDir = Split-Path -Parent $ExePath
    $proc = Start-Process -FilePath $ExePath -ArgumentList "--smoke-cycle" -WorkingDirectory $exeDir -PassThru

    $deadline = (Get-Date).AddSeconds(20)
    $newLines = @()

    while ((Get-Date) -lt $deadline) {
        $allLines = @(Read-LogLinesSafe -Path $LogPath)
        if ($allLines.Length -gt $initialLineCount) {
            $newLines = @($allLines[$initialLineCount..($allLines.Length - 1)])
            foreach ($line in $newLines) {
                if ($null -eq $coldStartMs) {
                    $m = [regex]::Match($line, 'COLD_START_MS[=:\s]+([0-9]+(?:\.[0-9]+)?)')
                    if ($m.Success) {
                        $coldStartMs = [double]::Parse($m.Groups[1].Value, [System.Globalization.CultureInfo]::InvariantCulture)
                    }
                }
                if ($line -match 'SMOKE_CYCLES_DONE') {
                    $smokeSeen = $true
                }
            }
        }

        if ($smokeSeen) {
            break
        }

        $proc.Refresh()
        if ($proc.HasExited) {
            # Re-read log one last time in case it flushed right before exit
            $allLines = @(Read-LogLinesSafe -Path $LogPath)
            if ($allLines.Length -gt $initialLineCount) {
                $newLines = @($allLines[$initialLineCount..($allLines.Length - 1)])
                foreach ($line in $newLines) {
                    if ($null -eq $coldStartMs) {
                        $m = [regex]::Match($line, 'COLD_START_MS[=:\s]+([0-9]+(?:\.[0-9]+)?)')
                        if ($m.Success) {
                            $coldStartMs = [double]::Parse($m.Groups[1].Value, [System.Globalization.CultureInfo]::InvariantCulture)
                        }
                    }
                    if ($line -match 'SMOKE_CYCLES_DONE') {
                        $smokeSeen = $true
                    }
                }
            }
            if (-not $smokeSeen) {
                $failureReason = "Process exited prematurely (ExitCode=$($proc.ExitCode)) before SMOKE_CYCLES_DONE appeared in log."
            }
            break
        }

        Start-Sleep -Milliseconds 250
    }

    if (-not $smokeSeen -and $null -eq $failureReason) {
        $failureReason = "Timed out after 20s waiting for SMOKE_CYCLES_DONE in $LogPath."
    }

    if ($null -eq $failureReason) {
        # Settle for 2 seconds after smoke cycles finish
        Start-Sleep -Seconds 2
        $proc.Refresh()
        if ($proc.HasExited) {
            $failureReason = "Process exited during 2s settle period (ExitCode=$($proc.ExitCode))."
        }
    }

    if ($null -eq $failureReason) {
        $cpuStart = $proc.TotalProcessorTime.TotalSeconds
        $wsStartBytes = $proc.WorkingSet64

        Start-Sleep -Seconds $IdleSeconds

        $proc.Refresh()
        if ($proc.HasExited) {
            $failureReason = "Process exited during ${IdleSeconds}s idle measurement window (ExitCode=$($proc.ExitCode))."
        }
        else {
            $cpuEnd = $proc.TotalProcessorTime.TotalSeconds
            $wsEndBytes = $proc.WorkingSet64
        }
    }
}
finally {
    if ($null -ne $proc) {
        try {
            $proc.Refresh()
            if (-not $proc.HasExited) {
                $null = $proc.CloseMainWindow()
                if (-not $proc.WaitForExit(2000)) {
                    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
                    $proc.WaitForExit(3000) | Out-Null
                }
            }
        }
        catch {
            try {
                Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            }
            catch {
                # Ignore cleanup errors
            }
        }
        finally {
            $proc.Dispose()
        }
    }
}

if ($null -ne $failureReason) {
    Write-Host "=== CYBER LAUNCH IDLE CPU VERIFICATION ==="
    Write-Host "ExePath           : $ExePath"
    Write-Host "LogPath           : $LogPath"
    Write-Host "SmokeCyclesDone   : $smokeSeen"
    Write-Host "ColdStartMs       : $(if ($null -ne $coldStartMs) { $coldStartMs } else { 'N/A' })"
    Write-Host "FailureReason     : $failureReason"
    Write-Host "Result            : FAIL"
    exit 1
}

$logicalCores = [Environment]::ProcessorCount
$cpuDeltaSeconds = [Math]::Round(($cpuEnd - $cpuStart), 6)
$cpuPercentAllCores = if ($IdleSeconds -gt 0 -and $logicalCores -gt 0) {
    [Math]::Round((($cpuDeltaSeconds / ($IdleSeconds * $logicalCores)) * 100.0), 4)
}
else {
    0.0
}
$workingSetStartMiB = [Math]::Round(($wsStartBytes / 1MB), 2)
$workingSetMiB = [Math]::Round(($wsEndBytes / 1MB), 2)

$cpuDeltaPass = ($cpuDeltaSeconds -lt 0.1)
$cpuPctPass = ($cpuPercentAllCores -lt 0.2)
$ramPass = ($workingSetMiB -lt 90.0)
$coldStartPass = if ($null -ne $coldStartMs) { ($coldStartMs -lt 500.0) } else { $true }

$overallPass = $smokeSeen -and $cpuDeltaPass -and $cpuPctPass -and $ramPass -and $coldStartPass

Write-Host "=== CYBER LAUNCH IDLE CPU VERIFICATION ==="
Write-Host "ExePath           : $ExePath"
Write-Host "LogPath           : $LogPath"
Write-Host "IdleSeconds       : $IdleSeconds"
Write-Host "LogicalCores      : $logicalCores"
Write-Host "SmokeCyclesDone   : $smokeSeen"
Write-Host "ColdStartMs       : $(if ($null -ne $coldStartMs) { "$coldStartMs ms (Pass: $coldStartPass, < 500 ms)" } else { 'Not logged (skipped)' })"
Write-Host "CpuDeltaSeconds   : $cpuDeltaSeconds s (Pass: $cpuDeltaPass, < 0.1 s)"
Write-Host "CpuPercentAllCores: $cpuPercentAllCores % (Pass: $cpuPctPass, < 0.2 %)"
Write-Host "WorkingSetStartMiB: $workingSetStartMiB MiB"
Write-Host "WorkingSetMiB     : $workingSetMiB MiB (Pass: $ramPass, < 90 MiB)"
Write-Host ("Result            : {0}" -f $(if ($overallPass) { "PASS" } else { "FAIL" }))

if ($overallPass) {
    exit 0
}
else {
    exit 1
}
