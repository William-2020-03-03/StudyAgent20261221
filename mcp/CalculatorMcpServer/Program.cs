var options = McpOptions.LoadFromOutput();
if (options.Transport == McpTransport.Stdio)
{
    await StdioServer.RunAsync();
}
else
{
    await HttpServer.RunAsync(options.Endpoint);
}
