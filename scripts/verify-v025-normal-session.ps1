# IK4RUS Desktop V0.2.5 — Safe Normal-Session End-to-End Verification Runner
# Executes in normal interactive Windows session (zero admin, zero system modification, zero unrelated project access):
#  1. Verifies & gracefully closes any older IK4RUS Desktop processes (V0.1 / V0.1.5 / V0.2) via normal shutdown
#  2. Runs all 30 automated unit/integration/hardware tests
#  3. Verifies Task Manager PDH Dedicated VRAM vs IK4RUS SystemMonitorService side-by-side
#  4. Verifies primary global hotkeys (Alt+Space, Alt+Shift+R, Ctrl+Alt+Space) & lifecycle
#  5. Verifies live version-independent Single Instance (2nd EXE launch exits cleanly & wakes primary)
#  6. Runs controlled Real Media & Real WASAPI Loopback 13-step end-to-end validation
#  7. Runs V0.2.5 endurance benchmark (500 toggles, 500 searches, 1000 Core transitions, frame pacing)
#  8. Generates updated V0.2.5 screenshots (17 captures incl. 100% CPU/GPU & search highlight)
#  9. Records real animated 1920x1080 H.264 MP4 demonstration video (19 scenes)

$ErrorActionPreference = "Continue"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$TestExe     = Join-Path $ProjectRoot "tests\IK4RUS.Desktop.Tests\bin\Release\net8.0-windows\IK4RUS.Desktop.Tests.exe"
$PortableExe = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.2.5-win-x64\IK4RUS.Desktop.exe"
$IkDll       = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.2.5-win-x64\IK4RUS.Desktop.dll"
$OutDir      = Join-Path $ProjectRoot "artifacts"
$ShotDir     = Join-Path $OutDir "v025-screenshots"
$VideoPath   = Join-Path $OutDir "IK4RUS-Desktop-V0.2.5-demo.mp4"

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
New-Item -ItemType Directory -Path $ShotDir -Force | Out-Null

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
Add-Type -Path $IkDll

Write-Host "=== [1/9] Verified Older IK4RUS Process Discovery & Graceful Shutdown ==="
$legacyLog = Join-Path $OutDir "v025_legacy_shutdown_and_single_instance.txt"
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("IK4RUS Desktop V0.2.5 — Legacy Shutdown & Single Instance Verification")
[void]$sb.AppendLine("TimestampUTC: $([DateTime]::UtcNow.ToString('O'))")
[void]$sb.AppendLine("======================================================================")

$before = [IK4RUS.Desktop.Core.Lifecycle.SingleInstanceGuard]::DiscoverVerifiedRunningInstances($false)
[void]$sb.AppendLine("RunningVerifiedBefore: $($before.Count)")
foreach ($b in $before) {
    [void]$sb.AppendLine("  Found PID=$($b.ProcessId) Version=$($b.VersionLabel) Path=$($b.ExecutablePath)")
}

$reports = [IK4RUS.Desktop.Core.Lifecycle.SingleInstanceGuard]::ShutdownVerifiedOlderInstances([Version]::new(0, 2, 5), 4000)
foreach ($r in $reports) {
    $line = "  Shutdown PID=$($r.ProcessId) Version=$($r.VersionLabel) ExitedCleanly=$($r.ExitedCleanly) Method=$($r.MethodUsed) Detail=$($r.Detail)"
    [void]$sb.AppendLine($line)
    Write-Host $line
}
Start-Sleep -Milliseconds 400
$after = [IK4RUS.Desktop.Core.Lifecycle.SingleInstanceGuard]::DiscoverVerifiedRunningInstances($false)
[void]$sb.AppendLine("RunningVerifiedAfter: $($after.Count)")
Write-Host "Verified IK4RUS running before=$($before.Count) -> after=$($after.Count)"

Write-Host ""
Write-Host "=== [2/9] Automated Verification Suite (30 tests) ==="
$testReport = Join-Path $OutDir "v025_normal_session_tests.txt"
$testOut = & $TestExe 2>&1
$testCode = $LASTEXITCODE
$testOut | Set-Content -Path $testReport -Encoding UTF8
$testOut | Write-Host
Write-Host "TestSuiteExitCode=$testCode"

Write-Host ""
Write-Host "=== [3/9] Side-by-Side Task Manager PDH vs IK4RUS Dedicated VRAM Check ==="
$vramReport = Join-Path $OutDir "v025_vram_validation.txt"
$vramSb = New-Object System.Text.StringBuilder
[void]$vramSb.AppendLine("IK4RUS Desktop V0.2.5 — Dedicated VRAM Task Manager Parity Check")
[void]$vramSb.AppendLine("TimestampUTC: $([DateTime]::UtcNow.ToString('O'))")
[void]$vramSb.AppendLine("================================================================")
$pdhSamples = (Get-Counter '\GPU Adapter Memory(*)\Dedicated Usage' -ErrorAction SilentlyContinue).CounterSamples
foreach ($cs in $pdhSamples) {
    $gib = [Math]::Round($cs.CookedValue / 1GB, 3)
    [void]$vramSb.AppendLine("TaskMgr PDH Dedicated: Instance=$($cs.InstanceName) | Bytes=$($cs.CookedValue) | GiB=$gib")
}
$sysSvc = New-Object IK4RUS.Desktop.Core.SystemInfo.SystemMonitorService
$null = $sysSvc.SampleOnce()
Start-Sleep -Milliseconds 250
$snap = $sysSvc.SampleOnce()
$sysSvc.Dispose()
[void]$vramSb.AppendLine("IK4RUS SystemMonitor : GPU='$($snap.GpuName)' | LUID=$($snap.GpuAdapterLuidKey) | UsageAvailable=$($snap.VramUsageAvailable) | Used=$([Math]::Round($snap.VramUsedGiB,3)) GiB | Free=$([Math]::Round($snap.VramFreeGiB,3)) GiB | Total=$([Math]::Round($snap.VramTotalGiB,3)) GiB | Pct=$([Math]::Round($snap.VramUsedPercent,1))% | Status=$($snap.VramStatus)")
$vramSb.ToString() | Set-Content -Path $vramReport -Encoding UTF8
Write-Host $vramSb.ToString()

