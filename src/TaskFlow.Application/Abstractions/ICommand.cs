using MediatR;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Abstractions;

/// <summary>A write use case that changes state and reports only the outcome.</summary>
public interface ICommand : IRequest<Result>;

/// <summary>A write use case that changes state and returns a value on success.</summary>
public interface ICommand<TResponse> : IRequest<Result<TResponse>>;
