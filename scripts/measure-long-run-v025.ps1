# IK4RUS Desktop V0.2.5 — Long-Duration Idle (15-min) & Active Real Media (10-min) + Post-Stress Settlement Measurement
# Strictly zero artificial SetProcessWorkingSetSize / EmptyWorkingSet / GC.Collect trim.
# Measures WorkingSet, PrivateMemory, CPU%, HandleCount, and ThreadCount on the exact published V0.2.5 binary.

param(
    [int]$IdleSeconds = 905,
    [int]$ActiveMediaSeconds = 605,
    [int]$PostStressSeconds = 305,
    [switch]$SkipIdle,
    [switch]$SkipActiveMedia,
    [switch]$SkipPostStress
)

$ErrorActionPreference = "Continue"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$ExePath     = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.2.5-win-x64\IK4RUS.Desktop.exe"
$OutDir      = Join-Path $ProjectRoot "artifacts"
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

$LogicalCores = [Environment]::ProcessorCount

function Measure-ProcessWindow([System.Diagnostics.Process]$Proc, [int]$DurationSec, [int]$SampleIntervalSec, [string]$Title, [string]$ReportFile) {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("IK4RUS Desktop V0.2.5 — $Title")
    [void]$sb.AppendLine("StartUTC: $([DateTime]::UtcNow.ToString('O'))")
    [void]$sb.AppendLine("Binary: $ExePath | PID=$($Proc.Id) | LogicalCores=$LogicalCores | TargetSeconds=$DurationSec")
    [void]$sb.AppendLine("====================================================================================")

    $Proc.Refresh()
    $startCpuMs = $Proc.TotalProcessorTime.TotalMilliseconds
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    $wsSamples = New-Object System.Collections.Generic.List[double]
    $privSamples = New-Object System.Collections.Generic.List[double]
    $handleFirst = $Proc.HandleCount
    $threadFirst = $Proc.Threads.Count
    $handleLast = $handleFirst
    $threadLast = $threadFirst

    while ($sw.Elapsed.TotalSeconds -lt $DurationSec -and -not $Proc.HasExited) {
        $Proc.Refresh()
        $ws = $Proc.WorkingSet64 / 1MB
        $priv = $Proc.PrivateMemorySize64 / 1MB
        $cpuMs = $Proc.TotalProcessorTime.TotalMilliseconds
        $handleLast = $Proc.HandleCount
        $threadLast = $Proc.Threads.Count
        $wsSamples.Add($ws)
        $privSamples.Add($priv)

        $line = ("t={0,6:F1}s | WorkingSet={1,6:F2} MiB | Private={2,6:F2} MiB | CpuTotalMs={3,8:F1} | Handles={4} | Threads={5}" -f $sw.Elapsed.TotalSeconds, $ws, $priv, $cpuMs, $handleLast, $threadLast)
        [void]$sb.AppendLine($line)
        Write-Host $line

        $rem = $DurationSec - $sw.Elapsed.TotalSeconds
        if ($rem -le 0) { break }
        Start-Sleep -Seconds ([Math]::Min($SampleIntervalSec, [Math]::Ceiling($rem)))
    }

    $Proc.Refresh()
    $actualSec = $sw.Elapsed.TotalSeconds
    $endCpuMs = if (-not $Proc.HasExited) { $Proc.TotalProcessorTime.TotalMilliseconds } else { $startCpuMs }
    $cpuDeltaMs = [Math]::Max(0.0, $endCpuMs - $startCpuMs)
    $avgCpuPct = if ($actualSec -gt 0) { ($cpuDeltaMs / ($actualSec * 1000.0 * $LogicalCores)) * 100.0 } else { 0.0 }

    $wsMin = ($wsSamples | Measure-Object -Minimum).Minimum
    $wsAvg = ($wsSamples | Measure-Object -Average).Average
    $wsMax = ($wsSamples | Measure-Object -Maximum).Maximum
    $privMin = ($privSamples | Measure-Object -Minimum).Minimum
    $privMax = ($privSamples | Measure-Object -Maximum).Maximum

    [void]$sb.AppendLine("------------------------------------------------------------------------------------")
    [void]$sb.AppendLine(("ActualDurationSeconds: {0:F2}" -f $actualSec))
    [void]$sb.AppendLine(("CpuDeltaMs: {0:F2} ms across {1} logical cores" -f $cpuDeltaMs, $LogicalCores))
    [void]$sb.AppendLine(("NormalizedAvgCpuPercent: {0:F4}%" -f $avgCpuPct))
    [void]$sb.AppendLine(("WorkingSetMiB: Min={0:F2} | Avg={1:F2} | Max={2:F2} (First={3:F2} -> Last={4:F2})" -f $wsMin, $wsAvg, $wsMax, $wsSamples[0], $wsSamples[$wsSamples.Count - 1]))
    [void]$sb.AppendLine(("PrivateMemoryMiB: Min={0:F2} | Max={1:F2}" -f $privMin, $privMax))
    [void]$sb.AppendLine("Handles: $handleFirst -> $handleLast | Threads: $threadFirst -> $threadLast")
    [void]$sb.AppendLine("Notes: Zero artificial SetProcessWorkingSetSize/EmptyWorkingSet/GC.Collect trim used.")

    $sb.ToString() | Set-Content -Path $ReportFile -Encoding UTF8
    Write-Host "Saved: $ReportFile"
}

