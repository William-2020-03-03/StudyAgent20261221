using Microsoft.Extensions.Configuration;

internal enum McpTransport
{
    Stdio,
    StreamableHttp
}

// 三个入口共用相同的配置约定。启动时读取一次，运行期间不切换已有连接。
internal sealed record McpOptions(McpTransport Transport, Uri Endpoint)
{
    public static McpOptions LoadFromOutput()
    {
        using var configuration = new ConfigurationManager();
        configuration.SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.json");
        return FromConfiguration(configuration);
    }

    public static McpOptions FromConfiguration(IConfiguration configuration)
    {
        var transport = configuration["Mcp:Transport"]?.Trim().ToLowerInvariant() switch
        {
            null or "stdio" => McpTransport.Stdio,
            "streamablehttp" => McpTransport.StreamableHttp,
            _ => throw new InvalidOperationException("Mcp:Transport 只能是 Stdio 或 StreamableHttp。")
        };

        var address = configuration["Mcp:Endpoint"] ?? "http://localhost:5100/mcp";
        if (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttp || !endpoint.IsLoopback || endpoint.Port == 0 ||
            endpoint.Host is not ("localhost" or "127.0.0.1" or "[::1]") ||
            endpoint.AbsolutePath != "/mcp" || endpoint.UserInfo.Length != 0 ||
            endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
        {
            throw new InvalidOperationException(
                "本地实验的 Mcp:Endpoint 必须是回环 HTTP 地址，例如 http://localhost:5100/mcp。");
        }

        return new McpOptions(transport, endpoint);
    }
}
