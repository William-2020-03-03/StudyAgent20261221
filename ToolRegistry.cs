using System.Text.Json;

// 每个工具把“给模型看的说明”和“本机执行的方法”放在一起。
internal sealed record AgentTool(
    string Name,
    string Description,
    object Parameters,
    Func<JsonElement, object> Execute)
{
    // 只发送描述和参数结构，不把 C# 委托序列化给 Ollama。
    public object Definition => new
    {
        type = "function",
        function = new
        {
            name = Name,
            description = Description,
            parameters = Parameters
        }
    };
}

internal static class ToolRegistry
{
    private static readonly AgentTool[] Tools =
    [
        CalculatorTool.Tool,
        DictionaryTool.Tool,
        DateTool.Tool
    ];

    public static readonly object[] Definitions = Tools.Select(tool =>
    {
        return tool.Definition;
    }).ToArray();

    // 只允许模型调用列表中的工具。未知名称不能执行任何方法。
    public static AgentTool Resolve(string? name)
    {
        foreach (var tool in Tools)
        {
            if (tool.Name == name)
            {
                return tool;
            }
        }

        throw new InvalidDataException("模型请求了不支持的工具，已停止执行。");
    }
}
