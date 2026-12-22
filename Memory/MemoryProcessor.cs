using Microsoft.EntityFrameworkCore;

internal sealed class MemoryProcessor(
    StudyDbContext db,
    MemoryExtractor extractor,
    ILogger<MemoryProcessor> logger)
{
    public async Task ProcessNextAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var source = await db.MemoryJobs.AsNoTracking()
            .Where(j => j.Status == JobStatus.Pending && j.NextAttemptUtc <= now)
            .OrderBy(j => j.NextAttemptUtc)
            .ThenBy(j => j.SourceMessageId)
            .Select(j => new { j.SourceMessageId, j.SourceMessage.Content, j.SourceMessage.ConversationId })
            .FirstOrDefaultAsync(ct);

        if (source == null)
        {
            return;
        }

        // 等待模型期间不持有 SQLite 写事务，用户可以继续聊天或删除对话。
        MemoryCandidate[] candidates;
        try
        {
            candidates = await extractor.ExtractAsync(source.Content, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException)
        {
            await RecordFailureAsync(source.SourceMessageId, ex, ct);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = await FindPendingAsync(source.SourceMessageId, ct);
        if (job == null)
        {
            // 模型返回前，来源对话可能已被删除。
            return;
        }

        var userId = await db.Conversations.Where(c => c.Id == source.ConversationId)
            .Select(c => c.UserId).SingleAsync(ct);

        var seen = new HashSet<string>();
        foreach (var candidate in candidates)
        {
            var status = MemoryPolicy.Classify(candidate, source.Content);
            if (status == null || !seen.Add(candidate.Key))
            {
                continue;
            }

            await SaveMemoryAsync(userId, job.SourceMessageId, candidate, status.Value, ct);
        }

        // 没有符合条件的记忆也是一次成功的提取。
        job.Attempts++;
        job.Status = JobStatus.Completed;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task SaveMemoryAsync(
        int userId, long messageId, MemoryCandidate candidate, MemoryStatus status, CancellationToken ct)
    {
        var memory = await db.Memories.SingleOrDefaultAsync(
            m => m.UserId == userId && m.Key == candidate.Key && m.Status == status, ct);

        if (memory == null)
        {
            db.Memories.Add(new StudyMemory
            {
                UserId = userId,
                SourceMessageId = messageId,
                Key = candidate.Key,
                Value = candidate.Value,
                Status = status,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }
        else if (messageId > memory.SourceMessageId)
        {
            // 旧任务重试成功时，不覆盖后来表达的新偏好。
            memory.SourceMessageId = messageId;
            memory.Value = candidate.Value;
            memory.UpdatedAtUtc = DateTime.UtcNow;
        }
    }

    private Task<MemoryJob?> FindPendingAsync(long id, CancellationToken ct)
    {
        return db.MemoryJobs.SingleOrDefaultAsync(
            j => j.SourceMessageId == id && j.Status == JobStatus.Pending, ct);
    }

    private async Task RecordFailureAsync(long id, Exception error, CancellationToken ct)
    {
        var job = await FindPendingAsync(id, ct);
        if (job == null)
        {
            return;
        }

        job.Attempts++;
        if (job.Attempts >= 3)
        {
            job.Status = JobStatus.Failed;
        }
        else
        {
            job.NextAttemptUtc = DateTime.UtcNow.AddSeconds(job.Attempts == 1 ? 30 : 120);
        }

        await db.SaveChangesAsync(ct);
        logger.LogWarning("记忆任务 {Id} 第 {Attempts} 次提取失败，状态 {Status}，异常类型 {ErrorType}",
            id, job.Attempts, job.Status, error.GetType().Name);
    }
}
