namespace FullstackTemplate.Bff.Tests.Integration;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using OpenTelemetry.Trace;
using Serilog.Events;
using Shouldly;

public sealed class SpaFileTelemetryTests : IDisposable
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
    private readonly ConcurrentQueue<(Activity Span, bool Recorded)> _measured = new();
    private ActivityListener? _stopWatch;
    private MeterListener? _durationWatch;

    public void Dispose()
    {
        _stopWatch?.Dispose();
        _durationWatch?.Dispose();
    }

    [Test]
    public async Task a_published_bff_quiets_a_script_that_it_serves()
    {
        // Arrange
        var name = $"app-{Guid.NewGuid():N}.js";
        await File.WriteAllTextAsync(Path.Combine(WebRoot.Value, "assets", name), "export {};");
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();

        var traceId = ActivityTraceId.CreateRandom();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/assets/{name}");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");

        // Act
        var response = await browser.SendAsync(request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        // A span that the filter drops gets no tags, so the test finds it by the trace id that it sent
        var span = await StoppedSpanAsync(a => a.TraceId == traceId, $"trace {traceId}");
        Exported(span).ShouldBeFalse();
        RecordedAtDuration(span).ShouldBeFalse();
        RequestLogs(span).ShouldBeEmpty();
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
    public async Task a_published_bff_keeps_the_log_and_the_span_of_the_index_html_of_a_page()
    {
        // Arrange
        var path = $"/page-{Guid.NewGuid():N}";
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeLoggedAndExportedAsync(path);
    }

    [Test]
    public async Task a_dev_bff_keeps_the_log_and_the_span_of_the_redirect_of_a_page_to_the_spa_dev_server()
    {
        // Arrange
        var path = $"/page-{Guid.NewGuid():N}";
        await using var app = Start(published: false);
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await ShouldBeLoggedAndExportedAsync(path);
    }

    [Test]
    public async Task a_published_bff_exports_the_parent_of_each_span_of_a_signed_in_page_load()
    {
        // Arrange
        var path = $"/page-{Guid.NewGuid():N}";
        await using var app = Start(published: true);
        using var browser = app.CreateBrowser();
        await BffApp.SignInAsync(browser, providerQuery: $"test_sub=user-{Guid.NewGuid():N}");

        // Act
        var response = await browser.GetAsync(path);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var span = await StoppedSpanAsync(path);
        var trace = ExportedTrace(span.TraceId);
        // The read of the BFF session, so that the trace has a child span
        trace.ShouldContain(child => child.ParentSpanId == span.SpanId);
        trace.ShouldAllBe(child => child.ParentSpanId == default || trace.Any(parent => parent.SpanId == child.ParentSpanId));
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

    // The stop watch starts after the host, so it sees each span stop after the exporter of the host did.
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
        _durationWatch = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument is { Name: "http.server.request.duration", Meter.Name: "Microsoft.AspNetCore.Hosting" })
                    listener.EnableMeasurementEvents(instrument);
            },
        };
        // The exemplar of a measurement is the current span, and only when that span is recorded
        _durationWatch.SetMeasurementEventCallback<double>((_, _, _, _) =>
        {
            if (Activity.Current is { } current)
                _measured.Enqueue((current, current.Recorded));
        });
        _durationWatch.Start();
        return app;
    }

    private async Task ShouldBeLoggedAndExportedAsync(string marker)
    {
        var span = await StoppedSpanAsync(marker);
        Exported(span).ShouldBeTrue();
        RecordedAtDuration(span).ShouldBeTrue();
        RequestLogs(span).ShouldHaveSingleItem().Level.ShouldBe(LogEventLevel.Information);
    }

    // The server ends the request span after it sends the response. The request log is written before the span ends.
    // The span keeps each query key and hides each value, so a marker in a key also finds it.
    private Task<Activity> StoppedSpanAsync(string marker) =>
        StoppedSpanAsync(
            a => $"{a.GetTagItem("url.path")}{a.GetTagItem("url.query")}".Contains(marker, StringComparison.Ordinal),
            marker);

    private async Task<Activity> StoppedSpanAsync(Func<Activity, bool> match, string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var span = _stopped.FirstOrDefault(a => a.Kind == ActivityKind.Server && match(a));
            if (span is not null)
                return span;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No request span for {description}.");
            await Task.Delay(20);
        }
    }

    private bool Exported(Activity span)
    {
        lock (_exported)
            return _exported.Any(a => a.SpanId == span.SpanId);
    }

    private List<Activity> ExportedTrace(ActivityTraceId traceId)
    {
        lock (_exported)
            return [.. _exported.Where(a => a.TraceId == traceId)];
    }

    // ASP.NET Core records the request duration before the span stops, so a span that drops out only at its end
    // still gives the metric an exemplar that leads nowhere.
    private bool RecordedAtDuration(Activity span) =>
        _measured.Single(measured => ReferenceEquals(measured.Span, span)).Recorded;

    private static List<LogEvent> RequestLogs(Activity span) =>
        [.. BffApp.Logs.InTrace(span.TraceId).Where(e => e.Properties.ContainsKey("RequestPath"))];
}
