using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

// SDK 的工具绑定在发现它的客户端上。网站只需要它的描述和调用委托。
internal sealed record RemoteTool(
    Tool Definition,
    Func<IReadOnlyDictionary<string, object?>, CancellationToken, ValueTask<CallToolResult>> CallAsync);

internal interface IMcpToolSource
{
    bool IsConnected { get; }
    Task<IReadOnlyList<RemoteTool>> ConnectAndListAsync(CancellationToken cancellationToken);
    ValueTask DisconnectAsync();
}

// 每个服务端有自己的客户端。由 McpToolProvider 串行管理连接和断开。
internal sealed class McpClientManager(McpServerRegistration server, ILogger<McpClientManager> logger)
    : IMcpToolSource
{
    private McpClient? client;

    public bool IsConnected => client != null && !client.Completion.IsCompleted;

    public async Task<IReadOnlyList<RemoteTool>> ConnectAndListAsync(CancellationToken cancellationToken)
    {
        client = await McpClientFactory.ConnectAsync(server,
            line => logger.LogDebug("{Server}: {Line}", server.Name, line), cancellationToken);
        var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
        return tools.Select(tool => new RemoteTool(tool.ProtocolTool,
            (args, ct) => tool.CallAsync(args, cancellationToken: ct))).ToArray();
    }

    public async ValueTask DisconnectAsync()
    {
        var previous = client;
        client = null;
        if (previous != null)
        {
            await previous.DisposeAsync();
        }
    }
}
