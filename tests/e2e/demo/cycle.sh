#!/bin/bash
# A fresh demo stack for the README screenshots (docs/images), run from Git Bash on Windows or any bash:
#   stop the app, drop the throwaway database and the data folder, start, set up, plugin, restart, seed, reporting history.
# Then: node screens.js ../../../docs/images   (or a folder of your choice; names as arguments take only those pictures)
#
# The database is a throwaway PostgreSQL in a container on a docker host (never Docker Desktop on the developer PC), e.g.
#   ssh ve-docker-2 'docker run -d --name matbiz-shots-pg -e POSTGRES_PASSWORD=<pw> -p 15499:5432 postgres:17'
# and afterwards: ssh ve-docker-2 'docker rm -f matbiz-shots-pg'
#
# Environment: MB_PG_SSH (ssh host of the container, default ve-docker-2), MB_PG_CONTAINER (default matbiz-shots-pg), MB_PG_HOST / MB_PG_PORT
# (how the app reaches it), MB_PG_PASSWORD, MB_DATA (data folder of the app, default demo/.state/data), MB_PORT (default 9251).
# The app is the Debug build of src/MatBiz.Web (dotnet build first, and scripts/package-plugin.ps1 for the sample plugin).
set -e
cd "$(dirname "$0")"
here="$(pwd)"
repo="$(cd ../../.. && pwd)"
: "${MB_PG_SSH:=ve-docker-2}" "${MB_PG_CONTAINER:=matbiz-shots-pg}" "${MB_PG_PORT:=15499}" "${MB_PORT:=9251}" "${MB_DATA:=$here/.state/data}"
: "${MB_PG_HOST:?set MB_PG_HOST (address of the docker host)}" "${MB_PG_PASSWORD:?set MB_PG_PASSWORD}"
export MB_BASE="http://localhost:$MB_PORT"
db=matbiz_shots

stop_app() {
  powershell -NoProfile -Command "Get-CimInstance Win32_Process -Filter \"Name='dotnet.exe'\" | Where-Object { \$_.CommandLine -like '*bin/Debug/net10.0/MatBiz.Web.dll*' } | ForEach-Object { Stop-Process -Id \$_.ProcessId -Force; 'stopped ' + \$_.ProcessId }" 2>/dev/null \
    || pkill -f 'bin/Debug/net10.0/MatBiz.Web.dll' || true
}

start_app() {
  mkdir -p "$MB_DATA"
  (
    export ASPNETCORE_ENVIRONMENT=Development MATBIZ_PORT="$MB_PORT" MATBIZ_DATA="$MB_DATA" TZ=Europe/Berlin
    export MATBIZ__Database__Host="$MB_PG_HOST" MATBIZ__Database__Port="$MB_PG_PORT" MATBIZ__Database__Username=postgres
    export MATBIZ__Database__Password="$MB_PG_PASSWORD" MATBIZ__Database__Database="$db"
    cd "$repo/src/MatBiz.Web"
    nohup dotnet bin/Debug/net10.0/MatBiz.Web.dll > "$here/.state/app.log" 2>&1 &
  )
  for _ in $(seq 1 60); do
    c=$(curl -s -o /dev/null -w "%{http_code}" "$MB_BASE/" || true)
    if [[ "$c" == 200 || "$c" == 302 ]]; then echo "up $c"; return 0; fi
    sleep 2
  done
  echo "not up (see .state/app.log)"; return 1
}

mkdir -p .state
stop_app
ssh "$MB_PG_SSH" "docker exec $MB_PG_CONTAINER psql -U postgres -c \"DROP DATABASE IF EXISTS $db WITH (FORCE)\""
rm -rf "$MB_DATA"
start_app
node setup.js
node seed-ui.js
node plugin.js
stop_app; sleep 2
start_app; sleep 3
node seed-api.js
node history.js | ssh "$MB_PG_SSH" "docker exec -i $MB_PG_CONTAINER psql -U postgres -d $db -q"
echo "demo stack ready on $MB_BASE"
