namespace FullstackTemplate.Bff.Tests.Integration;

using System.Collections.Concurrent;
using System.Diagnostics;
using FullstackTemplate.Bff.Sessions;
using FullstackTemplate.Bff.Tests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Shouldly;

// The tracer of each BFF listens to the sources of the whole process, so the exporter also gets the spans of the
// tests that run at the same time.
[NotInParallel(BffSessionStoreContractTests.EndedRowDeletes)]
public sealed class BffSessionCleanupTelemetryTests
{
    private const string CleanupSpan = "bff.sessions.cleanup";

    // Each session and logout token ends after this time, so a cleanup at this time finds no row
    private static readonly DateTimeOffset BeforeAnyRow = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly List<Activity> _exported = [];

    [Test]
    public async Task a_run_with_no_row_to_delete_exports_no_span()
    {
        // Arrange
        var runSpans = new RunSpans();
        // With no pool, each open is a physical connection, and Npgsql starts a span for it with no command filter
        var connectionString = BffApp.Instance.Services.GetRequiredService<IConfiguration>().GetConnectionString(BffDbContext.DatabaseName);
        await using var app = Start(
            services => services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(runSpans)),
            new Dictionary<string, string?> { [$"ConnectionStrings:{BffDbContext.DatabaseName}"] = $"{connectionString};Pooling=false" });
        var cleanup = CleanupAt(app, new TestClock(BeforeAnyRow));

        // Act
        var deleted = await RunSpans.RunAsync(() => cleanup.CleanupAsync(CancellationToken.None));

        // Assert
        deleted.ShouldBe(0);
        runSpans.Started.Select(span => span.DisplayName).ShouldBeEmpty();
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

    private BffApp Start(Action<IServiceCollection>? services = null, IReadOnlyDictionary<string, string?>? settings = null) =>
        BffApp.StartAnotherInstance(settings, collection =>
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

    /// <summary>
    /// The recorded spans that start in the async flow of <see cref="RunAsync"/>. The tracer listens to the whole
    /// process, so this leaves out the spans of the tests that run at the same time.
    /// </summary>
    private sealed class RunSpans : BaseProcessor<Activity>
    {
        private static readonly AsyncLocal<bool> InRun = new();

        public ConcurrentQueue<Activity> Started { get; } = new();

        public static async Task<T> RunAsync<T>(Func<Task<T>> run)
        {
            InRun.Value = true;
            return await run();
        }

        public override void OnStart(Activity data)
        {
            if (InRun.Value)
                Started.Enqueue(data);
        }
    }
}
