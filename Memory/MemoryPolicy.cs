internal static class MemoryPolicy
{
    // 提取和检索共用同一份白名单，避免把任意数据库文本拼入系统提示词。
    public static bool IsAllowedValue(string key, string value)
    {
        return key switch
        {
            "FavoriteSubject" => value is "语文" or "数学" or "英语" or "科学" or "音乐" or "美术" or "体育",
            "AnswerStyle" => value is "简短" or "简洁" or "详细" or "分步骤" or "举例",
            "Grade" => value is "一年级" or "二年级" or "三年级" or "四年级" or "五年级" or "六年级",
            _ => false
        };
    }

    // 宁可少记。只接收原文支持的有限取值，原始证据不再复制到记忆表。
    public static MemoryStatus? Classify(MemoryCandidate? candidate, string text)
    {
        if (candidate == null || string.IsNullOrWhiteSpace(candidate.Evidence) ||
            !IsAllowedValue(candidate.Key, candidate.Value) ||
            !text.Contains(candidate.Evidence, StringComparison.Ordinal) ||
            !candidate.Evidence.Contains(candidate.Value, StringComparison.Ordinal))
        {
            return null;
        }

        // 证据可能只截取了题目中的半句话。再检查原句，挡住常见引用、假设和疑问。
        var evidence = candidate.Evidence.Trim().TrimEnd('。', '！', '!', '.', '，', ',');
        var statements = text.Split(['。', '！', '!', '.', '\n', '；', ';'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!statements.Any(sentence =>
            sentence.Contains(evidence, StringComparison.Ordinal) &&
            !ContainsAny(sentence, "翻译", "造句", "假如", "如果", "假设", "例如", "“", "”", "\"", "？", "?")))
        {
            return null;
        }

        if (ContainsAny(evidence, "不", "没", "这次", "今天", "以前", "曾经"))
        {
            return null;
        }

        switch (candidate.Key)
        {
            case "FavoriteSubject":
                if (ContainsAny(evidence, "我喜欢", "我最喜欢", "我很喜欢", "我最爱", "我爱"))
                {
                    return MemoryStatus.Active;
                }
                break;

            case "AnswerStyle":
                if (ContainsAny(evidence, "我喜欢", "我希望", "我习惯", "以后", "每次", "请记住"))
                {
                    return MemoryStatus.Active;
                }
                break;

            case "Grade":
                if (ContainsAny(evidence, "我读", "我上", "我是", "我在读", "我现在", "我今年"))
                {
                    return MemoryStatus.PendingReview;
                }
                break;
        }

        return null;
    }

    private static bool ContainsAny(string text, params string[] words)
    {
        return words.Any(word => text.Contains(word, StringComparison.Ordinal));
    }
}