if (-not $SkipIdle) {
    Write-Host "=== [PHASE 1] 15-Minute Steady Idle Measurement ($IdleSeconds s) ==="
    $idleReport = Join-Path $OutDir "v025_idle_15min_report.txt"
    $smokeTotal = $IdleSeconds + 20
    $p = Start-Process -FilePath $ExePath -ArgumentList "--smoke-seconds", "$smokeTotal" -PassThru
    Start-Sleep -Seconds 12
    Measure-ProcessWindow -Proc $p -DurationSec $IdleSeconds -SampleIntervalSec 30 -Title "15-Minute Steady Idle CPU & Memory Report" -ReportFile $idleReport
    $p.WaitForExit(35000) | Out-Null
    Add-Content -Path $idleReport -Value "CleanExit: HasExited=$($p.HasExited) | ExitCode=$(if ($p.HasExited) {$p.ExitCode} else {'Running'})"
}

if (-not $SkipActiveMedia) {
    Write-Host ""
    Write-Host "=== [PHASE 2] 10-Minute Real Local Media & Active WASAPI Visualizer Measurement ($ActiveMediaSeconds s) ==="
    $activeReport = Join-Path $OutDir "v025_active_media_10min_report.txt"

    # Generate looping local synthesized WAV track (60s looped continuously at safe 0.06 volume)
    $tmpDir = Join-Path $env:TEMP ("ik4rus_active10m_" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null
    $wavPath = Join-Path $tmpDir "ambient_loop_60s.wav"

    $sr = 48000; $ch = 2; $dur = 30
    $dataBytes = $sr * $dur * $ch * 2
    $fs = [System.IO.File]::Create($wavPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF")); $bw.Write([int](36 + $dataBytes))
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE")); $bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
    $bw.Write([int]16); $bw.Write([int16]1); $bw.Write([int16]$ch); $bw.Write([int]$sr)
    $bw.Write([int]($sr * $ch * 2)); $bw.Write([int16]($ch * 2)); $bw.Write([int16]16)
    $bw.Write([System.Text.Encoding]::ASCII.GetBytes("data")); $bw.Write([int]$dataBytes)
    $buf = New-Object byte[] ($sr * $ch * 2)
    for ($sec = 0; $sec -lt $dur; $sec++) {
        $f = 146.83 * (1.0 + ($sec % 4) * 0.12)
        $idx = 0
        for ($s = 0; $s -lt $sr; $s++) {
            $t = $sec + ($s / [double]$sr)
            $v = (0.35 * [Math]::Sin(2 * [Math]::PI * ($f * 0.5) * $t) + 0.25 * [Math]::Sin(2 * [Math]::PI * ($f * 2) * $t) + 0.15 * [Math]::Sin(2 * [Math]::PI * ($f * 6) * $t)) * 0.6
            $pcm = [int16]([Math]::Clamp($v, -0.9, 0.9) * 32767)
            $lo = [byte]($pcm -band 0xFF); $hi = [byte](($pcm -shr 8) -band 0xFF)
            $buf[$idx++] = $lo; $buf[$idx++] = $hi; $buf[$idx++] = $lo; $buf[$idx++] = $hi
        }
        $bw.Write($buf)
    }
    $bw.Dispose(); $fs.Dispose()

    [void][Windows.Media.Playback.MediaPlayer, Windows.Media, ContentType = WindowsRuntime]
    [void][Windows.Media.Playback.MediaPlaybackItem, Windows.Media, ContentType = WindowsRuntime]
    [void][Windows.Media.Core.MediaSource, Windows.Media, ContentType = WindowsRuntime]
    [void][Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
    [void][Windows.Media.MediaPlaybackType, Windows.Media, ContentType = WindowsRuntime]
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    })[0]
    $sfTask = $asTaskGeneric.MakeGenericMethod([Windows.Storage.StorageFile]).Invoke($null, @([Windows.Storage.StorageFile]::GetFileFromPathAsync($wavPath)))
    $sfTask.Wait(6000) | Out-Null

    $item = New-Object Windows.Media.Playback.MediaPlaybackItem ([Windows.Media.Core.MediaSource]::CreateFromStorageFile($sfTask.Result))
    $dp = $item.GetDisplayProperties()
    $dp.Type = [Windows.Media.MediaPlaybackType]::Music
    $dp.MusicProperties.Title = "IK4RUS 10-Min Continuous Stability Loop"
    $dp.MusicProperties.Artist = "IK4RUS Acoustic Lab"
    $item.ApplyDisplayProperties($dp)

    $player = New-Object Windows.Media.Playback.MediaPlayer
    $player.Volume = 0.06
    $player.IsLoopingEnabled = $true
    $player.CommandManager.IsEnabled = $true
    $player.Source = $item
    $player.Play()

    try {
        Start-Sleep -Seconds 2
        $smokeTotal = $ActiveMediaSeconds + 25
        $p = Start-Process -FilePath $ExePath -ArgumentList "--smoke-seconds", "$smokeTotal" -PassThru
        Start-Sleep -Seconds 10
        Measure-ProcessWindow -Proc $p -DurationSec $ActiveMediaSeconds -SampleIntervalSec 30 -Title "10-Minute Active Real Media & WASAPI Visualizer Report" -ReportFile $activeReport
        $player.Pause(); $player.Source = $null
        $p.WaitForExit(35000) | Out-Null
        Add-Content -Path $activeReport -Value "CleanExit: HasExited=$($p.HasExited) | ExitCode=$(if ($p.HasExited) {$p.ExitCode} else {'Running'})"
    }
    finally {
        try { $player.Dispose() } catch {}
        if (Test-Path $tmpDir) { Remove-Item -Recurse -Force $tmpDir }
    }
}

if (-not $SkipPostStress) {
    Write-Host ""
    Write-Host "=== [PHASE 3] Same-PID Pre-Stress -> Stress -> 5-Minute Post-Stress Measurement ($PostStressSeconds s) ==="
    $benchReport = Join-Path $OutDir "v025_benchmark_same_pid_report.txt"
    $postReport  = Join-Path $OutDir "v025_post_stress_5min_report.txt"
    # Runs pre-stress baseline, full stress test, and 5-min post-stress settlement ALL on the exact SAME PID
    # recording WorkingSet, PrivateBytes, ManagedHeap, Threads, Handles, GDI Objects, and LeakAssessment.
    $p = Start-Process -FilePath $ExePath -ArgumentList "--benchmark", "`"$benchReport`"", "--settle-seconds", "$PostStressSeconds", "--settle-report", "`"$postReport`"" -PassThru
    Write-Host "Launched single PID=$($p.Id) for Pre-Stress + Stress + ${PostStressSeconds}s Post-Stress settlement..."
    $p.WaitForExit(($PostStressSeconds + 300) * 1000) | Out-Null
    Add-Content -Path $postReport -Value "CleanExit: PID=$($p.Id) | HasExited=$($p.HasExited) | ExitCode=$(if ($p.HasExited) {$p.ExitCode} else {'Running'})"
    Write-Host "Saved same-PID stress report: $benchReport"
    Write-Host "Saved same-PID post-stress report: $postReport"
}
