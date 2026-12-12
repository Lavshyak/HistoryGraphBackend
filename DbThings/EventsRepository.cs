using System.Text;
using DbThings.PureEntities;
using Neo4j.Driver;

namespace DbThings;

public class EventsRepository
{
    public const string KeywordsFullTextIndex = "history_event_keywords_ft";

    private readonly IAsyncSession _session;

    public EventsRepository(IAsyncSession session)
    {
        _session = session;
    }
    
    public async Task<IAsyncTransaction> BeginTransactionAsync() => await _session.BeginTransactionAsync();

    public record EventsAndRelationships(PureHistoryEvent[] Events, PureRelationWithIdsAndLabel[] Relations);

    /// <summary>How many nodes and relations were removed by <see cref="DeleteAll"/>.</summary>
    /// <param name="Nodes">Number of deleted nodes.</param>
    /// <param name="Relations">Number of deleted relations.</param>
    public record DeletedGraph(int Nodes, int Relations);

    /// <summary>Client id to server id mappings produced while adding nodes and edges.</summary>
    /// <param name="Events">Event ids: client id -&gt; server id written to the graph.</param>
    /// <param name="Relations">Relation ids: client id -&gt; server id written to the graph.</param>
    public record IdMappings(Dictionary<Guid, Guid> Events, Dictionary<Guid, Guid> Relations);
    public async Task<EventsAndRelationships> GetAll()
    {
        var result = await _session.RunAsync(@"
            MATCH (n)
            OPTIONAL MATCH ()-[r]-(n)
            RETURN COLLECT(DISTINCT n) AS nodes, COLLECT(DISTINCT r) AS rels
        ");

        var list = await result.ToListAsync();
        var record = list[0];
        var nodesList = record["nodes"].As<List<INode>>();
        var relationsList = record["rels"].As<List<IRelationship>>();

        var nodesUnique = nodesList.DistinctBy(n => n.ElementId).ToArray();
        var relationsUnique = relationsList.DistinctBy(r => r.ElementId).ToArray();
        
        var nodeElementIdToIdDict = nodesUnique.ToDictionary(n => n.ElementId, n => Guid.Parse(n.Properties["id"].As<string>()));

        var historyEvents = nodesUnique.Select(MapEvent).ToArray();

        var relationships = relationsUnique.Select(r => new PureRelationWithIdsAndLabel()
        {
            Id = Guid.Parse(r.Properties["id"].As<string>()),
            FromId = nodeElementIdToIdDict[r.StartNodeElementId.As<string>()],
            ToId = nodeElementIdToIdDict[r.EndNodeElementId.As<string>()],
            Label = r.Type,
        }).ToArray();
        
        return new EventsAndRelationships(historyEvents, relationships);
    }

    /// <summary>
    /// Deletes every node of the history database together with all its relations.
    /// </summary>
    /// <remarks>
    /// Runs <c>DETACH DELETE</c> on all nodes, so relations are removed implicitly. Schema (indexes and
    /// constraints) is kept. Counts are collected before the deletion, inside the same query.
    /// </remarks>
    /// <returns>Counts of the removed nodes and relations.</returns>
    public async Task<DeletedGraph> DeleteAll()
    {
        var result = await _session.RunAsync(@"
            MATCH (n)
            WITH collect(n) AS nodes
            OPTIONAL MATCH ()-[r]->()
            WITH nodes, collect(r) AS relations
            WITH nodes, size(nodes) AS deletedNodes, size(relations) AS deletedRelations
            FOREACH (node IN nodes | DETACH DELETE node)
            RETURN deletedNodes, deletedRelations
        ");

        var record = await result.SingleAsync();
        return new DeletedGraph(
            (int)record["deletedNodes"].As<long>(),
            (int)record["deletedRelations"].As<long>());
    }

    /// <summary>
    /// Поиск событий по ключевым словам через full-text индекс.
    /// </summary>
    /// <param name="keywords">Ключевые слова. Пустые и пробельные игнорируются.</param>
    /// <param name="matchAll">true — событие должно содержать все слова (AND), false — любое (OR).</param>
    /// <param name="limit">Максимальное количество результатов, от 1 до 1000.</param>
    public async Task<PureHistoryEvent[]> SearchByKeywords(string[]? keywords, bool matchAll = true, int limit = 50)
    {
        var terms = (keywords ?? [])
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => EscapeLuceneTerm(k.Trim()))
            .ToArray();

        if (terms.Length == 0)
        {
            return [];
        }

        // Lucene: "+term" — обязательное слово, без плюса — необязательное (OR).
        var luceneQuery = string.Join(' ', terms.Select(t => matchAll ? $"+{t}" : t));

        var result = await _session.RunAsync($@"
            CALL db.index.fulltext.queryNodes($indexName, $query, {{ limit: $limit }})
            YIELD node, score
            RETURN node, score
            ORDER BY score DESC
        ", new
        {
            indexName = KeywordsFullTextIndex,
            query = luceneQuery,
            limit = Math.Clamp(limit, 1, 1000)
        });

        var records = await result.ToListAsync();
        return records.Select(record => MapEvent(record["node"].As<INode>())).ToArray();
    }

    private static PureHistoryEvent MapEvent(INode node) => new()
    {
        Id = Guid.Parse(node.Properties["id"].As<string>()),
        Title = node.Properties["title"].As<string>(),
        Description = node.Properties["description"].As<string>(),
        Keywords = node.Properties["keywords"].As<List<string>>().ToArray(),
        TimeFrom = node.Properties["time_from"].As<ZonedDateTime>().UtcDateTime,
        TimeTo = node.Properties["time_to"].As<ZonedDateTime>().UtcDateTime
    };

    private static string EscapeLuceneTerm(string term)
    {
        // Спецсимволы Lucene, которые ломают или меняют смысл запроса.
        var builder = new StringBuilder(term.Length + 8);
        foreach (var c in term)
        {
            if (c is '+' or '-' or '&' or '|' or '!' or '(' or ')' or '{' or '}' or '[' or ']'
                or '^' or '"' or '~' or '*' or '?' or ':' or '\\' or '/')
            {
                builder.Append('\\');
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    public async Task<bool> AddEvents(PureHistoryEvent[] historyEvents, IAsyncQueryRunner queryRunner)
    {
        foreach (var historyEvent in historyEvents)
        {
            if (historyEvent.Id == Guid.Empty)
            {
                historyEvent.Id = Guid.CreateVersion7();
            }
        }

        var events = historyEvents.Select(e => new
        {
            IdStr = e.Id.ToString(),
            TimeFrom = e.TimeFrom,
            TimeTo = e.TimeTo,
            Keywords = e.Keywords,
            Title = e.Title,
            Description = e.Description
        }).ToArray();

        var result = await queryRunner.RunAsync($@"
                UNWIND $Events AS event
                MERGE (e:HISTORY_EVENT {{id: event.IdStr}})
                ON CREATE SET
                    e.time_from = datetime(event.TimeFrom),
                    e.time_to = datetime(event.TimeTo),
                    e.keywords = event.Keywords,
                    e.title = event.Title,
                    e.description = event.Description
                RETURN count(e) AS createdCount
            ",
            new
            {
                Events = events,
            }
        );

        var peek = await result.PeekAsync();
        var createdCount = (await result.SingleAsync());

        return true;
    }
    
    public async Task<bool> AddEvents(PureHistoryEvent[] historyEvents)
    {
        return await AddEvents(historyEvents, _session);
    }

    /// <summary>
    /// Adds events and relations in one call, assigning GUIDv7 server ids to new entities.
    /// </summary>
    /// <remarks>
    /// A client id is kept when a node/relation with that id already exists in the graph; otherwise a new GUIDv7 is
    /// generated. Relation endpoints are translated through the event id mapping, so relations may reference either
    /// existing server ids or client ids of the events added in the same call.
    /// </remarks>
    /// <param name="historyEvents">Events to add. Ids are rewritten in place.</param>
    /// <param name="relationsToAdd">Relations to add. Endpoints and ids are rewritten in a copy.</param>
    /// <param name="queryRunner">Session or transaction to run everything in.</param>
    /// <returns>Mappings client id -&gt; server id for newly created events and relations.</returns>
    public async Task<IdMappings> AddNodesAndEdges(
        PureHistoryEvent[] historyEvents,
        RelationsToAdd relationsToAdd,
        IAsyncQueryRunner queryRunner)
    {
        var eventIdMappings = await EnsureEventIds(historyEvents, queryRunner);
        var mappedRelations = MapRelationEndpoints(relationsToAdd, eventIdMappings);
        var relationIdMappings = await EnsureRelationIds(mappedRelations, queryRunner);

        await AddEvents(historyEvents, queryRunner);
        await AddRelations(mappedRelations, queryRunner);

        return new IdMappings(eventIdMappings, relationIdMappings);
    }

    private static async Task<Dictionary<Guid, Guid>> EnsureEventIds(
        PureHistoryEvent[] historyEvents,
        IAsyncQueryRunner queryRunner)
    {
        var requestedIds = historyEvents
            .Where(e => e.Id != Guid.Empty)
            .Select(e => e.Id)
            .Distinct()
            .ToArray();

        var existingIds = await GetExistingEventIds(requestedIds, queryRunner);
        var mappings = new Dictionary<Guid, Guid>();

        foreach (var historyEvent in historyEvents)
        {
            if (existingIds.Contains(historyEvent.Id))
            {
                continue;
            }

            var serverId = Guid.CreateVersion7();
            if (historyEvent.Id != Guid.Empty)
            {
                mappings[historyEvent.Id] = serverId;
            }

            historyEvent.Id = serverId;
        }

        return mappings;
    }

    private static async Task<Dictionary<Guid, Guid>> EnsureRelationIds(
        RelationsToAdd relationsToAdd,
        IAsyncQueryRunner queryRunner)
    {
        var relations = relationsToAdd.AllRelations().ToArray();
        var requestedIds = relations
            .Where(r => r.Id != Guid.Empty)
            .Select(r => r.Id)
            .Distinct()
            .ToArray();

        var existingIds = await GetExistingRelationIds(requestedIds, queryRunner);
        var mappings = new Dictionary<Guid, Guid>();

        foreach (var relation in relations)
        {
            if (existingIds.Contains(relation.Id))
            {
                continue;
            }

            var serverId = Guid.CreateVersion7();
            if (relation.Id != Guid.Empty)
            {
                mappings[relation.Id] = serverId;
            }

            relation.Id = serverId;
        }

        return mappings;
    }

    private static RelationsToAdd MapRelationEndpoints(
        RelationsToAdd relationsToAdd,
        Dictionary<Guid, Guid> eventIdMappings)
    {
        Guid Map(Guid id) => eventIdMappings.GetValueOrDefault(id, id);

        return new RelationsToAdd
        {
            Continues = relationsToAdd.Continues.Select(r => new PureRelationContinue
            {
                Id = r.Id,
                FromId = Map(r.FromId),
                ToId = Map(r.ToId)
            }).ToList(),
            Influenceds = relationsToAdd.Influenceds.Select(r => new PureRelationPureInfluenced
            {
                Id = r.Id,
                FromId = Map(r.FromId),
                ToId = Map(r.ToId)
            }).ToList(),
            Referencess = relationsToAdd.Referencess.Select(r => new PureRelationPureReferences
            {
                Id = r.Id,
                FromId = Map(r.FromId),
                ToId = Map(r.ToId)
            }).ToList(),
            Relatess = relationsToAdd.Relatess.Select(r => new PureRelationPureRelates
            {
                Id = r.Id,
                FromId = Map(r.FromId),
                ToId = Map(r.ToId)
            }).ToList(),
            ThemeRelatess = relationsToAdd.ThemeRelatess.Select(r => new PureRelationPureRelatesTheme
            {
                Id = r.Id,
                FromId = Map(r.FromId),
                ToId = Map(r.ToId)
            }).ToList(),
        };
    }

    private static async Task<HashSet<Guid>> GetExistingEventIds(Guid[] ids, IAsyncQueryRunner queryRunner)
    {
        if (ids.Length == 0)
        {
            return [];
        }

        var result = await queryRunner.RunAsync(@"
            UNWIND $Ids AS id
            MATCH (e:HISTORY_EVENT {id: id})
            RETURN e.id AS id
        ", new { Ids = ids.Select(id => id.ToString()).ToArray() });

        var records = await result.ToListAsync();
        return records.Select(record => Guid.Parse(record["id"].As<string>())).ToHashSet();
    }

    private static async Task<HashSet<Guid>> GetExistingRelationIds(Guid[] ids, IAsyncQueryRunner queryRunner)
    {
        if (ids.Length == 0)
        {
            return [];
        }

        var result = await queryRunner.RunAsync(@"
            UNWIND $Ids AS id
            MATCH ()-[r]->()
            WHERE r.id = id
            RETURN DISTINCT r.id AS id
        ", new { Ids = ids.Select(id => id.ToString()).ToArray() });

        var records = await result.ToListAsync();
        return records.Select(record => Guid.Parse(record["id"].As<string>())).ToHashSet();
    }

    public class RelationsToAdd
    {
        public List<PureRelationContinue> Continues { get; set; } = [];
        public List<PureRelationPureInfluenced> Influenceds { get; set; } = [];
        public List<PureRelationPureReferences> Referencess { get; set; } = [];
        public List<PureRelationPureRelates> Relatess { get; set; } = [];

        public List<PureRelationPureRelatesTheme> ThemeRelatess { get; set; } = [];

        /// <summary>All relations of every group as a single sequence.</summary>
        public IEnumerable<IPureRelationWithIds> AllRelations()
        {
            return Continues.Cast<IPureRelationWithIds>()
                .Concat(Influenceds)
                .Concat(Referencess)
                .Concat(Relatess)
                .Concat(ThemeRelatess);
        }
    }

    public async Task<bool> AddRelations(RelationsToAdd relationsToAdd)
    {
        return await AddRelations(relationsToAdd, _session);
    }
    public async Task<bool> AddRelations(RelationsToAdd relationsToAdd, IAsyncQueryRunner queryRunner)
    {
        async Task<IResultCursor?> HandleRelations(
            IReadOnlyList<IPureRelationWithIds> relations,
            string relationLabel,
            string fromLabel,
            string toLabel)
        {
            if (relations.Count == 0) return null;

            // Проставляем Id, если их нет
            foreach (var r in relations)
            {
                if (r.Id == Guid.Empty)
                    r.Id = Guid.CreateVersion7();
            }

            // Подготавливаем данные для UNWIND
            var records = relations.Select(r => new
            {
                Id = r.Id.ToString(),
                FromId = r.FromId.ToString(),
                ToId = r.ToId.ToString()
            }).ToArray();

            var cypher = $@"
                UNWIND $Rels AS rel
                MATCH (from:{fromLabel} {{id: rel.FromId}})
                MATCH (to:{toLabel} {{id: rel.ToId}})
                MERGE (from)-[r:{relationLabel} {{id: rel.Id}}]->(to)
            ";

            var result = await queryRunner.RunAsync(cypher, new { Rels = records });
            var resp = await result.ToListAsync();
            return result;
        }

        var r1 = await HandleRelations(
            relationsToAdd.Continues,
            PureRelationContinue.Label,
            PureRelationContinue.FromLabel,
            PureRelationContinue.ToLabel);

        var r2 = await HandleRelations(
            relationsToAdd.Influenceds,
            PureRelationPureInfluenced.Label,
            PureRelationPureInfluenced.FromLabel,
            PureRelationPureInfluenced.ToLabel);

        var r3 = await HandleRelations(
            relationsToAdd.Referencess,
            PureRelationPureReferences.Label,
            PureRelationPureReferences.FromLabel,
            PureRelationPureReferences.ToLabel);

        var r4 = await HandleRelations(
            relationsToAdd.Relatess,
            PureRelationPureRelates.Label,
            PureRelationPureRelates.FromLabel,
            PureRelationPureRelates.ToLabel);

        var r5 = await HandleRelations(
            relationsToAdd.ThemeRelatess,
            PureRelationPureRelatesTheme.Label,
            PureRelationPureRelatesTheme.FromLabel,
            PureRelationPureRelatesTheme.ToLabel);
        return true;
    }
}