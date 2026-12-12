#!/usr/bin/env bash
# Regenerates docs/openapi.json from the WebApi Swagger endpoint.
# No Neo4j is required: migrations are disabled and the dummy bolt URIs are never dialed.
set -euo pipefail

cd "$(dirname "$0")/.."

PORT=5099
OUT="$(pwd)/docs/openapi.json"

export PATH="$HOME/.dotnet:$PATH"
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS="http://127.0.0.1:$PORT"
export NEO4J__HISTORY__URI=bolt://localhost:7687
export NEO4J__HISTORY__USER=neo4j
export NEO4J__HISTORY__PASSWORD=dummy
export NEO4J__MIGRATIONS__URI=bolt://localhost:7688
export NEO4J__MIGRATIONS__USER=neo4j
export NEO4J__MIGRATIONS__PASSWORD=dummy
export Migrations__RunOnStartup=false
export Cors__DefaultPolicy__OriginsJsonArray='["http://localhost:5173"]'

dotnet build WebApi/WebApi.csproj -v q --nologo

cd artifacts/WebApi/bin/Debug/net9.0
dotnet WebApi.dll > /tmp/webapi-openapi.log 2>&1 &
PID=$!
trap 'kill "$PID" 2>/dev/null || true' EXIT

for _ in $(seq 1 60); do
    if curl -sf -m 1 "http://127.0.0.1:$PORT/swagger/v1/swagger.json" -o "/tmp/openapi.tmp.json"; then
        break
    fi
    sleep 0.5
done

# Servers are derived from the request host; drop them to keep the snapshot host-neutral.
# Swashbuckle 9 emits openapi 3.0.4, but Rider/older Swagger UI viewers only accept
# the hardcoded list 3.0.0..3.0.3 -> downgrade the version string (no 3.0.4-only features used).
python3 - "$OUT" <<'PY'
import json, sys
doc = json.load(open("/tmp/openapi.tmp.json"))
doc.pop("servers", None)
doc["openapi"] = "3.0.3"
with open(sys.argv[1], "w") as f:
    json.dump(doc, f, ensure_ascii=False, indent=2)
    f.write("\n")
print(f"wrote {sys.argv[1]}")
PY
