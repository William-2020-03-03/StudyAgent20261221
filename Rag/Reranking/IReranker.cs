internal interface IReranker
{
    // 同时读取问题和候选原文，返回重排后的列表。最终 TopK 由 KnowledgeRetriever 截取。
    Task<IReadOnlyList<KnowledgeHit>> RerankAsync(
        string question, IReadOnlyList<KnowledgeHit> candidates, CancellationToken ct);
}
