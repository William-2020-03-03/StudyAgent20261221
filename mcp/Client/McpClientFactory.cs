using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

internal static class McpClientFactory
{
    public static async Task<McpClient> ConnectAsync(
        McpServerRegistration server, Action<string> log, CancellationToken cancellationToken)
    {
        if (server.Options.Transport == McpTransport.Stdio && !File.Exists(server.StdioAssembly))
        {
            throw new FileNotFoundException($"找不到服务端，请重新生成项目。预期位置为 {server.StdioAssembly}");
        }

        var transport = CreateTransport(server, log);
        return await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
    }

    internal static IClientTransport CreateTransport(McpServerRegistration server, Action<string> log)
    {
        if (server.Options.Transport == McpTransport.StreamableHttp)
        {
            // HTTP 服务独立运行，不创建子进程，也不自动尝试旧版 SSE。
            return new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = server.Options.Endpoint,
                OAuth = server.OAuth,
                TransportMode = HttpTransportMode.StreamableHttp
            });
        }

        return new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = server.Name,
            Command = "dotnet",
            Arguments = [server.StdioAssembly],
            StandardErrorLines = log
        });
    }
}

internal static class McpResults
{
    public static string ReadText(CallToolResult result)
    {
        return string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>()
            .Select(block => block.Text));
    }
}
