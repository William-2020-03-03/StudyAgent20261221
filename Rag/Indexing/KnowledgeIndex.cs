using System.Text.Json;
using Microsoft.EntityFrameworkCore;

internal record IndexedSection(int Position, Section Section, double[] Vector);

internal sealed class KnowledgeIndex(
    IDbContextFactory<StudyDbContext> factory,
    IHostEnvironment environment,
    RagOptions options,
    ILogger<KnowledgeIndex> logger)
{
    public const string Source = "Math.md";
    // 单机版共用一个锁，防止手机和电脑同时首次提问时重复入库。
    private readonly SemaphoreSlim indexLock = new(1, 1);

    public async Task<List<IndexedSection>> LoadAsync(HttpClient client, int dimensions, CancellationToken ct)
    {
        await indexLock.WaitAsync(ct);
        try
        {
            var path = Path.Combine(environment.ContentRootPath, "Data", Source);
            var markdown = await File.ReadAllTextAsync(path, ct);
            var sections = MarkdownChunker.Split(markdown);

            // 独立的 DbContext 避免索引失败影响当前对话的保存。
            await using var db = await factory.CreateDbContextAsync(ct);
            var stored = await db.KnowledgeChunks.AsNoTracking()
                .Where(c => c.Source == Source)
                .OrderBy(c => c.Position)
                .ToListAsync(ct);

            var cached = ReadMatchingIndex(stored, sections, dimensions);
            if (cached != null)
            {
                return cached;
            }

            // 先在事务外生成向量。模型失败或被取消时，不会清空旧索引。
            var texts = sections.Select(s => s.EmbeddingText).ToArray();
            var vectors = await LocalEmbedder.EmbedAsync(client, options.EmbeddingModel, texts, ct);
            if (vectors[0].Length != dimensions)
            {
                throw new InvalidDataException("教材与问题的向量维度不同。");
            }

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.KnowledgeChunks.Where(c => c.Source == Source).ExecuteDeleteAsync(ct);
            var indexed = new List<IndexedSection>();
            for (int i = 0; i < sections.Count; i++)
            {
                db.KnowledgeChunks.Add(new KnowledgeChunk
                {
                    Source = Source,
                    Position = i + 1,
                    Heading = sections[i].Heading,
                    Content = sections[i].Content,
                    EmbeddingModel = options.EmbeddingModel,
                    EmbeddingJson = JsonSerializer.Serialize(vectors[i])
                });
                indexed.Add(new IndexedSection(i + 1, sections[i], vectors[i]));
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            logger.LogInformation("教材 {Source} 已建立索引，共 {Count} 个小节。", Source, indexed.Count);
            return indexed;
        }
        finally
        {
            indexLock.Release();
        }
    }

    private List<IndexedSection>? ReadMatchingIndex(
        List<KnowledgeChunk> stored, List<Section> sections, int dimensions)
    {
        // 小教材直接比较原文即可。更新了例题、模型名称或维度就重新生成整份索引。
        if (stored.Count != sections.Count)
        {
            return null;
        }

        var cached = new List<IndexedSection>();
        for (int i = 0; i < sections.Count; i++)
        {
            var row = stored[i];
            if (row.EmbeddingModel != options.EmbeddingModel ||
                row.Heading != sections[i].Heading || row.Content != sections[i].Content)
            {
                return null;
            }

            double[]? vector;
            try
            {
                vector = JsonSerializer.Deserialize<double[]>(row.EmbeddingJson);
            }
            catch (JsonException)
            {
                return null;
            }

            if (vector == null || vector.Length != dimensions || vector.All(x => x == 0) ||
                vector.Any(x => !double.IsFinite(x)))
            {
                return null;
            }

            cached.Add(new IndexedSection(row.Position, sections[i], vector));
        }

        return cached;
    }
}
