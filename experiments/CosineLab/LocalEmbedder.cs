using System.Net;
using System.Net.Http.Json;

internal static class LocalEmbedder
{
    public const string Model = "qwen3-embedding:0.6b";

    public static async Task<double[][]> EmbedAsync(string[] texts)
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:11434"),
            Timeout = TimeSpan.FromMinutes(3)
        };

        return await EmbedAsync(client, Model, texts, CancellationToken.None);
    }

    public static async Task<double[][]> EmbedAsync(
        HttpClient client, string model, string[] texts, CancellationToken ct)
    {
        // 一次 POST 发送整批文本。这里使用 input，不需要聊天角色、提示词或工具。
        using var response = await client.PostAsJsonAsync("/api/embed", new
        {
            model,
            input = texts,
            truncate = false
        }, ct);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new InvalidDataException($"未找到模型或接口。请检查 Ollama 版本并执行 ollama pull {model}。");
        }

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<EmbedResponse>(ct);
        var vectors = result?.Embeddings;
        if (vectors == null || vectors.Length == 0 || vectors.Length != texts.Length)
        {
            throw new InvalidDataException("返回的向量数量与输入文本数量不符。");
        }

        if (vectors.Any(v => v == null || v.Length == 0 || v.Length != vectors[0].Length))
        {
            throw new InvalidDataException("返回的向量为空或维度不一致。");
        }

        if (vectors.Any(v => v.All(x => x == 0) || v.Any(x => !double.IsFinite(x))))
        {
            throw new InvalidDataException("模型返回了零向量或非有限数值。");
        }

        return vectors;
    }

    private record EmbedResponse(double[][] Embeddings);
}
