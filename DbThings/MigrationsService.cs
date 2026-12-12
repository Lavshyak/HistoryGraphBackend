using DbThings.PureEntities;
using Microsoft.Extensions.DependencyInjection;
using Neo4j.Driver;
using Shared;

namespace DbThings;

public class MigrationsService
{
    private readonly DataBase _dataBase;
    private readonly IAsyncSession _sessionMigrations;

    public MigrationsService(
        DataBase dataBase,
        [FromKeyedServices(ServiceKeys.Neo4jMigrationsSession)]
        IAsyncSession sessionMigrations
    )
    {
        _dataBase = dataBase;
        _sessionMigrations = sessionMigrations;
    }

    public record Migration(string Id, string Description)
    {
        public const string Label = "MIGRATION";
    }

    public async Task<bool> GetIsMigrationExists(string id)
    {
        var cursor = await _sessionMigrations.RunAsync($@"
            RETURN EXISTS {{
                    MATCH (m:{Migration.Label} {{id: $id}})
            }} AS exists
        ", new
        {
            id = id
        });

        var record = await cursor.SingleAsync();
        bool exists = record["exists"].As<bool>();

        return exists;
    }

    public async Task TryApplyMigrationToHistory(string id, string description, Func<IAsyncQueryRunner, Task> func)
    {
        var isApplied = await GetIsMigrationExists(id);
        if (!isApplied)
        {
            try
            {
                await using var transaction1 = await _dataBase.BeginTransactionAsync();
                var wts = await BeginMigration(_sessionMigrations, new Migration(id, description));
                try
                {
                    await func(transaction1);
                    await transaction1.CommitAsync();
                    await FinishMigration(_sessionMigrations, id, wts);
                }
                catch (Exception ex)
                {
                    await transaction1.RollbackAsync();
                    throw;
                }
            }
            catch
            {
                await EnsureMigrationDeleted(_sessionMigrations, id);
                throw;
            }
        }
    }

    public async Task TryApplyMigrationToMigrations(string id, string description, Func<IAsyncQueryRunner, Task> func)
    {
        var isApplied = await GetIsMigrationExists(id);
        if (!isApplied)
        {
            try
            {
                // Bookkeeping is a data write, the migration body is usually schema DDL. Neo4j forbids
                // mixing writes and schema modifications in one transaction, so bookkeeping runs in its
                // own implicit transaction before the migration transaction starts.
                var wts = await BeginMigration(_sessionMigrations, new Migration(id, description));
                await using var transaction1 = await _sessionMigrations.BeginTransactionAsync();
                try
                {
                    await func(transaction1);
                    await transaction1.CommitAsync();
                    await FinishMigration(_sessionMigrations, id, wts);
                }
                catch (Exception ex)
                {
                    await transaction1.RollbackAsync();
                    throw;
                }
            }
            catch
            {
                await EnsureMigrationDeleted(_sessionMigrations, id);
                throw;
            }
        }
    }
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    /// <param name="migration"></param>
    /// <returns>wts</returns>
    public async Task<string> BeginMigration(IAsyncQueryRunner transaction, Migration migration)
    {
        var wts = Guid.NewGuid().ToString();
        var cursor = await transaction.RunAsync($@"
             MERGE (m:{Migration.Label} {{id: $id}})
             ON CREATE SET m.description = $description, m.finished = false, m.wts = $wts
             RETURN m.wts = $wts AS success
        ", new
        {
            id = migration.Id,
            description = migration.Description,
            wts = wts
        });

        var record = await cursor.SingleAsync();
        if (!record.TryGetValue("success", out var isSuccess) || isSuccess is not true)
        {
            throw new InvalidOperationException();
        }
        
        return wts;
    }

    public async Task FinishMigration(IAsyncQueryRunner transaction, string migrationId, string wts)
    {
        var cursor = await transaction.RunAsync($@"
             MATCH (m:{Migration.Label} {{id: $id, wts: $wts}})
             SET m.finished = true
             RETURN true AS success
        ", new
        {
            id = migrationId,
            wts = wts
        });

        var record = await cursor.SingleAsync();
        if (!record.TryGetValue("success", out var isSuccess) || isSuccess is not true)
        {
            throw new InvalidOperationException();
        }
    }

    public async Task EnsureMigrationDeleted(IAsyncQueryRunner transaction, string migrationId)
    {
        var cursor = await transaction.RunAsync($@"
             MATCH (m:{Migration.Label} {{id: $id}})
             DETACH DELETE m
        ", new
        {
            id = migrationId,
        });

        var list = await cursor.ToListAsync();
    }

    public async Task Migrate()
    {
        await TryApplyMigrationToMigrations("1", "Уникальный индекс миграций по id", async transaction =>
        {
            // Уникальный индекс миграций по id
            var cursor = await transaction.RunAsync($@"
                 CREATE CONSTRAINT {Migration.Label}_id_unique IF NOT EXISTS
                 FOR (m:{Migration.Label})
                 REQUIRE m.id IS UNIQUE;
            ");
            var list = await cursor.ToListAsync();
        });

        await TryApplyMigrationToHistory("2", "Индексы евента и связей по id", async transaction =>
        {
            // Уникальный индекс по UUID (id)
            var cursor = await transaction.RunAsync(@"
                CREATE CONSTRAINT history_event_id_unique IF NOT EXISTS
                FOR (e:HISTORY_EVENT)
                REQUIRE e.id IS UNIQUE;
            ");
            var list = await cursor.ToListAsync();

            // Индекс по UUID (id)
            var c1 = await transaction.RunAsync(
                $"CREATE INDEX rel_range_index_{PureRelationContinue.Label} FOR ()-[r:{PureRelationContinue.Label}]-() ON (r.id)");
            var l1 = await c1.ToListAsync();
            var c2 = await transaction.RunAsync(
                $"CREATE INDEX rel_range_index_{PureRelationPureInfluenced.Label} FOR ()-[r:{PureRelationPureInfluenced.Label}]-() ON (r.id)");
            var l2 = await c2.ToListAsync();
            var c3 = await transaction.RunAsync(
                $"CREATE INDEX rel_range_index_{PureRelationPureReferences.Label} FOR ()-[r:{PureRelationPureReferences.Label}]-() ON (r.id)");
            var l3 = await c2.ToListAsync();
            var c4 = await transaction.RunAsync(
                $"CREATE INDEX rel_range_index_{PureRelationPureRelates.Label} FOR ()-[r:{PureRelationPureRelates.Label}]-() ON (r.id)");
            var l4 = await c3.ToListAsync();
            var c5 = await transaction.RunAsync(
                $"CREATE INDEX rel_range_index_{PureRelationPureRelatesTheme.Label} FOR ()-[r:{PureRelationPureRelatesTheme.Label}]-() ON (r.id)");
            var l5 = await c4.ToListAsync();
        });

        await TryApplyMigrationToHistory("3", "Full-text индекс по ключевым словам событий", async transaction =>
        {
            // Полнотекстовый индекс (Lucene) по массиву keywords.
            // Russian-анализатор приводит регистр и стеммит слова.
            var cursor = await transaction.RunAsync(@"
                CREATE FULLTEXT INDEX history_event_keywords_ft IF NOT EXISTS
                FOR (e:HISTORY_EVENT)
                ON EACH [e.keywords]
                OPTIONS { indexConfig: { `fulltext.analyzer`: 'russian' } }
            ");
            var list = await cursor.ToListAsync();
        });
    }
}