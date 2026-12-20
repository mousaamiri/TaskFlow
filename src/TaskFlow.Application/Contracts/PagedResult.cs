namespace TaskFlow.Application.Contracts;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Offset, int PageSize, int TotalCount);
