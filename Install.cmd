@echo off
chcp 65001 >nul
rem Install MdViewer on this PC (no admin rights needed).
rem 1) Remove the "downloaded from internet" mark so Windows does not block the files.
rem 2) Register the program for .md and show diagnostics.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File"
"%~dp0MdViewer.exe" /register /quiet
start "" "%~dp0MdViewer.exe" /check
