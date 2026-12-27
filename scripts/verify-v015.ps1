# IK4RUS Desktop V0.1.5 — Isolated Lifecycle, Focus, & Stress Verification Runner
# Runs ONLY IK4RUS-owned windows via the published V0.1.5 portable EXE.
# Never sends keystrokes to user apps, never captures user desktop, cleans up all own windows/hotkeys.

$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$PortableExe = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.1.5-win-x64\IK4RUS.Desktop.exe"
$LifecycleReport = Join-Path $ProjectRoot "artifacts\v015_lifecycle_verification.txt"
$BenchmarkReport = Join-Path $ProjectRoot "artifacts\v015_benchmark_report.txt"

if (-not (Test-Path $PortableExe)) {
    Write-Error "Portable EXE not found at: $PortableExe"
    exit 1
}

Write-Host "1/2 Running V0.1.5 isolated lifecycle & focus verification..."
$p1 = Start-Process -FilePath $PortableExe -ArgumentList "--verify-lifecycle", $LifecycleReport -Wait -PassThru
if (Test-Path $LifecycleReport) { Get-Content $LifecycleReport }

Write-Host ""
Write-Host "2/2 Running V0.1.5 stress & performance benchmark (100 toggles, 100 queries, monitor switches, all Core states)..."
$p2 = Start-Process -FilePath $PortableExe -ArgumentList "--benchmark", $BenchmarkReport -Wait -PassThru
if (Test-Path $BenchmarkReport) { Get-Content $BenchmarkReport }

$lingering = @(Get-Process -Name "IK4RUS.Desktop" -ErrorAction SilentlyContinue)
Write-Host ""
Write-Host "LifecycleExit=$($p1.ExitCode) | BenchmarkExit=$($p2.ExitCode) | LingeringIK4RUSProcesses=$($lingering.Count)"
if ($p1.ExitCode -ne 0) { exit $p1.ExitCode }
exit $p2.ExitCode
