using Microsoft.EntityFrameworkCore;

// 只把生成回答所需的两个字段带出数据库。
internal record MemoryFact(string Key, string Value);

internal sealed class MemoryRetriever(StudyDbContext db)
{
    public async Task<List<MemoryFact>> RetrieveAsync(int userId, CancellationToken ct)
    {
        // 按用户检索，因此新对话也能读到之前保存的偏好。每个类型最多一条 Active。
        var active = await db.Memories.AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == MemoryStatus.Active)
            .OrderBy(m => m.Key)
            .Select(m => new MemoryFact(m.Key, m.Value))
            .ToListAsync(ct);

        return active.Where(m => MemoryPolicy.IsAllowedValue(m.Key, m.Value)).ToList();
    }
}
