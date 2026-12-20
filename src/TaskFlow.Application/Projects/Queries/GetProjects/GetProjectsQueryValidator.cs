using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Queries.GetProjects;

/// <summary>
/// Guards the paging contract of the read use case: offset is a row count and page size stays inside the
/// published range. The defaults are not a validation concern and stay in the handler.
/// </summary>
public sealed class GetProjectsQueryValidator : IValidator<GetProjectsQuery>
{
    public IReadOnlyList<Error> Validate(GetProjectsQuery request)
    {
        var offset = request.Offset ?? 0;
        var pageSize = request.PageSize ?? GetProjectsQuery.DefaultPageSize;

        if (offset < 0)
        {
            return [Error.Validation("paging.offset.invalid", "Offset must be zero or greater.")];
        }

        if (pageSize is < 1 or > GetProjectsQuery.MaxPageSize)
        {
            return
            [
                Error.Validation(
                    "paging.page_size.invalid",
                    $"Page size must be between 1 and {GetProjectsQuery.MaxPageSize}."),
            ];
        }

        return [];
    }
}
