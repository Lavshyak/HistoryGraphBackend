using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using DbThings;
using DbThings.PureEntities;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using WebApi.Dtos;

namespace WebApi.Controllers;

/// <summary>
/// History graph endpoints: keyword search, full graph dump, graph import and full graph wipe.
/// </summary>
/// <remarks>
/// Routes follow <c>{controller}/{action}</c>, so every operation lives under <c>/History/</c>.
/// All responses are JSON and use <c>application/json</c>.
/// </remarks>
[ApiController]
[Route("[controller]/[action]")]
[Produces("application/json")]
public class HistoryController : ControllerBase
{
    private readonly ILogger<HistoryController> _logger;
    private readonly EventsRepository _eventsRepository;

    /// <summary>Creates the controller.</summary>
    /// <param name="logger">Logger.</param>
    /// <param name="eventsRepository">Neo4j-backed events repository.</param>
    public HistoryController(ILogger<HistoryController> logger, EventsRepository eventsRepository)
    {
        _logger = logger;
        _eventsRepository = eventsRepository;
    }

    /// <summary>
    /// Query parameters of <see cref="Search"/>.
    /// </summary>
    /// <param name="Keywords">
    /// Terms to look for. Repeat the parameter for several words
    /// (<c>?Keywords=наука&amp;Keywords=открытие</c>). Blank entries are ignored.
    /// <para>
    /// Only the repeated form is supported: the parameter name is literally <c>Keywords</c>. Bracket
    /// notation such as <c>Keywords[]=наука</c> (used by some clients and query serializers) is not bound;
    /// it is ignored, so the request behaves like one without keywords and returns <c>200 []</c>.
    /// </para>
    /// </param>
    /// <param name="MatchAll">
    /// <c>true</c> (default) - event must contain every keyword (AND).
    /// <c>false</c> - any keyword is enough (OR).
    /// </param>
    /// <param name="Limit">
    /// Maximum number of events to return, clamped to 1..1000. Default 50.
    /// </param>
    public record SearchParams(string[]? Keywords, bool MatchAll = true, int Limit = 50);

    /// <summary>
    /// Finds history events by keywords using the full-text index on HISTORY_EVENT.keywords.
    /// </summary>
    /// <remarks>
    /// <para>Returns matching events ranked by Lucene relevance. Example:</para>
    /// <code>GET /History/Search?Keywords=наука&amp;Keywords=открытие&amp;MatchAll=true&amp;Limit=50</code>
    /// <para>Matching rules:</para>
    /// <para>- Lucene full-text search with the <c>russian</c> analyzer: case-insensitive, words are stemmed, so «открытия» matches «открытие».</para>
    /// <para>- Each keyword list entry is tokenized. A tag like «XIX век» is searched as two tokens (<c>xix</c>, <c>век</c>); there is no phrase search.</para>
    /// <para>- No keywords (or only blank ones) returns <c>[]</c> immediately - that is not an error, the status is still 200.</para>
    /// <para>- Array query syntax <c>Keywords[]=</c> is not supported and counts as no keywords; use repeated <c>Keywords=</c> parameters.</para>
    /// <para>- Results are ordered by relevance (Lucene score, descending); there is no other sorting or paging - use <c>Limit</c> plus <c>MatchAll=false</c> to widen/narrow the result.</para>
    /// <para>- An unknown keyword simply produces an empty array, not 404.</para>
    /// <para>Response item shape: <c>id</c> (GUID), <c>title</c>, <c>description</c>,
    /// <c>keywords</c> (string array), <c>timeFrom</c>/<c>timeTo</c> (UTC ISO-8601, respectively the start and end of the event period).</para>
    /// </remarks>
    /// <param name="searchParams">Search parameters bound from the query string.</param>
    /// <returns>
    /// Up to <c>Limit</c> matching events, best match first. Empty array when nothing matches.
    /// </returns>
    [HttpGet]
    [ProducesResponseType(typeof(DtoPureHistoryEvent[]), StatusCodes.Status200OK)]
    public async Task<DtoPureHistoryEvent[]> Search([FromQuery] SearchParams searchParams)
    {
        var events = await _eventsRepository.SearchByKeywords(
            searchParams.Keywords ?? [],
            searchParams.MatchAll,
            searchParams.Limit);

        return events.Select(DtoPureHistoryEvent.FromPureHistoryEvent).ToArray();
    }

