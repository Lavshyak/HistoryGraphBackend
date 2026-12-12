using WebApi.Dtos;
using WebApi.E2eTests.Infrastructure;

namespace WebApi.E2eTests;

/// <summary>E2E tests for <c>GET /History/GetAll</c>.</summary>
public class GetAllTests : E2eTestBase
{
    public GetAllTests(Neo4jE2eFixture fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task GetAll_OnEmptyGraph_ReturnsEmptyCollections()
    {
        var graph = await GetAllAsync();

        Assert.Empty(graph.Events);
        Assert.Empty(graph.Relationships);
    }

    [Fact]
    public async Task GetAll_ReturnsEventsAndLabeledRelationships()
    {
        var fromClientId = Guid.NewGuid();
        var toClientId = Guid.NewGuid();

        var added = await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [EventDto(fromClientId, "Первое", "первое"), EventDto(toClientId, "Второе", "второе")],
            new DtoRelationsToAdd(
                Continues: [new DtoRelation(Guid.NewGuid(), fromClientId, toClientId)],
                Influenceds: [new DtoRelation(Guid.NewGuid(), fromClientId, toClientId)],
                Referencess: [new DtoRelation(Guid.NewGuid(), fromClientId, toClientId)])));

        var graph = await GetAllAsync();

        Assert.Equal(2, graph.Events.Count());
        var labels = graph.Relationships.Select(relationship => relationship.Label).OrderBy(label => label).ToArray();
        Assert.Equal(new[] { "CONTINUE", "INFLUENCED", "REFERENCES" }, labels);

        foreach (var relationship in graph.Relationships)
        {
            Assert.Equal(added.EventIds[fromClientId], relationship.FromId);
            Assert.Equal(added.EventIds[toClientId], relationship.ToId);
        }
    }
}
