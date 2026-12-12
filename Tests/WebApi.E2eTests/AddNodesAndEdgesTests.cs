using System.Net;
using System.Net.Http.Json;
using WebApi.Dtos;
using WebApi.E2eTests.Infrastructure;

namespace WebApi.E2eTests;

/// <summary>E2E tests for <c>POST /History/AddNodesAndEdges</c>.</summary>
public class AddNodesAndEdgesTests : E2eTestBase
{
    public AddNodesAndEdgesTests(Neo4jE2eFixture fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task AddNodesAndEdges_GeneratesServerId_AndReturnsMapping()
    {
        var clientEventId = Guid.NewGuid();

        var result = await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [EventDto(clientEventId, "Новое событие", "новое")]));

        Assert.True(result.EventIds.TryGetValue(clientEventId, out var serverEventId));
        Assert.NotEqual(Guid.Empty, serverEventId);
        Assert.NotEqual(clientEventId, serverEventId);
        Assert.Empty(result.RelationIds);

        var graph = await GetAllAsync();
        Assert.Equal(serverEventId, Assert.Single(graph.Events).Id);
    }

    [Fact]
    public async Task AddNodesAndEdges_EmptyIdIsCreated_ButNotMapped()
    {
        var result = await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [EventDto(Guid.Empty, "Без клиентского id", "без-id")]));

        Assert.Empty(result.EventIds);

        var graph = await GetAllAsync();
        var graphEvent = Assert.Single(graph.Events);
        Assert.NotEqual(Guid.Empty, graphEvent.Id);
        Assert.Equal("Без клиентского id", graphEvent.Title);
    }

    [Fact]
    public async Task AddNodesAndEdges_TranslatesClientRelationEndpoints()
    {
        var fromClientId = Guid.NewGuid();
        var toClientId = Guid.NewGuid();
        var relationClientId = Guid.NewGuid();

        var result = await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [EventDto(fromClientId, "От", "от"), EventDto(toClientId, "До", "до")],
            new DtoRelationsToAdd(
                Continues: [new DtoRelation(relationClientId, fromClientId, toClientId)])));

        Assert.Equal(2, result.EventIds.Count);
        Assert.True(result.RelationIds.TryGetValue(relationClientId, out var serverRelationId));

        var graph = await GetAllAsync();
        var relationship = Assert.Single(graph.Relationships);
        Assert.Equal("CONTINUE", relationship.Label);
        Assert.Equal(serverRelationId, relationship.Id);
        Assert.Equal(result.EventIds[fromClientId], relationship.FromId);
        Assert.Equal(result.EventIds[toClientId], relationship.ToId);
    }

    [Fact]
    public async Task AddNodesAndEdges_ExistingIdKeepsExistingData_AndIsNotRemapped()
    {
        var serverEventId = await CreateEventAsync("Оригинал", "оригинал");

        var result = await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [EventDto(serverEventId, "Перезапись", "другое")]));

        Assert.Empty(result.EventIds);

        var graph = await GetAllAsync();
        var graphEvent = Assert.Single(graph.Events);
        Assert.Equal(serverEventId, graphEvent.Id);
        Assert.Equal("Оригинал", graphEvent.Title);
    }

    [Fact]
    public async Task AddNodesAndEdges_DuplicateIds_ReturnBadRequest_AndWriteNothing()
    {
        var duplicateId = Guid.NewGuid();
        var input = new DtoAddNodesAndEdgesInput(
            [EventDto(duplicateId, "Первый", "первый"), EventDto(duplicateId, "Второй", "второй")]);

        var response = await Client.PostAsJsonAsync("/History/AddNodesAndEdges", input);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var graph = await GetAllAsync();
        Assert.Empty(graph.Events);
    }

    [Fact]
    public async Task AddNodesAndEdges_RelationWithUnknownEndpoint_IsSkipped()
    {
        var existingEventId = await CreateEventAsync("Есть", "есть");

        await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [],
            new DtoRelationsToAdd(
                Continues: [new DtoRelation(Guid.NewGuid(), existingEventId, Guid.NewGuid())])));

        var graph = await GetAllAsync();
        Assert.Single(graph.Events);
        Assert.Empty(graph.Relationships);
    }
}
