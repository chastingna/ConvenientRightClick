# Build a distributable zip of release\ (for GitHub Releases).
#
# Why a separate step: release\ is a directory of ~300 files. Zipping it flat
# would leave the downloader with 300 loose files; the zip must contain a single
# top-level directory named ConvenientRightClick/.
#
# NOTE: this file is deliberately ASCII-only. Windows PowerShell 5.1 reads a
# UTF-8 file *without* BOM as ANSI, so any non-ASCII text (even in comments) can
# break parsing -- that actually happened twice here. Explanations live in PLAN.md.
#
# Usage:
#   .\make-release.ps1                    # version read from Directory.Build.props
#   .\make-release.ps1 -Version 1.0.1     # explicit version
#   .\make-release.ps1 -OutDir D:\out     # default is dist\
param(
    [string]$Version,
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$release = Join-Path $repo 'release'

if (-not (Test-Path -LiteralPath $release)) {
    Write-Output "release directory not found -- run build-publish.bat Release first"
    exit 1
}

# Version: parameter wins, otherwise read the repo-wide Directory.Build.props.
if (-not $Version) {
    $props = Join-Path $repo 'Directory.Build.props'
    if (-not (Test-Path -LiteralPath $props)) { Write-Output "Directory.Build.props not found"; exit 1 }
    $match = [regex]::Match([System.IO.File]::ReadAllText($props), '<Version>([^<]+)</Version>')
    if (-not $match.Success) { Write-Output "no <Version> in Directory.Build.props -- pass -Version"; exit 1 }
    $Version = $match.Groups[1].Value.Trim()
}

# The manifest must ship with the package: without it the uninstaller cannot
# prove the directory belongs to us and refuses to delete it.
if (-not (Test-Path -LiteralPath (Join-Path $release 'hash.txt'))) {
    Write-Output "release\hash.txt is missing -- it is the ownership manifest. Re-run build-publish.bat"
    exit 1
}

if (-not $OutDir) { $OutDir = Join-Path $repo 'dist' }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

$name = "ConvenientRightClick-v$Version-win-x64"
$zip = Join-Path $OutDir ($name + '.zip')

Write-Output "=== Compressing ==="
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
Remove-Item $zip -Force -ErrorAction SilentlyContinue

# Not using ZipFile.CreateFromDirectory: on Windows it writes entry separators as
# `\`, while the ZIP spec requires `/`. With backslashes, unzip on Linux / macOS
# treats the whole path as a single file name.
$files = @(Get-ChildItem -LiteralPath $release -Recurse -File)
$zipStream = [System.IO.File]::Open($zip, [System.IO.FileMode]::Create)
try {
    $archive = New-Object System.IO.Compression.ZipArchive($zipStream, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            $rel = $file.FullName.Substring($release.Length + 1).Replace('\', '/')
            $entry = $archive.CreateEntry('ConvenientRightClick/' + $rel,
                [System.IO.Compression.CompressionLevel]::Optimal)
            try { $entry.LastWriteTime = $file.LastWriteTime } catch { }
            $outStream = $entry.Open()
            $inStream = [System.IO.File]::OpenRead($file.FullName)
            try { $inStream.CopyTo($outStream) }
            finally { $inStream.Dispose(); $outStream.Dispose() }
        }
    }
    finally { $archive.Dispose() }
}
finally { $zipStream.Dispose() }

# SHA-256 via .NET: Get-FileHash lives in Microsoft.PowerShell.Utility and
# disappears when PSModulePath belongs to another PowerShell (measured).
$sha = [System.Security.Cryptography.SHA256]::Create()
$readStream = [System.IO.File]::OpenRead($zip)
try { $hash = (-join ($sha.ComputeHash($readStream) | ForEach-Object { $_.ToString('x2') })) }
finally { $readStream.Dispose(); $sha.Dispose() }

$sizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
$sumFile = Join-Path $OutDir ($name + '.sha256.txt')
[System.IO.File]::WriteAllText($sumFile, "$hash  $name.zip`n", (New-Object System.Text.UTF8Encoding($false)))

Write-Output ("  file : " + $zip)
Write-Output ("  size : " + $sizeMb + " MB, " + $files.Count + " files (top level ConvenientRightClick/)")
Write-Output ("  sha256: " + $hash)
Write-Output ("  sums : " + $sumFile)
exit 0
