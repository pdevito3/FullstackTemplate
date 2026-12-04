namespace FullstackTemplate.FunctionalTests.FunctionalTests.Telemetry;

using System.Diagnostics;
using FullstackTemplate.Server.Resources.Entrypoints.DPoP;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

/// <summary>
/// The cleanup runs each <c>Auth:DPoP:CleanupInterval</c>, and most runs have no row to delete. Only a run that
/// deletes rows or fails sends a trace. The exporter also gets the spans of the tests that run at the same time, so
/// each test reads only the spans of the cleanup. No other test writes the replay cache.
/// </summary>
[NotInParallel(nameof(DPoPReplayCacheCleanupTelemetryTests))]
public sealed class DPoPReplayCacheCleanupTelemetryTests : TestBase
{
    private const string CleanupSpan = "dpop.replay_cache.cleanup";

    private static IServiceProvider Services => TestingWebApplicationFactory.Instance.Services;

    [Test]
    public async Task a_run_with_no_row_to_delete_exports_no_span()
    {
        // Arrange
        // No row of the replay cache expired before 1980
        var cleanup = CleanupAt(Services.GetRequiredService<IServiceScopeFactory>(),
            new FixedClock(new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero)));

        // Act
        var deleted = await cleanup.CleanupAsync(CancellationToken.None);

        // Assert
        deleted.ShouldBe(0);
        ExportedSpans().Where(IsOfTheCleanup).Select(span => span.DisplayName).ShouldBeEmpty();
    }

    [Test]
    public async Task a_run_that_deletes_rows_is_one_trace_with_its_commands()
    {
        // Arrange
        // The row expires after the real time, so the cleanup that the server runs on its timer cannot delete it first
        var now = DateTimeOffset.UtcNow;
        await using (var scope = Services.CreateAsyncScope())
        {
            var added = await scope.ServiceProvider.GetRequiredService<IDPoPReplayCache>()
                .TryAddAsync(Guid.NewGuid().ToString("N"), "jti", now.AddHours(1), CancellationToken.None);
            added.ShouldBeTrue();
        }
        var cleanup = CleanupAt(Services.GetRequiredService<IServiceScopeFactory>(), new FixedClock(now.AddHours(2)));
        var before = TestingWebApplicationFactory.Instance.ExportedActivities.Count;

        // Act
        var deleted = await cleanup.CleanupAsync(CancellationToken.None);

        // Assert
        deleted.ShouldBeGreaterThanOrEqualTo(1);
        var spans = TestingWebApplicationFactory.Instance.ExportedActivities.Snapshot().Skip(before).ToList();
        var root = spans.Where(span => span.DisplayName == CleanupSpan).ShouldHaveSingleItem();
        root.ParentSpanId.ShouldBe(default);
        spans.Where(IsOfTheCleanup).ShouldAllBe(span => span.TraceId == root.TraceId);
        spans.ShouldContain(span => span.Source.Name == "Npgsql" && span.TraceId == root.TraceId);
    }

    [Test]
    public async Task a_run_that_fails_exports_its_trace_with_the_error()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddScoped<IDPoPReplayCache, FailingReplayCache>();
        await using var provider = services.BuildServiceProvider();
        var cleanup = CleanupAt(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);

        // Act
        await Should.ThrowAsync<InvalidOperationException>(() => cleanup.CleanupAsync(CancellationToken.None));

        // Assert
        var root = ExportedSpans().Where(span => span.DisplayName == CleanupSpan).ShouldHaveSingleItem();
        root.Status.ShouldBe(ActivityStatusCode.Error);
    }

    private static DPoPReplayCacheCleanupService CleanupAt(IServiceScopeFactory scopeFactory, TimeProvider clock) =>
        new(scopeFactory, Services.GetRequiredService<IOptions<DPoPOptions>>(), clock);

    private static bool IsOfTheCleanup(Activity span) =>
        span.DisplayName is CleanupSpan or "HasExpiredDPoPProofs.Query" or "DeleteExpiredDPoPProofs.Command"
        || span.TagObjects.Any(tag => tag.Value is string text && text.Contains("dpop_used_proofs.", StringComparison.Ordinal));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FailingReplayCache : IDPoPReplayCache
    {
        public Task<bool> TryAddAsync(string jwkThumbprint, string jti, DateTimeOffset expires, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The database is down.");

        public Task<int> DeleteExpiredAsync(DateTimeOffset now, int batchSize, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The database is down.");

        public Task<bool> HasExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The database is down.");
    }
}
