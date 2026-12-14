@echo off
setlocal EnableExtensions

set "PROJECT_FILE=%~dp0CodexBillingDashboard.csproj"
set "PUBLISH_DIR=%~dp0bin\Release\net8.0-windows"
set "EXIT_CODE=1"

if not exist "%PROJECT_FILE%" (
    echo [ERROR] Project file was not found:
    echo "%PROJECT_FILE%"
    goto finish
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] dotnet was not found. Please install the .NET SDK.
    goto finish
)

echo Publishing CodexBillingDashboard for Windows x64...
echo.
dotnet publish "%PROJECT_FILE%" -c Release -r win-x64 --self-contained false -p:AppendRuntimeIdentifierToOutputPath=false -o "%PUBLISH_DIR%" --nologo
set "EXIT_CODE=%ERRORLEVEL%"
if not "%EXIT_CODE%"=="0" (
    echo.
    echo [ERROR] Publish failed with exit code %EXIT_CODE%.
    goto finish
)

echo.
echo [OK] Publish completed.
echo Output: "%PUBLISH_DIR%"
echo The executable and its dependency files must stay together.
echo Requires the .NET 8 Desktop Runtime and WebView2 Runtime.

:finish
echo.
pause
exit /b %EXIT_CODE%
