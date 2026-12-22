using FluentValidation;

namespace TaskFlow.Application.Projects.Members.Queries.GetProjectMembers;

public sealed class GetProjectMembersQueryValidator : AbstractValidator<GetProjectMembersQuery>
{
    public GetProjectMembersQueryValidator()
    {
        RuleFor(query => query.Offset)
            .Must(offset => offset is null or >= 0)
            .WithMessage("Offset must be zero or greater.")
            .WithErrorCode("paging.offset.invalid");

        RuleFor(query => query.PageSize)
            .Must(pageSize => pageSize is null or (>= 1 and <= GetProjectMembersQuery.MaxPageSize))
            .WithMessage($"Page size must be between 1 and {GetProjectMembersQuery.MaxPageSize}.")
            .WithErrorCode("paging.page_size.invalid");
    }
}
