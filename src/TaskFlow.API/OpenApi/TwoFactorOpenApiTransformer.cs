using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TaskFlow.API.Controllers;

namespace TaskFlow.API.OpenApi;

/// <summary>
/// Documents the two-step login response alternatives and the phase-10 two-factor endpoints. The login
/// endpoint returns either a session or a two-factor challenge with the same 200 status, so the response
/// schema is expressed as a <c>oneOf</c> of both contracts.
/// </summary>
internal sealed class TwoFactorOpenApiTransformer : IOpenApiOperationTransformer
{
    private const string LoginResponseSchema = "LoginResponse";
    private const string ChallengeResponseSchema = "TwoFactorChallengeResponse";

    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor actionDescriptor
            || actionDescriptor.ControllerTypeInfo.AsType() != typeof(AuthController))
        {
            return Task.CompletedTask;
        }

        if (string.Equals(actionDescriptor.ActionName, nameof(AuthController.Login), StringComparison.Ordinal))
        {
            if (context.Document is not null)
            {
                AddLoginResponseAlternatives(operation, context.Document);
            }
        }
        else if (TwoFactorDescriptions.TryGetValue(actionDescriptor.ActionName, out var description))
        {
            operation.Description = string.IsNullOrEmpty(operation.Description)
                ? description
                : $"{operation.Description} {description}";
        }

        return Task.CompletedTask;
    }

    private static readonly Dictionary<string, string> TwoFactorDescriptions = new(StringComparer.Ordinal)
    {
        [nameof(AuthController.CompleteTwoFactorLogin)] =
            "Completes a two-factor login challenge with a TOTP or recovery code and issues a session.",
        [nameof(AuthController.BeginTwoFactorEnrollment)] =
            "Starts mandatory two-factor enrollment for a privileged account using its challenge token.",
        [nameof(AuthController.ConfirmTwoFactorEnrollment)] =
            "Confirms mandatory two-factor enrollment and issues a session with recovery codes.",
        [nameof(AuthController.BeginTwoFactorSetup)] =
            "Starts authenticator setup for the signed-in user; requires re-authentication with the password.",
        [nameof(AuthController.ConfirmTwoFactorSetup)] =
            "Confirms authenticator setup and returns the one-time recovery codes.",
        [nameof(AuthController.RegenerateRecoveryCodes)] =
            "Replaces the recovery codes for the signed-in user; requires re-authentication with the password.",
        [nameof(AuthController.DisableTwoFactor)] =
            "Disables two-factor authentication for a non-mandatory account; requires password and code.",
    };

    private static void AddLoginResponseAlternatives(OpenApiOperation operation, OpenApiDocument document)
    {
        if (operation.Responses is null
            || !operation.Responses.TryGetValue("200", out var response)
            || response is not OpenApiResponse concreteResponse
            || concreteResponse.Content is null)
        {
            return;
        }

        var jsonContent = concreteResponse.Content
            .FirstOrDefault(entry => entry.Key.StartsWith("application/json", StringComparison.OrdinalIgnoreCase));
        if (jsonContent.Value is null)
        {
            return;
        }

        jsonContent.Value.Schema = new OpenApiSchema
        {
            OneOf =
            [
                new OpenApiSchemaReference(LoginResponseSchema, document, null!),
                new OpenApiSchemaReference(ChallengeResponseSchema, document, null!),
            ],
        };
    }
}
