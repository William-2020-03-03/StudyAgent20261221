using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

internal static class CalculatorConnection
{
    public static async Task<McpClient> ConnectAsync(Action<string> log, CancellationToken cancellationToken)
    {
        var serverPath = Path.Combine(AppContext.BaseDirectory, "server", "CalculatorMcpServer.dll");
        if (!File.Exists(serverPath))
        {
            throw new FileNotFoundException($"找不到服务端，请重新生成项目。预期位置为 {serverPath}");
        }

        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "CalculatorMcpServer",
            Command = "dotnet",
            Arguments = [serverPath],
            StandardErrorLines = log
        });

        return await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
    }

    public static string ReadText(CallToolResult result)
    {
        return string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>()
            .Select(block => block.Text));
    }
}
