# IK4RUS Desktop V0.1.5 — Clean Release Packaging Script
# Builds IK4RUS-Desktop-V0.1.5.zip containing:
#   - Source code (src/, tests/, scripts/, IK4RUS.Desktop.sln, NuGet.Config, .gitignore)
#   - Portable V0.1.5 binary & OFL font licenses (dist/IK4RUS-Desktop-V0.1.5-win-x64/, excluding data/)
#   - Final 9 V0.1.5 screenshots (artifacts/v015-screenshots/) & visual rounds archive
#   - Verification, benchmark, and 10-minute idle reports
#   - README.md & V0.1.5_REPORT.md
# Preserves V0.1 backup, V0.1 dist, and IK4RUS-Desktop-V0.1.zip completely untouched.

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ZipPath = Join-Path $Root "IK4RUS-Desktop-V0.1.5.zip"
$StageDir = Join-Path $env:TEMP ("ik4rus_v015_stage_" + [Guid]::NewGuid().ToString("N"))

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

    foreach ($f in @("IK4RUS.Desktop.sln", "NuGet.Config", ".gitignore", "README.md", "V0.1.5_REPORT.md")) {
        $p = Join-Path $Root $f
        if (Test-Path $p) { Copy-Item $p -Destination (Join-Path $StageDir $f) -Force }
    }

    Copy-TreeFiltered "src" '\\(bin|obj|data)\\'
    Copy-TreeFiltered "tests" '\\(bin|obj|data)\\'
    Copy-TreeFiltered "scripts" '\\(bin|obj|data)\\'
    Copy-TreeFiltered "dist\IK4RUS-Desktop-V0.1.5-win-x64" '\\(data)\\'
    Copy-TreeFiltered "artifacts\v015-screenshots" '\\(data)\\|_capture_settings'

    foreach ($rep in @("v015_lifecycle_verification.txt", "v015_benchmark_report.txt", "v015_idle_10min_report.txt")) {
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
    Write-Host "Packaged $ZipPath | Files=$count | Bytes=$bytes"
}
finally {
    if (Test-Path $StageDir) { Remove-Item -Recurse -Force $StageDir }
}
