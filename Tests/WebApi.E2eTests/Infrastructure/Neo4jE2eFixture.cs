using DbThings;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Neo4j.Driver;
using Testcontainers.Neo4j;

namespace WebApi.E2eTests.Infrastructure;

/// <summary>
/// E2E infrastructure: starts two Neo4j containers (history and migrations - the application expects a
/// separate database for migration bookkeeping), boots the real <c>WebApi</c> host against them and
/// applies migrations once. Shared by every test class of the <see cref="Neo4jE2eCollection"/>.
/// </summary>
public sealed class Neo4jE2eFixture : IAsyncLifetime
{
    // Must match the image from docker-compose.yaml, so tests run against the same Neo4j version.
    private const string Neo4jImage = "neo4j:2025.07.1";

    // The Neo4j test container runs with NEO4J_AUTH=none, so these values are not verified by the server.
    // The application still requires non-empty credentials in its configuration.
    // For external instances (NEO4J_E2E_HISTORY_URI) the credentials can be overridden.
    private const string DefaultNeo4jUser = "neo4j";
    private const string DefaultNeo4jPassword = "e2e-tests";

    private static string Neo4jUser =>
        Environment.GetEnvironmentVariable("NEO4J_E2E_USER") ?? DefaultNeo4jUser;

    private static string Neo4jPassword =>
        Environment.GetEnvironmentVariable("NEO4J_E2E_PASSWORD") ?? DefaultNeo4jPassword;

    private static readonly string[] EnvironmentVariables =
    [
        "NEO4J__HISTORY__URI",
        "NEO4J__HISTORY__USER",
        "NEO4J__HISTORY__PASSWORD",
        "NEO4J__MIGRATIONS__URI",
        "NEO4J__MIGRATIONS__USER",
        "NEO4J__MIGRATIONS__PASSWORD",
        "Cors__DefaultPolicy__OriginsJsonArray",
        "Migrations__RunOnStartup"
    ];

    private Neo4jContainer? _historyContainer;
    private Neo4jContainer? _migrationsContainer;
    private WebApplicationFactory<Program>? _factory;
    private IDriver? _driver;

    /// <summary>HTTP client wired to the in-process <c>WebApi</c> host.</summary>
    public HttpClient Client { get; private set; } = null!;

    /// <summary>Driver connected to the history database, for direct assertions and cleanup.</summary>
    public IDriver Driver => _driver ?? throw new InvalidOperationException("The fixture is not initialized.");

    public async Task InitializeAsync()
    {
        var (historyUri, migrationsUri) = await StartDatabasesAsync();
        SetEnvironment(historyUri, migrationsUri);

        _driver = GraphDatabase.Driver(historyUri, AuthTokens.Basic(Neo4jUser, Neo4jPassword));

        // The configuration is read from environment variables by WebApplication.CreateBuilder
        // during the first access to the factory, so they must be set before the factory is used.
        _factory = new WebApplicationFactory<Program>();
        Client = _factory.CreateClient();

        await MigrateAsync();
        await ResetAsync();
    }

    /// <summary>Removes every node and relation from the history database (migration bookkeeping lives elsewhere).</summary>
    public async Task ResetAsync()
    {
        await using var session = Driver.AsyncSession();
        await session.RunAsync("MATCH (n) DETACH DELETE n").ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();

        if (_driver is not null)
        {
            await _driver.DisposeAsync();
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_historyContainer is not null)
        {
            await _historyContainer.DisposeAsync();
        }

        if (_migrationsContainer is not null)
        {
            await _migrationsContainer.DisposeAsync();
        }

        ClearEnvironment();
    }

    private async Task MigrateAsync()
    {
        using var scope = _factory!.Services.CreateScope();
        var migrations = scope.ServiceProvider.GetRequiredService<MigrationsService>();
        await migrations.Migrate();
    }

    private async Task<(string HistoryUri, string MigrationsUri)> StartDatabasesAsync()
    {
        // Escape hatch for local debugging / CI without Docker: point the tests at already running
        // instances (they must be empty, the fixture deletes every node).
        var externalHistoryUri = Environment.GetEnvironmentVariable("NEO4J_E2E_HISTORY_URI");
        if (!string.IsNullOrWhiteSpace(externalHistoryUri))
        {
            var externalMigrationsUri = Environment.GetEnvironmentVariable("NEO4J_E2E_MIGRATIONS_URI");
            return (externalHistoryUri, string.IsNullOrWhiteSpace(externalMigrationsUri) ? externalHistoryUri : externalMigrationsUri);
        }

        _historyContainer = new Neo4jBuilder(Neo4jImage).Build();
        _migrationsContainer = new Neo4jBuilder(Neo4jImage).Build();
        await Task.WhenAll(_historyContainer.StartAsync(), _migrationsContainer.StartAsync());

        return (BoltUri(_historyContainer), BoltUri(_migrationsContainer));
    }

    private static string BoltUri(Neo4jContainer container) =>
        $"bolt://{container.Hostname}:{container.GetMappedPublicPort(Neo4jBuilder.Neo4jBoltPort)}";

    // WebApplicationFactory does not run Program.cs migrations here because Migrations__RunOnStartup=false;
    // the fixture applies them explicitly (see MigrateAsync).
    private static void SetEnvironment(string historyUri, string migrationsUri)
    {
        Environment.SetEnvironmentVariable("NEO4J__HISTORY__URI", historyUri);
        Environment.SetEnvironmentVariable("NEO4J__HISTORY__USER", Neo4jUser);
        Environment.SetEnvironmentVariable("NEO4J__HISTORY__PASSWORD", Neo4jPassword);
        Environment.SetEnvironmentVariable("NEO4J__MIGRATIONS__URI", migrationsUri);
        Environment.SetEnvironmentVariable("NEO4J__MIGRATIONS__USER", Neo4jUser);
        Environment.SetEnvironmentVariable("NEO4J__MIGRATIONS__PASSWORD", Neo4jPassword);
        Environment.SetEnvironmentVariable("Cors__DefaultPolicy__OriginsJsonArray", """["http://localhost"]""");
        Environment.SetEnvironmentVariable("Migrations__RunOnStartup", "false");
    }

    private static void ClearEnvironment()
    {
        foreach (var name in EnvironmentVariables)
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}
