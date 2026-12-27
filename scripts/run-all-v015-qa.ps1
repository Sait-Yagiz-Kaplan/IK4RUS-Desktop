# IK4RUS Desktop V0.1.5 — Complete Scoped QA Runner for Normal Windows Session
# Runs:
#   1. Automated unit/integration tests (11 checks)
#   2. Final 9 UI-only RenderTargetBitmap screenshots from exact published V0.1.5 EXE
#   3. Isolated lifecycle, DWM API HRESULT, & truthful foreground focus check
#   4. Stress & performance benchmark (100 toggles, 100 queries, monitor switches, all Core states)
#   5. Optional 10-minute (602s) steady idle CPU & memory verification (-IncludeIdle10Min)
#
# Safety: Never touches unrelated processes, never modifies Windows shell/registry/auto-start,
# never captures user desktop contents.

param(
    [switch]$IncludeIdle10Min
)

$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$TestExe     = Join-Path $ProjectRoot "tests\IK4RUS.Desktop.Tests\bin\Release\net8.0-windows\IK4RUS.Desktop.Tests.exe"
$PortableExe = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.1.5-win-x64\IK4RUS.Desktop.exe"
$ShotDir     = Join-Path $ProjectRoot "artifacts\v015-screenshots"

Write-Host "=== [1/4] Automated Unit & Integration Tests ==="
& $TestExe
$unitExit = $LASTEXITCODE
Write-Host "UnitTestExit=$unitExit"
Write-Host ""

Write-Host "=== [2/4] Final 9 UI-Only Screenshots (Exact Published V0.1.5 EXE) ==="
$capProc = Start-Process -FilePath $PortableExe -ArgumentList "--capture", $ShotDir -Wait -PassThru
Write-Host "CaptureExit=$($capProc.ExitCode)"
Get-ChildItem $ShotDir | Select-Object Name, Length | Format-Table -AutoSize

Write-Host "=== [3/4] Lifecycle, DWM API & Stress Benchmark ==="
powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "verify-v015.ps1")
$verifyExit = $LASTEXITCODE
Write-Host "VerifyExit=$verifyExit"
Write-Host ""

$idleExit = 0
if ($IncludeIdle10Min) {
    Write-Host "=== [4/4] 10-Minute Steady Idle CPU & Memory Measurement (602s) ==="
    powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "measure-idle-v015.ps1") -IdleSeconds 602
    $idleExit = $LASTEXITCODE
    Write-Host "IdleExit=$idleExit"
} else {
    Write-Host "=== [4/4] 10-Minute Idle skipped (pass -IncludeIdle10Min to run full 602s idle test) ==="
}

Write-Host ""
Write-Host "SUMMARY: UnitExit=$unitExit | CaptureExit=$($capProc.ExitCode) | VerifyExit=$verifyExit | IdleExit=$idleExit"
if ($unitExit -ne 0 -or $capProc.ExitCode -ne 0 -or $verifyExit -ne 0 -or $idleExit -ne 0) { exit 1 }
exit 0
