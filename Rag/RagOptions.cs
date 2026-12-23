internal sealed class RagOptions
{
    public bool Enabled { get; init; } = true;
    public string EmbeddingModel { get; init; } = LocalEmbedder.Model;
    public int TopK { get; init; } = 3;
    public double MinSimilarity { get; init; } = 0.5;
}
