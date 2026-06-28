@echo off
REM Double-click to launch Roomba Control (opens http://localhost:5180)
powershell -ExecutionPolicy Bypass -NoProfile -File "%~dp0Start-RoombaControl.ps1"
pause
