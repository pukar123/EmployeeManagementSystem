@echo off
setlocal
cd /d "%~dp0"

echo ============================================
echo  EMS - Start Docker stack (local use only)
echo ============================================
echo  Starts: SQL Server (EMSDevDB + UserManagementDb),
echo          MongoDB, ems-api, ems-web
echo  Mongo Express only with: docker compose --profile tools up -d
echo ============================================
echo.

if not exist ".env" (
  echo ERROR: .env not found.
  echo   1. copy docker-compose.env.example .env
  echo   2. Open .env and fill in every required value (the file says how).
  echo   3. Run this file again.
  exit /b 1
)

findstr /c:"change-me" ".env" >nul
if not errorlevel 1 (
  echo ERROR: .env still has change-me placeholder values. Replace them first.
  exit /b 1
)

docker compose up -d --build --wait
if errorlevel 1 (
  echo.
  echo ERROR: the stack did not start. Is Docker Desktop running?
  echo   A missing .env value is named above. For the API, run: docker compose logs ems-api
  echo   and look for the line "EMS.API refused to start".
  exit /b 1
)

echo.
echo Done. Every service is healthy.
echo   Web app:     http://127.0.0.1:3000  (sign in with SEED_ADMIN_EMAIL / SEED_ADMIN_PASSWORD from .env)
echo   EMS.API:     http://127.0.0.1:5246  (health: /health)
echo   SQL Server:  127.0.0.1,1433  (user sa, password SQL_SA_PASSWORD from .env)
echo   MongoDB:     127.0.0.1:27017 (user admin, password MONGO_ROOT_PASSWORD from .env)
echo   Mongo UI:    only with "docker compose --profile tools up -d", then http://127.0.0.1:8081
echo.
pause
