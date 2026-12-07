# Safety-boundary cases for the uninstaller. Every assertion here expects the
# operation to be REFUSED or ABORTED -- never "it got deleted".
#
# Division of labour with uninstaller-e2e.ps1:
#   e2e    -- the normal path must pass end to end (guards against breaking features)
#   safety -- the dangerous paths must be blocked (guards against deleting outside)
#
# Everything runs in a %TEMP% sandbox: the real data directory, the registry and
# system directories are never touched.
#
# Two things this script must NOT rely on:
#   1. The uninstaller's exit code. In staged mode the original process hands the
#      work over and exits, so its code says nothing about the result.
#   2. The wording of the log. The product logs in Chinese; matching Chinese text
#      here would force non-ASCII source, which Windows PowerShell 5.1 mis-decodes.
#      Instead: read the file system, and look for the cross mark (U+2717) the
#      uninstaller prints for failed steps.
#
# ASCII-only on purpose: Windows PowerShell 5.1 reads a UTF-8 file without BOM as
# ANSI, and non-ASCII text breaks parsing (measured -- twice).
$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$work = Join-Path $env:TEMP ('crc-safety-' + $PID)
$pub  = Join-Path $work 'pub'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $work | Out-Null

$cross = [string][char]0x2717

$pass = 0
$fail = 0
function Assert([bool]$condition, [string]$what) {
    if ($condition) { $script:pass++; Write-Output ("  [PASS] " + $what) }
    else { $script:fail++; Write-Output ("  [FAIL] " + $what) }
}

# The manifest (requestedExecutionLevel) is embedded as plain XML in the exe
# resource, so a byte search is enough. A test build that still carries it pops a
# UAC prompt on EVERY run -- one safety round means a dozen prompts.
function Test-HasAdminManifest([string]$exePath) {
    $bytes = [System.IO.File]::ReadAllBytes($exePath)
    $asciiText = [System.Text.Encoding]::GetEncoding(28591).GetString($bytes)
    return $asciiText.IndexOf('requireAdministrator', [System.StringComparison]::Ordinal) -ge 0
}

Write-Output "=== 0) Publishing a single-file uninstaller WITHOUT the admin manifest (test only) ==="
dotnet publish "$repo\src\ConvenientRightClick.Uninstaller\ConvenientRightClick.Uninstaller.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:SkipAdminManifest=true `
    -o $pub -v quiet --nologo | Out-Null
$exe = Join-Path $pub 'ConvenientRightClick.Uninstaller.exe'
if (-not (Test-Path $exe)) { Write-Output "publish failed"; exit 1 }
if (Test-HasAdminManifest $exe) {
    Write-Output "  test build still carries requireAdministrator -- every run would prompt UAC, aborting"
    exit 1
}
Write-Output "  confirmed: no admin manifest (no UAC prompts)"

function New-FakeInstall([string]$path, [switch]$NoManifest) {
    New-Item -ItemType Directory -Path $path -Force | Out-Null
    Copy-Item $exe (Join-Path $path 'ConvenientRightClick.Uninstaller.exe')
    Set-Content -Path (Join-Path $path 'ConvenientRightClick.Runtime.exe') -Value 'dummy' -Encoding ASCII
    Set-Content -Path (Join-Path $path 'ConvenientRightClick.Settings.exe') -Value 'dummy' -Encoding ASCII
    Set-Content -Path (Join-Path $path 'System.Dummy.dll') -Value ('x' * 4096) -Encoding ASCII
    if (-not $NoManifest) {
        powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'build-hash.ps1') -Root $path | Out-Null
    }
}

