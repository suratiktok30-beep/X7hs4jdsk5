@echo off
setlocal
title IMPULSUM 16 - build launcher
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo .NET 8 SDK missing, installing... & winget install -e --id Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements)
echo Building Impulsum16.exe (single file)...
dotnet publish Impulsum16.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableWindowsTargeting=true -o dist
if errorlevel 1 (echo BUILD FAILED & pause & exit /b 1)
echo.
echo Done: %~dp0dist\Impulsum16.exe  (put it in your FIFA 16 folder or anywhere; it asks for fifa16.exe once)
pause
