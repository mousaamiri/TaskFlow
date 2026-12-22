using FluentValidation;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tasks.Queries.GetProjectTasks;

public sealed class GetProjectTasksQueryValidator : AbstractValidator<GetProjectTasksQuery>
{
    public GetProjectTasksQueryValidator()
    {
        RuleFor(query => query.Offset)
            .Must(offset => offset is null or >= 0)
            .WithMessage("Offset must be zero or greater.")
            .WithErrorCode("paging.offset.invalid");

        RuleFor(query => query.PageSize)
            .Must(pageSize => pageSize is null or (>= 1 and <= GetProjectTasksQuery.MaxPageSize))
            .WithMessage($"Page size must be between 1 and {GetProjectTasksQuery.MaxPageSize}.")
            .WithErrorCode("paging.page_size.invalid");

        RuleFor(query => query.Search)
            .Must(search => search is null || search.Trim().Length <= GetProjectTasksQuery.MaxSearchLength)
            .WithMessage($"Search must not exceed {GetProjectTasksQuery.MaxSearchLength} characters.")
            .WithErrorCode("search.too_long");

        RuleFor(query => query.Status)
            .Must(status => status is null || EnumParsing.TryParseDefined<TaskItemStatus>(status, out _))
            .WithMessage("Task status is invalid.")
            .WithErrorCode("task.status.invalid");
    }
}
