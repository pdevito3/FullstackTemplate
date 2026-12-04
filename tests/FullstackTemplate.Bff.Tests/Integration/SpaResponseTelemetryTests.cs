namespace FullstackTemplate.Bff.Tests.Integration;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using OpenTelemetry.Trace;
using Serilog.Events;
using Shouldly;

/// <summary>
/// A response of the SPA that succeeded writes no request log at Information and exports no span. Each other request
/// keeps both.
/// </summary>
public sealed class SpaResponseTelemetryTests : IDisposable
{
    private static readonly Lazy<string> WebRoot = new(() =>
    {
        var webRoot = Directory.CreateTempSubdirectory("bff-wwwroot-").FullName;
        File.WriteAllText(Path.Combine(webRoot, "index.html"), "<!doctype html><title>published spa</title>");
        Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
        return webRoot;
    });

    private readonly List<Activity> _exported = [];
    private readonly ConcurrentQueue<Activity> _stopped = new();
    private ActivityListener? _stopWatch;

    public void Dispose() => _stopWatch?.Dispose();

    [Test]
    public async Task a_published_bff_quiets_a_script_that_it_serves()
    {
        // Arrange
        var name = $"app-{Guid.NewGuid():N}.js";
        await File.WriteAllTextAsync(Path.Combine(WebRoot.Value, "assets", name), "export {};");
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetAsync($"/assets/{name}");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeQuietAsync($"/assets/{name}");
    }

    [Test]
    public async Task a_published_bff_quiets_the_index_html_of_a_page()
    {
        // Arrange
        var path = $"/page-{Guid.NewGuid():N}";
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeQuietAsync(path);
    }

    [Test]
    public async Task a_dev_bff_quiets_the_redirect_of_a_page_to_the_spa_dev_server()
    {
        // Arrange
        var path = $"/page-{Guid.NewGuid():N}";
        await using var app = Start(published: false);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await ShouldBeQuietAsync(path);
    }

    [Test]
    public async Task a_published_bff_keeps_the_log_and_the_span_of_a_missing_file()
    {
        // Arrange
        var path = $"/assets/missing-{Guid.NewGuid():N}.js";
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await ShouldBeLoggedAndExportedAsync(path);
    }

    [Test]
    [Arguments("/api/v1/probe-{0}")]
    [Arguments("/local-api/hello?probe_{0}=1")]
    public async Task a_published_bff_keeps_the_log_and_the_span_of_an_api_call(string format)
    {
        // Arrange
        var marker = Guid.NewGuid().ToString("N");
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetApiAsync(format.Replace("{0}", marker, StringComparison.Ordinal));

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeLoggedAndExportedAsync(marker);
    }

    [Test]
    public async Task a_published_bff_keeps_the_log_and_the_span_of_the_login_redirect()
    {
        // Arrange
        var marker = Guid.NewGuid().ToString("N");
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetAsync($"/bff/login?returnUrl=/&probe_{marker}=1");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await ShouldBeLoggedAndExportedAsync(marker);
    }

    /// <summary>
    /// A BFF with an in-memory exporter. A published BFF has no <c>services:webfrontend</c> and serves the SPA from a
    /// web root. The stop watch starts after the host, so it sees each span stop after the exporter of the host did.
    /// </summary>
    private BffApp Start(bool published)
    {
        var app = BffApp.StartAnotherInstance(
            published ? new Dictionary<string, string?> { ["services:webfrontend:http:0"] = "" } : null,
            services =>
            {
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(_exported));
                if (published)
                    services.Configure<StaticFileOptions>(options => options.FileProvider = new PhysicalFileProvider(WebRoot.Value));
            });
        _stopWatch = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.None,
            ActivityStopped = _stopped.Enqueue,
        };
        ActivitySource.AddActivityListener(_stopWatch);
        return app;
    }

    private async Task ShouldBeQuietAsync(string marker)
    {
        var span = await StoppedSpanAsync(marker);
        Exported(span).ShouldBeFalse();
        RequestLogs(span).ShouldBeEmpty();
    }

    private async Task ShouldBeLoggedAndExportedAsync(string marker)
    {
        var span = await StoppedSpanAsync(marker);
        Exported(span).ShouldBeTrue();
        RequestLogs(span).ShouldHaveSingleItem().Level.ShouldBe(LogEventLevel.Information);
    }

    // The server ends the request span after it sends the response. The request log is written before the span ends.
    // The span keeps each query key and hides each value, so a marker in a key also finds it.
    private async Task<Activity> StoppedSpanAsync(string marker)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var span = _stopped.FirstOrDefault(a => a.Kind == ActivityKind.Server
                && $"{a.GetTagItem("url.path")}{a.GetTagItem("url.query")}".Contains(marker, StringComparison.Ordinal));
            if (span is not null)
                return span;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No request span for {marker}.");
            await Task.Delay(20);
        }
    }

    private bool Exported(Activity span)
    {
        lock (_exported)
            return _exported.Any(a => a.SpanId == span.SpanId);
    }

    private static List<LogEvent> RequestLogs(Activity span) =>
        [.. BffApp.Logs.InTrace(span.TraceId).Where(e => e.Properties.ContainsKey("RequestPath"))];
}
