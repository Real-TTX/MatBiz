#!/usr/bin/env bash
# A throwaway PostgreSQL for the tests on another machine, never Docker Desktop on the development PC.
#
#   MATBIZ_TEST_SSH=<ssh host> MATBIZ_TEST_PORT=<port> scripts/test-db.sh up|env|down
#
#   up    starts postgres:17 there (data in tmpfs, a random password), unless it runs already; waits until it answers
#   env   prints MATBIZ_TEST_DB=Host=...;Port=...;Username=postgres;Password=...  (export "$(scripts/test-db.sh env)")
#   down  removes the container and with it every database in it
#
# MATBIZ_TEST_SSH   the machine with Docker, as ssh knows it (a name from ~/.ssh/config, user@host ...); required
# MATBIZ_TEST_PORT  the port PostgreSQL gets there; default 15432
# MATBIZ_TEST_HOST  the address the tests connect to; default the host name ssh resolves MATBIZ_TEST_SSH to
# MATBIZ_TEST_NAME  the name of the container; default matbiz-test-pg (several runs and agents share it: each takes its own database)
#
# Nothing about the machine, its address or the password is kept in the repository: the password lives in the container only.
set -euo pipefail

ssh_target="${MATBIZ_TEST_SSH:-}"
port="${MATBIZ_TEST_PORT:-15432}"
name="${MATBIZ_TEST_NAME:-matbiz-test-pg}"

if [ -z "$ssh_target" ]; then
  echo "MATBIZ_TEST_SSH is not set: the machine (as ssh knows it) that runs the throwaway PostgreSQL." >&2
  exit 2
fi

remote() { ssh -T -o BatchMode=yes "$ssh_target" "$@"; }

password() {
  remote "docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' $name" | sed -n 's/^POSTGRES_PASSWORD=//p'
}

host() {
  if [ -n "${MATBIZ_TEST_HOST:-}" ]; then
    echo "$MATBIZ_TEST_HOST"
  else
    ssh -G "$ssh_target" 2> /dev/null | awk '/^hostname / { print $2; exit }'
  fi
}

case "${1:-}" in
  up)
    if [ "$(remote "docker ps -q -f name=^${name}\$")" != "" ]; then
      echo "$name runs already on $ssh_target." >&2
    else
      secret="$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n')"
      remote "docker run -d --rm --name $name -p $port:5432 --tmpfs /var/lib/postgresql/data:rw -e POSTGRES_PASSWORD=$secret postgres:17" > /dev/null
      echo "$name started on $ssh_target, port $port." >&2
    fi
    for _ in $(seq 1 60); do
      if remote "docker exec $name pg_isready -h 127.0.0.1 -U postgres -q" 2> /dev/null; then
        echo "$name answers." >&2
        exit 0
      fi
      sleep 1
    done
    echo "$name did not answer within a minute." >&2
    exit 1
    ;;
  env)
    secret="$(password 2> /dev/null || true)"
    if [ -z "$secret" ]; then
      echo "$name does not run on $ssh_target: scripts/test-db.sh up" >&2
      exit 1
    fi
    actual_port="$(remote "docker port $name 5432/tcp" | head -n 1 | sed 's/.*://')"
    echo "MATBIZ_TEST_DB=Host=$(host);Port=${actual_port:-$port};Username=postgres;Password=$secret"
    ;;
  down)
    remote "docker rm -f $name" > /dev/null 2>&1 || true
    echo "$name removed from $ssh_target." >&2
    ;;
  *)
    echo "usage: scripts/test-db.sh up|env|down   (MATBIZ_TEST_SSH, MATBIZ_TEST_PORT)" >&2
    exit 2
    ;;
esac
