internal sealed class FakeMcpSource : IMcpToolSource
{
    public IReadOnlyList<RemoteTool> Tools { get; set; } = [];
    public bool IsConnected { get; private set; }
    public int Discoveries { get; private set; }

    public async Task<IReadOnlyList<RemoteTool>> ConnectAndListAsync(CancellationToken cancellationToken)
    {
        Discoveries++;
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        IsConnected = true;
        return Tools;
    }

    public ValueTask DisconnectAsync()
    {
        IsConnected = false;
        return ValueTask.CompletedTask;
    }
}
