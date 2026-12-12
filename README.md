# HistoryGraphBackend

> **License:** proprietary / source-available — see [LICENSE](LICENSE). Not open source.

https://github.com/users/Lavshyak/projects/6/views/1

frontend: https://github.com/Lavshyak/history-graph-frontend

## API documentation

Both documents are generated from the same controllers and XML comments
(`<GenerateDocumentationFile>` in `WebApi/WebApi.csproj`):

- OpenAPI JSON for client generators: `/openapi/v1.json` (Development only, `MapOpenApi`)
- Swagger UI and JSON: `/swagger`, `/swagger/v1/swagger.json` (Development only, Swashbuckle)
- Committed snapshot: [`docs/openapi.json`](docs/openapi.json)

Operation ids are stable (`Search`, `GetAll`, `AddNodesAndEdges`), and request bodies advertise only
`application/json`. `GET /History/Search` accepts repeated `Keywords=` parameters;
`Keywords[]=` is **not** supported.

Regenerate the snapshot (Neo4j is not needed):

```bash
./docs/generate-openapi.sh
```

CI regenerates it and fails when the committed snapshot is stale (`.github/workflows/openapi.yml`).

## E2E tests

`Tests/WebApi.E2eTests` contains end-to-end tests. They start disposable Neo4j instances with
Testcontainers, boot the real WebApi in-process (`WebApplicationFactory<Program>`) and call the HTTP endpoints.

Requirements: Docker (the tests pull `neo4j:2025.07.1`, the same image as `docker-compose.yaml`).

```bash
dotnet test Tests/WebApi.E2eTests/WebApi.E2eTests.csproj
```

Two containers are started (history + migrations, the app expects separate databases), migrations are applied
once and all graph data is deleted before every test.

For debugging, the suite can run against already running Neo4j instances instead of Docker. **The history
database is wiped**, so use dedicated instances:

```bash
NEO4J_E2E_HISTORY_URI=bolt://localhost:7687 \
NEO4J_E2E_MIGRATIONS_URI=bolt://localhost:7688 \
dotnet test Tests/WebApi.E2eTests/WebApi.E2eTests.csproj
```

Credentials for external instances: `NEO4J_E2E_USER` / `NEO4J_E2E_PASSWORD`.

