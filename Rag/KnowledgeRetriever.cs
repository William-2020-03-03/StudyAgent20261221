internal sealed class KnowledgeRetriever(
    IEnumerable<IRetriever> retrievers,
    RagOptions options,
    ILogger<KnowledgeRetriever> logger,
    IRankFusion? fusion = null,
    IReranker? reranker = null)
{
    private readonly IRetriever[] strategies = retrievers.ToArray();

    public async Task<List<KnowledgeHit>> RetrieveAsync(string query, CancellationToken ct)
    {
        if (!options.Enabled || string.IsNullOrWhiteSpace(query))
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
            rankings.Add(await strategy.RetrieveAsync(query, ct));
        }

        // 2. 单路直接使用原排名。多路先融合，再按需结合问题和原文重排。
        var candidates = rankings.Count == 1 ? rankings[0] : fusion!.Fuse(rankings);
        if (reranker != null && candidates.Count > 0)
        {
            candidates = await reranker.RerankAsync(query, candidates, ct);
        }

        // 3. 最后才限制注入上下文的小节数，保留初排靠后但可能相关的候选项。
        var hits = candidates.Take(options.TopK).ToList();
        logger.LogInformation("教材检索命中 {Count} 个小节。", hits.Count);
        return hits;
    }
}
