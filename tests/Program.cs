using System.Net;
using System.Text;
using System.Text.Json;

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
Check(plain.Truncated && plain.Calculations.Count == 0 && direct.Requests.Count == 1, "Direct reply");

var math = new FakeOllama(calculate, answer);
var reply = await Ask(math, "计算图中的算式", "AQID");
Check(reply.Answer == "答案是 1300。" && !reply.Truncated, "Final reply");
Check(reply.Calculations.Single().Result == "1300", "Calculator trace");
var first = math.Requests[0];
Check(first.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString() == "calculate",
    "Declare the tool");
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

await ExpectRejection(new FakeOllama(calculate.Replace("calculate", "unknown")), "不支持的工具");
await ExpectRejection(new FakeOllama(calculate, calculate, calculate, calculate), "次数过多");
Console.WriteLine("All offline calculator and agent checks passed.");

static async Task<ChatReply> Ask(FakeOllama handler, string question, string? image = null)
{
    using var client = new HttpClient(handler) { BaseAddress = new Uri("http://offline.invalid") };
    var agent = new ChatAgent(client, "test-model");
    return await agent.ReplyAsync([new ChatMessage("user", question, image)], CancellationToken.None);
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

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var json = await request.Content!.ReadAsStringAsync(cancellationToken);
        Requests.Add(JsonSerializer.Deserialize<JsonElement>(json));

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responses[Requests.Count - 1], Encoding.UTF8, "application/json")
        };
    }
}
