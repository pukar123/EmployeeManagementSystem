@echo off
setlocal
cd /d "%~dp0"

echo Stopping EMS Docker stack (containers removed; data volumes kept)...
echo   Note: "docker compose down -v" would DELETE the volumes (databases and uploaded files).
docker compose --profile tools down
if errorlevel 1 (
  echo ERROR: docker compose down failed.
  exit /b 1
)

echo Done.
pause
