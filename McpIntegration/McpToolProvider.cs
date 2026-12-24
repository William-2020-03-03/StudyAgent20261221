internal interface IMcpToolAdapter
{
    string Name { get; }
    AgentTool? Fallback { get; }
    AgentTool Adapt(RemoteTool remote, McpTransport transport);
}

// 一个 Provider 对应一个服务端。缓存只在创建它的连接有效时复用。
internal sealed class McpToolProvider(
    McpServerRegistration server,
    IMcpToolSource source,
    IReadOnlyList<IMcpToolAdapter> adapters,
    ILogger<McpToolProvider> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private IReadOnlyList<AgentTool>? cachedTools;

    public async Task<IReadOnlyList<AgentTool>> GetToolsAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (cachedTools != null && source.IsConnected)
            {
                return cachedTools;
            }

            cachedTools = null;
            await source.DisconnectAsync();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var discovered = await source.ConnectAndListAsync(timeout.Token);

            // 按网站允许的名称取工具。服务端新增的其他工具不会自动交给模型。
            var tools = new List<AgentTool>();
            foreach (var adapter in adapters)
            {
                var remote = discovered.SingleOrDefault(tool => tool.Definition.Name == adapter.Name)
                    ?? throw new InvalidDataException($"MCP 服务端没有提供 {adapter.Name}。");
                tools.Add(adapter.Adapt(remote, server.Options.Transport));
            }

            cachedTools = tools.AsReadOnly();
            return cachedTools;
        }
        catch (Exception ex)
        {
            await source.DisconnectAsync();
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(ex, "{Server} 连接或发现失败，本次只使用已配置的备用工具。", server.Name);
            // 不缓存降级结果。下一次提问重新发现工具。
            return adapters.Select(adapter => adapter.Fallback).OfType<AgentTool>().ToArray();
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await source.DisconnectAsync();
        gate.Dispose();
    }
}
