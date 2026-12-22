using FluentValidation;

namespace TaskFlow.Application.Projects.Queries.GetProjects;

/// <summary>
/// Guards the paging contract of the read use case: offset is a row count and page size stays inside the
/// published range. The defaults are not a validation concern and stay in the handler.
/// </summary>
public sealed class GetProjectsQueryValidator
    : AbstractValidator<GetProjectsQuery>
{
    public GetProjectsQueryValidator()
    {
        RuleFor(query => query.Offset)
            .Must(offset => offset is null or >= 0)
            .WithMessage("Offset must be zero or greater.")
            .WithErrorCode("paging.offset.invalid");

        RuleFor(query => query.PageSize)
            .Must(pageSize => pageSize is null or (>= 1 and <= GetProjectsQuery.MaxPageSize))
            .WithMessage($"Page size must be between 1 and {GetProjectsQuery.MaxPageSize}.")
            .WithErrorCode("paging.page_size.invalid");

        RuleFor(query => query.Search)
            .Must(search => search is null || search.Trim().Length <= GetProjectsQuery.MaxSearchLength)
            .WithMessage($"Search must not exceed {GetProjectsQuery.MaxSearchLength} characters.")
            .WithErrorCode("search.too_long");
    }
}
