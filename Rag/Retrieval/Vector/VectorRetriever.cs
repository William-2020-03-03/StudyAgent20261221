using System.Text.Json;
using Microsoft.EntityFrameworkCore;

internal sealed class VectorRetriever(
    KnowledgeIndex index,
    IHttpClientFactory clients,
    RagOptions options,
    ILogger<VectorRetriever> logger) : IRetriever
{
    public async Task<IReadOnlyList<KnowledgeHit>> RetrieveAsync(string question, CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient("ollama");
            client.Timeout = TimeSpan.FromMinutes(2);

            // 先取得问题向量的实际维度，再加载或重建同维度的教材索引。
            var query = await LocalEmbedder.EmbedAsync(client, options.EmbeddingModel, [question], ct);
            var sections = await index.LoadAsync(client, query[0].Length, ct);
            return Rank(query[0], sections, options.MinSimilarity);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or InvalidDataException
                or IOException or UnauthorizedAccessException or JsonException or ArgumentException
                or DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            // 只跳过向量检索，保留其他检索策略和原有问答功能。
            logger.LogWarning("本次跳过向量检索，原因 {ErrorType}。请检查 Data/Math.md 和模型 {Model}。",
                ex.GetType().Name, options.EmbeddingModel);
            return [];
        }
    }

    private static List<KnowledgeHit> Rank(
        double[] queryVector, IEnumerable<IndexedSection> sections, double minSimilarity)
    {
        var scored = new List<KnowledgeHit>();
        foreach (var item in sections)
        {
            double score = VectorMath.CosineSimilarity(queryVector, item.Vector);
            scored.Add(new KnowledgeHit(KnowledgeIndex.Source, item.Position, item.Section, score));
        }

        // MinSimilarity 是余弦相似度阈值，只在向量检索中使用。
        return scored
            .Where(hit => hit.Score >= minSimilarity)
            .OrderByDescending(hit => hit.Score)
            .ToList();
    }
}
