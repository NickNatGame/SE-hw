#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
docker compose up -d --build
python3 scripts/wait-ready.py
MARKET_INTEGRATION=1 dotnet test VyshMarket.sln -c Release --logger 'trx;LogFileName=integration.trx'
postman collection run postman/VyshMarket.postman_collection.json --bail
