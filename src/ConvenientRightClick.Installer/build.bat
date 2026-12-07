@echo off
chcp 65001 >nul
rem ============================================================================
rem One command builds the complete product: src\ -> release\
rem
rem   build.bat            Release configuration (default)
rem   build.bat Debug      Debug configuration
rem
rem Steps, in order:
rem   1. wipe release\
rem   2. publish Runtime + Settings into release\   (self-contained win-x64)
rem   3. publish Uninstaller as ONE file into a scratch dir, copy only the exe
rem   4. trim: drop pdb / design-time dll / dump helpers / msquic / clretwrc /
rem      the 12 extra satellite languages
rem   5. generate release\hash.txt -- the uninstaller needs it to prove the
rem      directory holds only our files; without it, uninstall refuses to delete
rem   6. clear the MSBuild file lists, so a later `dotnet build` cannot delete
rem      release\ files as "stale outputs" (measured; see PLAN.md)
rem
rem English comments + CRLF line endings on purpose: cmd.exe mis-decodes Chinese
rem comments in a UTF-8-without-BOM .bat, and LF endings make it execute every
rem line as a separate command. Both cost a debugging round.
rem ============================================================================
setlocal

set CONFIG=Release
if /i "%~1"=="Debug" set CONFIG=Debug

rem Capture the script directory before anything can shift %0.
set HERE=%~dp0
set ROOT=%~dp0..\..\
set OUT=%ROOT%release
set UNOUT=%ROOT%release-uninstaller

rem ============================================================================
rem Prerequisite check: .NET 6 SDK.
rem A build machine needs the SDK (compiler + MSBuild). Only the RUNTIME is not
rem enough: `dotnet build` then fails with "It was not possible to find any
rem installed .NET SDKs". Do not make the user guess -- say exactly what is
rem missing, where to get it, and how to verify it afterwards.
rem ============================================================================
set SDK_URL=https://dotnet.microsoft.com/download/dotnet/6.0

where dotnet >nul 2>&1
if errorlevel 1 (
    echo.
    echo [缺少依赖] 找不到 dotnet 命令，无法从源码构建。
    echo.
    echo 需要：.NET 6 SDK ^(不是 Runtime^)
    echo 下载：%SDK_URL%
    echo 装完请新开一个窗口再运行本脚本（PATH 才会生效）。
    echo.
    exit /b 1
)

dotnet --list-sdks 2>nul | findstr /b /c:"6." >nul
if errorlevel 1 (
    echo.
    echo [缺少依赖] 没有找到 .NET 6 SDK。
    echo.
    echo 已安装的 SDK：
    dotnet --list-sdks
    echo.
    echo 需要：.NET 6 SDK ^(6.0.400 或更高^)。只装 Runtime 不够——构建要编译器。
    echo 下载：%SDK_URL%
    echo.
    exit /b 1
)

echo === 清理 release ===
if exist "%OUT%" rmdir /s /q "%OUT%"
mkdir "%OUT%"

echo === 发布 Runtime（自包含 win-x64）===
dotnet publish "%ROOT%src\ConvenientRightClick.Runtime\ConvenientRightClick.Runtime.csproj" -c %CONFIG% -r win-x64 --self-contained true -o "%OUT%" -v minimal
if errorlevel 1 exit /b 1

echo === 发布 Settings（自包含 win-x64）===
dotnet publish "%ROOT%src\ConvenientRightClick.Settings\ConvenientRightClick.Settings.csproj" -c %CONFIG% -r win-x64 --self-contained true -o "%OUT%" -v minimal
if errorlevel 1 exit /b 1

