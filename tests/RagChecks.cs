using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

internal static class RagChecks
{
    public static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("StudyAgent-rag-");
        var data = root.CreateSubdirectory("Data");
        var path = Path.Combine(data.FullName, KnowledgeIndex.Source);
        try
        {
            await VerifyAsync(root.FullName, path);
            Console.WriteLine("All offline RAG checks passed.");
        }
        finally
        {
            File.Delete(path);
            data.Delete();
            root.Delete();
        }
    }

    private static async Task VerifyAsync(string root, string path)
    {
        const string markdown = "# 教材\r\n## 花坛\r\n底 18 米。\r\n\r\n答 252 株。\r\n## 租车\r\n租 5 辆。";
        await File.WriteAllTextAsync(path, markdown);
        const string query = """{"embeddings":[[1,0]]}""";
        const string book = """{"embeddings":[[1,0],[0,1]]}""";
        using var embed = new FakeOllama(query, book, query, query, book, query, "{}", query, book);
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();

        // 只构造依赖容器。不启动网站、后台服务或真实模型。
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = root,
            DisableDefaults = true
        });
        builder.Services.AddDbContextFactory<StudyDbContext>(o => o.UseSqlite(connection));
        builder.Services.AddTextbookRag(new RagOptions());
        builder.Services.AddSingleton<IHttpClientFactory>(new OfflineClients(embed));
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
        await db.Database.MigrateAsync();
        var retriever = scope.ServiceProvider.GetRequiredService<KnowledgeRetriever>();

        var ct = CancellationToken.None;
        var question = new ChatMessage("user", "花坛要种几株？", null);
        const string answer = """{"message":{"role":"assistant","content":"252 株"}}""";
        const string search = """
            {"message":{"role":"assistant","content":"","tool_calls":[
              {"id":"s1","function":{"name":"search_knowledge","arguments":{"query":"花坛种植例题"}}}
            ]}}
            """;
        const string call = """
            {"message":{"role":"assistant","content":"","tool_calls":[
              {"function":{"name":"calculate","arguments":{"expression":"63 * 4"}}}
            ]}}
            """;
        // 启用了检索工具，但模型可以选择直接回答，连第一次教材建库都不会触发。
        using var direct = new FakeOllama("""{"message":{"role":"assistant","content":"你好！"}}""");
        using var directClient = new OfflineClients(direct).CreateClient("ollama");
        var plain = await new ChatAgent(directClient, "test-model", retriever)
            .ReplyAsync([new ChatMessage("user", "你好", null)], [], ct);
        var definitions = direct.Requests.Single().GetProperty("tools");
        var function = definitions.EnumerateArray().Select(tool => tool.GetProperty("function"))
            .Single(f => f.GetProperty("name").GetString() == "search_knowledge");
        Check(definitions.GetArrayLength() == 4 &&
            function.GetProperty("parameters").GetProperty("required")[0].GetString() == "query",
            "Search tool advertised");
        Check(plain.ToolRuns.Count == 0 && plain.RetrievedSections.Count == 0
            && embed.Requests.Count == 0 && !await db.KnowledgeChunks.AnyAsync(), "No eager retrieval");

        using var chat = new FakeOllama(search, call, answer);
        using var client = new OfflineClients(chat).CreateClient("ollama");
        var agent = new ChatAgent(client, "test-model", retriever);
        var reply = await agent.ReplyAsync([question], [new MemoryFact("FavoriteSubject", "科学")], ct);
        Check(reply.RetrievedSections.Single() == new RetrievedSection("Math.md", "花坛", 1)
            && reply.ToolRuns is [
                { Round: 1, Name: "search_knowledge", CallId: "s1", Output: KnowledgeSearchResult { Query: "花坛种植例题" } },
                { Round: 2, Name: "calculate", Output: Calculation { Result: "252" } }
            ], "Search then calculate");
        Check(embed.Requests.Count == 2 && embed.Requests[0].GetProperty("input")[0].GetString() == "花坛种植例题"
            && embed.Requests[1].GetProperty("input").GetArrayLength() == 2,
            "Only embed the model query and one textbook batch across three chat requests");
        foreach (var request in chat.Requests)
        {
            var messages = request.GetProperty("messages");
            var system = messages[0].GetProperty("content").GetString()!;
            Check(!system.Contains("底 18 米。") && system.Contains("科学")
                && messages[1].GetProperty("content").GetString() == question.Content,
                "Memory and original question preserved");
        }

        Check(chat.Requests[0].GetProperty("messages").GetArrayLength() == 2, "No initial textbook message");
        var result = chat.Requests[1].GetProperty("messages")[3];
        var content = result.GetProperty("content").GetString()!;
        Check(result.GetProperty("role").GetString() == "tool"
            && result.GetProperty("tool_name").GetString() == "search_knowledge"
            && result.GetProperty("tool_call_id").GetString() == "s1"
            && content.Contains("## 花坛") && content.Contains("底 18 米。") && content.Contains("答 252 株。")
            && !content.Contains("租 5 辆。"), "Only relevant full text in search tool response");
        var last = chat.Requests[2].GetProperty("messages");
        Check(last[3].GetProperty("content").GetString() == content
            && last[5].GetProperty("tool_name").GetString() == "calculate", "Reuse search in later rounds");
        // 用实际的对话保存和恢复逻辑确认刷新后能显示命中摘要，原文只出现在发给模型的消息里。
        var store = new ConversationStore(db, queueExtraction: false);
        var conversation = await store.OpenAsync(null, 0, question, ct);
        var saved = await store.SaveTurnAsync(conversation!, question, reply, ct);
        var restored = await store.GetAsync(saved.Id, ct);
        var run = restored!.Messages[1].ToolRuns[0];
        var summary = (JsonElement)run.Output;
        Check(run.Name == "search_knowledge" && summary.GetProperty("query").GetString() == "花坛种植例题"
            && summary.GetProperty("sections")[0].GetProperty("heading").GetString() == "花坛"
            && !summary.GetRawText().Contains("18"), "History captures metadata without textbook body");

        await retriever.RetrieveAsync(question.Content, ct);
        Check(embed.Requests.Count == 3 && await db.KnowledgeChunks.CountAsync() == 2, "Reuse stored vectors");
        await File.WriteAllTextAsync(path, markdown.Replace("252", "300"));
        var changed = await retriever.RetrieveAsync(question.Content, ct);
        Check(changed.Single().Section.Content.Contains("300") && await db.KnowledgeChunks.CountAsync() == 2,
            "Rebuild on change without duplicates");

        await File.WriteAllTextAsync(path, markdown);
        var failed = await retriever.RetrieveAsync(question.Content, ct);
        Check(failed.Count == 0 && await db.KnowledgeChunks.AnyAsync(c => c.Content.Contains("300")),
            "Invalid response leaves old index intact without injecting stale text");
        var recovered = await retriever.RetrieveAsync(question.Content, ct);
        Check(recovered.Single().Section.Content.Contains("252"), "Retry on next request");

        await VerifySearchLimitsAsync(scope.ServiceProvider, search, question);
        await VerifyRankingStagesAsync(scope.ServiceProvider, path);
    }

    private static async Task VerifySearchLimitsAsync(IServiceProvider services, string search, ChatMessage question)
    {
        const string miss = """{"embeddings":[[-1,0]]}""";
        const string hit = """{"embeddings":[[0,1]]}""";
        using var embed = new FakeOllama(miss, hit, miss);
        var vector = ActivatorUtilities.CreateInstance<VectorRetriever>(services, new OfflineClients(embed));
        IRetriever[] strategies = [vector];
        var retriever = ActivatorUtilities.CreateInstance<KnowledgeRetriever>(services, [strategies]);
        var tool = new KnowledgeSearchTool(retriever).Tool;
        var ct = CancellationToken.None;
        foreach (var invalid in new object[]
        {
            new { }, new { query = " " }, new { query = 123 }, new { query = new string('花', 201) },
            new { query = "花坛", path = "other.md" }
        })
        {
            var failure = await tool.ExecuteAsync(JsonSerializer.SerializeToElement(invalid), ct);
            Check(failure.Output is KnowledgeSearchResult { Error: not null, Sections.Count: 0 }
                && embed.Requests.Count == 0, "Invalid search arguments cannot reach embedding");
        }

        const string retry = """
            {"message":{"role":"assistant","tool_calls":[
              {"id":"s2","function":{"name":"search_knowledge","arguments":{"query":"花坛种植例题"}}},
              {"id":"s3","function":{"name":"search_knowledge","arguments":{"query":"租车"}}},
              {"id":"s4","function":{"name":"search_knowledge","arguments":{"query":"第三次查询"}}}
            ]}}
            """;
        const string stop = """{"message":{"role":"assistant","content":"没有足够资料。"}}""";
        using var chat = new FakeOllama(search, retry, stop, search, stop);
        using var client = new OfflineClients(chat).CreateClient("ollama");
        var agent = new ChatAgent(client, "test-model", retriever);
        var reply = await agent.ReplyAsync([question], [], ct);
        Check(embed.Requests.Count == 2 && reply.RetrievedSections.Single().Heading == "租车"
            && reply.ToolRuns.Select(run => ((KnowledgeSearchResult)run.Output).Error != null)
                .SequenceEqual([true, true, false, true]), "Miss, duplicate, second query and search limit");
        Check(chat.Requests[1].GetProperty("messages")[3].GetProperty("content").GetString()!
            .Contains("没有可用的教材片段"), "No-hit feedback to model");
        await agent.ReplyAsync([question], [], ct);
        Check(embed.Requests.Count == 3, "Each turn gets its own search budget");
    }

    private static async Task VerifyRankingStagesAsync(IServiceProvider services, string path)
    {
        // 四个余弦分数依次降低，星芽花园初排第四。模拟第二路检索、融合和重排。
        await File.WriteAllTextAsync(path, """
            ## 围栏
            求周长。
            ## 面积
            求面积。
            ## 阳光花园
            种玫瑰。
            ## 星芽花园
            种金盏菊。
            """);
        using var embed = new FakeOllama(
            """{"embeddings":[[1,0]]}""",
            """{"embeddings":[[1,0],[3,1],[2,1],[1,1]]}""");
        var vector = ActivatorUtilities.CreateInstance<VectorRetriever>(services, new OfflineClients(embed));
        IRetriever[] strategies = [vector, new TestKeywordRetriever()];
        var pipeline = ActivatorUtilities.CreateInstance<KnowledgeRetriever>(
            services, strategies, new TestFusion(), new TestReranker());

        var question = new ChatMessage("user", "星芽花园种什么花？", null);
        var hits = await pipeline.RetrieveAsync(question.Content, CancellationToken.None);
        Check(hits.Select(hit => hit.Position).SequenceEqual([4, 1, 2]),
            "Rerank before final TopK without resorting by cosine score");
    }

    private sealed class TestKeywordRetriever : IRetriever
    {
        public Task<IReadOnlyList<KnowledgeHit>> RetrieveAsync(string question, CancellationToken ct)
        {
            Check(question == "星芽花园种什么花？", "Keyword query");
            var hit = new KnowledgeHit("Math.md", 4, new Section("星芽花园", "种金盏菊。"), 12);
            return Task.FromResult<IReadOnlyList<KnowledgeHit>>([hit]);
        }
    }

    private sealed class TestFusion : IRankFusion
    {
        public IReadOnlyList<KnowledgeHit> Fuse(IReadOnlyList<IReadOnlyList<KnowledgeHit>> rankings)
        {
            Check(rankings.Count == 2 && rankings[0].Count == 4 && rankings[1].Single().Position == 4,
                "Fusion receives both complete rankings");
            return rankings.SelectMany(list => list).DistinctBy(hit => (hit.Source, hit.Position)).ToList();
        }
    }

    private sealed class TestReranker : IReranker
    {
        public Task<IReadOnlyList<KnowledgeHit>> RerankAsync(
            string question, IReadOnlyList<KnowledgeHit> candidates, CancellationToken ct)
        {
            Check(question == "星芽花园种什么花？" && candidates.Count == 4
                && candidates[3].Section.Heading == "星芽花园", "Rerank fused candidates");
            return Task.FromResult<IReadOnlyList<KnowledgeHit>>([candidates[3], .. candidates.Take(3)]);
        }
    }

    private sealed class OfflineClients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            return new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("http://offline.invalid") };
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("RAG check failed: " + message);
        }
    }
}
