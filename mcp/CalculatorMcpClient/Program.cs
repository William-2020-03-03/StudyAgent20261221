using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

var expression = args.Length == 0 ? "167 * 8 - 36" : string.Join(" ", args);
var serverPath = Path.Combine(AppContext.BaseDirectory, "server", "CalculatorMcpServer.dll");
if (!File.Exists(serverPath))
{
    Console.Error.WriteLine($"找不到服务端，请重新生成客户端项目。预期位置为 {serverPath}");
    return 1;
}

// 第一步：描述子进程的启动命令。连接时由 SDK 启动进程并接管标准输入和输出。
var transport = new StdioClientTransport(new StdioClientTransportOptions
{
    Name = "CalculatorMcpServer",
    Command = "dotnet",
    Arguments = [serverPath],
    StandardErrorLines = line => Console.Error.WriteLine($"[Server] {line}")
});

try
{
    await using var client = await McpClient.CreateAsync(transport);

    // 第二步：向已连接的服务端请求工具列表（tools/list）。
    var tools = await client.ListToolsAsync();
    Console.WriteLine($"发现 {tools.Count} 个工具");
    foreach (var tool in tools)
    {
        Console.WriteLine($"{tool.Name} — {tool.Description}");
        Console.WriteLine($"输入参数 {tool.ProtocolTool.InputSchema}");
    }

    // 本节由客户端按名称选择工具，后续再交给模型选择。
    var calculator = tools.FirstOrDefault(tool => tool.Name == "calculate");
    if (calculator is null)
    {
        Console.Error.WriteLine("服务端没有提供 calculate 工具。");
        return 1;
    }

    // 第三步：算式作为工具参数发送（tools/call），由服务端计算。
    var arguments = new Dictionary<string, object?>
    {
        ["expression"] = expression
    };
    var result = await client.CallToolAsync(calculator.Name, arguments);
    var text = string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>()
        .Select(block => block.Text));

    if (result.IsError == true)
    {
        Console.Error.WriteLine($"计算失败：{text}");
        return 1;
    }

    if (string.IsNullOrWhiteSpace(text))
    {
        Console.Error.WriteLine("计算器没有返回文本结果。");
        return 1;
    }

    Console.WriteLine($"{expression} = {text}");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"MCP 连接或调用失败：{ex.Message}");
    return 1;
}
