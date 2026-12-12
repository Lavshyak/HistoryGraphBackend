using System.Text.Json;
using DbThings;
using DbThings.PureEntities;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using WebApi.Dtos;

namespace WebApi.Controllers;

/// <summary>
/// History graph endpoints: keyword search, full graph dump and graph import.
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
    /// </param>
    /// <param name="MatchAll">
    /// <c>true</c> (default) - event must contain every keyword (AND).
    /// <c>false</c> - any keyword is enough (OR).
    /// </param>
    /// <param name="Limit">
    /// Maximum number of events to return, clamped to 1..1000. Default 50.
    /// </param>
    public record SearchParams(string[] Keywords, bool MatchAll = true, int Limit = 50);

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
            searchParams.Keywords,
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
    /// Payload of <see cref="AddNodesAndEdges"/>: events and relations to upsert in one transaction.
    /// </summary>
    /// <param name="PureHistoryEvents">
    /// Events to create. A missing/empty <c>id</c> is replaced with a new GUID.
    /// Existing events are merged by <c>id</c> and are **not** updated.
    /// </param>
    /// <param name="RelationsToAdd">
    /// Relations grouped by type: <c>continues</c>, <c>influenceds</c>, <c>referencess</c>,
    /// <c>relatess</c>, <c>themeRelatess</c>. Each relation references existing events by <c>fromId</c>/<c>toId</c>.
    /// </param>
    public record AddNodesAndEdgesInput(PureHistoryEvent[] PureHistoryEvents, EventsRepository.RelationsToAdd RelationsToAdd);

    /// <summary>
    /// Imports events and relations into the graph in a single transaction.
    /// </summary>
    /// <remarks>
    /// All-or-nothing: events are written first, then each relation group; the transaction is committed only
    /// when every step succeeds. Relations whose endpoints do not exist are silently skipped (Cypher <c>MATCH</c>).
    /// The endpoint returns an empty body.
    /// </remarks>
    /// <param name="nodesAndEdgesInput">Events and relations to import.</param>
    /// <returns><c>200 OK</c> with an empty body on success.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<Ok> AddNodesAndEdges(AddNodesAndEdgesInput nodesAndEdgesInput)
    {
        _logger.LogDebug(JsonSerializer.Serialize(nodesAndEdgesInput));
        var transaction = await _eventsRepository.BeginTransactionAsync();
        await _eventsRepository.AddEvents(nodesAndEdgesInput.PureHistoryEvents, transaction);
        await _eventsRepository.AddRelations(nodesAndEdgesInput.RelationsToAdd, transaction);
        await transaction.CommitAsync();
        return TypedResults.Ok();
    }
}
