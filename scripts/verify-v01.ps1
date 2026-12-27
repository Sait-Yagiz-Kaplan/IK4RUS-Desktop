# IK4RUS Desktop V0.1 — Safe Isolated Lifecycle Verification Runner
# Runs ONLY IK4RUS-owned windows via the published portable EXE (--verify-lifecycle).
# Never sends keystrokes to any user app, never captures desktop, cleans up all own windows/hotkeys.

$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$PortableExe = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.1-win-x64\IK4RUS.Desktop.exe"
$ReportPath  = Join-Path $ProjectRoot "artifacts\lifecycle_verification.txt"

if (-not (Test-Path $PortableExe)) {
    Write-Error "Portable EXE not found at: $PortableExe"
    exit 1
}

Write-Host "Running isolated Phase 1 lifecycle verification on portable EXE..."
$proc = Start-Process -FilePath $PortableExe -ArgumentList "--verify-lifecycle", $ReportPath -Wait -PassThru

if (Test-Path $ReportPath) {
    Get-Content $ReportPath
}

$lingering = @(Get-Process -Name "IK4RUS.Desktop" -ErrorAction SilentlyContinue)
Write-Host "ExitCode=$($proc.ExitCode) | LingeringIK4RUSProcesses=$($lingering.Count)"
exit $proc.ExitCode
