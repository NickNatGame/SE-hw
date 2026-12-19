#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
docker compose up -d --build
bash scripts/wait-ready.sh
MARKET_INTEGRATION=1 dotnet test VyshMarket.sln -c Release -p:EnableProjectDataOnBuild=false --logger 'trx;LogFileName=integration.trx'
postman collection run postman/VyshMarket.postman_collection.json --bail
