// Source 和 Position 对应 SQLite 中的小节标识，便于多路检索时识别同一段原文。
internal record KnowledgeHit(string Source, int Position, Section Section, double Score);
