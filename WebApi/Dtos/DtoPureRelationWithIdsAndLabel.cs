using DbThings.PureEntities;

namespace WebApi.Dtos;

/// <summary>A directed relation between two events (a graph edge).</summary>
/// <param name="Id">Relation identifier.</param>
/// <param name="FromId">Event id of the relation source (matches <see cref="DtoPureHistoryEvent.Id"/>).</param>
/// <param name="ToId">Event id of the relation target (matches <see cref="DtoPureHistoryEvent.Id"/>).</param>
/// <param name="Label">Neo4j relation type, e.g. <c>CONTINUES</c>, <c>INFLUENCED</c>.</param>
public record DtoPureRelationWithIdsAndLabel(Guid Id,
    Guid FromId,
    Guid ToId,
    string Label)
{
    /// <summary>Maps a repository entity to the API DTO.</summary>
    /// <param name="pureRelationWithIdsAndLabel">Repository entity.</param>
    /// <returns>API DTO with the same values.</returns>
    public static DtoPureRelationWithIdsAndLabel FromPureRelationWithIdsAndLabel(IPureRelationWithIdsAndLabel pureRelationWithIdsAndLabel)
    {
        return new DtoPureRelationWithIdsAndLabel(
            pureRelationWithIdsAndLabel.Id,
            pureRelationWithIdsAndLabel.FromId,
            pureRelationWithIdsAndLabel.ToId,
            pureRelationWithIdsAndLabel.Label
        );
    }
}
