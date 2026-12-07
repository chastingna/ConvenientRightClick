# Generates the release manifest (hash.txt) used by the uninstaller to decide
# whether the install directory still holds ONLY our own files.
#
# Format is locked to Core\Persistence\ReleaseManifest.cs:
#   # ConvenientRightClick release manifest
#   # created=...   # algorithm=sha256   # files=... dirs=...
#   f <sha256> <relative path>
#   d <relative path>
#   # digest=<sha256 of all f/d lines sorted OrdinalIgnoreCase and joined with LF>
#
# Two rules that must not be broken:
#   1. Do NOT enter reparse points (junctions / symlinks) while recursing.
#      Measured: .NET's EnumerateFiles(AllDirectories) walks into them and would
#      pull files from outside the directory into the manifest -- and "delete the
#      listed files" would then delete those outside files.
#   2. Sorting must match the C# side exactly (whole line, OrdinalIgnoreCase),
#      otherwise the two sides compute different digests.
#
# NOTE: this file is deliberately ASCII-only. Windows PowerShell 5.1 reads a
# UTF-8 file without BOM as ANSI; Chinese comments get mis-decoded and break
# parsing (that actually happened here). Explanations live in PLAN.md.
#
# Usage: build-hash.ps1 -Root <release directory>
# Exit code: 0 on success, 1 on failure (the build must stop on failure).

param(
    [Parameter(Mandatory = $true)][string]$Root
)

$ErrorActionPreference = 'Stop'

function Get-Sha256Text([string]$text) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
        $hash = $sha.ComputeHash($bytes)
        return (-join ($hash | ForEach-Object { $_.ToString('x2') }))
    }
    finally { $sha.Dispose() }
}

# Computed with .NET directly on purpose: Get-FileHash lives in
# Microsoft.PowerShell.Utility, and when this script is launched from a shell that
# inherits another PowerShell's PSModulePath, Windows PowerShell 5.1 cannot load its
# own modules -- the cmdlet disappears ("Get-FileHash is not recognized"). Measured.
function Get-FileSha256([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($path)
    try {
        $hash = $sha.ComputeHash($stream)
        return (-join ($hash | ForEach-Object { $_.ToString('x2') }))
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

function Add-Entries([string]$root, [string]$current,
    [System.Collections.Generic.List[string]]$files,
    [System.Collections.Generic.List[string]]$dirs) {
    foreach ($file in [System.IO.Directory]::EnumerateFiles($current)) {
        $name = [System.IO.Path]::GetFileName($file)
        if ($name -ieq 'hash.txt') { continue }
        $rel = $file.Substring($root.Length + 1).Replace('\', '/')
        $hash = Get-FileSha256 $file
        $files.Add("f $hash $rel")
    }

    foreach ($dir in [System.IO.Directory]::EnumerateDirectories($current)) {
        $attr = [System.IO.File]::GetAttributes($dir)
        if ($attr -band [System.IO.FileAttributes]::ReparsePoint) {
            Write-Host ("  skip reparse point (not entered): " + $dir)
            continue
        }
        $rel = $dir.Substring($root.Length + 1).Replace('\', '/')
        $dirs.Add("d $rel")
        Add-Entries $root $dir $files $dirs
    }
}

if (-not (Test-Path -LiteralPath $Root)) {
    Write-Host ("manifest: directory not found: " + $Root)
    exit 1
}
$Root = (Resolve-Path -LiteralPath $Root).Path.TrimEnd('\')

Write-Host "=== Generating release manifest ==="
$files = [System.Collections.Generic.List[string]]::new()
$dirs  = [System.Collections.Generic.List[string]]::new()
Add-Entries $Root $Root $files $dirs

$lines = [System.Collections.Generic.List[string]]::new()
foreach ($line in $files) { $lines.Add($line) }
foreach ($line in $dirs)  { $lines.Add($line) }
$lines.Sort([System.StringComparer]::OrdinalIgnoreCase)

$digest = Get-Sha256Text ([string]::Join("`n", $lines))

$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine('# ConvenientRightClick release manifest')
[void]$sb.AppendLine('# created=' + (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz'))
[void]$sb.AppendLine('# algorithm=sha256')
[void]$sb.AppendLine(('# files={0} dirs={1}' -f $files.Count, $dirs.Count))
foreach ($line in $lines) { [void]$sb.AppendLine($line) }
[void]$sb.AppendLine('# digest=' + $digest)

$out = Join-Path $Root 'hash.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($out, $sb.ToString(), $utf8)
Write-Host ("  wrote {0} ({1} files / {2} dirs)" -f $out, $files.Count, $dirs.Count)

# Self-check: read the file back, recompute, and compare.
$readBack = @([System.IO.File]::ReadAllLines($out))
$entryLines = [System.Collections.Generic.List[string]]::new()
$claimed = $null
foreach ($line in $readBack) {
    if ($line.StartsWith('#')) {
        if ($line.StartsWith('# digest=')) { $claimed = $line.Substring(9).Trim() }
        continue
    }
    if ($line.Length -eq 0) { continue }
    if ($line.StartsWith('f ') -or $line.StartsWith('d ')) { $entryLines.Add($line) }
}
$entryLines.Sort([System.StringComparer]::OrdinalIgnoreCase)
$recomputed = Get-Sha256Text ([string]::Join("`n", $entryLines))

if (-not $claimed) { Write-Host "manifest self-check FAILED: no digest line"; exit 1 }
if ($claimed -ne $recomputed) {
    Write-Host ("manifest self-check FAILED: digest mismatch (written {0}, recomputed {1})" -f $claimed, $recomputed)
    exit 1
}
if ($entryLines.Count -ne $lines.Count) {
    Write-Host ("manifest self-check FAILED: entry count mismatch (wrote {0}, read {1})" -f $lines.Count, $entryLines.Count)
    exit 1
}

Write-Host "  self-check passed"
exit 0
