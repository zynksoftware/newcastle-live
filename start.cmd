@echo off
rem Windows: runs the API (http://localhost:8080) in its own window and the screen
rem (http://localhost:5173) in this one. Close both windows to stop.
cd /d "%~dp0"
where dotnet >nul 2>&1 || (echo Need the .NET SDK 8 or newer:  winget install Microsoft.DotNet.SDK.8 & pause & exit /b 1)
where npm >nul 2>&1 || (echo Need Node.js 18 or newer:  winget install OpenJS.NodeJS.LTS & pause & exit /b 1)

start "Newcastle Live API" cmd /k "cd backend && dotnet run --urls http://localhost:8080"

cd frontend
if not exist node_modules call npm install
npm run dev -- --open
