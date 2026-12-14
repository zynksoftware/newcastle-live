#!/bin/sh
# Mac/Linux: runs the API (http://localhost:8080) and the screen (http://localhost:5173) together.
# Ctrl+C stops both.
cd "$(dirname "$0")"
command -v dotnet >/dev/null || { echo "Need the .NET SDK (8 or newer):  brew install dotnet"; exit 1; }
command -v npm    >/dev/null || { echo "Need Node.js (18 or newer):  brew install node"; exit 1; }

trap 'trap - INT TERM EXIT; kill 0' INT TERM EXIT
(cd backend && dotnet run --urls http://localhost:8080) &

cd frontend
[ -d node_modules ] || npm install
npm run dev -- --open
