#!/usr/bin/env bash
set -euo pipefail

base_url="${MARKET_URL:-http://localhost:5100}"
base_url="${base_url%/}"
deadline=$((SECONDS + 600))

for service in orders payments; do
    status=000

    while [ "$SECONDS" -lt "$deadline" ]; do
        status=$(curl -s -L -o /dev/null -w '%{http_code}' --max-time 3 \
            "$base_url/$service/health/ready") || status=000

        if [ "$status" = 200 ]; then
            break
        fi

        sleep 1
    done

    if [ "$status" != 200 ]; then
        echo "Service did not become ready: $service" >&2
        exit 1
    fi
done

echo "Gateway, Orders and Payments are ready."
