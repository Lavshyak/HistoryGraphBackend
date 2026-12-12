using System.Reflection;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace WebApi.OpenApi;

/// <summary>
/// Workarounds for known generator issues and for keeping the two generated documents
/// (<c>/openapi/v1.json</c> from <c>MapOpenApi</c> and <c>/swagger/v1/swagger.json</c> from Swashbuckle)
/// consistent: stable operation ids and a single JSON request content type.
/// </summary>
internal static class OpenApiWorkarounds
{
    /// <summary>
    /// Workaround for <see href="https://github.com/dotnet/aspnetcore/issues/61194"/> (fixed only in .NET 10):
    /// when the same complex type is the item type of several arrays, the OpenAPI generator emits
    /// <c>items: {}</c> for every array after the first one. Restores the <c>$ref</c> to the component schema.
    /// </summary>
    /// <remarks>
    /// Example: <c>DtoRelationsToAdd</c> has five <c>DtoRelation[]?</c> properties; without this fix only
    /// <c>continues</c> keeps <c>items: {"$ref": "#/components/schemas/DtoRelation"}</c> and the generated
    /// clients type the other four groups as <c>unknown[]</c>.
    /// </remarks>
    public static Task RestoreArrayItemReferences(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (schema.Properties is not { Count: > 0 } properties || context.JsonTypeInfo.Properties is null)
        {
            return Task.CompletedTask;
        }

        foreach (var jsonProperty in context.JsonTypeInfo.Properties)
        {
            if (!properties.TryGetValue(jsonProperty.Name, out var propertySchema) ||
                propertySchema.Type != "array")
            {
                continue;
            }

            // The generator emits either an empty items schema or an unrooted relative reference
            // (e.g. "#/properties/relations/properties/continues/items") for the repeated types.
            if (!IsEmpty(propertySchema.Items) && !HasUnrootedReference(propertySchema.Items))
            {
                continue;
            }

            var itemType = GetCollectionElementType(jsonProperty.PropertyType);
            if (itemType is null || IsSimple(itemType) || itemType.IsArray || itemType.IsGenericType || !itemType.IsClass)
            {
                continue;
            }

            // Component schemas are named after the CLR type (the generator's default naming).
            propertySchema.Items = new OpenApiSchema
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.Schema,
                    Id = itemType.Name,
                },
            };
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Assigns the MVC action name as <c>operationId</c> (e.g. <c>Search</c>, <c>GetAll</c>,
    /// <c>AddNodesAndEdges</c>) so generated clients do not depend on the route shape.
    /// </summary>
    public static Task AssignOperationId(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(operation.OperationId) &&
            context.Description.ActionDescriptor.RouteValues.TryGetValue("action", out var action) &&
            !string.IsNullOrWhiteSpace(action))
        {
            operation.OperationId = action;
        }

        return Task.CompletedTask;
    }

    /// <summary>Same operationId strategy as <see cref="AssignOperationId"/>, for Swashbuckle.</summary>
    public static string GetOperationId(ApiDescription description) =>
        description.ActionDescriptor.RouteValues["action"]
        ?? throw new InvalidOperationException($"Action {description.ActionDescriptor.Id} has no route action name.");

    /// <summary>
    /// MVC registers several JSON input formatters (<c>application/json</c>, <c>text/json</c>,
    /// <c>application/*+json</c>) and both generators advertise all of them. Clients pick the last one;
    /// keep only <c>application/json</c> in the document, which is the canonical JSON content type.
    /// </summary>
    /// <remarks>MapOpenApi variant; see <see cref="JsonRequestContentTypeOperationFilter"/> for Swashbuckle.</remarks>
    public static Task NormalizeRequestContent(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        KeepOnlyJsonRequestContent(operation);
        return Task.CompletedTask;
    }

    /// <summary>Keeps only <c>application/json</c> in the request body content.</summary>
    public static void KeepOnlyJsonRequestContent(OpenApiOperation operation)
    {
        if (operation.RequestBody?.Content is not { Count: > 1 } content ||
            !content.TryGetValue("application/json", out var jsonContent))
        {
            return;
        }

        content.Clear();
        content["application/json"] = jsonContent;
    }

    private static bool HasUnrootedReference(OpenApiSchema? schema) =>
        schema?.Reference?.Id?.StartsWith("#/", StringComparison.Ordinal) == true;

    private static bool IsEmpty(OpenApiSchema? schema) =>
        schema is null ||
        (schema.Reference is null &&
         string.IsNullOrEmpty(schema.Type) &&
         string.IsNullOrEmpty(schema.Format) &&
         (schema.Properties is null || schema.Properties.Count == 0) &&
         (schema.Enum is null || schema.Enum.Count == 0) &&
         (schema.AllOf is null || schema.AllOf.Count == 0) &&
         (schema.AnyOf is null || schema.AnyOf.Count == 0) &&
         (schema.OneOf is null || schema.OneOf.Count == 0) &&
         schema.Items is null &&
         schema.AdditionalProperties is null &&
         schema.Not is null);

    private static Type? GetCollectionElementType(Type type)
    {
        if (type.IsArray)
        {
            return type.GetElementType();
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return type.GetGenericArguments()[0];
        }

        return type.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            ?.GetGenericArguments()[0];
    }

    private static bool IsSimple(Type type)
    {
        var underlyingType = Nullable.GetUnderlyingType(type);
        if (underlyingType is not null)
        {
            return IsSimple(underlyingType);
        }

        return type.IsPrimitive ||
               type.IsEnum ||
               type == typeof(string) ||
               type == typeof(decimal) ||
               type == typeof(Guid) ||
               type == typeof(DateTime) ||
               type == typeof(DateTimeOffset) ||
               type == typeof(TimeSpan);
    }
}

/// <summary>Swashbuckle variant of <see cref="OpenApiWorkarounds.KeepOnlyJsonRequestContent"/>.</summary>
internal sealed class JsonRequestContentTypeOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context) =>
        OpenApiWorkarounds.KeepOnlyJsonRequestContent(operation);
}

/// <summary>
/// Swashbuckle's <c>NonNullableReferenceTypesAsRequired</c> marks non-nullable reference types as required,
/// but non-nullable value types (for example <c>Guid</c>) still stay optional. MapOpenApi marks every
/// non-nullable member as required, so mirror that here to keep both documents in sync.
/// </summary>
internal sealed class RequiredNonNullableValueTypesSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema.Properties is not { Count: > 0 } properties || context.Type is null)
        {
            return;
        }

        var clrProperties = context.Type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(property => property.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var jsonPropertyName in properties.Keys)
        {
            if (clrProperties.TryGetValue(jsonPropertyName, out var clrProperty) &&
                clrProperty.PropertyType.IsValueType &&
                Nullable.GetUnderlyingType(clrProperty.PropertyType) is null)
            {
                schema.Required.Add(jsonPropertyName);
            }
        }
    }
}
