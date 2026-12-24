using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

internal static class HistoryChecks
{
    public static async Task RunAsync()
    {
        // 文件型数据库才能验证关闭所有连接后，下一次打开仍能恢复历史。
        var temp = Directory.CreateTempSubdirectory("StudyAgent-checks-");
        var file = Path.Combine(temp.FullName, "history.db");
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = file,
            ForeignKeys = true,
            Pooling = false
        };
        var options = new DbContextOptionsBuilder<StudyDbContext>()
            .UseSqlite(connection.ToString())
            .Options;

        try
        {
            await VerifyAsync(options);
            Console.WriteLine("All offline SQLite history checks passed.");
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + "-wal");
            File.Delete(file + "-shm");
            temp.Delete();
        }
    }

    private static async Task VerifyAsync(DbContextOptions<StudyDbContext> options)
    {
        var ct = CancellationToken.None;
        var photo = new ChatMessage("user", "图上有几个苹果？", "TEST_PHOTO_MUST_NOT_PERSIST");
        var reply = new ChatReply("有 7 个。", true,
            [new ToolRun(1, "calculate", "call1", new Calculation("4+3", "7", null), true, "StreamableHttp")]);
        ConversationInfo first;

        await using (var db = new StudyDbContext(options))
        {
            await db.Database.MigrateAsync(ct);
            var store = new ConversationStore(db);
            var draft = await store.OpenAsync(null, 0, photo, ct);
            Check((await store.ListAsync(ct)).Count == 0, "Draft not saved");
            var context = await store.BuildContextAsync(draft!, photo, ct);
            Check(context.Single().Image == photo.Image, "Current image reaches model");
            first = await store.SaveTurnAsync(draft!, photo, reply, ct);
        }

        await using var reopened = new StudyDbContext(options);
        await reopened.Database.MigrateAsync(ct);
        var history = new ConversationStore(reopened);
        Check((await history.ListAsync(ct)).Single() == first, "Reopen database");
        Check(await reopened.MemoryJobs.AnyAsync(j => j.Status == JobStatus.Pending &&
            j.SourceMessage.Role == "user"), "Pending extraction survives restart");
        var restored = (await history.GetAsync(first.Id, ct))!;
        Check(restored.Messages.Count == 2, "Complete turn after restart");
        Check(restored.Messages[0] is { Role: "user", HadImage: true }, "Question first");
        Check(restored.Messages[1] is { Role: "assistant", Truncated: true }, "Reply second");
        var json = JsonSerializer.SerializeToElement(restored, JsonSerializerOptions.Web);
        Check(!json.GetRawText().Contains(photo.Image!), "Photo absent from history");
        var output = json.GetProperty("messages")[1].GetProperty("toolRuns")[0].GetProperty("output");
        Check(output.GetProperty("result").GetString() == "7", "Tool result restored");
        Check(restored.Messages[1].ToolRuns.Single() is { ViaMcp: true, McpTransport: "StreamableHttp" },
            "MCP origin and transport restored");
        var legacyRun = JsonSerializer.Deserialize<ToolRun>(
            """{"round":1,"name":"calculate","output":{"result":"7"},"viaMcp":true}""",
            JsonSerializerOptions.Web);
        Check(legacyRun is { ViaMcp: true, McpTransport: null }, "Keep pre-HTTP MCP history readable");

        var other = new ConversationStore(reopened, 2);
        Check((await other.ListAsync(ct)).Count == 0, "Private list");
        Check(await other.GetAsync(first.Id, ct) == null, "Private detail");
        Check(await other.OpenAsync(first.Id, 1, photo, ct) == null, "Private context");
        Check(!await other.DeleteAsync(first.Id, 1, ct), "Private delete");

        var question = new ChatMessage("user", "再加一个呢？", null);
        var selected = (await history.OpenAsync(first.Id, 1, question, ct))!;
        var followUp = await history.BuildContextAsync(selected, question, ct);
        Check(followUp.Count == 3 && followUp[1].Content == reply.Answer && followUp[2] == question,
            "Resume previous conversation");
        Check(followUp.TrueForAll(m => m.Image == null), "Old image not resent");

        // 两个页面读到版本 1，先提交的一方成功，另一方被拒绝。
        await using var parallel = new StudyDbContext(options);
        var otherPage = new ConversationStore(parallel);
        var stale = (await otherPage.OpenAsync(first.Id, 1, question, ct))!;
        var next = new ChatReply("8 个。", false, []);
        await history.SaveTurnAsync(selected, question, next, ct);
        try
        {
            await otherPage.SaveTurnAsync(stale, question, next, ct);
            throw new Exception("Expected stale write rejection");
        }
        catch (DbUpdateConcurrencyException)
        {
            Check((await history.GetAsync(first.Id, ct))!.Messages.Count == 4, "No duplicate turns");
        }

        var fresh = (await history.OpenAsync(null, 0, question, ct))!;
        Check((await history.BuildContextAsync(fresh, question, ct)).Count == 1, "No cross-chat context");
        var second = await history.SaveTurnAsync(fresh, question, next, ct);

        for (int i = 3; i <= 7; i++)
        {
            var prompt = new ChatMessage("user", $"问题{i}", null);
            await history.SaveTurnAsync(selected, prompt, new ChatReply($"答案{i}", false, []), ct);
        }

        var recent = await history.BuildContextAsync(selected, question, ct);
        Check(recent.Count == 10 && recent[0].Content == "答案3" && recent[^1] == question, "Bounded context");
        Check((await history.GetAsync(first.Id, ct))!.Messages.Count == 14, "Full display history");
        Check((await history.ListAsync(ct))[0].Id == first.Id, "Latest first");
        Check(!await history.DeleteAsync(first.Id, 1, ct), "Stale delete rejected");
        Check(await history.DeleteAsync(first.Id, 7, ct), "Delete current version");
        Check(!await reopened.Messages.AnyAsync(m => m.ConversationId == first.Id, ct), "Cascade delete");
        Check((await history.ListAsync(ct)).Single().Id == second.Id, "Other conversation survives");
    }

    private static void Check(bool passed, string description)
    {
        if (!passed)
        {
            throw new Exception("History check failed: " + description);
        }
    }
}
