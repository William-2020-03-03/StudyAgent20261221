using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class ChatAgent(HttpClient client, string model)
{
    private const int MaxToolRounds = 3;
    private const int MaxCallsPerRound = 4;

    private const string Instructions =
        "你是一位帮助小学五年级学生学习的中文助手。直接回答，数学题给出答案和简洁步骤，生活问题用简单易懂的语言回答。" +
        "根据问题自行决定是否调用工具。需要准确计算四则运算时优先调用 calculate，尽量一次提交完整算式。" +
        "图片题先看清数字和符号。看不清就请孩子重新拍照，不要猜。" +
        "回答时核对算式和工具结果，不要重复调用已成功的相同算式。工具报错时修正算式或说明原因，不编造结果。";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<ChatReply> ReplyAsync(
        IReadOnlyList<ChatMessage> history,
        CancellationToken cancellationToken)
    {
        var messages = new List<OllamaMessage> { new("system", Instructions) };
        foreach (var item in history)
        {
            messages.Add(new OllamaMessage(
                item.Role,
                item.Content,
                string.IsNullOrEmpty(item.Image) ? null : [item.Image]));
        }

        var calculations = new List<Calculation>();
        for (int round = 0; ; round++)
        {
            // 1. 每轮都让模型根据当前对话决定下一步。
            var response = await AskModelAsync(messages, cancellationToken);
            var assistant = response.Message;
            if (assistant?.Role != "assistant")
            {
                throw new InvalidDataException("本地模型返回的消息格式不正确。");
            }

            // 2. 工具请求中的 content 可能为空，所以先判断 tool_calls。
            if (assistant.ToolCalls is not { Length: > 0 } calls)
            {
                if (string.IsNullOrWhiteSpace(assistant.Content))
                {
                    throw new InvalidDataException("模型没有返回内容，请重试。");
                }

                return new ChatReply(assistant.Content, response.DoneReason == "length", calculations);
            }

            if (round >= MaxToolRounds || calls.Length > MaxCallsPerRound)
            {
                throw new InvalidDataException("模型请求的计算次数过多，请把题目拆开再试。");
            }

            // 3. 保留模型原来的请求，再按顺序补上每个工具的返回值。
            messages.Add(assistant);
            foreach (var call in calls)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (call?.Function?.Name != CalculatorTool.Name)
                {
                    throw new InvalidDataException("模型请求了不支持的工具，已停止执行。");
                }

                var calculation = CalculatorTool.Execute(call.Function.Arguments ?? default);
                calculations.Add(calculation);
                messages.Add(new OllamaMessage(
                    "tool",
                    JsonSerializer.Serialize(calculation, JsonOptions),
                    ToolName: CalculatorTool.Name,
                    ToolCallId: call.Id));
            }

            // 4. 回到循环开头。下一轮模型能看到计算结果，可以回答或继续请求工具。
        }
    }

    private async Task<OllamaResponse> AskModelAsync(
        List<OllamaMessage> messages,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync("/api/chat", new
        {
            model,
            messages,
            tools = new[] { CalculatorTool.Definition },
            stream = false,
            options = new
            {
                num_ctx = 4096,
                num_predict = 512
            }
        }, JsonOptions, cancellationToken);

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            throw new InvalidDataException("Ollama 拒绝了请求，请检查模型是否支持工具调用和当前输入。");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidDataException($"Ollama 返回 {(int)response.StatusCode}，请检查本地模型是否可用。");
        }

        return await response.Content.ReadFromJsonAsync<OllamaResponse>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("Ollama 的响应为空。");
    }

    private record OllamaResponse(
        OllamaMessage? Message,
        [property: JsonPropertyName("done_reason")] string? DoneReason);

    private record OllamaMessage(
        string Role,
        string? Content,
        string[]? Images = null,
        [property: JsonPropertyName("tool_calls")] ToolCall[]? ToolCalls = null,
        [property: JsonPropertyName("tool_name")] string? ToolName = null,
        [property: JsonPropertyName("tool_call_id")] string? ToolCallId = null);

    private record ToolCall(ToolFunction? Function, string? Id, string? Type);

    private record ToolFunction(string Name, JsonElement? Arguments, int? Index);
}

internal record ChatMessage(string Role, string Content, string? Image);

internal record ChatReply(string Answer, bool Truncated, List<Calculation> Calculations);
