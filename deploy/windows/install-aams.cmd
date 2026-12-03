@echo off
REM ============================================================
REM  AAMS one-click installer launcher.
REM  Double-click this file (or right-click > Run as administrator).
REM  It re-launches itself elevated, then runs install-aams.ps1.
REM ============================================================
net session >nul 2>&1
if %errorlevel% neq 0 (
  echo Requesting administrator rights...
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-aams.ps1" %*
echo.
pause
