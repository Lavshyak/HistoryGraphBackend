using System.Reflection;
using System.Text.Json;
using DbThings;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.OpenApi.Models;
using WebApi.OpenApi;

Console.WriteLine("Program.cs start");

var builder = WebApplication.CreateBuilder(args);

T GetRequiredConfigurationValue<T>(string key)
{
    return builder.Configuration.GetValue<T?>(key) ?? throw new InvalidOperationException();
}

#region AddServices

{
    var config = builder.Configuration;

    Neo4jConnectionConfig historyConfig;
    {
        var section = config.GetRequiredSection("NEO4J:HISTORY");
        historyConfig = new Neo4jConnectionConfig(
            section["URI"] ?? throw new InvalidOperationException("NEO4J:HISTORY:URI"),
            section["USER"] ?? throw new InvalidOperationException("NEO4J:HISTORY:USER"),
            section["PASSWORD"] ?? throw new InvalidOperationException("NEO4J:HISTORY:PASSWORD")
        );
    }
    Neo4jConnectionConfig migrationsConfig;
    {
        var section = config.GetRequiredSection("NEO4J:MIGRATIONS");
        migrationsConfig = new Neo4jConnectionConfig(
            section["URI"] ?? throw new InvalidOperationException("NEO4J:MIGRATIONS:URI"),
            section["USER"] ?? throw new InvalidOperationException("NEO4J:MIGRATIONS:USER"),
            section["PASSWORD"] ?? throw new InvalidOperationException("NEO4J:MIGRATIONS:PASSWORD")
        );
    }

    builder.Services.AddDbThings(historyConfig, migrationsConfig);
}

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options =>
{
    // Both workarounds keep /openapi/v1.json in sync with /swagger/v1/swagger.json.
    options.AddSchemaTransformer(OpenApiWorkarounds.RestoreArrayItemReferences);
    options.AddOperationTransformer(OpenApiWorkarounds.AssignOperationId);
    options.AddOperationTransformer(OpenApiWorkarounds.NormalizeRequestContent);
});
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "HistoryGraph API",
        Version = "v1",
        Description =
            "Backend for the HistoryGraph service: historical events as a graph " +
            "(nodes = history events, edges = relations between them). " +
            "Sources of truth: `GET /History/Search` (full-text keyword search) " +
            "and `GET /History/GetAll` (whole graph in one response).",
    });

    // Descriptions come from XML comments (see <GenerateDocumentationFile> in WebApi.csproj).
    var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);
    }

    // Keep operations grouped by controller (History/Search, History/GetAll, ...).
    options.TagActionsBy(api => [api.ActionDescriptor.RouteValues["controller"] ?? "default"]);

    // <Nullable>enable</Nullable> in WebApi.csproj: non-nullable members become required and not nullable.
    options.SupportNonNullableReferenceTypes();
    options.NonNullableReferenceTypesAsRequired();
    options.SchemaFilter<RequiredNonNullableValueTypesSchemaFilter>();

    // Same operationId contract as /openapi/v1.json: Search, GetAll, AddNodesAndEdges.
    options.CustomOperationIds(OpenApiWorkarounds.GetOperationId);

    // Advertise only application/json for request bodies (MVC also accepts text/json and application/*+json).
    options.OperationFilter<JsonRequestContentTypeOperationFilter>();
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        var originsJson = GetRequiredConfigurationValue<string>("Cors:DefaultPolicy:OriginsJsonArray");
        var origins = JsonSerializer.Deserialize<string[]>(originsJson) ?? throw new InvalidOperationException();
        policy.WithOrigins(origins);
    });
});

#endregion AddServices

var app = builder.Build();

#region AppConfiguration

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger(c =>
    {
        c.PreSerializeFilters.Add((swagger, httpReq) =>
        {
            var scheme = httpReq.Headers["X-Forwarded-Proto"];
            if (string.IsNullOrWhiteSpace(scheme))
                scheme = httpReq.Scheme;

            swagger.Servers = new List<OpenApiServer>
            {
                new OpenApiServer
                    { Url = $"{scheme}://{httpReq.Host.Value}/{httpReq.Headers["X-Forwarded-Prefix"]}" },
                new OpenApiServer
                    { Url = $"http://{httpReq.Host.Value}/{httpReq.Headers["X-Forwarded-Prefix"]}" },
                new OpenApiServer
                    { Url = $"https://{httpReq.Host.Value}/{httpReq.Headers["X-Forwarded-Prefix"]}" }
            };
        });
    });
    app.UseSwaggerUI(options => { options.SwaggerEndpoint("v1/swagger.json", "My API V1"); });
}

//app.UseHttpsRedirection();

app.UseCors();

app.UseAuthorization();

app.MapControllers();

// Migrations touch Neo4j at startup. They can be disabled for offline runs
// (e.g. generating OpenAPI/Swagger without a database): Migrations__RunOnStartup=false
if (app.Configuration.GetValue("Migrations:RunOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    var migrations = scope.ServiceProvider.GetRequiredService<MigrationsService>();
    await migrations.Migrate();
}

#endregion AppConfiguration

app.Run();

// Required by WebApplicationFactory<Program> in the e2e test project: top-level statements
// generate an internal Program class, the tests need it to be public.
public partial class Program;