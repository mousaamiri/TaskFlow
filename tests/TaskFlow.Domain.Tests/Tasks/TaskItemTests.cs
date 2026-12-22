using TaskFlow.Domain.Common;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Domain.Tests.Tasks;

public class TaskItemTests
{
    private static readonly DateTimeOffset Now = new(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid CreatorId = Guid.NewGuid();
    private static readonly Guid AssigneeId = Guid.NewGuid();

    private static TaskItem CreateTask(
        string? title = "Task",
        string? description = null,
        Guid? assigneeId = null,
        DateTimeOffset? dueAtUtc = null) =>
        TaskItem.Create(
            Guid.NewGuid(),
            ProjectId,
            title,
            description,
            CreatorId,
            assigneeId,
            dueAtUtc,
            Now);

    [Fact]
    public void Create_starts_in_todo_with_trimmed_fields_and_utc_timestamps()
    {
        var due = Now.AddDays(2);

        var task = CreateTask("  Ship it ", "  details ", AssigneeId, due);

        Assert.Equal(ProjectId, task.ProjectId);
        Assert.Equal("Ship it", task.Title);
        Assert.Equal("details", task.Description);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
        Assert.Equal(CreatorId, task.CreatedBy);
        Assert.Equal(AssigneeId, task.AssigneeId);
        Assert.Equal(due, task.DueAtUtc);
        Assert.Equal(Now, task.CreatedAtUtc);
        Assert.Equal(Now, task.UpdatedAtUtc);
        Assert.Null(task.ReopenedAtUtc);
        Assert.Null(task.LastReopenReason);
    }

    [Fact]
    public void Create_allows_an_unassigned_task()
    {
        var task = CreateTask();

        Assert.Null(task.AssigneeId);
    }

    [Fact]
    public void Create_rejects_an_empty_id()
    {
        var ex = Assert.Throws<DomainException>(
            () => TaskItem.Create(Guid.Empty, ProjectId, "A", null, CreatorId, null, null, Now));

        Assert.Equal("task.id.empty", ex.Code);
    }

    [Fact]
    public void Create_rejects_an_empty_project_id()
    {
        var ex = Assert.Throws<DomainException>(
            () => TaskItem.Create(Guid.NewGuid(), Guid.Empty, "A", null, CreatorId, null, null, Now));

        Assert.Equal("task.project_id.empty", ex.Code);
    }

    [Fact]
    public void Create_rejects_an_empty_creator_id()
    {
        var ex = Assert.Throws<DomainException>(
            () => TaskItem.Create(Guid.NewGuid(), ProjectId, "A", null, Guid.Empty, null, null, Now));

        Assert.Equal("task.created_by.empty", ex.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_a_blank_title(string? title)
    {
        var ex = Assert.Throws<DomainException>(() => CreateTask(title));

        Assert.Equal("task.title.empty", ex.Code);
    }

    [Fact]
    public void Create_rejects_a_title_longer_than_the_limit()
    {
        var ex = Assert.Throws<DomainException>(() => CreateTask(new string('t', TaskItem.MaxTitleLength + 1)));

        Assert.Equal("task.title.too_long", ex.Code);
    }

    [Fact]
    public void Create_rejects_a_description_longer_than_the_limit()
    {
        var ex = Assert.Throws<DomainException>(
            () => CreateTask(description: new string('d', TaskItem.MaxDescriptionLength + 1)));

        Assert.Equal("task.description.too_long", ex.Code);
    }

    [Fact]
    public void Create_treats_a_blank_description_as_absent()
    {
        var task = CreateTask(description: "   ");

        Assert.Null(task.Description);
    }

    [Fact]
    public void Create_rejects_an_empty_assignee_id()
    {
        var ex = Assert.Throws<DomainException>(() => CreateTask(assigneeId: Guid.Empty));

        Assert.Equal("task.assignee.empty", ex.Code);
    }

    [Fact]
    public void Create_rejects_a_due_date_with_a_non_zero_offset()
    {
        var local = new DateTimeOffset(2025, 1, 2, 5, 34, 5, TimeSpan.FromHours(2));

        var ex = Assert.Throws<DomainException>(() => CreateTask(dueAtUtc: local));

        Assert.Equal("task.due_at.not_utc", ex.Code);
    }

    [Fact]
    public void Create_converts_a_non_utc_creation_time_to_utc()
    {
        var local = new DateTimeOffset(2025, 1, 2, 5, 34, 5, TimeSpan.FromHours(2));

        var task = TaskItem.Create(Guid.NewGuid(), ProjectId, "A", null, CreatorId, null, null, local);

        Assert.Equal(TimeSpan.Zero, task.CreatedAtUtc.Offset);
        Assert.Equal(local.ToUniversalTime(), task.CreatedAtUtc);
    }

    [Fact]
    public void ChangeStatus_walks_todo_to_in_progress_to_done()
    {
        var task = CreateTask();
        var later = Now.AddMinutes(5);

        task.ChangeStatus(TaskItemStatus.InProgress, later);
        Assert.Equal(TaskItemStatus.InProgress, task.Status);
        Assert.Equal(later, task.UpdatedAtUtc);

        task.ChangeStatus(TaskItemStatus.Done, later.AddMinutes(5));
        Assert.Equal(TaskItemStatus.Done, task.Status);
    }

    [Theory]
    [InlineData(TaskItemStatus.Todo, TaskItemStatus.Done)]
    [InlineData(TaskItemStatus.InProgress, TaskItemStatus.Todo)]
    [InlineData(TaskItemStatus.Done, TaskItemStatus.InProgress)]
    public void ChangeStatus_rejects_an_invalid_transition(TaskItemStatus from, TaskItemStatus to)
    {
        var task = CreateTask();
        if (from == TaskItemStatus.InProgress)
        {
            task.ChangeStatus(TaskItemStatus.InProgress, Now);
        }
        else if (from == TaskItemStatus.Done)
        {
            task.ChangeStatus(TaskItemStatus.InProgress, Now);
            task.ChangeStatus(TaskItemStatus.Done, Now);
        }

        var ex = Assert.Throws<DomainException>(() => task.ChangeStatus(to, Now));

        Assert.Equal("task.status.transition_invalid", ex.Code);
        Assert.Equal(from, task.Status);
    }

    [Fact]
    public void ChangeStatus_rejects_done_to_todo_and_requires_reopen()
    {
        var task = CreateTask();
        task.ChangeStatus(TaskItemStatus.InProgress, Now);
        task.ChangeStatus(TaskItemStatus.Done, Now);

        var ex = Assert.Throws<DomainException>(() => task.ChangeStatus(TaskItemStatus.Todo, Now));

        Assert.Equal("task.status.reopen_required", ex.Code);
        Assert.Equal(TaskItemStatus.Done, task.Status);
    }

    [Fact]
    public void ChangeStatus_rejects_an_undefined_status()
    {
        var task = CreateTask();

        var ex = Assert.Throws<DomainException>(() => task.ChangeStatus((TaskItemStatus)99, Now));

        Assert.Equal("task.status.invalid", ex.Code);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
    }

    [Fact]
    public void UpdateDetails_replaces_fields_and_stamps_updated_at()
    {
        var task = CreateTask();
        var due = Now.AddDays(1);
        var later = Now.AddMinutes(10);

        task.UpdateDetails("  New ", "  body ", due, later);

        Assert.Equal("New", task.Title);
        Assert.Equal("body", task.Description);
        Assert.Equal(due, task.DueAtUtc);
        Assert.Equal(later, task.UpdatedAtUtc);
    }

    [Fact]
    public void UpdateDetails_rejects_a_completed_task()
    {
        var task = CreateTask();
        task.ChangeStatus(TaskItemStatus.InProgress, Now);
        task.ChangeStatus(TaskItemStatus.Done, Now);

        var ex = Assert.Throws<DomainException>(() => task.UpdateDetails("New", null, null, Now));

        Assert.Equal("task.update.done", ex.Code);
        Assert.Equal("Task", task.Title);
    }

    [Fact]
    public void UpdateDetails_with_invalid_input_leaves_the_task_unchanged()
    {
        var task = CreateTask("Original", "body", null, null);

        Assert.Throws<DomainException>(() => task.UpdateDetails(" ", "changed", null, Now));
        Assert.Throws<DomainException>(
            () => task.UpdateDetails("New", new string('d', TaskItem.MaxDescriptionLength + 1), null, Now));

        Assert.Equal("Original", task.Title);
        Assert.Equal("body", task.Description);
    }

    [Fact]
    public void Assign_sets_and_clears_the_assignee()
    {
        var task = CreateTask();
        var later = Now.AddMinutes(3);

        task.Assign(AssigneeId, later);
        Assert.Equal(AssigneeId, task.AssigneeId);
        Assert.Equal(later, task.UpdatedAtUtc);

        task.Assign(null, later.AddMinutes(1));
        Assert.Null(task.AssigneeId);
    }

    [Fact]
    public void Assign_rejects_an_empty_assignee_id()
    {
        var task = CreateTask();

        var ex = Assert.Throws<DomainException>(() => task.Assign(Guid.Empty, Now));

        Assert.Equal("task.assignee.empty", ex.Code);
        Assert.Null(task.AssigneeId);
    }

    [Fact]
    public void Assign_rejects_a_completed_task()
    {
        var task = CreateTask();
        task.ChangeStatus(TaskItemStatus.InProgress, Now);
        task.ChangeStatus(TaskItemStatus.Done, Now);

        var ex = Assert.Throws<DomainException>(() => task.Assign(AssigneeId, Now));

        Assert.Equal("task.assign.done", ex.Code);
        Assert.Null(task.AssigneeId);
    }

    [Fact]
    public void Reopen_moves_a_done_task_back_to_todo_and_records_the_reason()
    {
        var task = CreateTask();
        task.ChangeStatus(TaskItemStatus.InProgress, Now);
        task.ChangeStatus(TaskItemStatus.Done, Now);
        var later = Now.AddHours(1);

        task.Reopen("  Found a regression  ", later);

        Assert.Equal(TaskItemStatus.Todo, task.Status);
        Assert.Equal("Found a regression", task.LastReopenReason);
        Assert.Equal(later, task.ReopenedAtUtc);
        Assert.Equal(later, task.UpdatedAtUtc);
    }

    [Fact]
    public void Reopen_rejects_a_task_that_is_not_done()
    {
        var task = CreateTask();

        var ex = Assert.Throws<DomainException>(() => task.Reopen("reason", Now));

        Assert.Equal("task.reopen.not_done", ex.Code);
        Assert.Equal(TaskItemStatus.Todo, task.Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Reopen_requires_a_reason(string? reason)
    {
        var task = CreateTask();
        task.ChangeStatus(TaskItemStatus.InProgress, Now);
        task.ChangeStatus(TaskItemStatus.Done, Now);

        var ex = Assert.Throws<DomainException>(() => task.Reopen(reason, Now));

        Assert.Equal("task.reopen.reason_required", ex.Code);
        Assert.Equal(TaskItemStatus.Done, task.Status);
    }

    [Fact]
    public void Reopen_rejects_a_reason_longer_than_the_limit()
    {
        var task = CreateTask();
        task.ChangeStatus(TaskItemStatus.InProgress, Now);
        task.ChangeStatus(TaskItemStatus.Done, Now);

        var ex = Assert.Throws<DomainException>(
            () => task.Reopen(new string('r', TaskItem.MaxReopenReasonLength + 1), Now));

        Assert.Equal("task.reopen.reason_too_long", ex.Code);
        Assert.Equal(TaskItemStatus.Done, task.Status);
    }
}
