using System.Text.Json;

internal static class DictionaryTool
{
    private const int MaxWordLength = 48;
    private static readonly Lazy<Dictionary<string, Entry>> Words = new(LoadWords);

    public static readonly AgentTool Tool = new(
        "lookup_word",
        "在本地小学英汉词典中查一个英文单词的词性、中文意思和英文例句。尽量用原形。",
        new
        {
            type = "object",
            properties = new
            {
                word = new { type = "string", description = "一个英文单词，例如 library。", maxLength = MaxWordLength }
            },
            required = new[] { "word" },
            additionalProperties = false
        },
        Execute);

    public static WordResult Execute(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object ||
            !arguments.TryGetProperty("word", out var value) ||
            value.ValueKind != JsonValueKind.String ||
            arguments.EnumerateObject().Count() != 1)
        {
            return new WordResult(Error: "需要且只接受一个字符串参数 word。");
        }

        var word = value.GetString()!.Trim().ToLowerInvariant();
        if (word.Length is 0 or > MaxWordLength || !char.IsAsciiLetter(word[0]) ||
            word.Any(c =>
            {
                return !char.IsAsciiLetter(c) && c != '-';
            }))
        {
            return new WordResult(Error: "请一次查询一个英文单词。");
        }

        try
        {
            if (!Words.Value.TryGetValue(word, out var entry))
            {
                return new WordResult(Word: word, Error: "本地词典暂未收录，请检查拼写或尝试单词原形。");
            }

            return new WordResult(word, entry.Meaning, entry.Example);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new WordResult(Error: "本地词库读取失败，请检查 Data/EnglishWords.json 后重新构建。");
        }
    }

    private static Dictionary<string, Entry> LoadWords()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "EnglishWords.json");
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream, JsonSerializerOptions.Web)
            ?? throw new JsonException("词库为空。");
    }

    private record Entry(string Meaning, string Example);
}

internal record WordResult(
    string? Word = null,
    string? Meaning = null,
    string? Example = null,
    string? Error = null);
