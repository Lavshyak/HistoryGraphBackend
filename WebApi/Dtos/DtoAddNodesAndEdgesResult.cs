namespace WebApi.Dtos;

/// <summary>
/// Result of <c>POST /History/AddNodesAndEdges</c>: mappings of client ids to server ids.
/// Keys are client ids sent in the request; values are the server ids actually written to the graph.
/// </summary>
/// <param name="EventIds">
/// Mapping for newly created events. Events whose id already existed in the graph keep their id and are absent here.
/// Events sent with <c>Guid.Empty</c> are created but cannot be mapped, so they are absent too.
/// </param>
/// <param name="RelationIds">Mapping for newly created relations, same rules as <paramref name="EventIds"/>.</param>
public record DtoAddNodesAndEdgesResult(
    IReadOnlyDictionary<Guid, Guid> EventIds,
    IReadOnlyDictionary<Guid, Guid> RelationIds);
