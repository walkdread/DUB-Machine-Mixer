@echo off
rem DubStemMix for Windows: PowerShell fallback for machines without GNU make.
rem Usage: make.cmd [target] [-Configuration Release] [-Runtime win-x64] [-Version 0.3.0] [-Project project.dubstem]
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0make.ps1" %*
exit /b %ERRORLEVEL%
