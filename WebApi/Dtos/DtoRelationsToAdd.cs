using DbThings;
using DbThings.PureEntities;

namespace WebApi.Dtos;

/// <summary>Relations to add, grouped by Neo4j relation type. Omitted groups are treated as empty.</summary>
/// <param name="Continues"><c>CONTINUE</c> relations: history event -&gt; history event.</param>
/// <param name="Influenceds"><c>INFLUENCED</c> relations: history event -&gt; history event.</param>
/// <param name="Referencess"><c>REFERENCES</c> relations: history event -&gt; history event.</param>
/// <param name="Relatess"><c>RELATES</c> relations: history event -&gt; history theme.</param>
/// <param name="ThemeRelatess"><c>THEME_RELATES</c> relations: history theme -&gt; history theme.</param>
public record DtoRelationsToAdd(
    DtoRelation[]? Continues = null,
    DtoRelation[]? Influenceds = null,
    DtoRelation[]? Referencess = null,
    DtoRelation[]? Relatess = null,
    DtoRelation[]? ThemeRelatess = null)
{
    /// <summary>Converts the DTO to repository entities with the same ids and endpoints.</summary>
    /// <returns>Relations grouped by type, ready for <see cref="EventsRepository.AddRelations(EventsRepository.RelationsToAdd)"/>.</returns>
    public EventsRepository.RelationsToAdd ToRelationsToAdd()
    {
        return new EventsRepository.RelationsToAdd
        {
            Continues = (Continues ?? []).Select(r => new PureRelationContinue
            {
                Id = r.Id,
                FromId = r.FromId,
                ToId = r.ToId
            }).ToList(),
            Influenceds = (Influenceds ?? []).Select(r => new PureRelationPureInfluenced
            {
                Id = r.Id,
                FromId = r.FromId,
                ToId = r.ToId
            }).ToList(),
            Referencess = (Referencess ?? []).Select(r => new PureRelationPureReferences
            {
                Id = r.Id,
                FromId = r.FromId,
                ToId = r.ToId
            }).ToList(),
            Relatess = (Relatess ?? []).Select(r => new PureRelationPureRelates
            {
                Id = r.Id,
                FromId = r.FromId,
                ToId = r.ToId
            }).ToList(),
            ThemeRelatess = (ThemeRelatess ?? []).Select(r => new PureRelationPureRelatesTheme
            {
                Id = r.Id,
                FromId = r.FromId,
                ToId = r.ToId
            }).ToList(),
        };
    }
}
