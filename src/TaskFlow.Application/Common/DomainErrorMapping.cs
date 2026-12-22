using TaskFlow.Domain.Common;

namespace TaskFlow.Application.Common;

/// <summary>Maps domain invariant failures to the stable API error category for each code family.</summary>
internal static class DomainErrorMapping
{
    internal static Error ToError(DomainException exception) => exception.Code switch
    {
        "member.inactive" or "member.already_inactive" or "member.already_active" => Error.Conflict(exception.Code, exception.Message),
        "task.update.done" or "task.assign.done" or "task.status.reopen_required"
            or "task.status.transition_invalid" or "task.reopen.not_done" => Error.Conflict(exception.Code, exception.Message),
        _ => Error.Validation(exception.Code, exception.Message),
    };
}
