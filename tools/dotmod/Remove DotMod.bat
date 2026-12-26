@echo off
title Go back to plain Cold Waters
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0dotmod.ps1" -Action remove
pause
