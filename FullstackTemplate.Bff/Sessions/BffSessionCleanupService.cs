using System.Diagnostics;
using FullstackTemplate.Bff.BackChannel;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using Serilog;
using ILogger = Serilog.ILogger;

namespace FullstackTemplate.Bff.Sessions;

/// <summary>
/// Deletes the ended BFF sessions and the expired logout tokens of the replay cache in batches, each
/// <c>Bff:Session:CleanupInterval</c>. Each BFF instance runs it.
/// The delete is idempotent, so the instances need no lock.
/// </summary>
public sealed class BffSessionCleanupService(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<BffSessionOptions> options,
    TimeProvider timeProvider) : BackgroundService
{
    public const int BatchSize = 500;

    private static readonly ILogger Logger = Log.ForContext<BffSessionCleanupService>();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.CurrentValue.CleanupInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CleanupAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The next run tries again. An exception here would stop the host.
                    Logger.Here().Error(ex, "The cleanup of the ended BFF sessions failed");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // A normal stop. When the host fails to start, it does not signal a stop, and it logs a cancellation
            // that escapes here as a failed service.
        }
    }

    /// <summary>
    /// Deletes all the BFF sessions that ended before now, and returns their number. Also deletes the expired rows
    /// of the replay cache of the logout tokens. A run with no row to delete sends no span, because most runs are
    /// such runs. A run that deletes rows or fails is one <c>bff.sessions.cleanup</c> trace.
    /// </summary>
    public async Task<int> CleanupAsync(CancellationToken cancellationToken)
    {
        // The cleanup has no request, so it starts its own trace.
        Activity.Current = null;
        Activity? activity = null;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IBffSessionStore>();
            var replayCache = scope.ServiceProvider.GetRequiredService<LogoutTokenReplayCache>();
            var now = timeProvider.GetUtcNow();

            using (SuppressInstrumentationScope.Begin())
            {
                if (!await store.HasEndedAsync(now, cancellationToken) && !await replayCache.HasExpiredAsync(now, cancellationToken))
                    return 0;
            }

            activity = Telemetry.Source.StartActivity("bff.sessions.cleanup");
            var total = await DeleteInBatchesAsync(async () =>
            {
                var deleted = await store.DeleteEndedAsync(now, BatchSize, cancellationToken);
                Telemetry.RecordSessionsEnded(SessionEndReason.Expiry, deleted);
                return deleted;
            });

            var expiredLogoutTokens = await DeleteInBatchesAsync(() => replayCache.DeleteExpiredAsync(now, BatchSize, cancellationToken));

            activity?.SetTag("app.deleted_count", total);
            activity?.SetTag("app.deleted_logout_token_count", expiredLogoutTokens);
            if (total > 0)
                Logger.Here().Information("Deleted {Count} ended BFF sessions", total);
            if (expiredLogoutTokens > 0)
                Logger.Here().Information("Deleted {Count} expired logout tokens from the replay cache", expiredLogoutTokens);
            return total;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            activity ??= Telemetry.Source.StartActivity("bff.sessions.cleanup");
            Telemetry.RecordError(activity, ex);
            throw;
        }
        finally
        {
            activity?.Dispose();
        }
    }

    private static async Task<int> DeleteInBatchesAsync(Func<Task<int>> deleteBatch)
    {
        var total = 0;
        int deleted;
        do
        {
            deleted = await deleteBatch();
            total += deleted;
        }
        while (deleted == BatchSize);

        return total;
    }
}
