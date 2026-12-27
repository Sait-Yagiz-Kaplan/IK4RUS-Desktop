# IK4RUS Desktop V0.2.5 — Clean Release Packaging Script
# Builds IK4RUS-Desktop-V0.2.5.zip containing:
#   - Full source code (src/, tests/, scripts/, IK4RUS.Desktop.sln, NuGet.Config, .gitignore)
#   - Portable V0.2.5 distribution & OFL font licenses (dist/IK4RUS-Desktop-V0.2.5-win-x64/, excluding runtime data/)
#   - Final V0.2.5 screenshots (artifacts/v025-screenshots/)
#   - Real animated H.264 MP4 demonstration video (artifacts/IK4RUS-Desktop-V0.2.5-demo.mp4)
#   - All V0.2.5 verification, real media, VRAM, benchmark, and long-duration reports
#   - README.md, V0.2.5_REPORT.md, PROGRESS.md
# Strictly preserves V0.1, V0.1.5, and V0.2 distributions, ZIPs, and backups untouched.

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ZipPath = Join-Path $Root "IK4RUS-Desktop-V0.2.5.zip"
$StageDir = Join-Path $env:TEMP ("ik4rus_v025_stage_" + [Guid]::NewGuid().ToString("N"))

try {
    New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

    function Copy-TreeFiltered($relDir, $excludeRegex) {
        $srcBase = Join-Path $Root $relDir
        if (-not (Test-Path $srcBase)) { return }
        $dstBase = Join-Path $StageDir $relDir
        Get-ChildItem -Path $srcBase -Recurse -File | Where-Object { $_.FullName -notmatch $excludeRegex } | ForEach-Object {
            $rel = $_.FullName.Substring($srcBase.Length).TrimStart('\')
            $dst = Join-Path $dstBase $rel
            $parent = Split-Path $dst -Parent
            if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
            Copy-Item $_.FullName -Destination $dst -Force
        }
    }

    foreach ($f in @("IK4RUS.Desktop.sln", "NuGet.Config", ".gitignore", "README.md", "V0.2.5_REPORT.md", "PROGRESS.md")) {
        $p = Join-Path $Root $f
        if (Test-Path $p) { Copy-Item $p -Destination (Join-Path $StageDir $f) -Force }
    }

    Copy-TreeFiltered "src" '\\(bin|obj|data)\\'
    Copy-TreeFiltered "tests" '\\(bin|obj|data)\\'
    Copy-TreeFiltered "scripts" '\\(bin|obj|data)\\'
    Copy-TreeFiltered "dist\IK4RUS-Desktop-V0.2.5-win-x64" '\\(data)\\'
    Copy-TreeFiltered "artifacts\v025-screenshots" '\\(data)\\|_capture_settings'

    $artifactFiles = @(
        "IK4RUS-Desktop-V0.2.5-demo.mp4",
        "v025_video_recording_log.txt",
        "v025_legacy_shutdown_and_single_instance.txt",
        "v025_normal_session_tests.txt",
        "v025_vram_validation.txt",
        "v025_normal_session_lifecycle.txt",
        "v025_real_media_validation.txt",
        "v025_benchmark_report.txt",
        "v025_idle_15min_report.txt",
        "v025_active_media_10min_report.txt",
        "v025_post_stress_5min_report.txt"
    )
    foreach ($rep in $artifactFiles) {
        $rp = Join-Path $Root ("artifacts\" + $rep)
        if (Test-Path $rp) {
            $dstDir = Join-Path $StageDir "artifacts"
            if (-not (Test-Path $dstDir)) { New-Item -ItemType Directory -Path $dstDir -Force | Out-Null }
            Copy-Item $rp -Destination (Join-Path $dstDir $rep) -Force
        }
    }

    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($StageDir, $ZipPath)

    $count = (Get-ChildItem -Path $StageDir -Recurse -File).Count
    $bytes = (Get-Item $ZipPath).Length
    Write-Host "Packaged $ZipPath | Files=$count | Bytes=$bytes ($([Math]::Round($bytes / 1MB, 2)) MiB)"
}
finally {
    if (Test-Path $StageDir) { Remove-Item -Recurse -Force $StageDir }
}
