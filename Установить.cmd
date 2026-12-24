@echo off
chcp 65001 >nul
rem Установка MdViewer на этот компьютер (права администратора не нужны).
rem 1) Снимаем с файлов пометку «скачано из интернета», чтобы Windows их не блокировала.
rem 2) Регистрируем программу для .md и показываем диагностику.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File"
"%~dp0MdViewer.exe" /register /quiet
start "" "%~dp0MdViewer.exe" /check
