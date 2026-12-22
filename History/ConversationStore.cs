using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// 每个 HTTP 请求使用独立的 DbContext。UserId 由服务端指定，不接受浏览器传入的用户 ID。
internal sealed class ConversationStore(
    StudyDbContext db,
    int userId = StudyDbContext.DefaultUserId,
    bool queueExtraction = true)
{
    private const int ContextLimit = 10;

    private IQueryable<Conversation> Owned => db.Conversations.Where(c => c.UserId == userId);

    public async Task<List<ConversationInfo>> ListAsync(CancellationToken ct)
    {
        return await Owned.AsNoTracking()
            .OrderByDescending(c => c.UpdatedAtUtc)
            .ThenBy(c => c.Id)
            .Select(c => new ConversationInfo(c.Id, c.Title, c.Version))
            .ToListAsync(ct);
    }

    public async Task<ConversationDetails?> GetAsync(Guid id, CancellationToken ct)
    {
        var conversation = await Owned.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (conversation == null)
        {
            return null;
        }

        var rows = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == id && m.Position <= conversation.Version * 2)
            .OrderBy(m => m.Position)
            .ToListAsync(ct);

        var messages = new List<HistoryMessage>();
        foreach (var row in rows)
        {
            var runs = row.ToolRunsJson == null
                ? []
                : JsonSerializer.Deserialize<List<ToolRun>>(row.ToolRunsJson, JsonSerializerOptions.Web);

            messages.Add(new HistoryMessage(row.Role, row.Content, row.HadImage, row.Truncated, runs ?? []));
        }

        return new ConversationDetails(Info(conversation), messages);
    }

    public async Task<Conversation?> OpenAsync(Guid? id, int version, ChatMessage question, CancellationToken ct)
    {
        if (id == null)
        {
            var text = question.Content.Trim();
            var boundaries = StringInfo.ParseCombiningCharacters(text);
            return new Conversation
            {
                UserId = userId,
                Title = boundaries.Length > 20 ? text[..boundaries[20]] + "…" : text
            };
        }

        var conversation = await Owned.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (conversation != null && conversation.Version != version)
        {
            throw new DbUpdateConcurrencyException();
        }

        return conversation;
    }

    // 侧栏可以打开全部消息，但每次只把最近 9 条文字和当前问题发给模型。
    public async Task<List<ChatMessage>> BuildContextAsync(
        Conversation conversation,
        ChatMessage question,
        CancellationToken ct)
    {
        var history = new List<ChatMessage>();
        if (conversation.Version > 0)
        {
            var recent = await db.Messages.AsNoTracking()
                .Where(m => m.ConversationId == conversation.Id && m.Position <= conversation.Version * 2)
                .OrderByDescending(m => m.Position)
                .Take(ContextLimit - 1)
                .Select(m => new { m.Role, m.Content, m.HadImage })
                .ToListAsync(ct);

            recent.Reverse();
            foreach (var message in recent)
            {
                var text = message.HadImage ? "【此前附图未保存】" + message.Content : message.Content;
                history.Add(new ChatMessage(message.Role, text, null));
            }
        }

        history.Add(question);
        return history;
    }

    public async Task<ConversationInfo> SaveTurnAsync(
        Conversation conversation,
        ChatMessage question,
        ChatReply reply,
        CancellationToken ct)
    {
        // 先更新版本，检查模型生成期间是否有人已在另一台设备上修改或删除了对话。
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (conversation.Version == 0)
        {
            db.Conversations.Add(conversation);
        }

        int position = conversation.Version * 2;
        conversation.Version++;
        conversation.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var source = new SavedMessage
        {
            ConversationId = conversation.Id,
            Position = position + 1,
            CreatedAtUtc = conversation.UpdatedAtUtc,
            Role = "user",
            Content = question.Content,
            HadImage = !string.IsNullOrEmpty(question.Image)
        };
        db.Messages.Add(source);

        // EF 在插入消息后自动填入任务的外键。两者一起提交或回滚。
        if (queueExtraction && !(source.HadImage && source.Content == "请读出图片中的内容，并回答问题。"))
        {
            db.MemoryJobs.Add(new MemoryJob { SourceMessage = source });
        }

        db.Messages.Add(new SavedMessage
        {
            ConversationId = conversation.Id,
            Position = position + 2,
            CreatedAtUtc = conversation.UpdatedAtUtc,
            Role = "assistant",
            Content = reply.Answer,
            Truncated = reply.Truncated,
            ToolRunsJson = JsonSerializer.Serialize(reply.ToolRuns, JsonSerializerOptions.Web)
        });

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Info(conversation);
    }

    public async Task<bool> DeleteAsync(Guid id, int version, CancellationToken ct)
    {
        var count = await Owned.Where(c => c.Id == id && c.Version == version).ExecuteDeleteAsync(ct);
        return count == 1;
    }

    private static ConversationInfo Info(Conversation conversation)
    {
        return new ConversationInfo(conversation.Id, conversation.Title, conversation.Version);
    }
}

internal record ConversationInfo(Guid Id, string Title, int Version);

internal record ConversationDetails(ConversationInfo Conversation, List<HistoryMessage> Messages);

internal record HistoryMessage(string Role, string Content, bool HadImage, bool Truncated, List<ToolRun> ToolRuns);
