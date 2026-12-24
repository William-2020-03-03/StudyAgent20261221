using ModelContextProtocol.AspNetCore;

internal static class HttpServer
{
    public static async Task RunAsync(Uri endpoint)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls(endpoint.GetLeftPart(UriPartial.Authority));
        builder.Services.AddMcpHttpSecurity();

        builder.Services.AddMcpServer()
            .WithHttpTransport(http =>
            {
                http.SessionMode = HttpServerSessionMode.Stateless;
            })
            .AddCalculatorCapabilities()
            .AddAuthorizationFilters();

        var app = builder.Build();
        app.UseMcpHttpSecurity(endpoint);
        app.MapMcp(endpoint.AbsolutePath);
        await app.RunAsync();
    }
}
