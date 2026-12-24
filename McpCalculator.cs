using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

// 网站复用 MCP 客户端。每次提问仍有自己的 ToolRegistry 和对话状态。
internal sealed class McpCalculator(ILogger<McpCalculator> logger, McpOptions options) : IAsyncDisposable
{
    private readonly SemaphoreSlim connectionLock = new(1, 1);
    private McpClient? client;
    private AgentTool? calculator;

    public async Task<AgentTool> GetToolAsync(CancellationToken cancellationToken)
    {
        // 两个页面同时首次提问时，只初始化一次客户端。
        await connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (client != null && !client.Completion.IsCompleted && calculator != null)
            {
                return calculator;
            }

            await DisconnectAsync();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            client = await CalculatorConnection.ConnectAsync(options,
                line => logger.LogDebug("Calculator MCP: {Line}", line), timeout.Token);

            // tools/list 可以返回多个工具。只允许这个服务端提供 calculate。
            var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
            var remote = tools.SingleOrDefault(tool => tool.Name == CalculatorTool.Tool.Name)
                ?? throw new InvalidDataException("MCP 服务端没有提供 calculate。");

            calculator = Adapt(remote.ProtocolTool, (arguments, ct) =>
                remote.CallAsync(arguments, cancellationToken: ct));
            return calculator;
        }
        catch (Exception ex)
        {
            await DisconnectAsync();
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(ex, "MCP 计算器连接或发现失败，本次提问使用本地计算器。");
            return CalculatorTool.Tool;
        }
        finally
        {
            connectionLock.Release();
        }
    }

    // 把 MCP 的工具描述和调用方法适配为现有 AgentTool。
    internal AgentTool Adapt(
        Tool definition,
        Func<IReadOnlyDictionary<string, object?>, CancellationToken, ValueTask<CallToolResult>> call)
    {
        return new AgentTool(
            definition.Name,
            definition.Description ?? CalculatorTool.Tool.Description,
            definition.InputSchema,
            ExecuteAsync)
        {
            McpTransport = options.Transport.ToString()
        };

        async Task<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
        {
            var expression = CalculatorTool.ReadExpression(arguments);
            if (expression == null)
            {
                return new ToolResult(CalculatorTool.InvalidArguments);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                // tools/call 只在模型真正请求计算时执行。
                var result = await call(new Dictionary<string, object?>
                {
                    ["expression"] = expression
                }, timeout.Token);
                var text = CalculatorConnection.ReadText(result);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return new ToolResult(new Calculation(null, null, "MCP 计算器未返回文本。"));
                }

                return new ToolResult(result.IsError == true
                    ? new Calculation(null, null, text)
                    : new Calculation(expression, text, null));
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogWarning(ex, "MCP 计算器调用失败。");
                return new ToolResult(new Calculation(null, null, "MCP 计算器调用失败，请稍后再试。"));
            }
        }
    }

    private async ValueTask DisconnectAsync()
    {
        calculator = null;
        var previous = client;
        client = null;
        if (previous != null)
        {
            await previous.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        connectionLock.Dispose();
    }
}
