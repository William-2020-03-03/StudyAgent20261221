using System.Globalization;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

Console.WriteLine("实验一  手工向量 · 对照上一节的手算结果");
double[] apple = [0.9, 0.8, 0.1];
double[] banana = [0.8, 0.9, 0.1];
double[] car = [0.1, 0.2, 0.9];

Verify("苹果 × 香蕉", apple, banana, 0.9932);
Verify("苹果 × 汽车", apple, car, 0.3034);
Verify("香蕉 × 汽车", banana, car, 0.3124);

// 默认只做手算。选择继续后才向本机 Ollama 发送实验文本。
if (!args.Contains("--embed"))
{
    if (Console.IsInputRedirected)
    {
        return 0;
    }

    Console.Write("\n继续用本地模型生成向量吗？输入 y 继续，直接回车结束。");
    if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
    {
        return 0;
    }
}

try
{
    await RunEmbeddingExperimentAsync();
    return 0;
}
catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
    or InvalidDataException or ArgumentException)
{
    Console.Error.WriteLine($"实验二未完成。{ex.Message}");
    Console.Error.WriteLine("请确认本机 Ollama 已启动，并用 ollama list 检查模型。");
    return 1;
}

static void Verify(string pair, double[] a, double[] b, double expected)
{
    double actual = VectorMath.CosineSimilarity(a, b);
    Console.WriteLine($"{pair}   计算值 {actual:F8}   四位小数 {actual:F4}   手算 {expected:F4}");
    if (Math.Round(actual, 4) != expected)
    {
        throw new InvalidOperationException($"{pair} 与手算结果不符。");
    }
}

static async Task RunEmbeddingExperimentAsync()
{
    Console.WriteLine($"\n实验二  本地模型 · {LocalEmbedder.Model}");
    string[] texts =
    [
        "苹果",
        "香蕉",
        "汽车",
        "我想吃一个苹果。",
        "我想吃一根香蕉。",
        "苹果公司发布了一款新手机。",
        "汽车发动机需要定期保养。"
    ];

    // 第 i 个向量与第 i 条输入对应，只预览前 6 个分量，计算时使用全部维度。
    double[][] vectors = await LocalEmbedder.EmbedAsync(texts);
    Console.WriteLine($"收到 {vectors.Length} 个向量，每个向量 {vectors[0].Length} 维。");
    var preview = vectors[0].Take(6).Select(value => value.ToString("F5"));
    Console.WriteLine($"“{texts[0]}”的向量开头为 [{string.Join(", ", preview)}, …]\n");

    for (int i = 0; i < 3; i++)
    {
        for (int j = i + 1; j < 3; j++)
        {
            double score = VectorMath.CosineSimilarity(vectors[i], vectors[j]);
            Console.WriteLine($"{texts[i]} × {texts[j]}   {score:F4}");
        }
    }

    // 用一句完整的话搜索另外三句话，观察“苹果”一词在不同语境中的表现。
    const int query = 3;
    Console.WriteLine($"\n按相似度从高到低排列，查询句为「{texts[query]}」");
    var results = new List<(string Text, double Score)>();
    for (int i = query + 1; i < texts.Length; i++)
    {
        double score = VectorMath.CosineSimilarity(vectors[query], vectors[i]);
        results.Add((texts[i], score));
    }

    foreach (var result in results.OrderByDescending(item => item.Score))
    {
        Console.WriteLine($"{result.Score:F4}   {result.Text}");
    }
}
