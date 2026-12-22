using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 20 * 1024 * 1024;
});

builder.Services.AddHttpClient("ollama", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Ollama:BaseUrl"] ?? "http://127.0.0.1:11434");
    client.Timeout = TimeSpan.FromMinutes(10);
});

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapPost("/api/chat", async (
    ChatRequest request,
    IHttpClientFactory factory,
    IConfiguration config,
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
        request.Messages[^1].Role != "user")
    {
        return Results.BadRequest(new
        {
            error = "问题或图片不符合要求，请缩短文字或换一张图片。"
        });
    }

    try
    {
        var client = factory.CreateClient("ollama");
        var model = config["Ollama:Model"] ?? "qwen3-vl:8b-instruct";
        var agent = new ChatAgent(client, model);

        var reply = await agent.ReplyAsync(request.Messages, cancellationToken);
        return Results.Ok(reply);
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

record ChatRequest(List<ChatMessage>? Messages);
