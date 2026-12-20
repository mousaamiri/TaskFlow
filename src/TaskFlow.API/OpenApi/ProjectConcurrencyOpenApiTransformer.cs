using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;
using TaskFlow.API.Controllers;

namespace TaskFlow.API.OpenApi;

internal sealed class ProjectConcurrencyOpenApiTransformer : IOpenApiOperationTransformer
{
    private const string IfMatchDescription =
        "Copy the ETag returned by GET /api/projects/{id}, including the surrounding double quotes.";

    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor actionDescriptor
            || actionDescriptor.ControllerTypeInfo.AsType() != typeof(ProjectsController))
        {
            return Task.CompletedTask;
        }

        if (string.Equals(actionDescriptor.ActionName, nameof(ProjectsController.GetById), StringComparison.Ordinal))
        {
            AddETagResponseHeader(operation);
        }
        else if (string.Equals(actionDescriptor.ActionName, nameof(ProjectsController.Update), StringComparison.Ordinal)
            || string.Equals(actionDescriptor.ActionName, nameof(ProjectsController.Delete), StringComparison.Ordinal))
        {
            AddIfMatchParameter(operation);
        }

        return Task.CompletedTask;
    }

    private static void AddETagResponseHeader(OpenApiOperation operation)
    {
        if (operation.Responses is null
            || !operation.Responses.TryGetValue("200", out var response)
            || response is not OpenApiResponse concreteResponse)
        {
            return;
        }

        concreteResponse.Headers ??= new Dictionary<string, IOpenApiHeader>();
        if (concreteResponse.Headers.Keys.Any(
                key => string.Equals(key, HeaderNames.ETag, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        concreteResponse.Headers[HeaderNames.ETag] = new OpenApiHeader
        {
            Description = "ETag of the current project version.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        };
    }

    private static void AddIfMatchParameter(OpenApiOperation operation)
    {
        if (operation.Parameters is not null
            && operation.Parameters.Any(
                parameter => string.Equals(parameter.Name, HeaderNames.IfMatch, StringComparison.OrdinalIgnoreCase)
                    && parameter.In == ParameterLocation.Header))
        {
            return;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = HeaderNames.IfMatch,
            In = ParameterLocation.Header,
            Required = true,
            Description = IfMatchDescription,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        });
    }
}
