using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Projects;

/// <summary>Phase 01 use cases for projects. Moved to CQRS handlers in phase 02.</summary>
public sealed class ProjectService
{
    private readonly IProjectRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public ProjectService(IProjectRepository repository, IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<Result<Guid>> CreateAsync(
        string? name,
        string? description,
        CancellationToken cancellationToken)
    {
        Project project;
        try
        {
            project = Project.Create(Guid.CreateVersion7(), name, description, _timeProvider.GetUtcNow());
        }
        catch (DomainException ex)
        {
            return Error.Validation(ex.Code, ex.Message);
        }

        _repository.Add(project);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return project.Id;
    }

    public async Task<Result> UpdateAsync(
        Guid id,
        string? name,
        string? description,
        byte[]? expectedRowVersion,
        CancellationToken cancellationToken)
    {
        if (expectedRowVersion is null || expectedRowVersion.Length == 0)
        {
            return Error.PreconditionRequired("project.if_match.required", "If-Match is required.");
        }

        var project = await _repository.GetByIdAsync(id, cancellationToken);
        if (project is null)
        {
            return ProjectNotFound();
        }

        try
        {
            project.Update(name, description);
        }
        catch (DomainException ex)
        {
            return Error.Validation(ex.Code, ex.Message);
        }

        _repository.SetExpectedRowVersion(project, expectedRowVersion);

        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> DeleteAsync(
        Guid id,
        byte[]? expectedRowVersion,
        CancellationToken cancellationToken)
    {
        if (expectedRowVersion is null || expectedRowVersion.Length == 0)
        {
            return Error.PreconditionRequired("project.if_match.required", "If-Match is required.");
        }

        var project = await _repository.GetByIdAsync(id, cancellationToken);
        if (project is null)
        {
            return ProjectNotFound();
        }

        _repository.SetExpectedRowVersion(project, expectedRowVersion);
        _repository.Remove(project);

        return await SaveAsync(cancellationToken);
    }

    private async Task<Result> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (ConcurrencyConflictException)
        {
            return Error.PreconditionFailed(
                "project.version_mismatch",
                "The project was modified by another request.");
        }
    }

    private static Error ProjectNotFound() =>
        Error.NotFound("project.not_found", "Project was not found.");
}
