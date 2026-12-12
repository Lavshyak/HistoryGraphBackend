using DbThings.PureEntities;

namespace WebApi.Dtos;

/// <summary>A single historical event (a graph node).</summary>
/// <param name="Id">Stable event identifier; used as <c>fromId</c>/<c>toId</c> in relations.</param>
/// <param name="TimeFrom">Start of the event period (UTC).</param>
/// <param name="TimeTo">End of the event period (UTC).</param>
/// <param name="Keywords">Tags used by full-text search, e.g. «наука», «XIX век».</param>
/// <param name="Title">Short event title.</param>
/// <param name="Description">Free-form event description.</param>
public record DtoPureHistoryEvent(
    Guid Id,
    DateTime TimeFrom,
    DateTime TimeTo,
    string[] Keywords,
    string Title,
    string Description)
{
    /// <summary>Maps a repository entity to the API DTO.</summary>
    /// <param name="pureHistoryEvent">Repository entity.</param>
    /// <returns>API DTO with the same values.</returns>
    public static DtoPureHistoryEvent FromPureHistoryEvent(IPureHistoryEvent pureHistoryEvent)
    {
        return new DtoPureHistoryEvent(pureHistoryEvent.Id, pureHistoryEvent.TimeFrom, pureHistoryEvent.TimeTo,
            pureHistoryEvent.Keywords, pureHistoryEvent.Title, pureHistoryEvent.Description);
    }
}
