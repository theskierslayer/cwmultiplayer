@echo off
title Go back to plain Cold Waters
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0dotmod.ps1" -Action remove
pause
