using FluentValidation;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tasks.Queries.GetMyTasks;

public sealed class GetMyTasksQueryValidator : AbstractValidator<GetMyTasksQuery>
{
    public GetMyTasksQueryValidator()
    {
        RuleFor(query => query.Offset)
            .Must(offset => offset is null or >= 0)
            .WithMessage("Offset must be zero or greater.")
            .WithErrorCode("paging.offset.invalid");

        RuleFor(query => query.PageSize)
            .Must(pageSize => pageSize is null or (>= 1 and <= GetMyTasksQuery.MaxPageSize))
            .WithMessage($"Page size must be between 1 and {GetMyTasksQuery.MaxPageSize}.")
            .WithErrorCode("paging.page_size.invalid");

        RuleFor(query => query.Search)
            .Must(search => search is null || search.Trim().Length <= GetMyTasksQuery.MaxSearchLength)
            .WithMessage($"Search must not exceed {GetMyTasksQuery.MaxSearchLength} characters.")
            .WithErrorCode("search.too_long");

        RuleFor(query => query.Status)
            .Must(status => status is null || EnumParsing.TryParseDefined<TaskItemStatus>(status, out _))
            .WithMessage("Task status is invalid.")
            .WithErrorCode("task.status.invalid");
    }
}
