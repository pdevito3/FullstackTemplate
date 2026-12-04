namespace FullstackTemplate.FunctionalTests.FunctionalTests.Telemetry;

using System.Diagnostics;
using FullstackTemplate.Server.Resources.Entrypoints.DPoP;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

[NotInParallel(nameof(DPoPReplayCacheCleanupTelemetryTests))]
public sealed class DPoPReplayCacheCleanupTelemetryTests : TestBase
{
    private const string CleanupSpan = "dpop.replay_cache.cleanup";

    // Each proof expires after this time, so a cleanup at this time finds no row
    private static readonly DateTimeOffset BeforeAnyRow = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static IServiceProvider Services => TestingWebApplicationFactory.Instance.Services;

    [Test]
    public async Task a_run_with_no_row_to_delete_exports_no_span()
    {
        // Arrange
        var cleanup = CleanupAt(Services.GetRequiredService<IServiceScopeFactory>(),
            new FixedClock(BeforeAnyRow));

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
        // The hosted cleanup of the test server runs on the real clock, so it keeps a proof that expires after now
        var expiresAfterNow = DateTimeOffset.UtcNow.AddHours(1);
        var pastTheExpiry = expiresAfterNow.AddHours(1);
        await using (var scope = Services.CreateAsyncScope())
        {
            var added = await scope.ServiceProvider.GetRequiredService<IDPoPReplayCache>()
                .TryAddAsync(Guid.NewGuid().ToString("N"), "jti", expiresAfterNow, CancellationToken.None);
            added.ShouldBeTrue();
        }
        var cleanup = CleanupAt(Services.GetRequiredService<IServiceScopeFactory>(), new FixedClock(pastTheExpiry));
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
