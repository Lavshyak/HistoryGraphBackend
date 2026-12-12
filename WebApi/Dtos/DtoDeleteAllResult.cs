namespace WebApi.Dtos;

/// <summary>
/// Result of <c>DELETE /History/DeleteAll</c>: how much was removed from the graph.
/// </summary>
/// <param name="DeletedNodes">Number of deleted nodes.</param>
/// <param name="DeletedRelations">Number of deleted relations.</param>
public record DtoDeleteAllResult(int DeletedNodes, int DeletedRelations);
