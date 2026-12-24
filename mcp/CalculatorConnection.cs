using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

internal static class CalculatorConnection
{
    private static readonly string ServerPath = Path.Combine(
        AppContext.BaseDirectory, "server", "CalculatorMcpServer.dll");

    public static async Task<McpClient> ConnectAsync(
        McpOptions options, Action<string> log, CancellationToken cancellationToken)
    {
        if (options.Transport == McpTransport.Stdio && !File.Exists(ServerPath))
        {
            throw new FileNotFoundException($"找不到服务端，请重新生成项目。预期位置为 {ServerPath}");
        }

        var transport = CreateTransport(options, log);
        return await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
    }

    internal static IClientTransport CreateTransport(McpOptions options, Action<string> log)
    {
        if (options.Transport == McpTransport.StreamableHttp)
        {
            // HTTP 服务独立运行，不创建子进程，也不自动尝试旧版 SSE。
            return new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = options.Endpoint,
                TransportMode = HttpTransportMode.StreamableHttp
            });
        }

        return new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "CalculatorMcpServer",
            Command = "dotnet",
            Arguments = [ServerPath],
            StandardErrorLines = log
        });
    }

    public static string ReadText(CallToolResult result)
    {
        return string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>()
            .Select(block => block.Text));
    }
}
