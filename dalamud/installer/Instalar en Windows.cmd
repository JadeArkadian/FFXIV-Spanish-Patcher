@echo off
if not exist "%~dp0files\install.ps1" (
  echo Extrae primero el ZIP completo en una carpeta y vuelve a abrir este archivo.
  pause
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\install.ps1"
