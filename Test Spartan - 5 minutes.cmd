@echo off
setlocal
set "SPARTAN_SECONDS=300"
set "localBuild=%~dp0bin\Debug\net9.0-windows\win-x64"
set "testBuild=%~dp0out\Spartan-Test"
set "app=%localBuild%\Spartan.exe"
if not exist "%localBuild%\Spartan.dll" set "app=%testBuild%\Spartan.exe"
if not exist "%app%" set "app=%testBuild%\Spartan.exe"
if exist "%testBuild%\Spartan.exe" if exist "%testBuild%\Spartan.dll" if exist "%localBuild%\Spartan.dll" (
    rem Compare the app assemblies because the .NET launcher can have an older timestamp.
    powershell.exe -NoProfile -NonInteractive -Command "if ([IO.File]::GetLastWriteTimeUtc($env:testBuild+'\Spartan.dll') -gt [IO.File]::GetLastWriteTimeUtc($env:localBuild+'\Spartan.dll')) {exit 42}"
    if errorlevel 42 if not errorlevel 43 set "app=%testBuild%\Spartan.exe"
)
if /i "%~1"=="--show-build" (
    echo "%app%"
    exit /b 0
)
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
if /i "%~1"=="--chatgpt-setup" (
    start "" "%app%" --chatgpt-setup
) else (
    start "" "%app%"
)
endlocal
