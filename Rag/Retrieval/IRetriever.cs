// 每种检索策略返回自己排好序的候选项。不同策略的原始分数不一定可比。
internal interface IRetriever
{
    Task<IReadOnlyList<KnowledgeHit>> RetrieveAsync(string question, CancellationToken ct);
}