    /// <summary>
    /// Returns the whole graph: all nodes and all relations.
    /// </summary>
    /// <remarks>
    /// Intended for the initial graph load of the frontend. No filtering, sorting or paging is applied.
    /// <c>relationships[*].label</c> carries the Neo4j relation type (e.g. <c>CONTINUES</c>, <c>INFLUENCED</c>),
    /// and <c>fromId</c>/<c>toId</c> reference <c>events[*].id</c>.
    /// </remarks>
    /// <returns>All events and relations in the database, or empty collections when the graph is empty.</returns>
    [HttpGet]
    [ProducesResponseType(typeof(DtoEventsAndRelationships), StatusCodes.Status200OK)]
    public async Task<DtoEventsAndRelationships> GetAll()
    {
        var getAllResult = await _eventsRepository.GetAll();

        var events = getAllResult.Events.Select(DtoPureHistoryEvent.FromPureHistoryEvent);
        var rels = getAllResult.Relations.Select(DtoPureRelationWithIdsAndLabel.FromPureRelationWithIdsAndLabel);
        var result = new DtoEventsAndRelationships(events, rels);
        return result;
    }

    /// <summary>
    /// Deletes every node and every relation from the graph.
    /// </summary>
    /// <remarks>
    /// <para>Destructive and idempotent: the whole history graph is wiped with <c>DETACH DELETE</c>, so relations
    /// disappear together with their nodes. Indexes and constraints are kept; an empty graph returns zeros.</para>
    /// <para>There is no confirmation step, filtering, dry run or restore - the deletion is committed immediately.</para>
    /// </remarks>
    /// <returns>Counts of the removed nodes and relations.</returns>
    [HttpDelete]
    [ProducesResponseType(typeof(DtoDeleteAllResult), StatusCodes.Status200OK)]
    public async Task<DtoDeleteAllResult> DeleteAll()
    {
        var deleted = await _eventsRepository.DeleteAll();
        return new DtoDeleteAllResult(deleted.Nodes, deleted.Relations);
    }

    /// <summary>
    /// Adds events and relations to the graph in a single transaction and returns client-id to server-id mappings.
    /// </summary>
    /// <remarks>
    /// <para>All-or-nothing: events are written first, then each relation group; the transaction is committed only
    /// when every step succeeds.</para>
    /// <para>Id assignment: for every event and relation whose <c>id</c> is not present in the graph yet, the server
    /// generates a new GUIDv7 and uses it instead of the client id. Ids that already exist in the graph are kept and
    /// the corresponding entity is **not** updated (events are merged by id on create only). Events/relations sent
    /// with <c>Guid.Empty</c> are created but cannot be mapped, so they are absent from the response mappings.</para>
    /// <para>Relation <c>fromId</c>/<c>toId</c> may reference existing server ids or client ids of
    /// <c>events</c> from the same request; client ids are translated to the generated server ids.</para>
    /// <para>Relations whose endpoints do not exist are silently skipped (Cypher <c>MATCH</c>).</para>
    /// <para>Duplicate non-empty ids inside the request are rejected with <c>400 Bad Request</c>.</para>
    /// </remarks>
    /// <param name="nodesAndEdgesInput">Events and relations to add.</param>
    /// <returns>
    /// <c>200 OK</c> with <see cref="DtoAddNodesAndEdgesResult"/>: two dictionaries mapping client ids to the server
    /// ids written to the graph (only newly created entities are listed).
    /// </returns>
    [HttpPost]
    [ProducesResponseType(typeof(DtoAddNodesAndEdgesResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(string), StatusCodes.Status400BadRequest)]
    public async Task<Results<Ok<DtoAddNodesAndEdgesResult>, BadRequest<string>>> AddNodesAndEdges(
        [Required] DtoAddNodesAndEdgesInput nodesAndEdgesInput)
    {
        _logger.LogDebug(JsonSerializer.Serialize(nodesAndEdgesInput));

        var historyEvents = (nodesAndEdgesInput.Events ?? [])
            .Select(e => e.ToPureHistoryEvent())
            .ToArray();
        var relationsToAdd = nodesAndEdgesInput.Relations?.ToRelationsToAdd()
                             ?? new EventsRepository.RelationsToAdd();

        var duplicateIds = historyEvents
            .Where(e => e.Id != Guid.Empty)
            .Select(e => e.Id)
            .Concat(relationsToAdd.AllRelations().Where(r => r.Id != Guid.Empty).Select(r => r.Id))
            .GroupBy(id => id)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        if (duplicateIds.Length > 0)
        {
            return TypedResults.BadRequest($"Duplicate ids in request: {string.Join(", ", duplicateIds)}");
        }

        var transaction = await _eventsRepository.BeginTransactionAsync();
        var mappings = await _eventsRepository.AddNodesAndEdges(historyEvents, relationsToAdd, transaction);
        await transaction.CommitAsync();

        return TypedResults.Ok(new DtoAddNodesAndEdgesResult(mappings.Events, mappings.Relations));
    }
}
