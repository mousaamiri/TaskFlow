using MediatR;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Abstractions;

/// <summary>A read use case that returns a value and never changes state.</summary>
public interface IQuery<TResponse> : IRequest<Result<TResponse>>;
