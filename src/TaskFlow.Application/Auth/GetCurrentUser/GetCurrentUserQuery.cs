using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth.GetCurrentUser;

/// <summary>Reads the authenticated caller from the current JWT principal (not from the database).</summary>
public sealed record GetCurrentUserQuery : IQuery<CurrentUserDto>;
