namespace Photino.Okf_Todo.Data;

public sealed class TaskComment
{
    public int Id { get; set; }

    public int TaskId { get; set; }

    public TaskItem? Task { get; set; }

    public string CommentText { get; set; } = string.Empty;

    public Guid? AuthorUserId { get; set; }

    public string? AuthorName { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}
