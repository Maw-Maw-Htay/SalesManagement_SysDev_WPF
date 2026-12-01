@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Start-TeamTest.ps1" %*
if errorlevel 1 pause
