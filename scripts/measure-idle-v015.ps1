# IK4RUS Desktop V0.1.5 — 10-Minute Steady Idle CPU & Memory Verification
# Launches the published portable EXE with --smoke-seconds 618 (10m 18s),
# waits 12s post-startup warmup, then samples CPU + Working Set + Private Memory
# across a full >=600s (10-minute) steady idle window with zero artificial trim.

param(
    [int]$IdleSeconds = 602,
    [int]$WarmupSeconds = 12,
    [int]$SampleIntervalSeconds = 30
)

$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$PortableExe = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.1.5-win-x64\IK4RUS.Desktop.exe"
$ReportPath  = Join-Path $ProjectRoot "artifacts\v015_idle_10min_report.txt"

if (-not (Test-Path $PortableExe)) {
    Write-Error "Portable EXE not found at: $PortableExe"
    exit 1
}

$totalSmoke = $WarmupSeconds + $IdleSeconds + 6
$cores = [Environment]::ProcessorCount

# Check no existing IK4RUS process is running
$existing = @(Get-Process -Name "IK4RUS.Desktop" -ErrorAction SilentlyContinue)
if ($existing.Count -gt 0) {
    Write-Host "Note: Found $($existing.Count) existing IK4RUS.Desktop process(es) prior to idle test."
}

$proc = Start-Process -FilePath $PortableExe -ArgumentList "--smoke-seconds", $totalSmoke -PassThru
Start-Sleep -Seconds $WarmupSeconds

$proc.Refresh()
if ($proc.HasExited) {
    Write-Error "IK4RUS.Desktop exited prematurely during warmup (ExitCode=$($proc.ExitCode))."
    exit 1
}

$startWall = Get-Date
$startCpuMs = $proc.TotalProcessorTime.TotalMilliseconds
$wsSamples = New-Object System.Collections.Generic.List[double]
$privSamples = New-Object System.Collections.Generic.List[double]
$lines = New-Object System.Collections.Generic.List[string]

$lines.Add("IK4RUS Desktop V0.1.5 - 10-Minute Steady Idle CPU & Memory Report")
$lines.Add("StartUTC: $((Get-Date).ToUniversalTime().ToString('O'))")
$lines.Add("Binary: $PortableExe")
$lines.Add("LogicalCores: $cores | WarmupSeconds: $WarmupSeconds | TargetIdleSeconds: $IdleSeconds")
$lines.Add("==================================================================")

$elapsed = 0.0
while ($elapsed -lt $IdleSeconds) {
    $proc.Refresh()
    if ($proc.HasExited) { break }

    $wsMiB = $proc.WorkingSet64 / 1MB
    $privMiB = $proc.PrivateMemorySize64 / 1MB
    $wsSamples.Add($wsMiB)
    $privSamples.Add($privMiB)

    $elapsed = ((Get-Date) - $startWall).TotalSeconds
    $lines.Add(("t={0,6:F1}s | WorkingSet={1,6:F2} MiB | Private={2,6:F2} MiB | CpuTotalMs={3:F1}" -f $elapsed, $wsMiB, $privMiB, $proc.TotalProcessorTime.TotalMilliseconds))

    $remaining = $IdleSeconds - $elapsed
    if ($remaining -le 0) { break }
    $sleepSec = [Math]::Min($SampleIntervalSeconds, [Math]::Ceiling($remaining))
    Start-Sleep -Seconds $sleepSec
}

$proc.Refresh()
$endWall = Get-Date
$endCpuMs = $proc.TotalProcessorTime.TotalMilliseconds
$actualSec = ($endWall - $startWall).TotalSeconds
$cpuDeltaMs = $endCpuMs - $startCpuMs
$normalizedCpuPct = if ($actualSec -gt 0) { ($cpuDeltaMs / ($actualSec * 1000.0 * $cores)) * 100.0 } else { 0.0 }

$wsMin = ($wsSamples | Measure-Object -Minimum).Minimum
$wsMax = ($wsSamples | Measure-Object -Maximum).Maximum
$wsAvg = ($wsSamples | Measure-Object -Average).Average
$privMin = ($privSamples | Measure-Object -Minimum).Minimum
$privMax = ($privSamples | Measure-Object -Maximum).Maximum

# Wait for clean self-exit
$proc.WaitForExit(15000) | Out-Null

$lines.Add("------------------------------------------------------------------")
$lines.Add(("ActualIdleDurationSeconds: {0:F2}" -f $actualSec))
$lines.Add(("CpuDeltaMs: {0:F2} ms across {1} logical cores" -f $cpuDeltaMs, $cores))
$lines.Add(("NormalizedIdleAvgCpuPercent: {0:F4}% (Target < 0.50%)" -f $normalizedCpuPct))
$lines.Add(("WorkingSetMiB: Min={0:F2} | Avg={1:F2} | Max={2:F2} (First={3:F2} -> Last={4:F2})" -f $wsMin, $wsAvg, $wsMax, $wsSamples[0], $wsSamples[$wsSamples.Count - 1]))
$lines.Add(("PrivateMemoryMiB: Min={0:F2} | Max={1:F2}" -f $privMin, $privMax))
$lines.Add(("CleanExit: HasExited=$($proc.HasExited) | ExitCode=$($proc.ExitCode)"))
$lines.Add("Notes: No artificial SetProcessWorkingSetSize trim used. GPU utilization not instrumented.")

$lines | Set-Content -Path $ReportPath -Encoding UTF8
Get-Content $ReportPath
