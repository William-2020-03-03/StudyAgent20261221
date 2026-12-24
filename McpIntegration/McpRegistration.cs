internal static class McpRegistration
{
    public static void AddStudyMcp(this IServiceCollection services, IConfiguration configuration)
    {
        var server = McpServerRegistration.Calculator(McpOptions.FromConfiguration(configuration));
        services.AddMcpTools(server, sp => [ActivatorUtilities.CreateInstance<CalculatorToolAdapter>(sp)]);
    }

    // 每调用一次就注册一个独立的 Provider。网站通过 IEnumerable<McpToolProvider> 获取全部。
    private static void AddMcpTools(this IServiceCollection services, McpServerRegistration server,
        Func<IServiceProvider, IReadOnlyList<IMcpToolAdapter>> createAdapters)
    {
        services.AddSingleton(sp => new McpToolProvider(
            server,
            new McpClientManager(server, sp.GetRequiredService<ILogger<McpClientManager>>()),
            createAdapters(sp),
            sp.GetRequiredService<ILogger<McpToolProvider>>()));
    }
}
