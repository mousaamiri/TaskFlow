using TaskFlow.Application.Common;

namespace TaskFlow.Application.Abstractions;

public interface IValidator<in TRequest> { IReadOnlyList<Error> Validate(TRequest request); }
