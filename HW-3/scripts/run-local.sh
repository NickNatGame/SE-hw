#!/usr/bin/env bash
set -euo pipefail

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."
dotnet build VyshBuild.sln --configuration Release --nologo

process_ids=()
cleanup() {
    trap - EXIT INT TERM
    for process_id in "${process_ids[@]}"; do
        kill "$process_id" 2>/dev/null || true
    done
    for process_id in "${process_ids[@]}"; do
        wait "$process_id" 2>/dev/null || true
    done
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

start_service() {
    local project_name="$1"
    local service_port="$2"
    dotnet "src/$project_name/bin/Release/net8.0/$project_name.dll" \
        --contentRoot "$PWD/src/$project_name" \
        --urls "http://localhost:$service_port" &
    process_ids+=("$!")
}

start_service FileStoringService 5001
start_service FileAnalysisService 5002
start_service ApiGateway 5000

printf '\nПосле запуска сервисов откройте http://localhost:5000\nДля остановки нажмите Ctrl+C.\n\n'
wait -n
