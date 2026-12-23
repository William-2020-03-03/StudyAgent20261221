internal interface IRankFusion
{
    // 每个列表代表一路检索结果。融合时按 (Source, Position) 去重并返回统一排名。
    IReadOnlyList<KnowledgeHit> Fuse(IReadOnlyList<IReadOnlyList<KnowledgeHit>> rankings);
}
