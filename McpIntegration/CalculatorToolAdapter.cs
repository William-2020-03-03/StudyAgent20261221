using System.Text.Json;

// 网站对 calculate 的约定集中在这里。适配器只处理参数、结果和错误。
internal sealed class CalculatorToolAdapter(ILogger<CalculatorToolAdapter> logger) : IMcpToolAdapter
{
    public string Name => CalculatorTool.Tool.Name;
    public AgentTool Fallback => CalculatorTool.Tool;

    public AgentTool Adapt(RemoteTool remote, McpTransport transport)
    {
        var definition = remote.Definition;
        return new AgentTool(
            definition.Name,
            definition.Description ?? CalculatorTool.Tool.Description,
            definition.InputSchema,
            ExecuteAsync)
        {
            McpTransport = transport.ToString()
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
                var result = await remote.CallAsync(new Dictionary<string, object?>
                {
                    ["expression"] = expression
                }, timeout.Token);
                var text = McpResults.ReadText(result);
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
}
