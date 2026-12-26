@echo off
title Install DotMod for Cold Waters
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0dotmod.ps1" -Action install
pause
