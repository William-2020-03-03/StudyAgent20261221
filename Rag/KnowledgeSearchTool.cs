using System.Text.Json;

internal sealed class KnowledgeSearchTool
{
    private const int MaxQueryLength = 200;
    private const int MaxSearches = 2;
    private readonly KnowledgeRetriever retriever;
    private readonly HashSet<string> queries = new(StringComparer.OrdinalIgnoreCase);

    public AgentTool Tool { get; }

    public KnowledgeSearchTool(KnowledgeRetriever retriever)
    {
        this.retriever = retriever;
        Tool = new AgentTool(
            "search_knowledge",
            "检索本地《五年级数学小讲义》的例题、条件和解题方法。问讲义、教材或其中的具体例题时使用。纯算式、闲聊和一般常识无需检索。",
            new
            {
                type = "object",
                properties = new
                {
                    query = new
                    {
                        type = "string",
                        description = "简短、独立的检索词，保留题目中的名称和要查的内容。不要猜测答案或补充未知数字。",
                        minLength = 1,
                        maxLength = MaxQueryLength
                    }
                },
                required = new[] { "query" },
                additionalProperties = false
            },
            ExecuteAsync);
    }

    private async Task<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken ct)
    {
        if (arguments.ValueKind != JsonValueKind.Object ||
            !arguments.TryGetProperty("query", out var value) ||
            value.ValueKind != JsonValueKind.String ||
            arguments.EnumerateObject().Count() != 1)
        {
            return Failure(null, "只接受一个字符串参数 query。");
        }

        var query = value.GetString()!.Trim();
        if (query.Length is 0 or > MaxQueryLength)
        {
            return Failure(null, $"检索词应为 1～{MaxQueryLength} 个字符。");
        }

        // 工具结果会保留在本次 Agent Loop 中。重复追加同一段教材会挤占上下文。
        if (queries.Count >= MaxSearches)
        {
            return Failure(query, "本次检索次数已用完，请根据已有资料回答，资料不足时直接说明。");
        }

        if (!queries.Add(query))
        {
            return Failure(query, "已经检索过相同内容，请使用之前的结果。");
        }

        var hits = await retriever.RetrieveAsync(query, ct);
        if (hits.Count == 0)
        {
            return Failure(query, "没有可用的教材片段，请勿猜测讲义内容。");
        }

        var sections = hits.Select(hit =>
            new RetrievedSection(hit.Source, hit.Section.Heading, hit.Score)).ToList();
        var text = string.Join("\n\n", hits.Select(hit => $"## {hit.Section.Heading}\n{hit.Section.Content}"));
        return new ToolResult(new KnowledgeSearchResult(query, sections), text);
    }

    private static ToolResult Failure(string? query, string error)
    {
        return new ToolResult(new KnowledgeSearchResult(query, [], error), error);
    }
}

internal record KnowledgeSearchResult(string? Query, List<RetrievedSection> Sections, string? Error = null);
