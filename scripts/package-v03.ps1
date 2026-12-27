# IK4RUS Desktop V0.3 — Clean Release Packaging Script
# Builds IK4RUS-Desktop-V0.3.zip containing:
#   - Solution & build metadata (IK4RUS.Desktop.sln, NuGet.Config, .gitignore)
#   - Full source code, tests, and scripts (excluding bin/, obj/, data/, *.tmp*)
#   - Clean single-level published binary (dist/IK4RUS-Desktop-V0.3-win-x64/, excluding data/ and any temp files)
#   - All 37 privacy-safe app screenshots (artifacts/v03_screenshots/)
#   - Verified 75.50s 1080p @ 30 FPS H.264 MP4 demo video (artifacts/IK4RUS-Desktop-V0.3-Demo-1080p.mp4)
#   - Final + preserved initial V0.3 test, benchmark, same-PID 300s settlement, and video reports
#   - Updated README.md, CHANGELOG.md, PROGRESS.md, V0.3_REPORT.md
# Strictly preserves all prior releases (V0.1, V0.1.5, V0.2, V0.2.5) and backups untouched.

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ZipPath = Join-Path $Root "IK4RUS-Desktop-V0.3.zip"
$StageDir = Join-Path $env:TEMP ("ik4rus_v03_stage_" + [Guid]::NewGuid().ToString("N"))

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

    foreach ($f in @("IK4RUS.Desktop.sln", "NuGet.Config", ".gitignore", "README.md", "CHANGELOG.md", "PROGRESS.md", "V0.3_REPORT.md")) {
        $p = Join-Path $Root $f
        if (-not (Test-Path $p)) { throw "Required root file missing: $p" }
        Copy-Item $p -Destination (Join-Path $StageDir $f) -Force
    }

    Copy-TreeFiltered "src" '\\(bin|obj|data)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "tests" '\\(bin|obj|data)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "scripts" '\\(bin|obj|data)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "dist\IK4RUS-Desktop-V0.3-win-x64" '\\(data|win-x64)\\|\.tmp$|settings\.json$'
    Copy-TreeFiltered "artifacts\v03_screenshots" '\\(data)\\|_capture_settings|\.tmp$|settings\.json$'

    $artifactFiles = @(
        "IK4RUS-Desktop-V0.3-Demo-1080p.mp4",
        "v03_video_recording_log.txt",
        "v03_tests_final.txt",
        "v03_benchmark_report.txt",
        "v03_same_pid_settle.txt",
        "v03_benchmark_report_initial.txt",
        "v03_same_pid_settle_initial.txt",
        "v03_benchmark_report_dist_300s_pre_fix.txt",
        "v03_same_pid_settle_dist_300s_pre_fix.txt"
    )
    $dstArtifacts = Join-Path $StageDir "artifacts"
    New-Item -ItemType Directory -Path $dstArtifacts -Force | Out-Null
    foreach ($rep in $artifactFiles) {
        $rp = Join-Path $Root ("artifacts\" + $rep)
        if (-not (Test-Path $rp)) { throw "Required artifact missing: $rp" }
        Copy-Item $rp -Destination (Join-Path $dstArtifacts $rep) -Force
    }

    # Verify screenshot count == 37 and zero temp/user-data files in staging
    $ssCount = (Get-ChildItem -Path (Join-Path $StageDir "artifacts\v03_screenshots") -File).Count
    if ($ssCount -ne 37) { throw "Expected 37 screenshots, found $ssCount" }
    $badFiles = @(Get-ChildItem -Path $StageDir -Recurse -File | Where-Object { $_.Name -match 'settings\.json$|\.tmp$' -or $_.FullName -match '\\data\\' })
    if ($badFiles.Count -gt 0) { throw "Disallowed user-data/temp files staged: $($badFiles.FullName -join ', ')" }

    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($StageDir, $ZipPath)

    $count = (Get-ChildItem -Path $StageDir -Recurse -File).Count
    $bytes = (Get-Item $ZipPath).Length
    Write-Output "Packaged $ZipPath | Files=$count | Screenshots=$ssCount | Bytes=$bytes ($([Math]::Round($bytes / 1MB, 2)) MiB)"
}
finally {
    if (Test-Path $StageDir) { Remove-Item -Recurse -Force $StageDir }
}
