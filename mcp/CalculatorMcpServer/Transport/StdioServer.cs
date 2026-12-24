internal static class StdioServer
{
    public static async Task RunAsync()
    {
        var builder = Host.CreateEmptyApplicationBuilder(settings: null);
        // stdout 专供 MCP 消息使用，普通日志全部写到 stderr。
        builder.Logging.AddConsole(logging =>
        {
            logging.LogToStandardErrorThreshold = LogLevel.Trace;
        });

        builder.Services.AddMcpServer()
            .WithStdioServerTransport()
            .AddCalculatorCapabilities();

        await builder.Build().RunAsync();
    }
}
