// 一行对应教材中的一个完整小节。Position 是小节在这份教材中的序号。
internal sealed class KnowledgeChunk
{
    public required string Source { get; set; }
    public int Position { get; set; }
    public required string Heading { get; set; }
    public required string Content { get; set; }
    public required string EmbeddingModel { get; set; }
    public required string EmbeddingJson { get; set; }
}
