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
        builder.Services.AddSingleton(new RagOptions());
        builder.Services.AddSingleton<KnowledgeIndex>();
        builder.Services.AddScoped<KnowledgeRetriever>();
        builder.Services.AddSingleton<IHttpClientFactory>(new OfflineClients(embed));
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
        await db.Database.MigrateAsync();
        var retriever = scope.ServiceProvider.GetRequiredService<KnowledgeRetriever>();

        var ct = CancellationToken.None;
        var question = new ChatMessage("user", "花坛要种几株？", null);
        const string call = """
            {"message":{"role":"assistant","content":"","tool_calls":[
              {"function":{"name":"calculate","arguments":{"expression":"63 * 4"}}}
            ]}}
            """;
        var chat = new FakeOllama(call, """{"message":{"role":"assistant","content":"252 株"}}""");
        using var client = new OfflineClients(chat).CreateClient("ollama");
        var agent = new ChatAgent(client, "test-model", retriever);
        var reply = await agent.ReplyAsync([question], [new MemoryFact("FavoriteSubject", "科学")], ct);
        Check(reply.RetrievedSections.Single().Heading == "花坛" && reply.ToolRuns.Count == 1, "Rank and tools");
        Check(embed.Requests.Count == 2 && embed.Requests[1].GetProperty("input").GetArrayLength() == 2,
            "Only one query embedding and one textbook batch for two chat rounds");
        foreach (var request in chat.Requests)
        {
            var messages = request.GetProperty("messages");
            var system = messages[0].GetProperty("content").GetString()!;
            Check(system.Contains("底 18 米。") && system.Contains("答 252 株。") && !system.Contains("租 5 辆。"),
                "Complete section without low scores");
            Check(system.Contains("科学") && messages[1].GetProperty("content").GetString() == question.Content,
                "Memory and original question preserved");
        }

        await retriever.RetrieveAsync(question, ct);
        Check(embed.Requests.Count == 3 && await db.KnowledgeChunks.CountAsync() == 2, "Reuse stored vectors");
        await File.WriteAllTextAsync(path, markdown.Replace("252", "300"));
        var changed = await retriever.RetrieveAsync(question, ct);
        Check(changed.Single().Section.Content.Contains("300") && await db.KnowledgeChunks.CountAsync() == 2,
            "Rebuild on change without duplicates");

        await File.WriteAllTextAsync(path, markdown);
        var failed = await retriever.RetrieveAsync(question, ct);
        Check(failed.Count == 0 && await db.KnowledgeChunks.AnyAsync(c => c.Content.Contains("300")),
            "Invalid response leaves old index intact without injecting stale text");
        var recovered = await retriever.RetrieveAsync(question, ct);
        Check(recovered.Single().Section.Content.Contains("252"), "Retry on next request");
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
