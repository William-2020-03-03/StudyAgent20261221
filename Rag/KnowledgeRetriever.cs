using System.Text.Json;
using Microsoft.EntityFrameworkCore;

internal sealed class RagOptions
{
    public bool Enabled { get; init; } = true;
    public string EmbeddingModel { get; init; } = LocalEmbedder.Model;
    public int TopK { get; init; } = 3;
    public double MinSimilarity { get; init; } = 0.5;
}

internal record KnowledgeHit(Section Section, double Score);

internal sealed class KnowledgeRetriever(
    KnowledgeIndex index,
    IHttpClientFactory clients,
    RagOptions options,
    ILogger<KnowledgeRetriever> logger)
{
    public async Task<List<KnowledgeHit>> RetrieveAsync(ChatMessage question, CancellationToken ct)
    {
        // 纯拍照时网页会自动填入这句占位文字，没有适合检索的题干。
        if (!options.Enabled || (question.Image != null && question.Content == "请读出图片中的内容，并回答问题。"))
        {
            return [];
        }

        try
        {
            using var client = clients.CreateClient("ollama");
            client.Timeout = TimeSpan.FromMinutes(2);

            // 先拿到本次问题的向量，确保索引的模型和维度与本次查询一致。
            var query = await LocalEmbedder.EmbedAsync(client, options.EmbeddingModel, [question.Content], ct);
            var sections = await index.LoadAsync(client, query[0].Length, ct);
            var hits = Rank(query[0], sections, options);
            logger.LogInformation("教材检索命中 {Count} 个小节。", hits.Count);
            return hits;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or InvalidDataException
                or IOException or UnauthorizedAccessException or JsonException or ArgumentException
                or DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            // 缺少教材或 Embedding 服务不可用时，保留原有的问答与工具功能。
            logger.LogWarning("本次未使用本地教材，原因 {ErrorType}。请检查 Data/Math.md 和模型 {Model}。",
                ex.GetType().Name, options.EmbeddingModel);
            return [];
        }
    }

    internal static List<KnowledgeHit> Rank(
        double[] queryVector, IEnumerable<IndexedSection> sections, RagOptions options)
    {
        // 教学用小库逐条比较。先过滤低分，再取最接近的 K 条。
        var scored = new List<KnowledgeHit>();
        foreach (var item in sections)
        {
            double score = VectorMath.CosineSimilarity(queryVector, item.Vector);
            scored.Add(new KnowledgeHit(item.Section, score));
        }

        return scored
            .Where(hit => hit.Score >= options.MinSimilarity)
            .OrderByDescending(hit => hit.Score)
            .Take(options.TopK)
            .ToList();
    }
}
