using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

Console.OutputEncoding = new UTF8Encoding(false);
var displayOptions = new JsonSerializerOptions
{
    Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
};
var expression = args.Length == 0 ? "167 * 8 - 36" : string.Join(" ", args);

try
{
    // 第一步：按配置连接。后续工具发现和调用与传输方式无关。
    var options = McpOptions.LoadFromOutput();
    Console.WriteLine(options.Transport == McpTransport.StreamableHttp
        ? $"MCP 传输方式：Streamable HTTP（{options.Endpoint}）"
        : "MCP 传输方式：STDIO");
    var server = McpServerRegistration.Calculator(options);
    await using var client = await McpClientFactory.ConnectAsync(
        server, line => Console.Error.WriteLine($"[Server] {line}"), CancellationToken.None);

    // 第二步：向已连接的服务端请求工具列表（tools/list）。
    var tools = await client.ListToolsAsync();
    Console.WriteLine($"发现 {tools.Count} 个工具");
    foreach (var tool in tools)
    {
        Console.WriteLine($"{tool.Name} — {tool.Description}");
        var schema = JsonSerializer.Serialize(tool.ProtocolTool.InputSchema, displayOptions);
        Console.WriteLine($"输入参数 {schema}");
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
    var text = McpResults.ReadText(result);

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
