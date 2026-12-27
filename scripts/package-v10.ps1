# IK4RUS Desktop V1.0 — Packaging & Staging Script (TEMPLATE — DO NOT RUN UNTIL PHASES 18–19 COMPLETE)
#
# Prepares V1.0 deliverables strictly following V1_OWNER_SPEC.md Sections 22, 23 & 24:
#   1. IK4RUS-Desktop-V1.0-Source.zip    (Clean source, tests, tools, scripts, docs; zero bin/obj/data/settings)
#   2. IK4RUS-Desktop-V1.0-Portable.zip  (Self-contained win-x64 portable folder + IK4RUS-Verify.exe)
#   3. IK4RUS-Desktop-V1.0-Setup.exe     (Built via Inno Setup from scripts\installer\IK4RUS-Setup.iss if ISCC is available)
#
# Safety & Integrity Guarantees:
#   - NEVER touches prior releases (V0.1..V0.3.5 zips or dist\IK4RUS-Desktop-V0.3.5-win-x64\) or backups\.
#   - NEVER packages personal data, settings.json, clipboard DPAPI files, logs, or *.tmp files.
#   - Enforces strict verification gate by default: refuses to declare stable V1.0 unless
#     V1.0_REPORT.md, PERFORMANCE_REPORT.md, >=50 real screenshots, and demo videos exist
#     (pass -AllowReleaseCandidate only when explicitly packaging a labeled V1.0-RC build).

[CmdletBinding()]
param(
    [switch]$SelfContained = $true,
    [switch]$AllowReleaseCandidate = $false,
    [switch]$SkipInstaller = $false
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$Tag = if ($AllowReleaseCandidate) { "V1.0-RC" } else { "V1.0" }
$DistDir = Join-Path $Root "dist\IK4RUS-Desktop-$Tag-win-x64"
$SourceZip = Join-Path $Root "IK4RUS-Desktop-$Tag-Source.zip"
$PortableZip = Join-Path $Root "IK4RUS-Desktop-$Tag-Portable.zip"
$StageRoot = Join-Path $env:TEMP ("ik4rus_v10_stage_" + [Guid]::NewGuid().ToString("N"))

Write-Output "=== IK4RUS Desktop $Tag Packaging Pipeline ==="

function Get-Sha256Hex([string]$filePath) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $fs = [System.IO.File]::OpenRead($filePath)
        try { return ([BitConverter]::ToString($sha.ComputeHash($fs))).Replace("-", "") }
        finally { $fs.Dispose() }
    }
    finally { $sha.Dispose() }
}

# 1. Verify prior V0.3.5 daily driver exists and will remain untouched
$v035Exe = Join-Path $Root "dist\IK4RUS-Desktop-V0.3.5-win-x64\IK4RUS.Desktop.exe"
$v035Zip = Join-Path $Root "IK4RUS-Desktop-V0.3.5.zip"
if ((Test-Path $v035Exe) -and (Test-Path $v035Zip)) {
    $hExeBefore = Get-Sha256Hex $v035Exe
    $hZipBefore = Get-Sha256Hex $v035Zip
    Write-Output "V0.3.5 Daily Driver guard recorded: EXE=$($hExeBefore.Substring(0,12))... ZIP=$($hZipBefore.Substring(0,12))..."
}

# 2. Enforce Section 23/24 Stable V1.0 Acceptance Gate
if (-not $AllowReleaseCandidate) {
    $requiredDocs = @(
        "V1.0_REPORT.md", "PERFORMANCE_REPORT.md", "REQUIREMENTS.md", "PROGRESS.md",
        "CHANGELOG.md", "README.md", "USER_GUIDE_TR.md", "KNOWN_ISSUES.md", "THIRD_PARTY_NOTICES.md"
    )
    foreach ($doc in $requiredDocs) {
        if (-not (Test-Path (Join-Path $Root $doc))) {
            throw "STABLE V1.0 GATE BLOCKED: Missing required document '$doc'. Complete Phases 18-20 or pass -AllowReleaseCandidate."
        }
    }

    $ssDir = Join-Path $Root "artifacts\v10_screenshots"
    $ssCount = if (Test-Path $ssDir) { (Get-ChildItem -Path $ssDir -Filter "*.png" -File).Count } else { 0 }
    if ($ssCount -lt 50) {
        throw "STABLE V1.0 GATE BLOCKED: Section 24 requires >=50 real screenshots in artifacts\v10_screenshots (found $ssCount)."
    }

    foreach ($vid in @("artifacts\IK4RUS-Desktop-V1.0-Demo-1080p.mp4", "artifacts\IK4RUS-Desktop-V1.0-Animations-60fps.mp4")) {
        if (-not (Test-Path (Join-Path $Root $vid))) {
            throw "STABLE V1.0 GATE BLOCKED: Missing required video '$vid'."
        }
    }
}

