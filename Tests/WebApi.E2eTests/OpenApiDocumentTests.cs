using System.Net;
using System.Text.Json;
using WebApi.E2eTests.Infrastructure;

namespace WebApi.E2eTests;

/// <summary>
/// Guards the generated OpenAPI documents: workarounds for the .NET 9 schema generator bug and
/// parity between <c>/openapi/v1.json</c> (MapOpenApi) and <c>/swagger/v1/swagger.json</c> (Swashbuckle).
/// </summary>
public class OpenApiDocumentTests : E2eTestBase
{
    public OpenApiDocumentTests(Neo4jE2eFixture fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task OpenApi_RepeatedRelationArraysKeepDtoRelationReferences()
    {
        using var document = await GetOpenApiDocumentAsync();

        var groups = Schemas(document)
            .GetProperty("DtoRelationsToAdd")
            .GetProperty("properties");

        Assert.Equal(5, groups.EnumerateObject().Count());
        foreach (var group in groups.EnumerateObject())
        {
            Assert.Equal(
                "#/components/schemas/DtoRelation",
                group.Value.GetProperty("items").GetProperty("$ref").GetString());
        }
    }

    [Fact]
    public async Task Documents_HaveSameOperationIdsAndSingleJsonRequestContentType()
    {
        using var openApi = await GetOpenApiDocumentAsync();
        using var swagger = await GetSwaggerDocumentAsync();

        var expectedOperationIds = new Dictionary<string, string>
        {
            ["/History/Search"] = "Search",
            ["/History/GetAll"] = "GetAll",
            ["/History/AddNodesAndEdges"] = "AddNodesAndEdges",
        };

        foreach (var (path, operationId) in expectedOperationIds)
        {
            Assert.Equal(operationId, Operation(openApi, path).GetProperty("operationId").GetString());
            Assert.Equal(operationId, Operation(swagger, path).GetProperty("operationId").GetString());
        }

        foreach (var document in new[] { openApi, swagger })
        {
            var requestBody = Operation(document, "/History/AddNodesAndEdges").GetProperty("requestBody");

            Assert.True(requestBody.GetProperty("required").GetBoolean());
            Assert.Equal(["application/json"], requestBody.GetProperty("content").EnumerateObject().Select(c => c.Name));
        }
    }

    [Fact]
    public async Task Documents_AgreeOnRequiredProperties()
    {
        using var openApi = await GetOpenApiDocumentAsync();
        using var swagger = await GetSwaggerDocumentAsync();

        var openApiSchemas = Schemas(openApi);
        var swaggerSchemas = Schemas(swagger);

        Assert.Equal(
            Names(openApiSchemas),
            Names(swaggerSchemas));

        foreach (var schema in openApiSchemas.EnumerateObject())
        {
            Assert.Equal(
                RequiredProperties(schema.Value),
                RequiredProperties(swaggerSchemas.GetProperty(schema.Name)));
        }
    }

    private async Task<JsonDocument> GetOpenApiDocumentAsync() => await GetDocumentAsync("/openapi/v1.json");

    private async Task<JsonDocument> GetSwaggerDocumentAsync() => await GetDocumentAsync("/swagger/v1/swagger.json");

    private async Task<JsonDocument> GetDocumentAsync(string path)
    {
        var response = await Client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static JsonElement Schemas(JsonDocument document) =>
        document.RootElement.GetProperty("components").GetProperty("schemas");

    private static JsonElement Operation(JsonDocument document, string path) =>
        document.RootElement.GetProperty("paths").GetProperty(path).EnumerateObject().Single().Value;

    private static string[] Names(JsonElement schemas) =>
        schemas.EnumerateObject().Select(schema => schema.Name).Order().ToArray();

    private static string[] RequiredProperties(JsonElement schema) =>
        schema.TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(name => name.GetString()!).Order().ToArray()
            : [];
}
