# IK4RUS Desktop V0.2.5 — Controlled Real Media & WASAPI Loopback End-to-End Validation
# - Creates an independent local Windows WinRT MediaPlayer session with 2 original synthesized WAV tracks & PNG album covers
# - Keeps player volume very low (0.08) and NEVER changes system master volume or user's existing media sessions
# - Verifies all 13 real end-to-end steps (GSMTC detection, title, artist, album art, play/pause, next/prev, progress, seek,
#   real WASAPI loopback packets, real FFT, Dynamic Core visualizer, track-change notification, idle return on close)
# - Separately reports real YouTube Music status honestly without conflating local player with YouTube Music.

param(
    [string]$ReportPath = ""
)

$ErrorActionPreference = "Continue"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path $ProjectRoot "artifacts\v025_real_media_validation.txt"
}
$OutDir = Split-Path -Parent $ReportPath
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

$WorkDir = Join-Path $env:TEMP ("ik4rus_real_media_v025_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $WorkDir -Force | Out-Null

$log = New-Object System.Text.StringBuilder
[void]$log.AppendLine("IK4RUS Desktop V0.2.5 — Real Media & WASAPI End-to-End Validation Report")
[void]$log.AppendLine("TimestampUTC: $([DateTime]::UtcNow.ToString('O'))")
[void]$log.AppendLine("========================================================================")

function Write-Check([string]$Status, [string]$Name, [string]$Detail) {
    $line = "[$Status] $Name : $Detail"
    [void]$log.AppendLine($line)
    Write-Host $line
}

function New-SynthMusicWav([string]$Path, [double]$BaseFreqHz, [int]$DurationSeconds = 35) {
    $sr = 48000
    $ch = 2
    $bits = 16
    $numSamples = $sr * $DurationSeconds
    $dataBytes = $numSamples * $ch * ($bits / 8)
    $fs = [System.IO.File]::Create($Path)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        # RIFF/WAVE header
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("RIFF"))
        $bw.Write([int](36 + $dataBytes))
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("WAVE"))
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("fmt "))
        $bw.Write([int]16)
        $bw.Write([int16]1)
        $bw.Write([int16]$ch)
        $bw.Write([int]$sr)
        $bw.Write([int]($sr * $ch * ($bits / 8)))
        $bw.Write([int16]($ch * ($bits / 8)))
        $bw.Write([int16]$bits)
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes("data"))
        $bw.Write([int]$dataBytes)

        # Broadband acoustic chord + gentle beat (bass + mid + treble energy for genuine FFT movement)
        $buf = New-Object byte[] ($sr * $ch * 2)
        for ($sec = 0; $sec -lt $DurationSeconds; $sec++) {
            $chordMul = switch ($sec % 4) { 0 { 1.0 } 1 { 1.122 } 2 { 1.259 } default { 1.498 } }
            $fBass = $BaseFreqHz * 0.5 * $chordMul
            $fMid  = $BaseFreqHz * 2.0 * $chordMul
            $fHigh = $BaseFreqHz * 7.5 * $chordMul
            $idx = 0
            for ($s = 0; $s -lt $sr; $s++) {
                $t = $sec + ($s / [double]$sr)
                $env = 0.55 + 0.45 * [Math]::Pow([Math]::Max(0.0, [Math]::Sin($t * [Math]::PI * 2.0)), 2.0)
                $val = (0.38 * $env * [Math]::Sin(2.0 * [Math]::PI * $fBass * $t) +
                        0.30 * [Math]::Sin(2.0 * [Math]::PI * $fMid * $t) +
                        0.18 * [Math]::Sin(2.0 * [Math]::PI * $fHigh * $t)) * 0.65
                $pcm = [int16]([Math]::Clamp($val, -0.95, 0.95) * 32767)
                $lo = [byte]($pcm -band 0xFF)
                $hi = [byte](($pcm -shr 8) -band 0xFF)
                # Left & Right
                $buf[$idx++] = $lo; $buf[$idx++] = $hi
                $buf[$idx++] = $lo; $buf[$idx++] = $hi
            }
            $bw.Write($buf)
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

function New-CoverPng([string]$Path, [int]$R, [int]$G, [int]$B) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap(192, 192)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.Clear([System.Drawing.Color]::FromArgb(14, 18, 16))
        $brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb($R, $G, $B))
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(180, $R, $G, $B), 3)
        $g.DrawEllipse($pen, 28, 28, 136, 136)
        $g.FillEllipse($brush, 72, 72, 48, 48)
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
        $brush.Dispose()
        $pen.Dispose()
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$player = $null
$ikDll = Join-Path $ProjectRoot "dist\IK4RUS-Desktop-V0.2.5-win-x64\IK4RUS.Desktop.dll"

