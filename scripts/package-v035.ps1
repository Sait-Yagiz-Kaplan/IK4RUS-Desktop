# IK4RUS Desktop V0.3.5 — Clean Release Packaging Script
# Builds IK4RUS-Desktop-V0.3.5.zip containing:
#   - Solution & build metadata (IK4RUS.Desktop.sln, NuGet.Config, .gitignore)
#   - Full source code, tests, tools (IK4RUS-Verify), and scripts (excluding bin/, obj/, data/, *.tmp*, settings.json)
#   - Clean published binary folder (dist/IK4RUS-Desktop-V0.3.5-win-x64/ incl. IK4RUS.Desktop.exe & IK4RUS-Verify.exe, excluding data/ and temp files)
#   - All 40 privacy-safe app screenshots (artifacts/v035_screenshots/)
#   - Frame-by-frame blur timeline PNGs on controlled synthetic desktop (artifacts/v035_blur_frames/)
#   - Verified 1080p @ 30 FPS demo video (artifacts/IK4RUS-Desktop-V0.3.5-Demo-1080p.mp4)
#   - Verified 60 FPS Command Space full-screen blur open/close regression video (artifacts/IK4RUS-Desktop-V0.3.5-Blur-60fps.mp4)
#   - Real automated test, normal-session verification, lifecycle, 3-round same-PID benchmark, and settlement reports
#   - Updated README.md, CHANGELOG.md, PROGRESS.md, V0.3.5_REPORT.md
# Strictly preserves all prior releases (V0.1, V0.1.5, V0.2, V0.2.5, V0.3) and backups untouched.

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ZipPath = Join-Path $Root "IK4RUS-Desktop-V0.3.5.zip"
$StageDir = Join-Path $env:TEMP ("ik4rus_v035_stage_" + [Guid]::NewGuid().ToString("N"))

try {
    New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

    function Copy-TreeFiltered($relDir, $excludeRegex) {
        $srcBase = Join-Path $Root $relDir
        if (-not (Test-Path $srcBase)) { throw "Required directory missing: $srcBase" }
        $dstBase = Join-Path $StageDir $relDir
        Get-ChildItem -Path $srcBase -Recurse -File | Where-Object { $_.FullName -notmatch $excludeRegex } | ForEach-Object {
            $rel = $_.FullName.Substring($srcBase.Length).TrimStart('\')
            $dst = Join-Path $dstBase $rel
            $parent = Split-Path $dst -Parent
            if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
            Copy-Item $_.FullName -Destination $dst -Force
        }
    }

    foreach ($f in @("IK4RUS.Desktop.sln", "NuGet.Config", ".gitignore", "README.md", "CHANGELOG.md", "PROGRESS.md", "V0.3.5_REPORT.md")) {
        $p = Join-Path $Root $f
        if (-not (Test-Path $p)) { throw "Required root file missing: $p" }
        Copy-Item $p -Destination (Join-Path $StageDir $f) -Force
    }

    Copy-TreeFiltered "src" '\\(bin|obj|data)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "tests" '\\(bin|obj|data)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "tools" '\\(bin|obj|data)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "scripts" '\\(bin|obj|data)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "dist\IK4RUS-Desktop-V0.3.5-win-x64" '\\(data|win-x64)\\|\.tmp$|settings\.json$|IK4RUS-Verify-Report\.txt$'
    Copy-TreeFiltered "artifacts\v035_screenshots" '\\(data)\\|_capture_settings|\.tmp$|settings\.json$'
    Copy-TreeFiltered "artifacts\v035_blur_frames" '\\(data)\\|\.tmp$|settings\.json$'

    $artifactFiles = @(
        "IK4RUS-Desktop-V0.3.5-Demo-1080p.mp4",
        "IK4RUS-Desktop-V0.3.5-Blur-60fps.mp4",
        "v035_tests_final.txt",
        "v035_tests_clean_run1.txt",
        "v035_tests_clean_run2.txt",
        "v035_tests_clean_run3.txt",
        "v035_tests_normal_session.txt",
        "v035_benchmark_report.txt",
        "v035_same_pid_settle.txt",
        "v035_lifecycle_verify.txt",
        "v035_lifecycle_normal_session.txt",
        "v035_verify_sandbox.txt",
        "v035_verify_normal_session.txt"
    )
    $dstArtifacts = Join-Path $StageDir "artifacts"
    New-Item -ItemType Directory -Path $dstArtifacts -Force | Out-Null
    foreach ($rep in $artifactFiles) {
        $rp = Join-Path $Root ("artifacts\" + $rep)
        if (-not (Test-Path $rp)) { throw "Required artifact missing: $rp" }
        Copy-Item $rp -Destination (Join-Path $dstArtifacts $rep) -Force
    }

    $ssCount = (Get-ChildItem -Path (Join-Path $StageDir "artifacts\v035_screenshots") -Filter "*.png" -File).Count
    if ($ssCount -lt 20) { throw "Expected >= 20 screenshots, found $ssCount" }
    $blurCount = (Get-ChildItem -Path (Join-Path $StageDir "artifacts\v035_blur_frames") -Filter "*.png" -File).Count
    if ($blurCount -lt 8) { throw "Expected >= 8 blur timeline frames, found $blurCount" }

    $badFiles = @(Get-ChildItem -Path $StageDir -Recurse -File | Where-Object { $_.Name -match 'settings\.json$|\.tmp$' -or $_.FullName -match '\\data\\' })
    if ($badFiles.Count -gt 0) { throw "Disallowed user-data/temp files staged: $($badFiles.FullName -join ', ')" }

    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($StageDir, $ZipPath)

    $count = (Get-ChildItem -Path $StageDir -Recurse -File).Count
    $bytes = (Get-Item $ZipPath).Length
    Write-Output "Packaged $ZipPath | Files=$count | Screenshots=$ssCount | BlurFrames=$blurCount | Bytes=$bytes ($([Math]::Round($bytes / 1MB, 2)) MiB)"
}
finally {
    if (Test-Path $StageDir) { Remove-Item -Recurse -Force $StageDir }
}
