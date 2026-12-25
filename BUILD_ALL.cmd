@echo off
cd /d "%~dp0"
rem remove server files that were copied into the launcher folder by mistake
del /q "launcher\Pg.cs" "launcher\LocalFUT16.csproj" 2>nul
echo Building server...
dotnet publish LocalFUT16.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out
if errorlevel 1 (echo SERVER BUILD FAILED & pause & exit /b 1)
echo Building launcher...
dotnet publish launcher\Impulsum16.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableWindowsTargeting=true -o launcher\dist
if errorlevel 1 (echo LAUNCHER BUILD FAILED & pause & exit /b 1)
echo.
echo Server:   out\LocalFUT16.exe
echo Launcher: launcher\dist\Impulsum16.exe
pause
