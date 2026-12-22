// 任务只引用已保存的用户消息，不复制原文或图片。
internal sealed class MemoryJob
{
    public long SourceMessageId { get; set; }
    public required SavedMessage SourceMessage { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public int Attempts { get; set; }
    public DateTime NextAttemptUtc { get; set; } = DateTime.UtcNow;
}

internal enum JobStatus
{
    Pending,
    Completed,
    Failed
}

internal sealed class StudyMemory
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public long SourceMessageId { get; set; }
    public required string Key { get; set; }
    public required string Value { get; set; }
    public required MemoryStatus Status { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

internal enum MemoryStatus
{
    PendingReview,
    Active
}
