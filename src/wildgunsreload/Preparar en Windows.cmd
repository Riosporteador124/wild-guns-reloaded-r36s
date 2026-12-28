@echo off
setlocal
cd /d "%~dp0" || exit /b 1
set "PYTHONUTF8=1"
"tools\windows\python\python.exe" -X utf8 -B tools\preparar.py .
set "RESULT=%ERRORLEVEL%"
if "%RESULT%"=="0" (echo Datos listos para Ports.) else (echo Revisa el error y los datos de gamedata.)
pause
exit /b %RESULT%
