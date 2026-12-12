namespace WebApi.Dtos;

/// <summary>A relation (edge) to add, referencing nodes by their ids.</summary>
/// <param name="Id">
/// Client-side relation id. <c>Guid.Empty</c> means "no client id": the server generates one and does not report it.
/// If the id already exists in the graph it is kept as is, otherwise it is replaced with a new server id.
/// </param>
/// <param name="FromId">
/// Id of the source node: a client id of a node from the same request or an existing server id.
/// Client ids are translated to the generated server ids.
/// </param>
/// <param name="ToId">Id of the target node, same rules as <paramref name="FromId"/>.</param>
public record DtoRelation(Guid Id, Guid FromId, Guid ToId);
