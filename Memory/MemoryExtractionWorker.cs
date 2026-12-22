internal sealed class MemoryExtractionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<MemoryExtractionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

                // Worker 与网站同寿命。每次取任务都新建作用域，用完释放本次的 DbContext。
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<MemoryProcessor>();
                await processor.ProcessNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // 正常关站。不把被中断的任务算作提取失败。
                break;
            }
            catch (Exception ex)
            {
                // 例如 SQLite 暂时不可用。保留任务，下次再检查，不记录原文。
                logger.LogError("后台记忆处理异常，类型 {ErrorType}", ex.GetType().Name);
            }
        }
    }
}
