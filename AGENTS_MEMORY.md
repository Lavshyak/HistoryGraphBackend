# AGENTS_MEMORY

## Project map
- `DbThings` — neo4j access: `EventsRepository`, `MigrationsService`, pure entities.
- `WebApi` — controllers + DTOs. `SeedNeo4jDb` — seed from `events.json` + migrations.
- `Shared` — `ServiceKeys` for keyed DI.
- Neo4j version in `docker-compose.yaml`: 2025.07.1 (APOC enabled).
- History DB default `IAsyncSession`; migrations DB keyed `ServiceKeys.Neo4jMigrationsSession`.

## Migrations convention
- Add migration in `MigrationsService.Migrate()`: `TryApplyMigrationToHistory("<next id>", "<description>", async transaction => ...)`.
- Applied ids tracked by `MIGRATION` nodes in migrations DB. Already used: `1`, `2`, `3`, `seed`.
- DDL runs inside explicit transaction (`transaction.RunAsync("CREATE INDEX ...")`) — existing pattern, works.

## Keyword search (events)
- Node: `HISTORY_EVENT`, property `keywords` = list<string>.
- Migration `3`: full-text Lucene index `history_event_keywords_ft` on `e.keywords`, analyzer `russian` (lowercase + stemming, e.g. «войны» → «войн»).
- Repo: `EventsRepository.SearchByKeywords(string[] keywords, bool matchAll = true, int limit = 50)`.
- Query built as Lucene: `matchAll` → `+term` (AND), else plain terms (OR). Empty/whitespace terms skipped.
- Input escaped via `EscapeLuceneTerm` (Lucene reserved chars). Do not drop escaping: raw `+ - * ? : " ( )` breaks query.
- Query: `CALL db.index.fulltext.queryNodes($indexName, $query, {limit: $limit}) YIELD node, score RETURN node, score ORDER BY score DESC`. Index name passed as parameter — allowed.
- API: `GET /History/Search?Keywords=война&Keywords=россия&MatchAll=true&Limit=50` → `DtoPureHistoryEvent[]`.
- Gotcha: full-text tokenizes each array element; tag `XIX век` matches terms `xix` + `век`. Phrase only with quotes (not used).
- Gotcha: empty query to `queryNodes` throws — repo returns `[]` early.
- Range-index alternative (exact tags) not implemented: `CREATE INDEX ... ON (e.keywords)` indexes each array element; `toLower()` in WHERE kills index usage.

## AddNodesAndEdges id mapping
- `POST /History/AddNodesAndEdges` body = `WebApi.Dtos.DtoAddNodesAndEdgesInput` (`Events`, `Relations`), response = `DtoAddNodesAndEdgesResult` = maps clientId -> serverId.
- New events/relations get `Guid.CreateVersion7()`. Id present in Neo4j -> kept as is, entity NOT updated, absent from map. `Guid.Empty` -> created, not mapped (no key).
- Relation `fromId`/`toId` translated through event map; ids not in map pass through (existing server nodes). Order-independent within one request.
- Duplicate non-empty ids in request -> `400 Bad Request` (checked in controller across events + all relation groups).
- Flow: controller DTO -> pure -> repo `AddNodesAndEdges(events, rels, tx)` -> `EnsureEventIds`/`MapRelationEndpoints`/`EnsureRelationIds` -> `AddEvents` + `AddRelations` -> `IdMappings`.
- Existence checks: `MATCH (e:HISTORY_EVENT {id: id})` and `MATCH ()-[r]->() WHERE r.id = id`; relationship id has no index -> full rel scan.
- `DtoRelation` is one type for all 5 relation groups; `DtoRelationsToAdd` arrays are nullable, missing/null = empty.
- Breaking: request JSON keys are now `events` / `relations` (was `pureHistoryEvents` / `relationsToAdd`), response is no longer empty.
- OpenAPI snapshot regenerated.

## OpenAPI / Swagger docs
- `WebApi/WebApi.csproj`: `GenerateDocumentationFile=true`, `NoWarn=1591`. XML comments feed Swashbuckle.
- `Program.cs` SwaggerGen: `IncludeXmlComments(WebApi.xml)`, title `HistoryGraph API`, tag = controller.
- Swashbuckle 9 maps positional record `<param>` docs to schema property descriptions. Keep them.
- `<list>` in `<remarks>` is NOT converted to markdown — renders raw tags. Use `<para>- item</para>` lines instead.
- Swagger UI + `/swagger/v1/swagger.json` only when `ASPNETCORE_ENVIRONMENT=Development`. `AddOpenApi()` also registered -> `/openapi/v1.json` (no UI).
- Committed snapshot `docs/openapi.json`; regenerate with `./docs/generate-openapi.sh` (build + run + curl + strip `servers`).
- Gotcha: Swashbuckle 9 writes `openapi: 3.0.4`; JetBrains Rider / older Swagger UI viewers reject it ("does not specify a valid version field") — they only allow 3.0.0..3.0.3. Script downgrades snapshot version string to `3.0.3`. Live `/swagger/v1/swagger.json` still 3.0.4; view via browser Swagger UI, not Rider preview.
- Offline generation needs dummy `NEO4J__*` env + `Migrations__RunOnStartup=false`. New config gate in `Program.cs`, default `true` -> production behavior unchanged.
- `servers` built from `X-Forwarded-Proto`/Host/`X-Forwarded-Prefix` -> host-specific; script removes them from snapshot.
- Swashbuckle CLI would start the real app (migrations) -> not used.

