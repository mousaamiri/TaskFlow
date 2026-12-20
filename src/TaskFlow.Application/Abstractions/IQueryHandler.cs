using MediatR;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Abstractions;

/// <summary>Handles an <see cref="IQuery{TResponse}"/> and returns its result.</summary>
public interface IQueryHandler<in TQuery, TResponse> : IRequestHandler<TQuery, Result<TResponse>>
    where TQuery : IQuery<TResponse>;
