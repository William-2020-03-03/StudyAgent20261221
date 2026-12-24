using System.Text.Json;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = StudyDbContext.ConnectionString(builder.Environment.ContentRootPath);
// 工厂还会注册原来按请求使用的 StudyDbContext，教材入库可以另外创建独立实例。
builder.Services.AddDbContextFactory<StudyDbContext>(options =>
{
    options.UseSqlite(connectionString);
});

var rag = builder.Configuration.GetSection("Rag").Get<RagOptions>() ?? new RagOptions();
if (rag.Enabled && (rag.TopK is < 1 or > 3 || !double.IsFinite(rag.MinSimilarity) ||
    rag.MinSimilarity is < -1 or > 1 || string.IsNullOrWhiteSpace(rag.EmbeddingModel)))
{
    throw new InvalidOperationException("请检查 Rag 配置。TopK 取 1～3，MinSimilarity 取 -1～1，并指定本地向量模型。");
}

builder.Services.AddTextbookRag(rag);
builder.Services.AddStudyMcp(builder.Configuration);

var queueExtraction = builder.Configuration.GetValue("MemoryExtraction:Enabled", true);
var retrievalEnabled = builder.Configuration.GetValue("MemoryRetrieval:Enabled", true);
builder.Services.AddScoped<MemoryRetriever>();
builder.Services.AddScoped(services =>
{
    var db = services.GetRequiredService<StudyDbContext>();
    return new ConversationStore(db, queueExtraction: queueExtraction);
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 20 * 1024 * 1024;
});

var model = builder.Configuration["Ollama:Model"] ?? "qwen3-vl:8b-instruct";
builder.Services.AddHttpClient("ollama", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Ollama:BaseUrl"] ?? "http://127.0.0.1:11434");
    client.Timeout = TimeSpan.FromMinutes(10);
});

if (queueExtraction)
{
    builder.Services.AddScoped(services =>
    {
        var client = services.GetRequiredService<IHttpClientFactory>().CreateClient("ollama");
        return new MemoryExtractor(client, model);
    });
    builder.Services.AddScoped<MemoryProcessor>();
    builder.Services.AddHostedService<MemoryExtractionWorker>();
}

var app = builder.Build();

// 首次启动建表。以后只应用尚未执行的迁移，保留已保存的对话。
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<StudyDbContext>();
    await db.Database.MigrateAsync();
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    await next();
});

app.MapGet("/api/conversations", async (ConversationStore store, CancellationToken ct) =>
{
    return Results.Ok(await store.ListAsync(ct));
});

app.MapGet("/api/conversations/{id:guid}", async (Guid id, ConversationStore store, CancellationToken ct) =>
{
    var details = await store.GetAsync(id, ct);
    return details == null ? Results.NotFound() : Results.Ok(details);
});

app.MapDelete("/api/conversations/{id:guid}", async (
    Guid id, int version, ConversationStore store, CancellationToken ct) =>
{
    if (!await store.DeleteAsync(id, version, ct))
    {
        return Results.Problem("对话已更新或删除，请刷新列表。", statusCode: 409);
    }

    return Results.NoContent();
});

app.MapPost("/api/chat", async (
    ChatRequest request,
    ConversationStore store,
    MemoryRetriever retriever,
    KnowledgeRetriever knowledge,
    [Microsoft.AspNetCore.Mvc.FromServices] IEnumerable<McpToolProvider> providers,
    IHttpClientFactory factory,
    CancellationToken cancellationToken) =>
{
    if (request.Messages is null ||
        request.Messages.Count is < 1 or > 20 ||
        request.Messages.Any(m =>
        {
            return m is null ||
                   m.Role is not ("user" or "assistant") ||
                   string.IsNullOrWhiteSpace(m.Content) ||
                   m.Content.Length > 4000 ||
                   m.Image?.Length > 8_000_000;
        }) ||
        request.Messages[^1].Role != "user" ||
        (request.ConversationId != null && request.Version is null or <= 0) ||
        (request.ConversationId == null && request.Version is not (null or 0)) ||
        (request.Version != null && request.Messages.Count != 1))
    {
        return Results.BadRequest(new
        {
            error = "问题或图片不符合要求，请缩短文字或换一张图片。"
        });
    }

    try
    {
        var client = factory.CreateClient("ollama");
        var mcpTools = new List<AgentTool>();
        foreach (var provider in providers)
        {
            mcpTools.AddRange(await provider.GetToolsAsync(cancellationToken));
        }

        var agent = new ChatAgent(client, model, rag.Enabled ? knowledge : null, mcpTools);

        // 旧客户端不提供 version，保留原来的无状态调用方式。
        if (request.Version == null)
        {
            return Results.Ok(await agent.ReplyAsync(request.Messages, [], cancellationToken));
        }

        var question = request.Messages.Single();
        var conversation = await store.OpenAsync(
            request.ConversationId, request.Version.Value, question, cancellationToken);
        if (conversation == null)
        {
            return Results.Problem("找不到这段对话，请刷新列表。", statusCode: 404);
        }

        var history = await store.BuildContextAsync(conversation, question, cancellationToken);

        // 3.3 每次提问只检索一次。用户归属来自服务端已检查的对话。
        var memories = retrievalEnabled
            ? await retriever.RetrieveAsync(conversation.UserId, cancellationToken)
            : [];
        var reply = await agent.ReplyAsync(history, memories, cancellationToken);
        var saved = await store.SaveTurnAsync(conversation, question, reply, cancellationToken);

        return Results.Ok(new
        {
            conversation = saved,
            reply.Answer,
            reply.Truncated,
            reply.ToolRuns,
            reply.RetrievedSections,
            reply.Calculations
        });
    }
    catch (DbUpdateConcurrencyException)
    {
        return Results.Problem("这段对话已在其他页面更新或删除，请刷新后重新提问。", statusCode: 409);
    }
    catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
    {
        return Results.Problem("无法读写本机对话记录，请检查存储空间后重试。", statusCode: 500);
    }
    catch (InvalidDataException ex)
    {
        return Results.Problem(ex.Message, statusCode: 502);
    }
    catch (JsonException)
    {
        return Results.Problem("本地模型返回了无法解析的消息，请重试。", statusCode: 502);
    }
    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
    {
        return Results.Problem("模型响应超时，请稍后重试。", statusCode: 504);
    }
    catch (HttpRequestException ex)
    {
        app.Logger.LogWarning(ex, "Could not connect to Ollama");
        return Results.Problem("无法连接本地 Ollama，请先启动 Ollama。", statusCode: 502);
    }
});

app.Run();

record ChatRequest(List<ChatMessage>? Messages, Guid? ConversationId = null, int? Version = null);
