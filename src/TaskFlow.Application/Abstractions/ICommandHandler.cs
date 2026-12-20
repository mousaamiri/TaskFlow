using MediatR;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Abstractions;

/// <summary>Handles a <see cref="ICommand"/> and returns its outcome.</summary>
public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand, Result>
    where TCommand : ICommand;

/// <summary>Handles an <see cref="ICommand{TResponse}"/> and returns its outcome.</summary>
public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, Result<TResponse>>
    where TCommand : ICommand<TResponse>;
