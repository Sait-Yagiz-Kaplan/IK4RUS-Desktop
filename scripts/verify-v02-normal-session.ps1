# IK4RUS Desktop V0.2 — Safe Normal-Session Verification Script
# Intended for execution in a normal interactive Windows user session (outside AppContainer sandbox)
# to verify real RegisterHotKey, real WinRT GSMTC read-only access, and interactive foreground focus.
#
# Safety guarantees:
# - Strictly read-only for media, volume, audio devices, and hardware sensors.
# - Never modifies user media sessions, system volume, default audio device, or Windows settings.
# - Never logs private song titles, artist names, or unclassified private app names.
# - Requires NO administrator rights and NO ExecutionPolicy Bypass.

$ErrorActionPreference = "Continue"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$TestExe     = Join-Path $ProjectRoot "tests\IK4RUS.Desktop.Tests\bin\Release\net8.0-windows\IK4RUS.Desktop.Tests.exe"
$PortableExe = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.2-win-x64\IK4RUS.Desktop.exe"
$OutDir      = Join-Path $ProjectRoot "artifacts"
$TestReport  = Join-Path $OutDir "v02_normal_session_tests.txt"
$LifeReport  = Join-Path $OutDir "v02_normal_session_lifecycle.txt"

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

Write-Host "=== 1. Automated Verification Suite (23 tests, read-only GSMTC/WASAPI/Audio/Hardware) ==="
if (Test-Path $TestExe) {
    $testOut = & $TestExe 2>&1
    $testCode = $LASTEXITCODE
    $testOut | Set-Content -Path $TestReport -Encoding UTF8
    $testOut | Write-Host
    Write-Host "TestSuiteExitCode=$testCode | Saved: $TestReport"
} else {
    Write-Warning "Test binary missing: $TestExe"
}

Write-Host ""
Write-Host "=== 2. Isolated Lifecycle, Global Hotkeys & Foreground Focus Verification ==="
if (Test-Path $PortableExe) {
    $p = Start-Process -FilePath $PortableExe -ArgumentList "--verify-lifecycle", $LifeReport -Wait -PassThru
    Write-Host "LifecycleExitCode=$($p.ExitCode) | Saved: $LifeReport"
    if (Test-Path $LifeReport) {
        Get-Content $LifeReport
    }
} else {
    Write-Warning "Portable V0.2 binary missing: $PortableExe"
}
