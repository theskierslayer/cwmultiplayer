@echo off
title Install DotMod for Cold Waters
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0dotmod.ps1" -Action install
pause
