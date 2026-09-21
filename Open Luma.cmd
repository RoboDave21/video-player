@echo off
if not exist "%~dp0dist\Luma\Luma.exe" (
  echo Build Luma first by running build.ps1 in PowerShell. See README.md.
  pause
  exit /b 1
)
start "" "%~dp0dist\Luma\Luma.exe" %*