Write-Host ""
Write-Host "=== [4/9] Primary Global Hotkeys (Alt+Space, Alt+Shift+R, Ctrl+Alt+Space) & Lifecycle ==="
$lifeReport = Join-Path $OutDir "v025_normal_session_lifecycle.txt"
$lp = Start-Process -FilePath $PortableExe -ArgumentList "--verify-lifecycle", $lifeReport -Wait -PassThru
Write-Host "LifecycleExitCode=$($lp.ExitCode)"
if (Test-Path $lifeReport) { Get-Content $lifeReport }

Write-Host ""
Write-Host "=== [5/9] Live Version-Independent Single Instance Test (2nd EXE Launch) ==="
$p1 = Start-Process -FilePath $PortableExe -ArgumentList "--smoke-seconds", "8" -PassThru
Start-Sleep -Milliseconds 2200
$p2 = Start-Process -FilePath $PortableExe -PassThru
$p2ExitedFast = $p2.WaitForExit(3500)
$liveCount = (Get-Process -Name "IK4RUS.Desktop" -ErrorAction SilentlyContinue).Count
$siPass = $p2ExitedFast -and ($p2.ExitCode -eq 0) -and ($liveCount -eq 1)
[void]$sb.AppendLine("LiveSingleInstanceTest: PrimaryPID=$($p1.Id) | SecondaryPID=$($p2.Id) | SecondaryExitedFast=$p2ExitedFast | SecondaryExitCode=$($p2.ExitCode) | RemainingCount=$liveCount | Status=$(if ($siPass) {'PASS'} else {'FAIL'})")
Write-Host "LiveSingleInstanceTest: $(if ($siPass) {'PASS'} else {'FAIL'}) (SecondaryExitedFast=$p2ExitedFast, RemainingCount=$liveCount)"
$p1.WaitForExit(10000) | Out-Null
$sb.ToString() | Set-Content -Path $legacyLog -Encoding UTF8

Write-Host ""
Write-Host "=== [6/9] Real Local Media & Real WASAPI Loopback 13-Step End-to-End Validation ==="
& (Join-Path $PSScriptRoot "test-real-media-v025.ps1")
$mediaCode = $LASTEXITCODE
Write-Host "RealMediaExitCode=$mediaCode"

Write-Host ""
Write-Host "=== [7/9] V0.2.5 Endurance & Frame-Pacing Benchmark (500 toggles, 500 searches, 1000 Core transitions) ==="
$benchReport = Join-Path $OutDir "v025_benchmark_report.txt"
$bp = Start-Process -FilePath $PortableExe -ArgumentList "--benchmark", $benchReport -Wait -PassThru
Write-Host "BenchmarkExitCode=$($bp.ExitCode)"
if (Test-Path $benchReport) { Get-Content $benchReport }

Write-Host ""
Write-Host "=== [8/9] V0.2.5 Updated UI Screenshots (17 captures incl. 100% CPU/GPU & Search Highlight) ==="
$cp = Start-Process -FilePath $PortableExe -ArgumentList "--capture", $ShotDir -Wait -PassThru
Write-Host "CaptureExitCode=$($cp.ExitCode) | Count=$((Get-ChildItem $ShotDir -Filter '*.png').Count)"

Write-Host ""
Write-Host "=== [9/9] Real Animated 1920x1080 H.264 MP4 Demo Video (19 scenes) ==="
$vp = Start-Process -FilePath $PortableExe -ArgumentList "--record-demo", $VideoPath -Wait -PassThru
Write-Host "VideoRecordExitCode=$($vp.ExitCode)"
if (Test-Path $VideoPath) {
    $vi = Get-Item $VideoPath
    Write-Host "Video Saved: $($vi.FullName) | Size=$([Math]::Round($vi.Length / 1MB, 2)) MiB"
}
$vlog = Join-Path $OutDir "v025_video_recording_log.txt"
if (Test-Path $vlog) { Get-Content $vlog }

Write-Host ""
Write-Host "DONE: TestExit=$testCode | LifeExit=$($lp.ExitCode) | SingleInst=$siPass | MediaExit=$mediaCode | BenchExit=$($bp.ExitCode) | CaptureExit=$($cp.ExitCode) | VideoExit=$($vp.ExitCode)"
