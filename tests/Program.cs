using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

// 只运行 C# 方法。所有 HTTP 请求都会被 FakeOllama 拦截，绝不连接真实模型。
var examples = new Dictionary<string, string>
{
    ["167 * 8 - 36"] = "1300",
    ["2 + 3 × 4"] = "14",
    ["（2 + 3）× 4"] = "20",
    ["12 ÷ 3 / 2"] = "2",
    ["0.1 + 0.2"] = "0.3",
    ["1 / 3 * 3"] = "1",
    ["-2 / 6"] = "-1/3",
    ["7 - 10 + 3"] = "0",
    ["-(1.5 + .5) * -2"] = "4"
};

foreach (var (expression, expected) in examples)
{
    Check(Calculator.Calculate(expression) == expected, expression);
}

foreach (var invalid in new[] { "1 / (2-2)", "(2+3", "1 2", "1.2.3", "1;exit", "", new string('9', 121) })
{
    var result = CalculatorTool.Execute(JsonSerializer.SerializeToElement(new { expression = invalid }));
    Check(result.Error != null && result.Result == null, "Reject: " + invalid);
}

// 先单测工具本身，不经过模型。
var word = DictionaryTool.Execute(Json("""{"word":"  CuRiOuS "}"""));
Check(word is { Word: "curious", Error: null, Example: not null } && word.Meaning!.Contains("好奇"),
    "Case-insensitive offline lookup");
var missing = DictionaryTool.Execute(Json("""{"word":"zzunknown"}"""));
Check(missing is { Word: "zzunknown", Error: not null, Meaning: null }, "Missing word");
foreach (var badWord in new[] { "{}", """{"word":1}""", """{"word":"two words"}""", """{"word":"apple","x":1}""" })
{
    Check(DictionaryTool.Execute(Json(badWord)).Error != null, "Reject invalid word: " + badWord);
}

var today = new DateOnly(2028, 2, 28);
var leapDay = DateTool.Evaluate(Json("""{"date":"today","days":1}"""), today);
Check(leapDay.Date == new DateOnly(2028, 2, 29) && leapDay.WeekdayEnglish == "Tuesday", "Leap day");
Check(DateTool.Evaluate(Json("""{"date":"today"}"""), today).Weekday == "星期一", "Local weekday");
Check(DateTool.Execute(Json("""{"date":"2027-01-01","days":-1}""")).Date == new DateOnly(2026, 12, 31),
    "Subtract one day across years");
Check(DateTool.Execute(Json("""{"date":"2028-03-01","endDate":"2028-02-28"}""")).Days == -2,
    "Signed day difference");
Check(DateTool.Evaluate(Json("""{"date":"2028-02-28","endDate":"today"}"""), today).Days == 0,
    "Same date");
foreach (var badDate in new[]
{
    "{}",
    """{"date":"2027-02-29"}""",
    """{"date":"today","days":1.5}""",
    """{"date":"today","days":1,"endDate":"today"}""",
    """{"date":"today","endDate":"2028-13-01"}""",
    """{"date":"9999-12-31","days":1}""",
    """{"date":"0001-01-01","days":-1}""",
    """{"date":"today","extra":true}"""
})
{
    Check(DateTool.Execute(Json(badDate)).Error != null, "Reject invalid date: " + badDate);
}

const string answer = """
    {"message":{"role":"assistant","content":"答案是 1300。"},"done_reason":"stop"}
    """;
const string calculate = """
    {"message":{"role":"assistant","content":"","tool_calls":[
      {"id":"call_1","function":{"index":0,"name":"calculate","arguments":{"expression":"167 * 8 - 36"}}}
    ]}}
    """;

var direct = new FakeOllama("""
    {"message":{"role":"assistant","content":"天空散射了蓝光。"},"done_reason":"length"}
    """);
var plain = await Ask(direct, "为什么天空是蓝色的？");
Check(plain.Truncated && plain.ToolRuns.Count == 0 && direct.Requests.Count == 1, "Direct reply");

