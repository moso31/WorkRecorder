@echo off
setlocal EnableExtensions

cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERROR] dotnet SDK not found. Please install .NET 9.0 SDK ^(or newer^).
    exit /b 1
)

set "ACTION=%~1"
if "%ACTION%"=="" set "ACTION=all"

set "CONFIG=Release"
set "RID=win-x64"
set "OUT_DIR=%~dp0publish"

if /I "%ACTION%"=="build" goto :do_build
if /I "%ACTION%"=="test" goto :do_test
if /I "%ACTION%"=="publish" goto :do_publish
if /I "%ACTION%"=="publish-standalone" goto :do_publish_standalone
if /I "%ACTION%"=="all" goto :do_all

echo Usage: build.cmd [all ^| build ^| test ^| publish ^| publish-standalone]
exit /b 1

:do_all
call :step_build || exit /b 1
call :step_test || exit /b 1
call :step_publish false || exit /b 1
echo.
echo [OK] Build, test, and publish succeeded: %OUT_DIR%\WorkflowRecorder.exe
exit /b 0

:do_build
call :step_build || exit /b 1
exit /b 0

:do_test
call :step_build || exit /b 1
call :step_test || exit /b 1
exit /b 0

:do_publish
call :step_publish false || exit /b 1
exit /b 0

:do_publish_standalone
call :step_publish true || exit /b 1
exit /b 0

:step_build
echo === [1/3] Build ^(%CONFIG%^) ===
dotnet build WorkflowRecorder.sln -c %CONFIG% --nologo
exit /b %errorlevel%

:step_test
echo === [2/3] Run Tests ===
dotnet run --project WorkflowRecorder.Tests\WorkflowRecorder.Tests.csproj -c %CONFIG% --no-build
exit /b %errorlevel%

:step_publish
set "SELF_CONTAINED=%~1"
echo === [3/3] Publish ^(%CONFIG%, %RID%, SelfContained=%SELF_CONTAINED%^) ===
dotnet publish WorkflowRecorder\WorkflowRecorder.csproj -c %CONFIG% -r %RID% --self-contained %SELF_CONTAINED% -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "%OUT_DIR%" --nologo
exit /b %errorlevel%
