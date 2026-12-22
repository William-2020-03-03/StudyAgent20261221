using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

internal static class MemoryChecks
{
    public static async Task RunAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<StudyDbContext>().UseSqlite(connection).Options;
        await using var db = new StudyDbContext(options);
        await db.Database.MigrateAsync();
        var ct = CancellationToken.None;

        async Task<ConversationInfo> SendAsync(string text, bool enabled = true, string? image = null)
        {
            await using var requestDb = new StudyDbContext(options);
            var store = new ConversationStore(requestDb, queueExtraction: enabled);
            var question = new ChatMessage("user", text, image);
            var conversation = await store.OpenAsync(null, 0, question, ct);
            return await store.SaveTurnAsync(conversation!, question, new ChatReply("assistant-only", false, []), ct);
        }

        async Task ProcessAsync(FakeOllama handler, CancellationToken token = default)
        {
            await using var workerDb = new StudyDbContext(options);
            using var client = new HttpClient(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("http://offline.invalid")
            };
            var processor = new MemoryProcessor(workerDb, new MemoryExtractor(client, "test-model"),
                NullLogger<MemoryProcessor>.Instance);
            await processor.ProcessNextAsync(token);
        }

        await SendAsync("我最喜欢数学", enabled: false);
        await SendAsync("请读出图片中的内容，并回答问题。", image: "fake-photo");
        Check(!await db.MemoryJobs.AnyAsync(), "Disabled and image-only messages skipped");

        const string text = "我最喜欢英语。我读五年级。以后请分步骤回答。";
        var first = await SendAsync(text, image: "fake-photo");
        Check(await db.MemoryJobs.CountAsync() == 1 && !await db.Memories.AnyAsync(), "Only enqueue on save");
        var handler = new FakeOllama(Answer("""
            {"memories":[
              {"key":"FavoriteSubject","value":"英语","evidence":"我最喜欢英语"},
              {"key":"Grade","value":"五年级","evidence":"我读五年级","status":"Active","userId":2},
              {"key":"AnswerStyle","value":"分步骤","evidence":"以后请分步骤回答"}
            ]}
            """));
        await ProcessAsync(handler);
        await ProcessAsync(handler);
        var request = handler.Requests.Single();
        var messages = request.GetProperty("messages");
        Check(messages.GetArrayLength() == 2 && messages[1].GetProperty("content").GetString() == text &&
            !messages[1].TryGetProperty("images", out _) && !request.TryGetProperty("tools", out _) &&
            request.GetProperty("format").GetProperty("type").GetString() == "object", "Isolated extraction request");
        Check(await db.Memories.CountAsync(m => m.Status == MemoryStatus.Active) == 2, "Active preferences");
        Check(await db.Memories.AnyAsync(m => m.UserId == 1 && m.Key == "Grade" &&
            m.Status == MemoryStatus.PendingReview), "Server controls approval and owner");
        Check(await db.MemoryJobs.AllAsync(j => j.Status == JobStatus.Completed && j.Attempts == 1),
            "Completed job skipped");
        Check(await new ConversationStore(db).DeleteAsync(first.Id, first.Version, ct) &&
            !await db.Memories.AnyAsync() && !await db.MemoryJobs.AnyAsync(), "Cascade deletion");

        await SendAsync("我喜欢苹果，4+3 等于几？");
        await ProcessAsync(new FakeOllama(Answer("""
            {"memories":[
              {"key":"Name","value":"苹果","evidence":"我喜欢苹果"},
              {"key":"FavoriteSubject","value":"苹果","evidence":"我喜欢苹果"},
              {"key":"Grade","value":"三年级","evidence":"我读三年级"}
            ]}
            """)));
        Check(!await db.Memories.AnyAsync() && await db.MemoryJobs.AllAsync(j => j.Status == JobStatus.Completed),
            "Ignore ungrounded or unsupported facts");

        await SendAsync("请翻译“我最喜欢数学”。");
        await ProcessAsync(new FakeOllama(Subject("数学")));
        Check(!await db.Memories.AnyAsync(), "Quoted homework is not a preference");

        await SendAsync("如果我最喜欢数学，你会推荐哪本书？");
        await ProcessAsync(new FakeOllama(Subject("数学")));
        Check(!await db.Memories.AnyAsync(), "Reject evidence taken out of a hypothetical question");

        var removed = await SendAsync("我最喜欢英语");
        var deleting = new FakeOllama(Subject("英语"))
        {
            BeforeReply = async () =>
            {
                await new ConversationStore(db).DeleteAsync(removed.Id, removed.Version, ct);
            }
        };
        await ProcessAsync(deleting);
        Check(!await db.Memories.AnyAsync(), "Deleted during inference");

        await SendAsync("我最喜欢英语");
        await ProcessAsync(new FakeOllama(Answer("broken")));
        var retry = db.MemoryJobs.Where(j => j.Status == JobStatus.Pending);
        Check(await retry.AnyAsync(j => j.Attempts == 1 && j.NextAttemptUtc > DateTime.UtcNow), "Retry delayed");
        await SendAsync("我最喜欢数学");
        await ProcessAsync(new FakeOllama(Subject("数学")));
        await retry.ExecuteUpdateAsync(s => s.SetProperty(j => j.NextAttemptUtc, DateTime.UnixEpoch));
        await ProcessAsync(new FakeOllama(Subject("英语")));
        Check((await db.Memories.SingleAsync()).Value == "数学" && !await retry.AnyAsync(),
            "Late retry cannot overwrite newer fact");

        await SendAsync("1 + 2");
        using var stop = new CancellationTokenSource();
        var cancel = new FakeOllama(Answer("""{"memories":[]}""")) { BeforeReply = stop.CancelAsync };
        try
        {
            await ProcessAsync(cancel, stop.Token);
            throw new Exception("Cancellation expected");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Check(await retry.AnyAsync(j => j.Attempts == 0), "Shutdown leaves pending work intact");
        }

        await ProcessAsync(new FakeOllama(Answer("""{"memories":[]}""")));
        Check(!await retry.AnyAsync(), "Empty extraction is successful");

        await SendAsync("异常测试");
        for (int i = 0; i < 3; i++)
        {
            await retry.ExecuteUpdateAsync(s => s.SetProperty(j => j.NextAttemptUtc, DateTime.UnixEpoch));
            await ProcessAsync(new FakeOllama(Answer("bad json")));
        }

        Check(await db.MemoryJobs.AnyAsync(j => j.Status == JobStatus.Failed && j.Attempts == 3), "Retry limit");
        Console.WriteLine("All offline memory extraction checks passed.");
    }

    private static string Answer(string content)
    {
        return JsonSerializer.Serialize(new { message = new { role = "assistant", content } });
    }

    private static string Subject(string value)
    {
        return Answer(JsonSerializer.Serialize(new
        {
            memories = new[] { new { key = "FavoriteSubject", value, evidence = "我最喜欢" + value } }
        }));
    }

    private static void Check(bool passed, string description)
    {
        if (!passed)
        {
            throw new Exception("Failed: " + description);
        }
    }
}
