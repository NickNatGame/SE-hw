#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
docker compose up -d --wait orders-db payments-db rabbitmq
dotnet build VyshMarket.sln -c Release -p:EnableProjectDataOnBuild=false
pids=()
cleanup() {
  if ((${#pids[@]})); then
    kill "${pids[@]}" 2>/dev/null || true
    wait "${pids[@]}" 2>/dev/null || true
  fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
for spec in OrdersService:5101 PaymentsService:5102 ApiGateway:5100; do
  project="${spec%:*}"
  port="${spec#*:}"
  (cd "src/$project" && exec dotnet "bin/Release/net8.0/$project.dll" --urls "http://localhost:$port") &
  pids+=("$!")
done
wait -n "${pids[@]}"