## Container / host environment
- Container `webtop-hgf-ai`, ip 172.30.10.3/24, WSL2 kernel. No default route -> internet only via squid `172.30.10.2:3128` (HTTP(S)_PROXY env set; no_proxy includes 172.30.10.0/24). Direct `curl` without proxy fails.
- Host filesystem is 9p/drvfs share of Windows `C:\`; only mounted subdirs visible: `/mnt/hgb`=`C:\CodeProjects\Startup\HistoryGraph\HistoryGraphBackend`, `/config`=webtop config, `/mnt/shared`=webtop shared. Arbitrary Windows paths NOT reachable.
- Gateway 172.30.10.1 = host side of bridge; open TCP only 111 (rpcbind) + 34059 (rpc.statd). No docker API, no docker.sock in container (`dockerd` binary exists, START_DOCKER=true, but useless without host socket).
- Capabilities minimal (`capsh --print`): no cap_sys_admin/net_admin -> no mount, no routes, no nsenter.

## E2E tests (`Tests/WebApi.E2eTests`)
- Stack: xUnit 2.9.3 + `Microsoft.AspNetCore.Mvc.Testing` + `Testcontainers.Neo4j` 4.17.0. Project in solution as `WebApi.E2eTests`.
- `WebApi/Program.cs` ends with `public partial class Program;` — required by `WebApplicationFactory<Program>`.
- Fixture `Neo4jE2eFixture` starts TWO containers (`neo4j:2025.07.1`, `NEO4J_AUTH=none`): history + migrations. One container per DB because history and migrations must be separate DBs and Community has only one user DB; sharing one container pollutes `GET /History/GetAll` with `MIGRATION` nodes (it does `MATCH (n)` with no label filter).
- Config passed via process env vars BEFORE factory touch: `WebApplication.CreateBuilder` reads `NEO4J__*`, `Cors__DefaultPolicy__OriginsJsonArray`, `Migrations__RunOnStartup=false` early; `ConfigureAppConfiguration`/`UseSetting` on the factory are too late.
- Fixture applies `MigrationsService.Migrate()` explicitly (startup migrations disabled), then deletes all nodes (`MATCH (n) DETACH DELETE n`) before every test.
- External mode: `NEO4J_E2E_HISTORY_URI` (+ optional `NEO4J_E2E_MIGRATIONS_URI`, `NEO4J_E2E_USER`, `NEO4J_E2E_PASSWORD`) skips Testcontainers. Wipes the given history DB — use dedicated instances.
- Test parallelization disabled at assembly level (`AssemblyInfo.cs`) because env vars + DB are shared.
- 15 tests: SearchTests, GetAllTests, AddNodesAndEdgesTests. Run: `NEO4J_E2E_*=... dotnet test Tests/WebApi.E2eTests/WebApi.E2eTests.csproj` (Docker needed otherwise).
- Gotcha: this container has no Docker daemon, so Testcontainers path not executable here. Verified instead with locally extracted Neo4j 2025.07.1 + Temurin JRE 21 in `/tmp/opencode` (env override): all 15 pass.

## Migrations gotchas (found by e2e tests, now fixed)
- `MigrationsService.BeginMigration` Cypher must use colons in map literal: `{id: $id, description: $description, finished: false, wts: $wts}`. `=` is a syntax error.
- `BeginMigration` MUST pass the same `wts` it returns to the query (`wts = $wts`), otherwise `FinishMigration` matches nothing.
- `TryApplyMigrationToMigrations` must run bookkeeping (`BeginMigration`) OUTSIDE the migration transaction: Neo4j rejects schema DDL after a write in the same transaction (`Tried to execute Schema modification after executing Write query`). Current code: Begin (session/implicit tx) -> DDL transaction -> Finish (session). Same-session `RunAsync` while a tx is open throws `TransactionNestingException`.
- `TryApplyMigrationToHistory` is fine: bookkeeping on migrations session, DDL on history transaction (different sessions/DBs).
- Constraint/index creation in migrations 2/3 already uses `IF NOT EXISTS` for the constraint but NOT for the `rel_range_index_*` indexes -> if migration bookkeeping is lost but history indexes remain, `Migrate()` fails with "An equivalent index already exists".

## Search API contract
- `GET /History/Search` without `Keywords` returns `200 []` (documented). `SearchParams.Keywords` is `string[]?`; non-nullable made `[ApiController]` return `400` on a missing query parameter.
- `EventsRepository.SearchByKeywords(string[]? keywords, ...)` accepts null and returns `[]`.

## Useful commands
- .NET SDK 9.0.321 installed user-local at `$HOME/.dotnet` (HOME=/config). PATH added to `~/.bashrc`: `export PATH="$HOME/.dotnet:$PATH"`. New shells get it; for current shell export manually.
- Build: `cd /mnt/hgb && dotnet build HistoryGraphBackend.sln -v q --nologo`.
- Gotcha: `artifacts/` (in `Directory.Build.props`) was root-owned → build failed `Access to the path '/mnt/hgb/artifacts/...' is denied`. Fixed with `sudo chown -R "$(id -u):$(id -g)" /mnt/hgb/artifacts`. sudo is passwordless here.
- Neo4j UI history: localhost:7474, migrations: localhost:7475. Bolt 7687 / 7688.
