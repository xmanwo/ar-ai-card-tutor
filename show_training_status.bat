@echo off
chcp 65001 >nul
cd /d "%~dp0"
title UNO Training Status
"%~dp0yolo\uno-recognition-2026-11-20\.venv\Scripts\python.exe" "%~dp0tools\training_console.py" watch
pause
