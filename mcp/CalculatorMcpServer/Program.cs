using ModelContextProtocol.AspNetCore;

var options = McpOptions.LoadFromOutput();
if (options.Transport == McpTransport.Stdio)
{
    await RunStdioAsync();
}
else
{
    await RunHttpAsync(options.Endpoint);
}

static async Task RunStdioAsync()
{
    var builder = Host.CreateEmptyApplicationBuilder(settings: null);
    // stdout 专供 MCP 消息使用，普通日志全部写到 stderr。
    builder.Logging.AddConsole(logging =>
    {
        logging.LogToStandardErrorThreshold = LogLevel.Trace;
    });

    builder.Services.AddMcpServer()
        .WithStdioServerTransport()
        .WithToolsFromAssembly();

    await builder.Build().RunAsync();
}

static async Task RunHttpAsync(Uri endpoint)
{
    var builder = WebApplication.CreateBuilder();
    var origin = endpoint.GetLeftPart(UriPartial.Authority);
    builder.WebHost.UseUrls(origin);

    // 计算器的每个请求都带有完整算式，无需在服务端保存会话状态。
    builder.Services.AddMcpServer()
        .WithHttpTransport(http =>
        {
            http.SessionMode = HttpServerSessionMode.Stateless;
        })
        .WithToolsFromAssembly();

    var app = builder.Build();
    // 本机 SDK 客户端通常不带 Origin。拒绝其他网站从浏览器发起的跨源请求。
    app.Use(async (context, next) =>
    {
        var request = context.Request;
        if (!string.Equals(request.Host.Host, endpoint.Host, StringComparison.OrdinalIgnoreCase) ||
            (request.Headers.TryGetValue("Origin", out var value) &&
             !string.Equals(value.ToString(), origin, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next();
    });

    app.MapMcp(endpoint.AbsolutePath);
    await app.RunAsync();
}
