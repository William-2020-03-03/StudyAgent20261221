internal sealed class KnowledgeRetriever(
    IEnumerable<IRetriever> retrievers,
    RagOptions options,
    ILogger<KnowledgeRetriever> logger,
    IRankFusion? fusion = null,
    IReranker? reranker = null)
{
    private readonly IRetriever[] strategies = retrievers.ToArray();

    public async Task<List<KnowledgeHit>> RetrieveAsync(ChatMessage question, CancellationToken ct)
    {
        // 纯拍照时网页会自动填入这句占位文字，没有适合检索的题干。
        if (!options.Enabled || (question.Image != null && question.Content == "请读出图片中的内容，并回答问题。"))
        {
            return [];
        }

        if (strategies.Length == 0 || (strategies.Length > 1 && fusion == null))
        {
            throw new InvalidOperationException("请注册至少一个 IRetriever，多路检索还需注册 IRankFusion。");
        }

        // 1. 保留每一路的独立排名，避免把余弦分数和关键词分数直接相加。
        var rankings = new List<IReadOnlyList<KnowledgeHit>>();
        foreach (var strategy in strategies)
        {
            rankings.Add(await strategy.RetrieveAsync(question.Content, ct));
        }

        // 2. 单路直接使用原排名。多路先融合，再按需结合问题和原文重排。
        var candidates = rankings.Count == 1 ? rankings[0] : fusion!.Fuse(rankings);
        if (reranker != null && candidates.Count > 0)
        {
            candidates = await reranker.RerankAsync(question.Content, candidates, ct);
        }

        // 3. 最后才限制注入上下文的小节数，保留初排靠后但可能相关的候选项。
        var hits = candidates.Take(options.TopK).ToList();
        logger.LogInformation("教材检索命中 {Count} 个小节。", hits.Count);
        return hits;
    }
}
