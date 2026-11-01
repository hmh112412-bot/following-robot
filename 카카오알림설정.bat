@echo off
chcp 65001 >nul
cd /d "%~dp0"
"..\object_tracking\.venv\Scripts\python.exe" guardian_setup.py
echo.
pause
