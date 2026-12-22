using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;
using TaskFlow.API.Controllers;

namespace TaskFlow.API.OpenApi;

internal sealed class ProjectConcurrencyOpenApiTransformer : IOpenApiOperationTransformer
{
    private const string ProjectIfMatchDescription =
        "Copy the ETag returned by GET /api/projects/{id}, including the surrounding double quotes.";

    private const string TaskIfMatchDescription =
        "Copy the ETag returned by GET /api/projects/{projectId}/tasks/{taskId} or the task's etag field, including the surrounding double quotes.";

    private const string MemberIfMatchDescription =
        "Copy the etag field returned by GET /api/projects/{projectId}/members, including the surrounding double quotes.";

    private const string MemberAddIfMatchDescription =
        "Optional for a new member; required when reactivating an inactive member. Copy the active or inactive member's etag field returned by GET /api/projects/{projectId}/members, including the surrounding double quotes.";

    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor actionDescriptor)
        {
            return Task.CompletedTask;
        }

        var controller = actionDescriptor.ControllerTypeInfo.AsType();
        if (controller == typeof(ProjectsController))
        {
            if (string.Equals(actionDescriptor.ActionName, nameof(ProjectsController.GetById), StringComparison.Ordinal))
            {
                AddETagResponseHeader(operation, "ETag of the current project version.");
            }
            else if (string.Equals(actionDescriptor.ActionName, nameof(ProjectsController.Update), StringComparison.Ordinal)
                || string.Equals(actionDescriptor.ActionName, nameof(ProjectsController.Delete), StringComparison.Ordinal))
            {
                AddIfMatchParameter(operation, ProjectIfMatchDescription);
            }
        }
        else if (controller == typeof(ProjectTasksController))
        {
            if (string.Equals(actionDescriptor.ActionName, nameof(ProjectTasksController.GetById), StringComparison.Ordinal))
            {
                AddETagResponseHeader(operation, "ETag of the current task version.");
            }
            else if (string.Equals(actionDescriptor.ActionName, nameof(ProjectTasksController.Update), StringComparison.Ordinal)
                || string.Equals(actionDescriptor.ActionName, nameof(ProjectTasksController.ChangeStatus), StringComparison.Ordinal)
                || string.Equals(actionDescriptor.ActionName, nameof(ProjectTasksController.Assign), StringComparison.Ordinal)
                || string.Equals(actionDescriptor.ActionName, nameof(ProjectTasksController.Reopen), StringComparison.Ordinal))
            {
                AddIfMatchParameter(operation, TaskIfMatchDescription);
            }
        }
        else if (controller == typeof(ProjectMembersController))
        {
            if (string.Equals(actionDescriptor.ActionName, nameof(ProjectMembersController.Add), StringComparison.Ordinal))
            {
                AddIfMatchParameter(operation, MemberAddIfMatchDescription, required: false);
            }
            else if (string.Equals(actionDescriptor.ActionName, nameof(ProjectMembersController.ChangeRole), StringComparison.Ordinal)
                || string.Equals(actionDescriptor.ActionName, nameof(ProjectMembersController.Deactivate), StringComparison.Ordinal))
            {
                AddIfMatchParameter(operation, MemberIfMatchDescription);
            }
        }

        return Task.CompletedTask;
    }

    private static void AddETagResponseHeader(OpenApiOperation operation, string description)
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
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        };
    }

    private static void AddIfMatchParameter(OpenApiOperation operation, string description, bool required = true)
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
            Required = required,
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        });
    }
}
