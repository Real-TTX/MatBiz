#!/usr/bin/env bash
# The tests of the CI in parts that run beside each other, each with a PostgreSQL of its own (.github/workflows/build.yml).
#
#   scripts/ci-tests.sh <part> <results folder>     runs one part of the Release build that is already there
#   scripts/ci-tests.sh --filter <part>             prints its filter only
#
# A part names folders of tests/MatBiz.Tests. "rest" is everything no other part names, and the test projects without a database: a new folder
# is tested there without a change here, and no test can be left out or run twice.
set -euo pipefail

declare -A parts=(
  [documents]="Documents Tax Editions"
  [trade]="Purchasing Invoicing Payments Accounting Sales Bank"
  [goods]="Connections Tracking Stock Rental Reports Site Used"
  [services]="Service Subscriptions Projects Production Pricelists Pos Assistant Archive Tasks Companies Personnel"
  [core]="Accounts Client Backup Rules Identity Items Shell Contacts Mail"
)

filter() {
  local out="" name
  if [ "$1" = rest ]; then
    for name in ${parts[*]}; do out+="${out:+&}FullyQualifiedName!~MatBiz.Tests.$name."; done
  else
    [ -n "${parts[$1]:-}" ] || { echo "no part $1: ${!parts[*]} rest" >&2; exit 2; }
    for name in ${parts[$1]}; do out+="${out:+|}FullyQualifiedName~MatBiz.Tests.$name."; done
  fi
  echo "$out"
}

if [ "$1" = --filter ]; then filter "$2"; exit; fi

# the filter finds nothing in a renamed folder: say so instead of testing less
for name in ${parts[*]}; do
  grep -rqE "^namespace MatBiz\.Tests\.$name[.;]" tests/MatBiz.Tests --include=*.cs || { echo "no tests in MatBiz.Tests.$name" >&2; exit 2; }
done

options=(-c Release --no-build --logger GitHubActions --logger trx --results-directory "$2")
if [ "$1" = rest ]; then
  dotnet test tests/MatBiz.Domain.Tests "${options[@]}"
  dotnet test tests/MatBiz.Rendering.Tests "${options[@]}"
fi
filter=$(filter "$1")
dotnet test tests/MatBiz.Tests "${options[@]}" --filter "$filter"
