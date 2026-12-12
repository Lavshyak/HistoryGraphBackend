namespace WebApi.E2eTests.Infrastructure;

/// <summary>
/// Single collection for all e2e tests: they share one Neo4j container plus one <c>WebApi</c> host and
/// therefore must not run in parallel (the database is reset before every test).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Neo4jE2eCollection : ICollectionFixture<Neo4jE2eFixture>
{
    public const string Name = "neo4j-e2e";
}
