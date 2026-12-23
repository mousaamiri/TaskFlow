using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;

namespace TaskFlow.API.Common;

/// <summary>
/// The MVC anti-forgery filter short-circuits with a 400 result instead of throwing, so the exception middleware
/// never sees it. On .NET 10 that result is an <see cref="ObjectResult"/> wrapping a plain <see cref="ProblemDetails"/>
/// (older runtimes use <see cref="IAntiforgeryValidationFailedResult"/>). This always-run filter converts it into the
/// project's stable <c>auth.csrf_invalid</c> problem contract.
/// </summary>
internal sealed class AntiforgeryProblemResultFilter : IAlwaysRunResultFilter, IOrderedFilter
{
    // MVC's ClientErrorResultFilter (order -2000) would otherwise turn the bare 400 result into a generic
    // ProblemDetails before this filter sees it, so run earlier than that.
    public int Order => -3000;

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!IsAntiforgeryFailure(context))
        {
            return;
        }

        var problem = ApiProblem.Create(
            StatusCodes.Status400BadRequest,
            "auth.csrf_invalid",
            "The anti-forgery token is missing or invalid.",
            context.HttpContext);

        context.Result = new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentTypes = { ApiProblem.ContentType },
        };
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private static bool IsAntiforgeryFailure(ResultExecutingContext context)
    {
        if (context.Result is IAntiforgeryValidationFailedResult)
        {
            return true;
        }

        return context.Result is ObjectResult { Value: ProblemDetails problem }
            && problem is not ValidationProblemDetails
            && problem.Status == StatusCodes.Status400BadRequest
            && !problem.Extensions.ContainsKey("code")
            && context.ActionDescriptor.EndpointMetadata.OfType<ValidateAntiForgeryTokenAttribute>().Any();
    }
}
