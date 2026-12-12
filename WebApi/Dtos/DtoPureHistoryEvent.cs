using DbThings.PureEntities;

namespace WebApi.Dtos;

/// <summary>A single historical event (a graph node).</summary>
/// <param name="Id">
/// Event identifier. On import (<c>AddNodesAndEdges</c>) the client may send its own (temporary) id;
/// the server replaces ids unknown to the graph with new ones and returns the mapping.
/// </param>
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

    /// <summary>Maps the API DTO to a repository entity; <see cref="Id"/> is copied as is (it may be a client id).</summary>
    /// <returns>Repository entity with the same values.</returns>
    public PureHistoryEvent ToPureHistoryEvent()
    {
        return new PureHistoryEvent
        {
            Id = Id,
            TimeFrom = TimeFrom,
            TimeTo = TimeTo,
            Keywords = Keywords,
            Title = Title,
            Description = Description
        };
    }
}
