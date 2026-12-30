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
                // longer than SQL retry windows (120s) so slow serverless wake-ups never overlap.
                string? lockValue = null;
                IDatabase? lockDb = null;
                if (_redis is { IsConnected: true })
                {
                    try
                    {
                        lockDb = _redis.GetDatabase();
                        var candidateValue = $"{Environment.MachineName}:{Guid.NewGuid():N}";
                        var acquired = await lockDb.StringSetAsync(
                            LeaderLockKey,
                            candidateValue,
                            TimeSpan.FromSeconds(120),
                            When.NotExists);

                        if (!acquired)
                        {
                            continue;
                        }
                        lockValue = candidateValue;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Redis leader lock check failed; proceeding with local aging tick.");
                    }
                }

                try
                {
                    using (var scope = _serviceProvider.CreateScope())
                    {
                        var doctorService = scope.ServiceProvider.GetRequiredService<IDoctorService>();

                        // 1. Auto-sweep stale unvisited tokens from previous days and 60-minute skipped holds
                        var expiredDoctorIds = await doctorService.ExpireStaleTokensWithDoctorsAsync();

                        // 2. Recalculate priority scores for waiting patients
                        var rescoredDoctorIds = await doctorService.RecalculateQueueScoresWithDoctorsAsync();

                        var affectedDoctorIds = new HashSet<Guid>(expiredDoctorIds);
                        affectedDoctorIds.UnionWith(rescoredDoctorIds);

                        // 3. Broadcast only to affected doctor rooms, their public lounge pings, and nurse desk
                        //    so idle doctor consoles stay quiet while affected doctors, nurses, and patients update live.
                        if (affectedDoctorIds.Count > 0)
                        {
                            var timestamp = DateTime.UtcNow;
                            foreach (var docId in affectedDoctorIds)
                            {
                                var normalizedId = docId.ToString().ToLowerInvariant();
                                await _hubContext.Clients.Group($"doctor-{normalizedId}")
                                    .SendAsync("QueueScoresRecalculated", timestamp, cancellationToken: stoppingToken);
                                await _hubContext.Clients.Group($"doctor-public-{normalizedId}")
                                    .SendAsync("QueueScoresRecalculated", timestamp, cancellationToken: stoppingToken);
                            }

                            await _hubContext.Clients.Group("nurse-station")
                                .SendAsync("QueueScoresRecalculated", timestamp, cancellationToken: stoppingToken);
                        }
                    }
                }
                finally
                {
                    // Release lock immediately on completion only if this instance still owns it
                    if (lockDb != null && lockValue != null)
                    {
                        try
                        {
                            const string releaseScript = "if redis.call('get', KEYS[1]) == ARGV[1] then return redis.call('del', KEYS[1]) else return 0 end";
                            await lockDb.ScriptEvaluateAsync(releaseScript, new RedisKey[] { LeaderLockKey }, new RedisValue[] { lockValue });
                        }
                        catch
                        {
                            // Lock will expire naturally after TTL
                        }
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
