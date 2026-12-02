using Microsoft.AspNetCore.SignalR;
using StackExchange.Redis;
using VitalQ.API.Hubs;
using VitalQ.BusinessLogic.Interfaces;

namespace VitalQ.API.BackgroundServices;

/// <summary>
/// Periodic background service running every 60 seconds to expire stale tokens, recalculate priority scores, and broadcast SignalR updates.
/// </summary>
public class AgingWorker : BackgroundService
{
    private const string LeaderLockKey = "VitalQ:AgingWorkerLock";
    private readonly ILogger<AgingWorker> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly IHubContext<QueueHub> _hubContext;
    private readonly IConnectionMultiplexer? _redis;

    public AgingWorker(
        ILogger<AgingWorker> logger,
        IServiceProvider serviceProvider,
        IHubContext<QueueHub> hubContext,
        IConnectionMultiplexer? redis = null)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _hubContext = hubContext;
        _redis = redis;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("AgingWorker background service started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);

                // In scaled-out multi-replica deployments, acquire an atomic Redis leader lock
                // so only one replica executes each 60-second aging tick against SQL Server.
                if (_redis is { IsConnected: true })
                {
                    try
                    {
                        var redisDb = _redis.GetDatabase();
                        var acquired = await redisDb.StringSetAsync(
                            LeaderLockKey,
                            Environment.MachineName,
                            TimeSpan.FromSeconds(55),
                            When.NotExists);

                        if (!acquired)
                        {
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Redis leader lock check failed; proceeding with local aging tick.");
                    }
                }

                using (var scope = _serviceProvider.CreateScope())
                {
                    var doctorService = scope.ServiceProvider.GetRequiredService<IDoctorService>();

                    // 1. Auto-sweep stale unvisited tokens from previous days
                    await doctorService.ExpireStaleTokensAsync();

                    // 2. Recalculate priority scores for waiting patients
                    var hasChanges = await doctorService.RecalculateQueueScoresAsync();

                    // 3. Only broadcast SignalR if scores actually changed (prevents broadcast spam)
                    if (hasChanges)
                    {
                        await _hubContext.Clients.All.SendAsync("QueueScoresRecalculated", DateTime.UtcNow, cancellationToken: stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred during queue aging recalculation.");
            }
        }

        _logger.LogInformation("AgingWorker background service stopping.");
    }
}
