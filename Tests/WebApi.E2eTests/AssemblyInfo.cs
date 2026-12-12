global using Xunit;

// E2E tests share process-wide configuration (environment variables) and a single Neo4j database.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