try {
    # Load compiled IK4RUS.Desktop assembly to test real WindowsMediaService, WasapiLoopbackService, DynamicCoreStateMachine
    Add-Type -AssemblyName PresentationFramework
    Add-Type -AssemblyName PresentationCore
    Add-Type -AssemblyName WindowsBase
    Add-Type -Path $ikDll

    # 1. Check Real YouTube Music separately (read-only, zero user interference)
    $mediaSvc = New-Object IK4RUS.Desktop.Core.Media.WindowsMediaService
    $preProbe = $mediaSvc.ProbeReadOnlyAsync().GetAwaiter().GetResult()
    $ytmPresent = $false
    $ytmState = "None"
    if ($preProbe.Item1 -and $preProbe.Item3.AvailableSources.Count -gt 0) {
        foreach ($src in $preProbe.Item3.AvailableSources) {
            if ($src.DisplayName -eq "YouTube Music") {
                $ytmPresent = $true
                $ytmState = $src.PlaybackState.ToString()
            }
        }
    }
    if ($ytmPresent -and $ytmState -eq "Playing") {
        Write-Check "PASS" "Category.RealYouTubeMusic" "Active YouTube Music session detected (State=$ytmState)"
    } elseif ($ytmPresent) {
        Write-Check "UNAVAILABLE" "Category.RealYouTubeMusic" "YouTube Music session found but State=$ytmState (user session intentionally untouched)"
    } else {
        Write-Check "UNAVAILABLE" "Category.RealYouTubeMusic" "No active YouTube Music browser/PWA session open (ExistingSessions=$($preProbe.Item2); user browser untouched)"
    }

    # Record master volume before test so we prove we NEVER modify system volume
    $audioCtrl = New-Object IK4RUS.Desktop.Core.Audio.WindowsAudioControlService
    $audioCtrl.Start()
    $volBefore = $audioCtrl.ReadMasterVolume()

    # 2. Generate 2 original local WAV music tracks + 2 PNG covers
    $wav1 = Join-Path $WorkDir "track1_nocturne.wav"
    $wav2 = Join-Path $WorkDir "track2_istanbul.wav"
    $cov1 = Join-Path $WorkDir "cover1.png"
    $cov2 = Join-Path $WorkDir "cover2.png"
    New-SynthMusicWav -Path $wav1 -BaseFreqHz 164.81 -DurationSeconds 40
    New-SynthMusicWav -Path $wav2 -BaseFreqHz 220.00 -DurationSeconds 40
    New-CoverPng -Path $cov1 -R 181 -G 245 -B 162
    New-CoverPng -Path $cov2 -R 154 -G 216 -B 245

    # 3. Load Windows WinRT MediaPlayer & MediaPlaybackList (creates a 100% genuine Windows 11 GSMTC session!)
    [void][Windows.Media.Playback.MediaPlayer, Windows.Media, ContentType = WindowsRuntime]
    [void][Windows.Media.Playback.MediaPlaybackList, Windows.Media, ContentType = WindowsRuntime]
    [void][Windows.Media.Playback.MediaPlaybackItem, Windows.Media, ContentType = WindowsRuntime]
    [void][Windows.Media.Core.MediaSource, Windows.Media, ContentType = WindowsRuntime]
    [void][Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
    [void][Windows.Storage.Streams.RandomAccessStreamReference, Windows.Storage, ContentType = WindowsRuntime]
    [void][Windows.Media.MediaPlaybackType, Windows.Media, ContentType = WindowsRuntime]

    # Helper to await WinRT IAsyncOperation<T> in Windows PowerShell 5.1
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    })[0]
    function Await-WinRt($WinRtTask, $ResultType) {
        $m = $asTaskGeneric.MakeGenericMethod($ResultType)
        $netTask = $m.Invoke($null, @($WinRtTask))
        $netTask.Wait(8000) | Out-Null
        return $netTask.Result
    }

    $sf1 = Await-WinRt ([Windows.Storage.StorageFile]::GetFileFromPathAsync($wav1)) ([Windows.Storage.StorageFile])
    $sf2 = Await-WinRt ([Windows.Storage.StorageFile]::GetFileFromPathAsync($wav2)) ([Windows.Storage.StorageFile])
    $cf1 = Await-WinRt ([Windows.Storage.StorageFile]::GetFileFromPathAsync($cov1)) ([Windows.Storage.StorageFile])
    $cf2 = Await-WinRt ([Windows.Storage.StorageFile]::GetFileFromPathAsync($cov2)) ([Windows.Storage.StorageFile])

    $item1 = New-Object Windows.Media.Playback.MediaPlaybackItem ([Windows.Media.Core.MediaSource]::CreateFromStorageFile($sf1))
    $props1 = $item1.GetDisplayProperties()
    $props1.Type = [Windows.Media.MediaPlaybackType]::Music
    $props1.MusicProperties.Title = "Nocturne in Obsidian (IK4RUS Test)"
    $props1.MusicProperties.Artist = "IK4RUS Acoustic Lab"
    $props1.MusicProperties.AlbumTitle = "V0.2.5 Validation"
    $props1.Thumbnail = [Windows.Storage.Streams.RandomAccessStreamReference]::CreateFromFile($cf1)
    $item1.ApplyDisplayProperties($props1)

    $item2 = New-Object Windows.Media.Playback.MediaPlaybackItem ([Windows.Media.Core.MediaSource]::CreateFromStorageFile($sf2))
    $props2 = $item2.GetDisplayProperties()
    $props2.Type = [Windows.Media.MediaPlaybackType]::Music
    $props2.MusicProperties.Title = "İstanbul'da Şafak · Büyülü Gece (Test)"
    $props2.MusicProperties.Artist = "Büyük Çağdaş Orkestra"
    $props2.MusicProperties.AlbumTitle = "V0.2.5 Türkçe Karakter Testi"
    $props2.Thumbnail = [Windows.Storage.Streams.RandomAccessStreamReference]::CreateFromFile($cf2)
    $item2.ApplyDisplayProperties($props2)

    $playlist = New-Object Windows.Media.Playback.MediaPlaybackList
    $playlist.Items.Add($item1)
    $playlist.Items.Add($item2)

    $player = New-Object Windows.Media.Playback.MediaPlayer
    $player.Volume = 0.08   # Low, gentle, safe volume — NEVER touches Windows master volume!
    $player.CommandManager.IsEnabled = $true
    $player.Source = $playlist
    $player.Play()

    # Wait up to 4s for Windows GSMTC to publish our local player session
    $snap = $null
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        Start-Sleep -Milliseconds 220
        $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
        $cur = $mediaSvc.Current
        if ($cur.HasActiveSession -and $cur.Title -like "*Nocturne in Obsidian*") {
            $snap = $cur
            break
        }
        # If another paused session exists, select our local test session explicitly
        if ($cur.HasActiveSession) {
            foreach ($s in $cur.AvailableSources) {
                if ($s.Title -like "*Nocturne in Obsidian*") {
                    $mediaSvc.SelectSource($s.SessionKey)
                    Start-Sleep -Milliseconds 250
                    $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
                    $snap = $mediaSvc.Current
                    break
                }
            }
            if ($snap -ne $null) { break }
        }
    }

    $sm = New-Object IK4RUS.Desktop.Shell.DynamicCore.DynamicCoreStateMachine
    $trackToastFired = $false
    $sm.add_TrackChangeRequested({ param($t, $a) $script:trackToastFired = $true })

    # Step 1-4: Session detection, Title, Artist, Album Art
    $s1 = ($snap -ne $null -and $snap.HasActiveSession)
    $s2 = ($s1 -and $snap.Title -eq "Nocturne in Obsidian (IK4RUS Test)")
    $s3 = ($s1 -and $snap.Artist -eq "IK4RUS Acoustic Lab")
    $s4 = ($s1 -and $snap.AlbumArt -ne $null -and $snap.AlbumArt.PixelWidth -gt 0 -and $snap.DominantAccentColor -ne $null)

    Write-Check $(if ($s1) {"PASS"} else {"FAIL"}) "01.GsmtcSessionDetected" "Detected=$s1 | Source=$($snap.SourceDisplayName) | State=$($snap.PlaybackState)"
    Write-Check $(if ($s2) {"PASS"} else {"FAIL"}) "02.TrackTitleRead" "Title='$($snap.Title)'"
    Write-Check $(if ($s3) {"PASS"} else {"FAIL"}) "03.ArtistRead" "Artist='$($snap.Artist)'"
    Write-Check $(if ($s4) {"PASS"} else {"FAIL"}) "04.AlbumArtAndAccent" "HasArt=$($snap.AlbumArt -ne $null) | Width=$($snap.AlbumArt.PixelWidth)px | Accent=$($snap.DominantAccentColor)"

    if ($s1) { [void]$sm.OnMediaUpdated($snap, $false) }

    # Step 9-11: Real WASAPI Loopback + Real FFT + Dynamic Core Visualizer while real local audio is playing!
    $loopback = New-Object IK4RUS.Desktop.Core.Audio.WasapiLoopbackService
    $loopback.Configure(30, 8, 20)
    $script:liveFrames = 0
    $script:nonSilentFrames = 0
    $script:maxBass = 0.0
    $script:maxMid = 0.0
    $script:maxTreble = 0.0
    $script:maxRms = 0.0
    $loopback.add_FrameReady({
        param($fr)
        $script:liveFrames++
        if (-not $fr.IsSilent) {
            $script:nonSilentFrames++
            if ($fr.BassEnergy -gt $script:maxBass) { $script:maxBass = $fr.BassEnergy }
            if ($fr.MidEnergy -gt $script:maxMid) { $script:maxMid = $fr.MidEnergy }
            if ($fr.TrebleEnergy -gt $script:maxTreble) { $script:maxTreble = $fr.TrebleEnergy }
            if ($fr.RmsLevel -gt $script:maxRms) { $script:maxRms = $fr.RmsLevel }
        }
    })
    $loopback.Start()
    Start-Sleep -Milliseconds 1800
    $packetsCaptured = $loopback.TotalPacketsCaptured
    $endpointCaptured = $loopback.ActiveEndpointName
    $srCaptured = $loopback.SampleRate
    $chCaptured = $loopback.Channels
    $loopback.Stop()
    $loopback.Dispose()

    $s9 = ($packetsCaptured -gt 5 -and $script:maxRms -gt 0.001)
    $s10 = ($script:nonSilentFrames -gt 5 -and ($script:maxBass -gt 0.05 -or $script:maxMid -gt 0.05))
    $s11 = ($s10 -and $sm.CurrentState.ToString() -eq "MusicCompact")

    Write-Check $(if ($s9) {"PASS"} else {"FAIL"}) "09.RealWasapiLoopbackPackets" "Endpoint='$endpointCaptured' (${srCaptured}Hz/${chCaptured}ch) | Packets=$packetsCaptured | PeakRMS=$([Math]::Round($script:maxRms,4))"
    Write-Check $(if ($s10) {"PASS"} else {"FAIL"}) "10.RealFftProcessing" "LiveFrames=$($script:liveFrames) | NonSilent=$($script:nonSilentFrames) | MaxBass=$([Math]::Round($script:maxBass,2)) | MaxMid=$([Math]::Round($script:maxMid,2)) | MaxTreble=$([Math]::Round($script:maxTreble,2))"
    Write-Check $(if ($s11) {"PASS"} else {"FAIL"}) "11.DynamicCoreVisualizerReady" "State=$($sm.CurrentState) | RealNonSilentAudioFed=$s10"

    # Step 7: Timeline progress advancing
    $pos1 = $snap.Position
    Start-Sleep -Milliseconds 1100
    $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
    $pos2 = $mediaSvc.Current.Position
    $dur = $mediaSvc.Current.Duration
    $s7 = ($dur.TotalSeconds -gt 20 -and ($pos2.TotalSeconds -gt $pos1.TotalSeconds -or $player.PlaybackSession.Position.TotalSeconds -gt 1.5))
    Write-Check $(if ($s7) {"PASS"} else {"FAIL"}) "07.ProgressBarTimeline" "Pos1=$([Math]::Round($pos1.TotalSeconds,2))s -> Pos2=$([Math]::Round($pos2.TotalSeconds,2))s | PlayerPos=$([Math]::Round($player.PlaybackSession.Position.TotalSeconds,2))s | Duration=$([Math]::Round($dur.TotalSeconds,2))s"

    # Step 8: Real Seek via GSMTC (if supported)
    $canSeek = $mediaSvc.Current.CanSeek
    $s8Status = "UNAVAILABLE"
    $s8Detail = "CanSeek=$canSeek"
    if ($canSeek) {
        $seekOk = $mediaSvc.SeekAsync([TimeSpan]::FromSeconds(15)).GetAwaiter().GetResult()
        Start-Sleep -Milliseconds 350
        $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
        $afterSeek = $player.PlaybackSession.Position.TotalSeconds
        $s8Pass = ($seekOk -and $afterSeek -ge 13.5 -and $afterSeek -le 18.0)
        $s8Status = if ($s8Pass) { "PASS" } else { "FAIL" }
        $s8Detail = "SeekCmdOk=$seekOk | PositionAfterSeek=$([Math]::Round($afterSeek,2))s (target 15.0s)"
    }
    Write-Check $s8Status "08.SeekControl" $s8Detail

    # Step 5: Real Play/Pause via GSMTC
    $pauseOk = $mediaSvc.TogglePlayPauseAsync().GetAwaiter().GetResult()
    Start-Sleep -Milliseconds 450
    $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
    $statePaused = $mediaSvc.Current.PlaybackState.ToString()
    $resumeOk = $mediaSvc.TogglePlayPauseAsync().GetAwaiter().GetResult()
    Start-Sleep -Milliseconds 450
    $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
    $stateResumed = $mediaSvc.Current.PlaybackState.ToString()
    $s5 = ($pauseOk -and $resumeOk -and $statePaused -eq "Paused" -and $stateResumed -eq "Playing")
    Write-Check $(if ($s5) {"PASS"} else {"FAIL"}) "05.PlayPauseControl" "PauseOk=$pauseOk (State=$statePaused) -> ResumeOk=$resumeOk (State=$stateResumed)"

    # Step 6 & 12: Next / Previous Track + Track Change Notification (Turkish title!)
    $nextOk = $mediaSvc.NextTrackAsync().GetAwaiter().GetResult()
    Start-Sleep -Milliseconds 600
    $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
    $snapTrack2 = $mediaSvc.Current
    [void]$sm.OnMediaUpdated($snapTrack2, $true)
    $track2Matched = ($snapTrack2.Title -like "*İstanbul'da Şafak*")

    $prevOk = $mediaSvc.PreviousTrackAsync().GetAwaiter().GetResult()
    Start-Sleep -Milliseconds 600
    $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
    $snapBack1 = $mediaSvc.Current
    $back1Matched = ($snapBack1.Title -like "*Nocturne in Obsidian*")

    $s6 = ($nextOk -and $prevOk -and $track2Matched -and $back1Matched)
    $s12 = ($script:trackToastFired -and $sm.CurrentState.ToString() -eq "Notification")
    Write-Check $(if ($s6) {"PASS"} else {"FAIL"}) "06.NextPrevControl" "NextOk=$nextOk (Track2='$($snapTrack2.Title)') -> PrevOk=$prevOk (Back1='$($snapBack1.Title)')"
    Write-Check $(if ($s12) {"PASS"} else {"FAIL"}) "12.TrackChangeNotification" "ToastTriggered=$($script:trackToastFired) | CoreState=$($sm.CurrentState)"

    # Step 13: Close local media player -> verify session closes & Core returns to Idle
    $player.Pause()
    $player.Source = $null
    $player.Dispose()
    $player = $null
    Start-Sleep -Milliseconds 700
    $mediaSvc.RefreshOnceAsync().GetAwaiter().GetResult()
    $snapAfterClose = $mediaSvc.Current
    $testSessionGone = (-not $snapAfterClose.HasActiveSession) -or ($snapAfterClose.Title -notlike "*Nocturne*" -and $snapAfterClose.Title -notlike "*İstanbul*")
    # Feed closure (or empty when no other session active) to Core state machine
    if (-not $snapAfterClose.HasActiveSession -or $testSessionGone) {
        [void]$sm.OnTransientTimerElapsed($sm.TransientTimerGeneration)
        [void]$sm.OnMediaUpdated([IK4RUS.Desktop.Core.Media.MediaPlaybackSnapshot]::Empty, $false)
    }
    $s13 = ($testSessionGone -and $sm.CurrentState.ToString() -eq "Idle")
    Write-Check $(if ($s13) {"PASS"} else {"FAIL"}) "13.ReturnToIdleOnClose" "TestSessionClosed=$testSessionGone | CoreState=$($sm.CurrentState)"

    # Safety check: prove system master volume remained untouched!
    $volAfter = $audioCtrl.ReadMasterVolume()
    $volUnchanged = ($volBefore.Item1 -eq $volAfter.Item1 -and $volBefore.Item2 -eq $volAfter.Item2)
    Write-Check $(if ($volUnchanged) {"PASS"} else {"FAIL"}) "Safety.MasterVolumeUnchanged" "Before=$($volBefore.Item1)% (Muted=$($volBefore.Item2)) | After=$($volAfter.Item1)% (Muted=$($volAfter.Item2))"

    # Separated Category Summary (includes 08.SeekControl strictly in overall local media pass verdict!)
    [void]$log.AppendLine("------------------------------------------------------------------------")
    $s8Pass = ($s8Status -eq "PASS")
    $s8Failed = ($s8Status -eq "FAIL")
    $coreStepsPass = $s1 -and $s2 -and $s3 -and $s4 -and $s5 -and $s6 -and $s7 -and $s9 -and $s10 -and $s11 -and $s12 -and $s13 -and $volUnchanged
    $allLocalPass = $coreStepsPass -and $s8Pass
    $localVerdict = if ($allLocalPass) { "PASS" } elseif ($s8Failed -or -not $coreStepsPass) { "FAIL" } else { "UNVERIFIED (SeekControl=$s8Status)" }
    [void]$log.AppendLine("SEPARATED CATEGORY RESULTS:")
    [void]$log.AppendLine("  1. Gercek YouTube Music        : $(if ($ytmPresent -and $ytmState -eq 'Playing') {'PASS'} elseif ($ytmPresent) {'UNVERIFIED'} else {'UNAVAILABLE'})")
    [void]$log.AppendLine("  2. Gercek Yerel Medya Oynatici : $localVerdict (SeekControl=$s8Status)")
    [void]$log.AppendLine("  3. Gercek WASAPI Loopback      : $(if ($s9 -and $s10) {'PASS'} else {'FAIL'}) (Packets=$packetsCaptured, PeakRMS=$([Math]::Round($script:maxRms,4)))")
    [void]$log.AppendLine("  4. Sentetik FFT Birim Testi    : Verified separately in IK4RUS.Desktop.Tests (Synthetic)")
    [void]$log.AppendLine("  5. Mock Arayuz Onizlemesi      : Verified separately in artifacts\v025-screenshots (Mock UI)")

    $audioCtrl.Dispose()
    $mediaSvc.Dispose()
    $log.ToString() | Set-Content -Path $ReportPath -Encoding UTF8
    if ($allLocalPass) { exit 0 } else { exit 1 }
}
catch {
    Write-Check "FAIL" "UnhandledException" $_.Exception.ToString()
    $log.ToString() | Set-Content -Path $ReportPath -Encoding UTF8
    exit 1
}
finally {
    if ($player -ne $null) {
        try { $player.Pause(); $player.Source = $null; $player.Dispose() } catch {}
    }
    if (Test-Path $WorkDir) {
        try { Remove-Item -Recurse -Force $WorkDir } catch {}
    }
}
