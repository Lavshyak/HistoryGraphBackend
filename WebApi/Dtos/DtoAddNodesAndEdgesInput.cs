namespace WebApi.Dtos;

/// <summary>Payload of <c>POST /History/AddNodesAndEdges</c>: events and relations to add in one transaction.</summary>
/// <param name="Events">
/// Events to add. The client may send its own ids (temporary/client-generated); the server replaces every id that
/// does not exist in the graph with a new GUIDv7 and returns the mapping. Ids that already exist are kept as is
/// and the event is not updated.
/// </param>
/// <param name="Relations">
/// Relations to add. Their <c>fromId</c>/<c>toId</c> may reference either existing server ids or client ids of
/// <paramref name="Events"/>; client ids are translated to the generated server ids. Omitted means "no relations".
/// </param>
public record DtoAddNodesAndEdgesInput(
    DtoPureHistoryEvent[]? Events = null,
    DtoRelationsToAdd? Relations = null);
