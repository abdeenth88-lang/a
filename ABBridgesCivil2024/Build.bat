@echo off
rem AB Bridges for Civil 3D 2024 - build and install (close Civil 3D first). The result is written to build_log.txt
cd /d "%~dp0"
dotnet build -c Release > build_log.txt 2>&1
echo EXIT CODE %ERRORLEVEL% >> build_log.txt
type build_log.txt | findstr /i /c:"error" /c:"EXIT CODE" /c:"installed"
pause