var math = new FakeOllama(calculate, answer);
var reply = await Ask(math, "计算图中的算式", "AQID");
Check(reply.Answer == "答案是 1300。" && !reply.Truncated, "Final reply");
Check(reply.Calculations.Single().Result == "1300", "Calculator trace");
var first = math.Requests[0];
var names = new HashSet<string>();
foreach (var definition in first.GetProperty("tools").EnumerateArray())
{
    var function = definition.GetProperty("function");
    names.Add(function.GetProperty("name").GetString()!);
    Check(function.GetProperty("parameters").GetProperty("required").GetArrayLength() == 1, "Tool schema");
}
Check(names.SetEquals(["calculate", "lookup_word", "date_math"]), "No search tool when RAG is disabled");
var messages = math.Requests[1].GetProperty("messages");
Check(messages[1].GetProperty("images")[0].GetString() == "AQID", "Preserve image");
Check(messages[2].GetProperty("tool_calls")[0].GetProperty("id").GetString() == "call_1", "Keep call");
Check(messages[3].GetProperty("role").GetString() == "tool", "Tool role");
Check(messages[3].GetProperty("tool_name").GetString() == "calculate", "Tool name");
Check(messages[3].GetProperty("tool_call_id").GetString() == "call_1", "Call ID");
var output = JsonSerializer.Deserialize<Calculation>(
    messages[3].GetProperty("content").GetString()!, JsonSerializerOptions.Web);
Check(output?.Result == "1300", "Send the actual calculation back to the model");

var retry = new FakeOllama("""
    {"message":{"role":"assistant","tool_calls":[
      {"function":{"name":"calculate","arguments":{"expression":"1 / 0"}}},
      {"function":{"name":"calculate"}}
    ]}}
    """, calculate, answer);
var retried = await Ask(retry, "重新检查算式");
Check(retried.Calculations is [{ Error: not null }, { Error: not null }, { Result: "1300" }],
    "Multiple calls, invalid arguments and recovery");

// 同一轮中模型请求两个工具，两个结果都要按调用 ID 返回。
var mixed = new FakeOllama("""
    {"message":{"role":"assistant","tool_calls":[
      {"id":"w1","function":{"name":"lookup_word","arguments":{"word":"apple"}}},
      {"id":"c1","function":{"name":"calculate","arguments":{"expression":"6*7"}}}
    ]}}
    """, """{"message":{"role":"assistant","content":"apple 是苹果，6 × 7 = 42。"}}""");
var mixedReply = await Ask(mixed, "查 apple，再算 6 × 7。");
Check(mixedReply.ToolRuns.Count == 2, "Two tools in the same round");
Check(mixedReply.ToolRuns[0] is { Round: 1, Name: "lookup_word", Output: WordResult { Word: "apple" } },
    "Dictionary result");
Check(mixedReply.ToolRuns[1] is { Round: 1, Name: "calculate", Output: Calculation { Result: "42" } },
    "Calculator result");
Check(mixedReply.Calculations.Single().Result == "42", "Legacy calculations");
var mixedHistory = mixed.Requests[1].GetProperty("messages");
CheckToolMessage(mixedHistory[3], "lookup_word", "w1", "meaning", "名词：苹果");
CheckToolMessage(mixedHistory[4], "calculate", "c1", "result", "42");

// 下一次请求带着日期结果，模拟模型再请求词典。这里不会真的调用 Qwen。
var chained = new FakeOllama("""
    {"message":{"role":"assistant","tool_calls":[
      {"id":"d1","function":{"name":"date_math","arguments":{"date":"2028-02-28","days":1}}}
    ]}}
    """, """
    {"message":{"role":"assistant","tool_calls":[
      {"id":"w2","function":{"name":"lookup_word","arguments":{"word":"Tuesday"}}}
    ]}}
    """, """{"message":{"role":"assistant","content":"星期二，Tuesday。"}}""");
var chainedReply = await Ask(chained, "算出日期后查对应星期的英文。");
CheckToolMessage(chained.Requests[1].GetProperty("messages")[3], "date_math", "d1", "weekdayEnglish", "Tuesday");
CheckToolMessage(chained.Requests[2].GetProperty("messages")[5], "lookup_word", "w2", "meaning", "名词：星期二");
Check(chainedReply.ToolRuns is [{ Round: 1, Name: "date_math" }, { Round: 2, Name: "lookup_word" }],
    "Dependent tool rounds");
var webReply = JsonSerializer.SerializeToElement(chainedReply, JsonSerializerOptions.Web);
Check(webReply.GetProperty("toolRuns")[0].GetProperty("output").GetProperty("date").GetString() == "2028-02-29",
    "Date sent to the browser");

await ExpectRejection(new FakeOllama(calculate.Replace("calculate", "unknown")), "不支持的工具");
await ExpectRejection(new FakeOllama(calculate.Replace("calculate", "search_knowledge")), "不支持的工具");
await ExpectRejection(new FakeOllama(calculate, calculate, calculate, calculate), "次数过多");
CheckMcpOptions();
await CheckMcpRegistrationAsync();
await CheckMcpCalculatorAsync(McpTransport.Stdio);
await CheckMcpCalculatorAsync(McpTransport.StreamableHttp);
Console.WriteLine("All offline tool and agent checks passed.");
await HistoryChecks.RunAsync();
await MemoryChecks.RunAsync();
await RagChecks.RunAsync();

