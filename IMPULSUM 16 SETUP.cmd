@echo off
setlocal
title IMPULSUM 16 - build launcher
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo .NET 8 SDK missing, installing... & winget install -e --id Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements)
echo Building Impulsum16.exe (single file, server inside)...
if exist build rmdir /s /q build
if exist dist rmdir /s /q dist
dotnet publish Impulsum16.csproj -c Release -r win-x64 --self-contained true -o build
if errorlevel 1 (echo BUILD FAILED & pause & exit /b 1)
mkdir dist
copy /y build\Impulsum16.exe dist\ >nul
rmdir /s /q build
echo.
echo Done: %~dp0dist\Impulsum16.exe  (share only this one file)
pause
