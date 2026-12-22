using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Contracts;

public sealed record ProjectMemberDto(
    Guid ProjectId,
    Guid UserId,
    ProjectResponsibility Responsibility,
    bool IsActive,
    DateTimeOffset JoinedAtUtc,
    byte[] RowVersion);
