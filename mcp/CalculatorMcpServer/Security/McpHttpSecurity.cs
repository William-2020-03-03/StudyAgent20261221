internal static class McpHttpSecurity
{
    public static void AddMcpHttpSecurity(this IServiceCollection services)
    {
        // 本机实验仍允许匿名访问。以后在这里指定认证方案和授权策略。
        services.AddAuthentication();
        services.AddAuthorization();
    }

    public static void UseMcpHttpSecurity(this WebApplication app, Uri endpoint)
    {
        // Host 和 Origin 校验只限制来源，不证明用户身份。
        var origin = endpoint.GetLeftPart(UriPartial.Authority);
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (!string.Equals(request.Host.Host, endpoint.Host, StringComparison.OrdinalIgnoreCase) ||
                (request.Headers.TryGetValue("Origin", out var value) &&
                 !string.Equals(value.ToString(), origin, StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next();
        });

        app.UseAuthentication();
        app.UseAuthorization();
    }
}