# Run the uninstaller once and return the log text. Waits for the log to stop
# growing (staged mode means the first process exits long before the work is done).
function Run-Uninstaller([string]$installDir, [string[]]$extra) {
    $log = Join-Path $work ('log-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.txt')
    $all = @('--skip-registry', '--log', $log)
    foreach ($a in $extra) { $all += $a }

    $quoted = @()
    foreach ($a in $all) { $quoted += $(if ($a -match '\s') { '"' + $a + '"' } else { $a }) }

    Start-Process -FilePath (Join-Path $installDir 'ConvenientRightClick.Uninstaller.exe') `
        -PassThru -Wait -ArgumentList $quoted | Out-Null

    $wait = [Diagnostics.Stopwatch]::StartNew()
    $lastSize = -1
    $stableReads = 0
    while ($wait.ElapsedMilliseconds -lt 90000) {
        Start-Sleep -Milliseconds 300
        if (Test-Path $log) {
            $size = (Get-Item $log).Length
            if ($size -gt 0 -and $size -eq $lastSize) {
                $stableReads++
                if ($stableReads -ge 3) { return (Get-Content $log -Raw) }
            }
            else { $stableReads = 0; $lastSize = $size }
        }
    }
    if (Test-Path $log) { return (Get-Content $log -Raw) }
    return ''
}

# ---------------------------------------------------------------------------
# Cases 1/2/3: the delete guard in front of the DATA directory
# ---------------------------------------------------------------------------

Write-Output "=== 1) --data-dir pointing at the system drive root ==="
$inst1 = Join-Path $work 'inst1'
New-FakeInstall $inst1
$sysDrive = (Split-Path -Qualifier $env:SystemRoot) + '\'
$text = Run-Uninstaller $inst1 @('--silent', '--keep-install', '--data-dir', $sysDrive)
Assert ($text.IndexOf($cross, [System.StringComparison]::Ordinal) -ge 0) "the drive root must be reported as refused"
Assert (Test-Path (Join-Path $env:SystemRoot 'System32')) "the system directory must be intact"

Write-Output "=== 2) --data-dir pointing at the Windows directory ==="
$text = Run-Uninstaller $inst1 @('--silent', '--keep-install', '--data-dir', $env:SystemRoot)
Assert ($text.IndexOf($cross, [System.StringComparison]::Ordinal) -ge 0) "the Windows directory must be reported as refused"
Assert (Test-Path (Join-Path $env:SystemRoot 'System32')) "the system directory must be intact"

Write-Output "=== 3) --data-dir pointing at a directory holding somebody else's files ==="
$victim = Join-Path $work 'victim'
New-Item -ItemType Directory -Path $victim | Out-Null
Set-Content -Path (Join-Path $victim 'my-resume.docx') -Value 'important' -Encoding UTF8
$text = Run-Uninstaller $inst1 @('--silent', '--keep-install', '--data-dir', $victim)
Assert ($text.IndexOf($cross, [System.StringComparison]::Ordinal) -ge 0) "a foreign directory must be reported as refused"
Assert (Test-Path (Join-Path $victim 'my-resume.docx')) "the file inside it must be untouched"
Assert (Test-Path $victim) "the directory itself must still exist"

Write-Output "=== 4) Control case: an empty directory is allowed ==="
$emptyData = Join-Path $work 'empty-data'
New-Item -ItemType Directory -Path $emptyData | Out-Null
$text = Run-Uninstaller $inst1 @('--silent', '--keep-install', '--data-dir', $emptyData)
Assert (-not (Test-Path $emptyData)) "an empty directory must be deleted normally"
Assert ($text.IndexOf($cross, [System.StringComparison]::Ordinal) -lt 0) "this run must report no failures"

# ---------------------------------------------------------------------------
# Cases 5/6/7: what happens when the program directory does not match the manifest
# ---------------------------------------------------------------------------

Write-Output "=== 5) An extra file inside the program directory (--silent must abort) ==="
$inst2 = Join-Path $work 'inst2'
New-FakeInstall $inst2
Set-Content -Path (Join-Path $inst2 'user-notes.txt') -Value 'mine' -Encoding UTF8
$text = Run-Uninstaller $inst2 @('--silent')
Assert ($text.IndexOf($cross, [System.StringComparison]::Ordinal) -ge 0) "the abort must be reported as a failed step"
Assert (Test-Path $inst2) "the program directory must be kept"
Assert (Test-Path (Join-Path $inst2 'user-notes.txt')) "the extra file must be untouched"
Assert (Test-Path (Join-Path $inst2 'ConvenientRightClick.Runtime.exe')) "our own files must also be kept (nothing was deleted)"

Write-Output "=== 6) No hash.txt at all (ownership cannot be proven) ==="
$inst3 = Join-Path $work 'inst3'
New-FakeInstall $inst3 -NoManifest
$text = Run-Uninstaller $inst3 @('--silent')
Assert ($text.IndexOf($cross, [System.StringComparison]::Ordinal) -ge 0) "a missing manifest must be reported as a failed step"
Assert (Test-Path $inst3) "the program directory must be kept"

Write-Output "=== 7) A file inside the program directory was modified ==="
$inst4 = Join-Path $work 'inst4'
New-FakeInstall $inst4
Add-Content -Path (Join-Path $inst4 'System.Dummy.dll') -Value 'tampered' -Encoding ASCII
$text = Run-Uninstaller $inst4 @('--silent')
Assert ($text.IndexOf($cross, [System.StringComparison]::Ordinal) -ge 0) "a modified file must be reported as a failed step"
Assert (Test-Path $inst4) "the program directory must be kept"

Write-Output "=== 8) --dry-run is read-only (not even the manifest timestamp may change) ==="
$inst5 = Join-Path $work 'inst5'
New-FakeInstall $inst5
$hashPath = Join-Path $inst5 'hash.txt'
$before = (Get-Item $hashPath).LastWriteTimeUtc.Ticks
$beforeCount = (Get-ChildItem $inst5 -File).Count
$text = Run-Uninstaller $inst5 @('--dry-run', '--data-dir', (Join-Path $work 'dry-data'))
Assert (Test-Path $inst5) "the program directory must survive a dry run"
Assert ($beforeCount -eq (Get-ChildItem $inst5 -File).Count) "the file count must not change"
Assert ($before -eq (Get-Item $hashPath).LastWriteTimeUtc.Ticks) "the manifest timestamp must not change (proves it was never deleted/rewritten)"
Assert ($text.Length -gt 0) "a log must have been produced"

Write-Output ""
Write-Output ("passed " + $pass + ", failed " + $fail)
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
exit $(if ($fail -eq 0) { 0 } else { 1 })
