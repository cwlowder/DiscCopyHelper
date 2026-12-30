@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\install.ps1"
if errorlevel 1 (
  echo.
  echo DCH-900: The installer did not finish. Take a photo of this window and send it to the person who helps you.
  pause
)
