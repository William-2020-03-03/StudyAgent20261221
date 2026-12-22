using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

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
            return m.Role is not ("user" or "assistant") ||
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

    var messages = new List<OllamaMessage>
    {
        new(
            "system",
            "你是一位帮助小学五年级学生学习的中文助手。" +
            "直接回答问题，数学题给出答案和简洁步骤；生活问题用简单易懂的语言回答。" +
            "仔细读图并核对计算，不确定时诚实说明，不要编造。" +
            "如果图片文字看不清，请请求重新拍照。",
            null)
    };

    messages.AddRange(request.Messages.Select(m =>
    {
        return new OllamaMessage(
            m.Role,
            m.Content,
            string.IsNullOrEmpty(m.Image) ? null : [m.Image]);
    }));

    try
    {
        var client = factory.CreateClient("ollama");
        using var response = await client.PostAsJsonAsync("/api/chat", new
        {
            model = config["Ollama:Model"] ?? "qwen3-vl:8b-instruct",
            messages,
            stream = false,
            options = new
            {
                num_ctx = 2048,
                num_predict = 512
            }
        }, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            app.Logger.LogWarning(
                "Ollama returned {Status}: {Detail}",
                response.StatusCode,
                detail);

            return Results.Problem(
                "本地模型无法处理请求。请检查 Ollama 是否启动以及模型是否已下载。",
                statusCode: 502);
        }

        var result = await response.Content.ReadFromJsonAsync<OllamaResponse>(
            cancellationToken: cancellationToken);

        if (string.IsNullOrWhiteSpace(result?.Message?.Content))
        {
            return Results.Problem("模型没有返回内容，请重试。", statusCode: 502);
        }

        return Results.Ok(new
        {
            answer = result.Message.Content,
            truncated = result.DoneReason == "length"
        });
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

record ChatMessage(string Role, string Content, string? Image);

record OllamaMessage(string Role, string Content, string[]? Images);

record OllamaResponse(
    OllamaMessage? Message,
    [property: JsonPropertyName("done_reason")] string? DoneReason);
