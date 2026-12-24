internal static class ServerCapabilities
{
    // 两个宿主只选择传输。业务能力统一从当前程序集中的 MCP 特性发现。
    public static IMcpServerBuilder AddCalculatorCapabilities(this IMcpServerBuilder server)
    {
        var assembly = typeof(ServerCapabilities).Assembly;
        return server
            .WithToolsFromAssembly(assembly)
            .WithResourcesFromAssembly(assembly)
            .WithPromptsFromAssembly(assembly);
    }
}
