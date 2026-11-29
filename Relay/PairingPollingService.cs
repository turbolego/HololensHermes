namespace HololensHermes.Relay;

internal sealed class PairingPollingService(TelegramPairingPoller poller, ILogger<PairingPollingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await poller.PollOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                logger.LogWarning("Telegram polling timed out.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (InvalidOperationException)
            {
                logger.LogWarning("Telegram polling failed or is blocked by an unhandled update; agent integration is required.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (IOException)
            {
                logger.LogWarning("Telegram polling encountered an I/O failure.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