rem === Uninstaller: single file, published to a separate folder ===
rem Single file is not cosmetic: the uninstaller stages itself into %TEMP% and
rem runs from there so the install directory can be deleted directly (same
rem strategy as NSIS and Inno Setup). "Copy myself" only works when it is ONE
rem file; a multi-file build would need all ~300 dlls copied too and would fall
rem back to the slower script-based deletion.
rem It goes to a SEPARATE folder and only the exe is copied over: publishing
rem single-file straight into release\ makes MSBuild's incremental clean delete
rem framework files that a previous project's file list claims to own
rem (measured: release\ collapsed from 301 files to 9).
echo === 发布 Uninstaller（单文件）===
if exist "%UNOUT%" rmdir /s /q "%UNOUT%"
dotnet publish "%ROOT%src\ConvenientRightClick.Uninstaller\ConvenientRightClick.Uninstaller.csproj" -c %CONFIG% -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%UNOUT%" -v minimal
if errorlevel 1 exit /b 1
copy /y "%UNOUT%\ConvenientRightClick.Uninstaller.exe" "%OUT%\ConvenientRightClick.Uninstaller.exe" >nul
rmdir /s /q "%UNOUT%"

rem ============================================================================
rem Trimming: keep only what normal use needs.
rem The criterion is not guesswork: both apps were started and the loaded module
rem list inspected. Every item removed below was measured as NOT loaded.
rem WindowsFormsIntegration.dll WAS loaded, so it stays.
rem ============================================================================
echo === 精简产物 ===

rem 1) Debug symbols of our own assemblies.
del /q "%OUT%\*.pdb" >nul 2>&1

rem 2) Design-time WinForms assembly: needed by the designer, not at runtime.
del /q "%OUT%\System.Windows.Forms.Design.dll" >nul 2>&1

rem 3) Crash-dump / debugger helpers.
del /q "%OUT%\createdump.exe" >nul 2>&1
del /q "%OUT%\dbgshim.dll" >nul 2>&1
del /q "%OUT%\mscordaccore.dll" >nul 2>&1
del /q "%OUT%\mscordaccore_amd64_*.dll" >nul 2>&1
del /q "%OUT%\mscordbi.dll" >nul 2>&1

rem 4) msquic: HTTP/3. This app only uses named pipes, no network.
del /q "%OUT%\msquic.dll" >nul 2>&1

rem 5) clretwrc: ETW resource strings, unused without ETW tracing.
rem    (mscorrc.dll STAYS: it holds exception message text.)
del /q "%OUT%\clretwrc.dll" >nul 2>&1

rem 6) Satellite languages: only zh-Hans is loaded at runtime.
for %%L in (cs de es fr it ja ko pl pt-BR ru tr zh-Hant) do (
    if exist "%OUT%\%%L" rmdir /s /q "%OUT%\%%L"
)

rem ============================================================================
rem Release manifest (hash.txt) -- MUST run after trimming.
rem It must describe the FINAL content: an entry for a file that the trim above
rem deleted would make every uninstall look "modified" and stop the deletion.
rem The generator also refuses to enter reparse points while enumerating
rem (measured: .NET's recursive enumeration walks into junctions and would pull
rem files from outside the directory into the manifest).
rem ============================================================================
echo === 生成发布清单 hash.txt ===
rem Windows PowerShell is a built-in component since Windows 10 1709
rem (System32\WindowsPowerShell\v1.0, protected by WRP). Only stripped
rem environments such as Server Core or WinPE lack it -- and those cannot build
rem a WPF app anyway. Fail loudly instead of dying with a cryptic error.
where powershell >nul 2>&1
if errorlevel 1 (
    echo.
    echo 错误：找不到 Windows PowerShell，无法生成 hash.txt。
    echo 它是 Windows 自带组件；若当前是 Server Core / WinPE 等精简环境，
    echo 请在带桌面的 Windows 10/11 上构建。
    exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%HERE%build-hash.ps1" -Root "%OUT%"
if errorlevel 1 exit /b 1

rem ============================================================================
rem Clear the MSBuild output file lists.
rem Without this: `dotnet publish -o release` records EVERY file it wrote into
rem src\*\obj\*\*.FileListAbsolute.txt, including ~111 entries under release\.
rem The next `dotnet build -c Release` reads those lists, decides those files are
rem stale outputs of a previous build, and DELETES them (measured: it removed
rem ConvenientRightClick.Uninstaller.exe and hash.txt, leaving a 306-file folder
rem that looked like a release but could not be shipped).
rem ============================================================================
echo === 清理 MSBuild 文件清单 ===
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem '%ROOT%src' -Recurse -Filter '*FileListAbsolute.txt' -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue"

echo.
echo 完成：%OUT%
endlocal
