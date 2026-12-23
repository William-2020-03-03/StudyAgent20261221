# 关键词检索扩展

这里预留给 `KeywordRetriever`。当前只运行 [VectorRetriever](../Vector/VectorRetriever.cs)。

以“星芽花园”为例，关键词检索可以先找出包含这个专名的小节。实现 [IRetriever](../IRetriever.cs) 时，按关键词相关程度返回候选项，沿用教材索引的 `Source` 和 `Position`。这样同一节被两路命中时，融合器可以去重。

接入前要确保关键词索引和向量索引对应同一版教材。中文分词、FTS5 查询和 BM25 排名属于这一路。余弦阈值仅适用于向量检索。

在 [AddTextbookRag](../../RagServiceCollectionExtensions.cs) 中将新策略注册为第二个 `IRetriever`，并注册 [IRankFusion](../../RankFusion/IRankFusion.cs) 实现。可以用“星芽花园”和“阳光花园”两道同类题检查最终排名。
