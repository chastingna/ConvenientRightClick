@echo off
chcp 65001 >nul
rem One-key build: compile the whole solution.
rem Usage: build.bat [Debug^|Release] [publish]
setlocal

set CONFIG=%1
if "%CONFIG%"=="" set CONFIG=Debug

set ROOT=%~dp0
set SLN=%ROOT%ConvenientRightClick.sln

echo === 构建 ConvenientRightClick (%CONFIG%) ===
dotnet build "%SLN%" -c %CONFIG% -v minimal
if errorlevel 1 (
    echo 构建失败。
    exit /b 1
)

if /i "%2"=="publish" (
    echo === 发布自包含版本到 release ===
    call "%ROOT%build-publish.bat" %CONFIG%
    if errorlevel 1 exit /b 1
)

echo 构建完成。
endlocal
