using FluentValidation;

namespace TaskFlow.Application.Common;

/// <summary>
/// Lets a FluentValidation rule publish the same typed <see cref="Error"/> a handler would return, so
/// failures that are not plain 400 shape errors (such as a missing 428 precondition) keep their type.
/// </summary>
internal static class ValidationRuleExtensions
{
    internal static IRuleBuilderOptions<T, TProperty> WithError<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule,
        Error error) =>
        rule
            .WithErrorCode(error.Code)
            .WithMessage(error.Message)
            .WithState(_ => (object)error);
}
