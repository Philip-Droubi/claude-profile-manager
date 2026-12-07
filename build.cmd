@echo off
rem Profile Manager for Claude - builds the app. See build.ps1 for the switches (-Rebuild, -Major).
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
