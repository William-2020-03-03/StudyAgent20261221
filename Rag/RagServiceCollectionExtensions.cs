internal static class RagServiceCollectionExtensions
{
    public static IServiceCollection AddTextbookRag(this IServiceCollection services, RagOptions options)
    {
        services.AddSingleton(options);
        services.AddSingleton<KnowledgeIndex>();

        // Basic RAG 只有一路。增加第二个 IRetriever 时，一并注册 IRankFusion。
        services.AddScoped<IRetriever, VectorRetriever>();
        services.AddScoped<KnowledgeRetriever>();
        return services;
    }
}
