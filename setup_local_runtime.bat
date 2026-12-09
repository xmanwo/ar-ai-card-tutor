@echo off
setlocal
cd /d "%~dp0"
if not exist "runtime\python\python.exe" (
    echo This helper is for the local offline dependency ZIP.
    echo For a Git clone, use yolo\uno-recognition-2026-11-20\setup_windows.bat instead.
    pause
    exit /b 1
)
"runtime\python\python.exe" -m venv --system-site-packages "yolo\uno-recognition-2026-11-20\.venv"
if errorlevel 1 (
    echo Failed to create the local environment.
    pause
    exit /b 1
)
"runtime\python\python.exe" -c "from pathlib import Path; import yaml; [(p.write_text(yaml.safe_dump(dict(yaml.safe_load(p.read_text(encoding='utf-8')),path=str(p.parent.resolve())),allow_unicode=True,sort_keys=False),encoding='utf-8')) for p in Path('data').rglob('data.yaml')]"
echo Ready. Start run_trained_hand_test.bat, then connect_quest_usb.bat.
echo Keep this extracted folder intact. Run setup again if you move it.
pause
