using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Tasks;

/// <summary>
/// A task owned by one project. The project id and creator are immutable after creation; assignee and
/// status only change through their dedicated domain operations, never through a direct entity bind.
/// </summary>
public sealed class TaskItem
{
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 4000;
    public const int MaxReopenReasonLength = 500;

    // Required by EF Core.
    private TaskItem()
    {
        Title = null!;
    }

    private TaskItem(
        Guid id,
        Guid projectId,
        string title,
        string? description,
        Guid createdBy,
        Guid? assigneeId,
        DateTimeOffset? dueAtUtc,
        DateTimeOffset nowUtc)
    {
        Id = id;
        ProjectId = projectId;
        Title = title;
        Description = description;
        Status = TaskItemStatus.Todo;
        CreatedBy = createdBy;
        AssigneeId = assigneeId;
        DueAtUtc = dueAtUtc;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid ProjectId { get; private set; }

    public string Title { get; private set; }

    public string? Description { get; private set; }

    public TaskItemStatus Status { get; private set; }

    public Guid? AssigneeId { get; private set; }

    /// <summary>Set from the authenticated actor at creation; never accepted from the request body.</summary>
    public Guid CreatedBy { get; private set; }

    public DateTimeOffset? DueAtUtc { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public DateTimeOffset? ReopenedAtUtc { get; private set; }

    public string? LastReopenReason { get; private set; }

    /// <summary>Optimistic concurrency token maintained by the database.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public static TaskItem Create(
        Guid id,
        Guid projectId,
        string? title,
        string? description,
        Guid createdBy,
        Guid? assigneeId,
        DateTimeOffset? dueAtUtc,
        DateTimeOffset nowUtc)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("task.id.empty", "Task id must not be empty.");
        }

        if (projectId == Guid.Empty)
        {
            throw new DomainException("task.project_id.empty", "Project id must not be empty.");
        }

        if (createdBy == Guid.Empty)
        {
            throw new DomainException("task.created_by.empty", "Creator id must not be empty.");
        }

        EnsureAssignee(assigneeId);

        return new TaskItem(
            id,
            projectId,
            NormalizeTitle(title),
            NormalizeDescription(description),
            createdBy,
            assigneeId,
            NormalizeDueAt(dueAtUtc),
            nowUtc.ToUniversalTime());
    }

    public void UpdateDetails(
        string? title,
        string? description,
        DateTimeOffset? dueAtUtc,
        DateTimeOffset nowUtc)
    {
        if (Status == TaskItemStatus.Done)
        {
            throw new DomainException("task.update.done", "A completed task cannot be edited; reopen it first.");
        }

        var newTitle = NormalizeTitle(title);
        var newDescription = NormalizeDescription(description);
        var newDueAt = NormalizeDueAt(dueAtUtc);

        Title = newTitle;
        Description = newDescription;
        DueAtUtc = newDueAt;
        UpdatedAtUtc = nowUtc.ToUniversalTime();
    }

    public void Assign(Guid? assigneeId, DateTimeOffset nowUtc)
    {
        if (Status == TaskItemStatus.Done)
        {
            throw new DomainException("task.assign.done", "A completed task cannot be reassigned; reopen it first.");
        }

        EnsureAssignee(assigneeId);

        AssigneeId = assigneeId;
        UpdatedAtUtc = nowUtc.ToUniversalTime();
    }

    public void ChangeStatus(TaskItemStatus next, DateTimeOffset nowUtc)
    {
        if (!Enum.IsDefined(next))
        {
            throw new DomainException("task.status.invalid", "Task status is invalid.");
        }

        if (Status == TaskItemStatus.Done && next == TaskItemStatus.Todo)
        {
            throw new DomainException(
                "task.status.reopen_required",
                "A completed task must be reopened through the reopen operation.");
        }

        var allowed = (Status, next) is
            (TaskItemStatus.Todo, TaskItemStatus.InProgress)
            or (TaskItemStatus.InProgress, TaskItemStatus.Done);

        if (!allowed)
        {
            throw new DomainException(
                "task.status.transition_invalid",
                $"Transition from {Status} to {next} is not allowed.");
        }

        Status = next;
        UpdatedAtUtc = nowUtc.ToUniversalTime();
    }

    public void Reopen(string? reason, DateTimeOffset nowUtc)
    {
        if (Status != TaskItemStatus.Done)
        {
            throw new DomainException("task.reopen.not_done", "Only a completed task can be reopened.");
        }

        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainException("task.reopen.reason_required", "A reopen reason is required.");
        }

        if (trimmed.Length > MaxReopenReasonLength)
        {
            throw new DomainException(
                "task.reopen.reason_too_long",
                $"Reopen reason must not exceed {MaxReopenReasonLength} characters.");
        }

        Status = TaskItemStatus.Todo;
        LastReopenReason = trimmed;
        ReopenedAtUtc = nowUtc.ToUniversalTime();
        UpdatedAtUtc = nowUtc.ToUniversalTime();
    }

    private static string NormalizeTitle(string? title)
    {
        var trimmed = title?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainException("task.title.empty", "Task title must not be blank.");
        }

        if (trimmed.Length > MaxTitleLength)
        {
            throw new DomainException(
                "task.title.too_long",
                $"Task title must not exceed {MaxTitleLength} characters.");
        }

        return trimmed;
    }

    private static string? NormalizeDescription(string? description)
    {
        var trimmed = description?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > MaxDescriptionLength)
        {
            throw new DomainException(
                "task.description.too_long",
                $"Task description must not exceed {MaxDescriptionLength} characters.");
        }

        return trimmed;
    }

    private static DateTimeOffset? NormalizeDueAt(DateTimeOffset? dueAtUtc)
    {
        if (dueAtUtc is not { } due)
        {
            return null;
        }

        if (due.Offset != TimeSpan.Zero)
        {
            throw new DomainException("task.due_at.not_utc", "Due date must be expressed in UTC.");
        }

        return due;
    }

    private static void EnsureAssignee(Guid? assigneeId)
    {
        if (assigneeId == Guid.Empty)
        {
            throw new DomainException("task.assignee.empty", "Assignee id must not be empty.");
        }
    }
}
