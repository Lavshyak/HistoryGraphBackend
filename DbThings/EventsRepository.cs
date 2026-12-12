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
    /// Поиск событий по ключевым словам через full-text индекс.
    /// </summary>
    /// <param name="keywords">Ключевые слова. Пустые и пробельные игнорируются.</param>
    /// <param name="matchAll">true — событие должно содержать все слова (AND), false — любое (OR).</param>
    /// <param name="limit">Максимальное количество результатов, от 1 до 1000.</param>
    public async Task<PureHistoryEvent[]> SearchByKeywords(string[] keywords, bool matchAll = true, int limit = 50)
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
                historyEvent.Id = Guid.NewGuid();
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

    public class RelationsToAdd
    {
        public List<PureRelationContinue> Continues { get; set; } = [];
        public List<PureRelationPureInfluenced> Influenceds { get; set; } = [];
        public List<PureRelationPureReferences> Referencess { get; set; } = [];
        public List<PureRelationPureRelates> Relatess { get; set; } = [];

        public List<PureRelationPureRelatesTheme> ThemeRelatess { get; set; } = [];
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
                    r.Id = Guid.NewGuid();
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