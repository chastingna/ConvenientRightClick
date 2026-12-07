# End-to-end test of the uninstall strategy on a FAKE install directory.
#
# A test-only publish WITHOUT the requireAdministrator manifest is used so this can
# run unelevated (the manifest only controls elevation; --skip-registry avoids HKLM).
# The user's real data directory is NOT touched: --data-dir/--legacy-dir point at temp.
#
# ASCII-only on purpose: Windows PowerShell 5.1 reads a UTF-8 file without BOM as
# ANSI, and non-ASCII text breaks parsing (measured -- twice).
$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$work = Join-Path $env:TEMP ('crc-e2e-' + $PID)
$pub  = Join-Path $work 'pub'
$fake = Join-Path $work 'fake-install'
$data = Join-Path $work 'data'
$legacy = Join-Path $work 'legacy'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $work, $data, $legacy | Out-Null

# The manifest (requestedExecutionLevel) is embedded as plain XML in the exe
# resource, so a byte search is enough. This check must stay: a test build that
# still carries the manifest pops a UAC prompt on EVERY run.
function Test-HasAdminManifest([string]$exePath) {
    $bytes = [System.IO.File]::ReadAllBytes($exePath)
    $text = [System.Text.Encoding]::GetEncoding(28591).GetString($bytes)
    return $text.IndexOf('requireAdministrator', [System.StringComparison]::Ordinal) -ge 0
}

Write-Output "=== 1) Publishing a single-file uninstaller WITHOUT the admin manifest (test only) ==="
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
Write-Output ("  single-file uninstaller: " + [math]::Round((Get-Item $exe).Length/1MB,1) + " MB")

Write-Output "=== 2) Creating a fake install directory ==="
New-Item -ItemType Directory -Path $fake | Out-Null
Copy-Item $exe (Join-Path $fake 'ConvenientRightClick.Uninstaller.exe')
# This file name is what identifies the directory as an install dir.
Set-Content -Path (Join-Path $fake 'ConvenientRightClick.Runtime.exe') -Value 'dummy' -Encoding ASCII
Set-Content -Path (Join-Path $fake 'ConvenientRightClick.Settings.exe') -Value 'dummy' -Encoding ASCII
foreach ($n in 1..8) { Set-Content -Path (Join-Path $fake ("System.Dummy$n.dll")) -Value ('x' * 50000) -Encoding ASCII }
Write-Output ("  fake install dir: " + (Get-ChildItem $fake -File).Count + " files")

Write-Output "=== 2.5) Generating the release manifest ==="
# Without a manifest the uninstaller cannot prove ownership and will abort the
# program-directory deletion (deliberate behaviour).
powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'build-hash.ps1') -Root $fake | Out-Null
if (-not (Test-Path (Join-Path $fake 'hash.txt'))) { Write-Output "manifest generation failed"; exit 1 }
Write-Output "  hash.txt generated"

Write-Output "=== 3) Running the uninstaller (silent, no registry, temp data dirs) ==="
$log = Join-Path $work 'uninstall.log'
$sw = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath (Join-Path $fake 'ConvenientRightClick.Uninstaller.exe') -PassThru -Wait -ArgumentList @(
    '--silent', '--skip-registry', '--data-dir', $data, '--legacy-dir', $legacy, '--log', $log)
$sw.Stop()
Write-Output ("  original process exit code: " + $p.ExitCode + ", took " + $sw.ElapsedMilliseconds + " ms")

Write-Output "=== 4) Waiting for the staged copy to delete the install dir ==="
$wait = [Diagnostics.Stopwatch]::StartNew()
while ((Test-Path $fake) -and $wait.ElapsedMilliseconds -lt 60000) { Start-Sleep -Milliseconds 300 }
Write-Output ("  install dir still there: " + (Test-Path $fake) + " (waited " + $wait.ElapsedMilliseconds + " ms)")

Write-Output "=== 5) Did the staged file clean itself up ==="
function Get-StageLeftover {
    @(Get-ChildItem $env:TEMP -Filter 'crc-uninstall-stage-*' -Force -ErrorAction SilentlyContinue)
}
$leftover = Get-StageLeftover
Write-Output ("  staged leftovers: " + $leftover.Count + " " + (($leftover | Select-Object -ExpandProperty Name) -join ', '))
$wait2 = [Diagnostics.Stopwatch]::StartNew()
while ($leftover.Count -gt 0 -and $wait2.ElapsedMilliseconds -lt 45000) {
    Start-Sleep -Milliseconds 400
    $leftover = Get-StageLeftover
}
Write-Output ("  after " + $wait2.ElapsedMilliseconds + " ms more: " + $leftover.Count)

Write-Output "=== 6) Was the single-file extraction cache (%TEMP%\.net) cleaned ==="
$netRoot = Join-Path $env:TEMP '.net'
function Get-NetLeftover {
    if (-not (Test-Path $netRoot)) { return @() }
    @(Get-ChildItem $netRoot -Directory -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like 'ConvenientRightClick.Uninstaller*' -or $_.Name -like 'crc-uninstall-stage-*' })
}
$netLeft = Get-NetLeftover
Write-Output ("  leftover extraction dirs: " + $netLeft.Count + " " + (($netLeft | Select-Object -ExpandProperty Name) -join ', '))
$wait3 = [Diagnostics.Stopwatch]::StartNew()
while ($netLeft.Count -gt 0 -and $wait3.ElapsedMilliseconds -lt 60000) {
    Start-Sleep -Milliseconds 500
    $netLeft = Get-NetLeftover
}
Write-Output ("  after " + $wait3.ElapsedMilliseconds + " ms more: " + $netLeft.Count)

Write-Output "=== uninstaller log ==="
if (Test-Path $log) { Get-Content $log } else { Write-Output "  (no log)" }

Write-Output "=== verdict ==="
$ok = $true
if (Test-Path $fake) { Write-Output "  [FAIL] install dir not fully deleted"; $ok = $false }
else { Write-Output "  [PASS] install dir gone entirely (including the uninstaller itself and hash.txt)" }
if ($leftover.Count -gt 0) { Write-Output "  [FAIL] staged file left behind"; $ok = $false }
else { Write-Output "  [PASS] staged file cleaned itself up" }
if ($netLeft.Count -gt 0) { Write-Output "  [FAIL] extraction cache left behind"; $ok = $false }
else { Write-Output "  [PASS] %TEMP%\.net extraction cache cleaned" }
if (Test-Path $data) { Write-Output "  [FAIL] data dir not deleted"; $ok = $false }
else { Write-Output "  [PASS] data dir deleted" }
if ($p.ExitCode -ne 0) { Write-Output ("  [FAIL] exit code should be 0, got " + $p.ExitCode); $ok = $false }
else { Write-Output "  [PASS] exit code 0" }
if (Test-Path $log) {
    # U+2717 is the cross mark the uninstaller prints for failed steps. Built at
    # runtime so this source stays ASCII -- PowerShell 5.1 has no `u{} escape.
    $crossMark = [string][char]0x2717
    if ((Get-Content $log -Raw).IndexOf($crossMark, [System.StringComparison]::Ordinal) -ge 0) {
        Write-Output "  [FAIL] log contains a failure line"; $ok = $false
    }
    else { Write-Output "  [PASS] log has no failure lines" }
}
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
if ($ok) { Write-Output "ALL PASSED" } else { Write-Output "SOME CHECKS FAILED" }
exit $(if ($ok) { 0 } else { 1 })
