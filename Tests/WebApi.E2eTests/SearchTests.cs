using WebApi.E2eTests.Infrastructure;

namespace WebApi.E2eTests;

/// <summary>E2E tests for <c>GET /History/Search</c> (Lucene full-text index on event keywords).</summary>
public class SearchTests : E2eTestBase
{
    public SearchTests(Neo4jE2eFixture fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task Search_MatchesCaseInsensitiveAndStemmedKeyword()
    {
        var expectedId = await CreateEventAsync("Открытие", "открытие", "наука");
        await CreateEventAsync("Война", "война");

        var results = await SearchAsync(["ОТКРЫТИЯ"]);

        var result = Assert.Single(results);
        Assert.Equal(expectedId, result.Id);
        Assert.Equal("Открытие", result.Title);
        Assert.Equal(new[] { "открытие", "наука" }, result.Keywords);
        Assert.Equal(new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc), result.TimeFrom);
        Assert.Equal(new DateTime(1999, 12, 31, 0, 0, 0, DateTimeKind.Utc), result.TimeTo);
    }

    [Fact]
    public async Task Search_MatchAllTrue_RequiresEveryKeyword()
    {
        var bothKeywordsId = await CreateEventAsync("Научное открытие", "наука", "открытие");
        await CreateEventAsync("Только наука", "наука");

        var results = await SearchAsync(["наука", "открытие"], matchAll: true);

        Assert.Equal(bothKeywordsId, Assert.Single(results).Id);
    }

    [Fact]
    public async Task Search_MatchAllFalse_ReturnsEventsWithAnyKeyword()
    {
        await CreateEventAsync("Научное открытие", "наука", "открытие");
        await CreateEventAsync("Только наука", "наука");

        var results = await SearchAsync(["наука", "открытие"], matchAll: false);

        Assert.Equal(2, results.Length);
    }

    [Fact]
    public async Task Search_WithoutKeywords_ReturnsEmptyArray()
    {
        await CreateEventAsync("Событие", "наука");

        var results = await SearchAsync([]);

        Assert.Empty(results);
    }

    [Fact]
    public async Task Search_UnknownKeyword_ReturnsEmptyArray()
    {
        await CreateEventAsync("Событие", "наука");

        var results = await SearchAsync(["космонавтика"]);

        Assert.Empty(results);
    }

    [Fact]
    public async Task Search_RespectsLimit()
    {
        for (var i = 0; i < 3; i++)
        {
            await CreateEventAsync($"Событие {i}", "наука");
        }

        var results = await SearchAsync(["наука"], limit: 2);

        Assert.Equal(2, results.Length);
    }

    [Fact]
    public async Task Search_EscapesLuceneSpecialCharacters()
    {
        var expectedId = await CreateEventAsync("ЭВМ", "компьютер (ЭВМ)");

        // Unescaped parentheses/quotes break the Lucene query; the repository escapes them.
        var results = await SearchAsync(["компьютер (ЭВМ)"]);

        Assert.Equal(expectedId, Assert.Single(results).Id);
    }
}
