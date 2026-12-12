using System.Net;
using System.Net.Http.Json;
using WebApi.Dtos;

namespace WebApi.E2eTests.Infrastructure;

/// <summary>
/// Base class for e2e tests: resets the history database before every test and exposes small API helpers
/// (<c>/History/GetAll</c>, <c>/History/Search</c>, <c>/History/AddNodesAndEdges</c>, <c>/History/DeleteAll</c>).
/// </summary>
[Collection(Neo4jE2eCollection.Name)]
public abstract class E2eTestBase : IAsyncLifetime
{
    private readonly Neo4jE2eFixture _fixture;

    protected E2eTestBase(Neo4jE2eFixture fixture)
    {
        _fixture = fixture;
    }

    protected HttpClient Client => _fixture.Client;

    /// <summary>Every test starts from an empty graph (constraints and indexes are kept).</summary>
    public Task InitializeAsync() => _fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    protected static DtoPureHistoryEvent EventDto(Guid id, string title, params string[] keywords) => new(
        id,
        new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        new DateTime(1999, 12, 31, 0, 0, 0, DateTimeKind.Utc),
        keywords,
        title,
        $"{title} description");

    protected async Task<DtoAddNodesAndEdgesResult> AddNodesAndEdgesAsync(DtoAddNodesAndEdgesInput input)
    {
        var response = await Client.PostAsJsonAsync("/History/AddNodesAndEdges", input);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DtoAddNodesAndEdgesResult>())!;
    }

    /// <summary>Creates one event through the API and returns its server id.</summary>
    protected async Task<Guid> CreateEventAsync(string title, params string[] keywords)
    {
        var clientId = Guid.NewGuid();
        var result = await AddNodesAndEdgesAsync(new DtoAddNodesAndEdgesInput(
            [EventDto(clientId, title, keywords)]));

        Assert.True(result.EventIds.TryGetValue(clientId, out var serverId), "The server id mapping is missing.");
        return serverId;
    }

    protected async Task<DtoEventsAndRelationships> GetAllAsync()
    {
        var response = await Client.GetAsync("/History/GetAll");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DtoEventsAndRelationships>())!;
    }

    protected async Task<DtoPureHistoryEvent[]> SearchAsync(string[] keywords, bool matchAll = true, int limit = 50)
    {
        var query = string.Join("&", keywords.Select(keyword => $"Keywords={Uri.EscapeDataString(keyword)}"));
        var url = $"/History/Search?{query}&MatchAll={(matchAll ? "true" : "false")}&Limit={limit}";

        var response = await Client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DtoPureHistoryEvent[]>())!;
    }

    protected async Task<DtoDeleteAllResult> DeleteAllAsync()
    {
        var response = await Client.DeleteAsync("/History/DeleteAll");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DtoDeleteAllResult>())!;
    }
}
