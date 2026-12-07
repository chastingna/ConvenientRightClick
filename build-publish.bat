@echo off
chcp 65001 >nul
rem Self-contained publish: Runtime + Settings + Uninstaller into release\
rem (no .NET needed on the target machine).
rem Usage: build-publish.bat [Debug^|Release]
rem
rem NOTE: this file is deliberately ASCII-only. cmd.exe reads a .bat with the
rem console code page; Chinese comments (UTF-8 without BOM) get mis-decoded and
rem can break parsing -- that actually happened and silently skipped the whole
rem trimming step below. Explanations live in PLAN.md section 32 instead.
setlocal

set CONFIG=%1
if "%CONFIG%"=="" set CONFIG=Release

set ROOT=%~dp0
set OUT=%ROOT%release

echo === Cleaning release dir ===
if exist "%OUT%" rmdir /s /q "%OUT%"
mkdir "%OUT%"

echo === Publishing Runtime (self-contained win-x64) ===
dotnet publish "%ROOT%src\ConvenientRightClick.Runtime\ConvenientRightClick.Runtime.csproj" -c %CONFIG% -r win-x64 --self-contained true -o "%OUT%" -v minimal
if errorlevel 1 exit /b 1

echo === Publishing Settings (self-contained win-x64) ===
dotnet publish "%ROOT%src\ConvenientRightClick.Settings\ConvenientRightClick.Settings.csproj" -c %CONFIG% -r win-x64 --self-contained true -o "%OUT%" -v minimal
if errorlevel 1 exit /b 1

rem === Publishing Uninstaller (self-contained win-x64, SINGLE FILE) ===
rem Single file is not cosmetic: the uninstaller stages itself into %TEMP% and runs
rem from there so the install directory can be deleted directly (same strategy as NSIS
rem and Inno Setup). "Copy myself" only works when the uninstaller is ONE file; a
rem multi-file build would need all ~300 dlls copied too, so it falls back to the
rem slower script-based deletion. Compression keeps it around 61 MB.
rem
rem It is published to a SEPARATE folder and only the exe is copied over.
rem Reason: publishing single-file straight into release\ makes MSBuild's incremental
rem clean delete the framework files that a previous project's file list says it used
rem to produce -- measured: release\ collapsed from 301 files / 131 MB to 9 files /
rem 61 MB because Runtime's and Settings' dlls got removed as "stale outputs".
set UNOUT=%ROOT%release-uninstaller
echo === Publishing Uninstaller (self-contained win-x64, single file) ===
if exist "%UNOUT%" rmdir /s /q "%UNOUT%"
dotnet publish "%ROOT%src\ConvenientRightClick.Uninstaller\ConvenientRightClick.Uninstaller.csproj" -c %CONFIG% -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%UNOUT%" -v minimal
if errorlevel 1 exit /b 1
copy /y "%UNOUT%\ConvenientRightClick.Uninstaller.exe" "%OUT%\ConvenientRightClick.Uninstaller.exe" >nul
rmdir /s /q "%UNOUT%"

rem ============================================================================
rem Trimming: keep only what normal use needs.
rem The criterion is not guesswork: both apps were started and the loaded module
rem list was inspected. Every item removed below was measured as NOT loaded.
rem WindowsFormsIntegration.dll WAS measured as loaded, so it stays.
rem (A config.default.json used to be copied here too; nothing reads it, so it is
rem  gone now.)
rem ============================================================================

echo === Trimming ===

rem 1) Debug symbols of our own assemblies.
del /q "%OUT%\*.pdb" >nul 2>&1

rem 2) Design-time WinForms assembly: needed by the designer, not at runtime.
del /q "%OUT%\System.Windows.Forms.Design.dll" >nul 2>&1

rem 3) Crash-dump / debugger helpers: only used when a dump is explicitly
rem    configured or a debugger attaches.
del /q "%OUT%\createdump.exe" >nul 2>&1
del /q "%OUT%\dbgshim.dll" >nul 2>&1
del /q "%OUT%\mscordaccore.dll" >nul 2>&1
del /q "%OUT%\mscordaccore_amd64_*.dll" >nul 2>&1
del /q "%OUT%\mscordbi.dll" >nul 2>&1

rem 4) msquic: HTTP/3. This app only uses named pipes, no network.
del /q "%OUT%\msquic.dll" >nul 2>&1

rem 5) clretwrc: ETW resource strings for the CLR; unused without ETW tracing.
rem    (mscorrc.dll STAYS -- it holds exception message text; deleting it turns
rem     readable exceptions into bare error codes.)
del /q "%OUT%\clretwrc.dll" >nul 2>&1

rem 6) Satellite language folders. The UI is Chinese and only zh-Hans was loaded
rem    at runtime. The other 12 languages are 17 files each, about 14 MB total.
for %%L in (cs de es fr it ja ko pl pt-BR ru tr zh-Hant) do (
    if exist "%OUT%\%%L" rmdir /s /q "%OUT%\%%L"
)

rem ============================================================================
rem Release manifest (hash.txt) -- MUST run after trimming.
rem The uninstaller uses this manifest to decide whether the install directory
rem still holds ONLY our files; if it lists something that was deleted by the
rem trimming step above, every uninstall would look "modified" and stop.
rem The generator also refuses to enter reparse points while enumerating (measured:
rem .NET's recursive enumeration walks into junctions and would pull files from
rem outside the directory into the manifest).
rem ============================================================================

echo === Generating release manifest ===
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%build-hash.ps1" -Root "%OUT%"
if errorlevel 1 exit /b 1

echo Done: %OUT%
endlocal
