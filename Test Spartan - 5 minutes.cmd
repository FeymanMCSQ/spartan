@echo off
setlocal
set "SPARTAN_SECONDS=300"
set "app=%~dp0bin\Debug\net9.0-windows\win-x64\Spartan.exe"
if exist "%~dp0out\Spartan-Test\Spartan.exe" set "app=%~dp0out\Spartan-Test\Spartan.exe"
if not exist "%app%" (
    echo Debug build missing. Build Spartan in Debug mode first.
    pause
    exit /b 1
)
if exist "%LOCALAPPDATA%\Spartan-Dev\session.json" (
    echo A previous test session file exists. This launcher cannot shorten a running session.
    pause
    exit /b 1
)
start "" "%app%"
endlocal