function Copy-TreeFiltered([string]$srcBase, [string]$dstBase, [string]$excludeRegex) {
    if (-not (Test-Path $srcBase)) { throw "Required directory missing: $srcBase" }
    Get-ChildItem -Path $srcBase -Recurse -File | Where-Object { $_.FullName -notmatch $excludeRegex } | ForEach-Object {
        $rel = $_.FullName.Substring($srcBase.Length).TrimStart('\')
        $dst = Join-Path $dstBase $rel
        $parent = Split-Path $dst -Parent
        if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
        Copy-Item $_.FullName -Destination $dst -Force
    }
}

try {
    New-Item -ItemType Directory -Path $StageRoot -Force | Out-Null

    # 3. Publish win-x64 desktop app & standalone verifier into clean V1.0 dist folder
    if (Test-Path $DistDir) { Remove-Item -Recurse -Force $DistDir }
    New-Item -ItemType Directory -Path $DistDir -Force | Out-Null

    $dotnetExe = (Get-Command "dotnet" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue)
    if (-not $dotnetExe) { $dotnetExe = "C:\Program Files\dotnet\dotnet.exe" }
    $env:DOTNET_CLI_HOME = Join-Path $Root ".dotnet"
    $env:APPDATA = Join-Path $Root ".local_appdata"

    if ($SelfContained) {
        Write-Output "Publishing IK4RUS.Desktop (win-x64, SelfContained=true)..."
        & $dotnetExe publish (Join-Path $Root "src\IK4RUS.Desktop\IK4RUS.Desktop.csproj") `
            -c Release -r win-x64 --self-contained true -o $DistDir -m:1 -p:BuildInParallel=false
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish IK4RUS.Desktop failed with exit code $LASTEXITCODE" }

        Write-Output "Publishing IK4RUS-Verify (win-x64, SelfContained=true)..."
        & $dotnetExe publish (Join-Path $Root "tools\IK4RUS.Verify\IK4RUS.Verify.csproj") `
            -c Release -r win-x64 --self-contained true -o $DistDir -m:1 -p:BuildInParallel=false
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish IK4RUS-Verify failed with exit code $LASTEXITCODE" }
    }
    else {
        Write-Output "Publishing IK4RUS.Desktop (win-x64 framework-dependent, offline --no-build)..."
        & $dotnetExe publish (Join-Path $Root "src\IK4RUS.Desktop\IK4RUS.Desktop.csproj") `
            -c Release --no-build -o $DistDir -m:1 -p:BuildInParallel=false
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish IK4RUS.Desktop failed with exit code $LASTEXITCODE" }

        Write-Output "Publishing IK4RUS-Verify (win-x64 framework-dependent, offline --no-build)..."
        & $dotnetExe publish (Join-Path $Root "tools\IK4RUS.Verify\IK4RUS.Verify.csproj") `
            -c Release --no-build -o $DistDir -m:1 -p:BuildInParallel=false
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish IK4RUS-Verify failed with exit code $LASTEXITCODE" }
    }

    # Ensure zero user-data/temp files exist in dist
    $badDist = @(Get-ChildItem -Path $DistDir -Recurse -File | Where-Object {
        $_.Name -match 'settings\.json$|\.tmp$|\.dpapi$' -or $_.FullName -match '\\data\\'
    })
    if ($badDist.Count -gt 0) {
        throw "Disallowed user-data/temp files found in publish output: $($badDist.FullName -join ', ')"
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem

    # 4. Build Portable ZIP
    $portableStage = Join-Path $StageRoot "portable"
    New-Item -ItemType Directory -Path $portableStage -Force | Out-Null
    Copy-TreeFiltered $DistDir $portableStage '\\(data)\\|\.tmp$|settings\.json$|\.dpapi$'
    foreach ($doc in @("README.md", "USER_GUIDE_TR.md", "KNOWN_ISSUES.md", "THIRD_PARTY_NOTICES.md", "CHANGELOG.md")) {
        $p = Join-Path $Root $doc
        if (Test-Path $p) { Copy-Item $p -Destination (Join-Path $portableStage $doc) -Force }
    }
    if (Test-Path $PortableZip) { Remove-Item $PortableZip -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($portableStage, $PortableZip)

    # 5. Build Source ZIP
    $sourceStage = Join-Path $StageRoot "source"
    New-Item -ItemType Directory -Path $sourceStage -Force | Out-Null
    foreach ($f in @("IK4RUS.Desktop.sln", "NuGet.Config", ".gitignore", "README.md", "CHANGELOG.md", "PROGRESS.md", "REQUIREMENTS.md", "USER_GUIDE_TR.md", "KNOWN_ISSUES.md", "THIRD_PARTY_NOTICES.md", "V1.0_REPORT.md", "PERFORMANCE_REPORT.md")) {
        $p = Join-Path $Root $f
        if (Test-Path $p) { Copy-Item $p -Destination (Join-Path $sourceStage $f) -Force }
    }
    $excludePattern = '\\(bin|obj|data)\\|\.tmp$|settings\.json$|\.dpapi$'
    Copy-TreeFiltered (Join-Path $Root "src") (Join-Path $sourceStage "src") $excludePattern
    Copy-TreeFiltered (Join-Path $Root "tests") (Join-Path $sourceStage "tests") $excludePattern
    Copy-TreeFiltered (Join-Path $Root "tools") (Join-Path $sourceStage "tools") $excludePattern
    Copy-TreeFiltered (Join-Path $Root "scripts") (Join-Path $sourceStage "scripts") $excludePattern

    if (Test-Path $SourceZip) { Remove-Item $SourceZip -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($sourceStage, $SourceZip)

    # 6. Optional Inno Setup Compilation (honest unsigned notice built into ISS)
    if (-not $SkipInstaller) {
        $issPath = Join-Path $PSScriptRoot "installer\IK4RUS-Setup.iss"
        $iscc = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
        if ($iscc -and (Test-Path $issPath)) {
            Write-Output "Compiling Setup installer via Inno Setup ($($iscc.Source))..."
            & $iscc.Source "/DSourceDistDir=$DistDir" "/DOutputVersionTag=$Tag" $issPath
            if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed with exit code $LASTEXITCODE" }
        }
        else {
            Write-Warning "ISCC.exe (Inno Setup Compiler) not found in PATH — Setup.exe step skipped. Install Inno Setup 6 and re-run to build IK4RUS-Desktop-$Tag-Setup.exe."
        }
    }

    # 7. Re-verify V0.3.5 daily driver remained 100% untouched
    if ($hExeBefore -and $hZipBefore) {
        $hExeAfter = Get-Sha256Hex $v035Exe
        $hZipAfter = Get-Sha256Hex $v035Zip
        if ($hExeBefore -ne $hExeAfter -or $hZipBefore -ne $hZipAfter) {
            throw "CRITICAL: V0.3.5 daily driver hash changed during packaging!"
        }
    }

    Write-Output "Packaged cleanly:"
    Write-Output "  Portable: $PortableZip ($([Math]::Round((Get-Item $PortableZip).Length / 1MB, 2)) MiB)"
    Write-Output "  Source:   $SourceZip ($([Math]::Round((Get-Item $SourceZip).Length / 1MB, 2)) MiB)"
}
finally {
    if (Test-Path $StageRoot) { Remove-Item -Recurse -Force $StageRoot }
}