// 只构造传输对象，不调用 ConnectAsync，不创建进程或发送 HTTP 请求。
static void CheckMcpOptions()
{
    // 控制台和服务端通过输出目录加载配置，网站则使用应用配置。
    var settings = McpOptions.LoadFromOutput();
    using var website = new ConfigurationManager();
    website.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
    Check(settings == McpOptions.FromConfiguration(website), "Same MCP configuration across entry points");

    using var config = new ConfigurationManager();
    var stdio = McpOptions.FromConfiguration(config);
    Check(McpClientFactory.CreateTransport(McpServerRegistration.Calculator(stdio), _ => { })
        is StdioClientTransport, "Default STDIO");

    config["Mcp:Transport"] = "StreamableHttp";
    config["Mcp:Endpoint"] = "http://127.0.0.1:5111/mcp";
    var http = McpOptions.FromConfiguration(config);
    Check(http.Endpoint.Port == 5111 &&
        McpClientFactory.CreateTransport(McpServerRegistration.Calculator(http), _ => { })
            is HttpClientTransport, "HTTP endpoint selection");

    foreach (var (name, address) in new[]
    {
        ("Sse", "http://localhost:5100/mcp"),
        ("StreamableHttp", "http://0.0.0.0:5100/mcp"),
        ("StreamableHttp", "http://localhost:5100/wrong")
    })
    {
        config["Mcp:Transport"] = name;
        config["Mcp:Endpoint"] = address;
        try
        {
            McpOptions.FromConfiguration(config);
            throw new Exception("Expected invalid MCP configuration");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Mcp:"))
        {
            // 非法配置应在启动时直接报错。
        }
    }
}

// 解析网站的真实 DI 配置。只有 GetToolsAsync 才能触发连接。
static async Task CheckMcpRegistrationAsync()
{
    using var configuration = new ConfigurationManager();
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddStudyMcp(configuration);
    await using var container = services.BuildServiceProvider(validateScopes: true);
    var provider = container.GetServices<McpToolProvider>().Single();
    Check(ReferenceEquals(provider, container.GetRequiredService<McpToolProvider>()), "One provider per server");
}

// 仅模拟 SDK 返回的数据，不启动网站、Ollama 或 MCP 子进程。
static async Task CheckMcpCalculatorAsync(McpTransport transport)
{
    var settings = new McpOptions(transport, new Uri("http://localhost:5100/mcp"));
    var adapter = new CalculatorToolAdapter(NullLogger<CalculatorToolAdapter>.Instance);
    var definition = new Tool
    {
        Name = "calculate",
        Description = "测试服务端提供的计算器",
        InputSchema = Json("""{"type":"object","properties":{"expression":{"type":"string","maxLength":99}},"required":["expression"]}""")
    };
    var calls = 0;
    var remote = new RemoteTool(definition, (arguments, ct) =>
    {
        ct.ThrowIfCancellationRequested();
        calls++;
        Check(arguments.Count == 1, "Only the expression reaches MCP");
        var expression = (string)arguments["expression"]!;
        var error = expression == "1 / 0";
        return ValueTask.FromResult(new CallToolResult
        {
            IsError = error,
            Content = [new TextContentBlock { Text = error ? "除数不能为零。" : "1300" }]
        });
    });

    var unknown = new RemoteTool(new Tool { Name = "unknown", InputSchema = definition.InputSchema },
        (_, _) => throw new Exception("Unexpected tool call"));
    var source = new FakeMcpSource { Tools = [unknown, remote] };
    await using var provider = new McpToolProvider(McpServerRegistration.Calculator(settings),
        source, [adapter], NullLogger<McpToolProvider>.Instance);

    var requests = await Task.WhenAll(provider.GetToolsAsync(CancellationToken.None),
        provider.GetToolsAsync(CancellationToken.None));
    var tool = requests[0].Single();
    Check(tool.Name == "calculate" && ReferenceEquals(tool, requests[1].Single()) &&
        source.Discoveries == 1 && calls == 0, "Cache only allowed tools without invoking them");

    var model = new FakeOllama(calculate, answer);
    using var http = new HttpClient(model) { BaseAddress = new Uri("http://offline.invalid") };
    var agent = new ChatAgent(http, "test-model", mcpTools: requests[0]);
    var reply = await agent.ReplyAsync([new ChatMessage("user", "计算", null)], [], CancellationToken.None);
    var function = model.Requests[0].GetProperty("tools").EnumerateArray()
        .Select(t => t.GetProperty("function"))
        .Single(f => f.GetProperty("name").GetString() == "calculate");
    Check(function.GetProperty("description").GetString() == definition.Description &&
        function.GetProperty("parameters").GetProperty("properties").GetProperty("expression")
            .GetProperty("maxLength").GetInt32() == 99, "Use the discovered MCP definition once");
    Check(calls == 1 && reply.ToolRuns is [{ ViaMcp: true, Output: Calculation { Expression: "167 * 8 - 36", Result: "1300" } }],
        "MCP calculator trace");
    Check(reply.ToolRuns.Single().McpTransport == transport.ToString(), "Show selected MCP transport");
    CheckToolMessage(model.Requests[1].GetProperty("messages")[3], "calculate", "call_1", "result", "1300");

    var failed = await tool.ExecuteAsync(Json("""{"expression":"1 / 0"}"""), CancellationToken.None);
    Check(failed.Output is Calculation { Result: null, Error: "除数不能为零。" }, "MCP tool error");
    var invalid = await tool.ExecuteAsync(Json("""{"expression":"2+2","extra":true}"""), CancellationToken.None);
    Check(invalid.Output is Calculation { Error: not null } && calls == 2, "Reject extra arguments before MCP");
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    try
    {
        await tool.ExecuteAsync(Json("""{"expression":"1+1"}"""), canceled.Token);
        throw new Exception("Expected cancellation");
    }
    catch (OperationCanceledException) when (canceled.IsCancellationRequested)
    {
        Check(calls == 2, "MCP cancellation");
    }

    await source.DisconnectAsync();
    source.Tools = [unknown];
    var fallback = await provider.GetToolsAsync(CancellationToken.None);
    Check(fallback.Single() == CalculatorTool.Tool && !source.IsConnected, "Missing calculator uses local fallback");

    source.Tools = [remote with { CallAsync = (_, _) => throw new IOException("offline") }];
    var recovered = (await provider.GetToolsAsync(CancellationToken.None)).Single();
    Check(recovered.ViaMcp && source.Discoveries == 3, "Reconnect without caching the fallback");
    var failure = await recovered.ExecuteAsync(Json("""{"expression":"1+1"}"""), CancellationToken.None);
    Check(failure.Output is Calculation { Error: not null, Result: null }, "Do not replay failed calls locally");

    try
    {
        _ = new ToolRegistry(null, [tool, recovered]);
        throw new Exception("Expected duplicate tool name rejection");
    }
    catch (InvalidDataException ex) when (ex.Message.Contains("calculate"))
    {
        // 不允许两个服务以同一个名字向模型公开工具。
    }
}

static JsonElement Json(string json)
{
    return JsonSerializer.Deserialize<JsonElement>(json);
}

static void CheckToolMessage(JsonElement message, string name, string id, string field, string expected)
{
    Check(message.GetProperty("role").GetString() == "tool", "Tool role");
    Check(message.GetProperty("tool_name").GetString() == name, "Tool name: " + name);
    Check(message.GetProperty("tool_call_id").GetString() == id, "Tool ID: " + id);
    var result = Json(message.GetProperty("content").GetString()!);
    Check(result.GetProperty(field).GetString() == expected, "Tool output: " + field);
}

static async Task<ChatReply> Ask(FakeOllama handler, string question, string? image = null)
{
    using var client = new HttpClient(handler) { BaseAddress = new Uri("http://offline.invalid") };
    var agent = new ChatAgent(client, "test-model");
    return await agent.ReplyAsync([new ChatMessage("user", question, image)], [], CancellationToken.None);
}

static async Task ExpectRejection(FakeOllama handler, string reason)
{
    try
    {
        await Ask(handler, "计算");
    }
    catch (InvalidDataException ex) when (ex.Message.Contains(reason))
    {
        return;
    }

    throw new Exception("Expected rejection: " + reason);
}

static void Check(bool passed, string description)
{
    if (!passed)
    {
        throw new Exception("Failed: " + description);
    }
}

internal sealed class FakeOllama(params string[] responses) : HttpMessageHandler
{
    public List<JsonElement> Requests { get; } = [];
    public Func<Task>? BeforeReply { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var json = await request.Content!.ReadAsStringAsync(cancellationToken);
        Requests.Add(JsonSerializer.Deserialize<JsonElement>(json));
        if (BeforeReply != null)
        {
            await BeforeReply();
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responses[Requests.Count - 1], Encoding.UTF8, "application/json")
        };
    }
}
