using WebApi.Dtos;
using WebApi.E2eTests.Infrastructure;

namespace WebApi.E2eTests;

/// <summary>E2E tests for <c>DELETE /History/DeleteAll</c>.</summary>
public class DeleteAllTests : E2eTestBase
{
    public DeleteAllTests(Neo4jE2eFixture fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task DeleteAll_OnPopulatedGraph_RemovesNodesAndRelations()
    {
        var fromClientId = Guid.NewGuid();
        var toClientId = Guid.NewGuid();
        await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [EventDto(fromClientId, "Первое", "первое"), EventDto(toClientId, "Второе", "второе")],
            new DtoRelationsToAdd(
                Continues: [new DtoRelation(Guid.NewGuid(), fromClientId, toClientId)],
                Influenceds: [new DtoRelation(Guid.NewGuid(), fromClientId, toClientId)])));

        var deleted = await DeleteAllAsync();

        Assert.Equal(2, deleted.DeletedNodes);
        Assert.Equal(2, deleted.DeletedRelations);

        var graph = await GetAllAsync();
        Assert.Empty(graph.Events);
        Assert.Empty(graph.Relationships);
    }

    [Fact]
    public async Task DeleteAll_OnEmptyGraph_ReturnsZeros()
    {
        var deleted = await DeleteAllAsync();

        Assert.Equal(0, deleted.DeletedNodes);
        Assert.Equal(0, deleted.DeletedRelations);
    }

    [Fact]
    public async Task DeleteAll_IsIdempotent_AndKeepsSearchIndexUsable()
    {
        await CreateEventAsync("Открытие", "открытие");

        await DeleteAllAsync();
        await DeleteAllAsync();

        Assert.Empty(await SearchAsync(["открытие"]));

        var id = await CreateEventAsync("Война", "война");
        var results = await SearchAsync(["война"]);
        Assert.Equal(id, Assert.Single(results).Id);
    }
}
