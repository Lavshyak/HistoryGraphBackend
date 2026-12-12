namespace WebApi.Dtos;

/// <summary>Whole history graph in one payload: all nodes plus all edges.</summary>
/// <param name="Events">All history events (graph nodes).</param>
/// <param name="Relationships">All relations between events (graph edges).</param>
public record DtoEventsAndRelationships(
    IEnumerable<DtoPureHistoryEvent> Events,
    IEnumerable<DtoPureRelationWithIdsAndLabel> Relationships)
{
}
