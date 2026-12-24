using System.Text.Json;

// Output 用于网页和历史记录。工具可另给模型一份临时正文，避免把整段讲义写进历史。
internal sealed record ToolResult(object Output, string? ModelContent = null);

// 每个工具把“给模型看的说明”和“如何执行”放在一起。
internal sealed record AgentTool(
    string Name,
    string Description,
    object Parameters,
    Func<JsonElement, CancellationToken, Task<ToolResult>> ExecuteAsync)
{
    // 只用于标注网页和历史记录，不发给模型。
    public string? McpTransport { get; init; }
    public bool ViaMcp => McpTransport != null;

    // 本地同步工具统一包装成可等待的调用方式。
    public AgentTool(string name, string description, object parameters, Func<JsonElement, object> execute)
        : this(name, description, parameters, (args, _) => Task.FromResult(new ToolResult(execute(args))))
    {
    }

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

internal sealed class ToolRegistry
{
    private readonly List<AgentTool> tools;

    public object[] Definitions { get; }

    // 每次提问创建一份注册表，检索工具只在本次对话轮次内共享状态。
    public ToolRegistry(KnowledgeRetriever? knowledge, IReadOnlyList<AgentTool> mcpTools)
    {
        tools = [.. mcpTools, DictionaryTool.Tool, DateTool.Tool];

        if (knowledge != null)
        {
            tools.Add(new KnowledgeSearchTool(knowledge).Tool);
        }

        // 模型按名称选择工具。同名时拒绝注册，避免调用错服务。
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in tools)
        {
            if (!names.Add(tool.Name))
            {
                throw new InvalidDataException($"工具名称重复，无法注册 {tool.Name}。");
            }
        }

        Definitions = tools.Select(tool => tool.Definition).ToArray();
    }

    // 只允许模型调用列表中的工具。未知名称不能执行任何方法。
    public AgentTool Resolve(string? name)
    {
        foreach (var tool in tools)
        {
            if (tool.Name == name)
            {
                return tool;
            }
        }

        throw new InvalidDataException("模型请求了不支持的工具，已停止执行。");
    }
}
