namespace TaskFlow.Domain.Tasks;

/// <summary>Lifecycle of a task: Todo → InProgress → Done. Reopening is a separate explicit operation.</summary>
public enum TaskItemStatus
{
    Todo = 1,
    InProgress = 2,
    Done = 3,
}
