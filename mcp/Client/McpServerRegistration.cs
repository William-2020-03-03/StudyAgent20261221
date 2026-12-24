using ModelContextProtocol.Authentication;

// 每个注册项代表一个服务端。只有 HTTP 传输会读取可选的 OAuth 配置。
internal sealed record McpServerRegistration(string Name, McpOptions Options, string StdioAssembly)
{
    public ClientOAuthOptions? OAuth { get; init; }

    public static McpServerRegistration Calculator(McpOptions options)
    {
        return new McpServerRegistration("CalculatorMcpServer", options,
            Path.Combine(AppContext.BaseDirectory, "server", "CalculatorMcpServer.dll"));
    }
}
