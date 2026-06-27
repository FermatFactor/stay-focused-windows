@echo off
setlocal

set "POWERSHELL=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"

"%POWERSHELL%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0StayFocusedWindows.ps1"

if errorlevel 1 (
    echo.
    echo Stay Focused Windows could not start.
    echo Copy the error above and send it to Codex.
    pause
)
