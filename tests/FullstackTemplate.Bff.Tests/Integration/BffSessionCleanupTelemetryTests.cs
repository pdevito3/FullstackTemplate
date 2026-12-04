namespace FullstackTemplate.Bff.Tests.Integration;

using System.Diagnostics;
using FullstackTemplate.Bff.Sessions;
using FullstackTemplate.Bff.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenTelemetry.Trace;
using Shouldly;

/// <summary>
/// The cleanup runs each <c>Bff:Session:CleanupInterval</c>, and most runs have no row to delete. Only a run that
/// deletes rows or fails sends a trace. Each test has its own BFF with an exporter. The tracer of each BFF listens to
/// the sources of the whole process, so the exporter also gets the spans of the tests that run at the same time, and
/// each test reads only the spans of the cleanup.
/// </summary>
[NotInParallel(BffSessionStoreContractTests.EndedRowDeletes)]
public sealed class BffSessionCleanupTelemetryTests
{
    private const string CleanupSpan = "bff.sessions.cleanup";

    private readonly List<Activity> _exported = [];

    [Test]
    public async Task a_run_with_no_row_to_delete_exports_no_span()
    {
        // Arrange
        await using var app = Start();
        // No row of another test ended before 1980
        var cleanup = CleanupAt(app, new TestClock(new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        var before = Exported().Count;

        // Act
        var deleted = await cleanup.CleanupAsync(CancellationToken.None);

        // Assert
        deleted.ShouldBe(0);
        Exported().Skip(before)
            .Where(span => span.DisplayName == CleanupSpan || span.TagObjects.Any(tag => tag.Value is string text
                && (text.Contains("bff_sessions.has_ended", StringComparison.Ordinal)
                    || text.Contains("bff_used_logout_tokens.has_expired", StringComparison.Ordinal))))
            .Select(span => span.DisplayName)
            .ShouldBeEmpty();
    }

    [Test]
    public async Task a_run_that_deletes_rows_is_one_trace_with_its_commands()
    {
        // Arrange
        await using var app = Start();
        var past = new TestClock(DateTimeOffset.UtcNow.AddDays(-2));
        var ended = BffSessionStoreContractTests.NewSession(past, TimeSpan.FromHours(1), TimeSpan.FromDays(30));
        await app.WithStoreAsync(store => store.CreateAsync(ended, BffSessionStoreContractTests.NewLogin(TimeProvider.System), CancellationToken.None));
        var before = Exported().Count;

        // Act
        var deleted = await app.Services.GetRequiredService<BffSessionCleanupService>().CleanupAsync(CancellationToken.None);

        // Assert
        deleted.ShouldBeGreaterThanOrEqualTo(1);
        var spans = Exported().Skip(before).ToList();
        var root = spans.Where(span => span.DisplayName == CleanupSpan).ShouldHaveSingleItem();
        root.ParentSpanId.ShouldBe(default);
        root.GetTagItem("app.deleted_count").ShouldBe(deleted);
        spans.ShouldContain(span => span.Source.Name == "Npgsql" && span.ParentSpanId == root.SpanId);
    }

    [Test]
    public async Task a_run_that_fails_exports_its_trace_with_the_error()
    {
        // Arrange
        await using var app = Start(services => services.ConfigureDbContext<BffDbContext>(
            options => options.AddInterceptors(new FailingCommandInterceptor("bff_sessions.has_ended"))));
        var before = Exported().Count;

        // Act
        await Should.ThrowAsync<NpgsqlException>(() =>
            app.Services.GetRequiredService<BffSessionCleanupService>().CleanupAsync(CancellationToken.None));

        // Assert
        var root = Exported().Skip(before).Where(span => span.DisplayName == CleanupSpan).ShouldHaveSingleItem();
        root.Status.ShouldBe(ActivityStatusCode.Error);
    }

    private BffApp Start(Action<IServiceCollection>? services = null) =>
        BffApp.StartAnotherInstance(services: collection =>
        {
            collection.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(_exported));
            services?.Invoke(collection);
        });

    private static BffSessionCleanupService CleanupAt(BffApp app, TimeProvider clock) =>
        new(app.Services.GetRequiredService<IServiceScopeFactory>(),
            app.Services.GetRequiredService<IOptionsMonitor<BffSessionOptions>>(),
            clock);

    private List<Activity> Exported()
    {
        lock (_exported)
            return [.. _exported];
    }
}
