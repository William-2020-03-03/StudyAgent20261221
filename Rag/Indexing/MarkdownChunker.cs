internal record Section(string Heading, string Content)
{
    // 检索也需要标题，例如“已知三角形的面积和底，怎样求高”。
    public string EmbeddingText => $"{Heading}\n{Content}";
}

internal static class MarkdownChunker
{
    // 约定：一份小讲义，每个二级标题下放一个完整的知识点或例题。
    public static List<Section> Split(string markdown)
    {
        var sections = new List<Section>();
        var lines = new List<string>();
        string? heading = null;

        void FinishSection()
        {
            if (heading == null)
            {
                return;
            }

            var content = string.Join("\n", lines).Trim();
            if (heading.Length is 0 or > 60 || content.Length is 0 or > 400)
            {
                throw new InvalidDataException("请检查教材标题和正文长度，较长例题请手工分节。");
            }

            sections.Add(new Section(heading, content));
            lines.Clear();
        }

        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                FinishSection();
                heading = line[3..].Trim();
            }
            else if (heading != null)
            {
                lines.Add(line);
            }
        }

        FinishSection();
        if (sections.Count == 0)
        {
            throw new InvalidDataException("教材至少需要一个以 ## 开头的小节。");
        }

        return sections;
    }
}
