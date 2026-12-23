using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using TaskFlow.API.Authentication;

namespace TaskFlow.API.OpenApi;

/// <summary>
/// Documents the refresh-cookie security scheme and the anti-forgery header on cookie-based auth operations.
/// </summary>
internal sealed class RefreshSessionOpenApiTransformer(IOptions<RefreshCookieOptions> refreshCookieOptions)
    : IOpenApiDocumentTransformer, IOpenApiOperationTransformer
{
    private const string CookieSchemeName = "RefreshCookie";
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[CookieSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie,
            Name = refreshCookieOptions.Value.Name,
            Description = "HttpOnly refresh-session cookie set by POST /api/auth/login and rotated by POST /api/auth/refresh.",
        };

        return Task.CompletedTask;
    }

    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (!context.Description.ActionDescriptor.EndpointMetadata.OfType<ValidateAntiForgeryTokenAttribute>().Any())
        {
            return Task.CompletedTask;
        }

        operation.Parameters ??= [];
        if (!operation.Parameters.Any(parameter => parameter.Name == CsrfHeaderName))
        {
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = CsrfHeaderName,
                In = ParameterLocation.Header,
                Required = true,
                Description = "Anti-forgery token returned by GET /api/auth/csrf.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }

        var action = context.Description.ActionDescriptor as ControllerActionDescriptor;
        if (action is { ControllerName: "Auth", ActionName: "Refresh" })
        {
            var scheme = new OpenApiSecuritySchemeReference(CookieSchemeName, context.Document, null!);
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement { [scheme] = [] });
        }
        else if (action is { ControllerName: "Auth", ActionName: "Logout" })
        {
            // Logout is idempotent and succeeds even without a refresh cookie, so the cookie is optional here.
            operation.Description = string.IsNullOrEmpty(operation.Description)
                ? "Revokes the session identified by the optional refresh cookie and clears it. Idempotent."
                : $"{operation.Description} The refresh cookie is optional; logout is idempotent.";
        }

        return Task.CompletedTask;
    }
}
