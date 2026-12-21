@echo off
rem Runs App Rack in Docker on http://127.0.0.1:8450 (data in .\data, settings from .env when present).
rem   run.bat          build and run in the foreground (Ctrl+C stops it)
rem   run.bat -d       build and run in the background
rem   run.bat --stop   stop the background container
rem   PORT=8450 and HOST=127.0.0.1 are the defaults (set them in .env).
setlocal
cd /d "%~dp0"

if "%~1"=="--stop" (
    docker compose down
    exit /b %errorlevel%
)

docker compose up --build %*
