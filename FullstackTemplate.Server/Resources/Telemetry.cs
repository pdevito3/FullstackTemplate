namespace FullstackTemplate.Server.Resources;

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>
/// Centralized telemetry for easy access to tracing and metrics, plus the two trace shapes the request
/// pipeline cannot express by itself: a span that starts its own trace (<see cref="TraceRoot"/>) and a
/// trace context that travels in data instead of headers (<see cref="TraceContext"/>).
/// Usage:
///   using var activity = Telemetry.Trace([("app.tenant_id", tenantId)], "operation-name");
///   Telemetry.AddEvent([], "cache.miss");
/// <para>
/// Privacy invariant: a span carries names, identifiers, and counts. It never carries user-entered
/// content or personal data such as names or email addresses. Every method here takes its tags from
/// the caller, so each call site keeps that rule.
/// </para>
/// </summary>
public static class Telemetry
{
    public const string ServiceName = "FullstackTemplate.Server";

    public static readonly ActivitySource Source = new(ServiceName);
    public static readonly Meter Meter = new(ServiceName);

    /// <summary>
    /// The version of the build: the informational version, which <c>-p:Version</c> sets. The SDK adds the commit
    /// after a <c>+</c> when it builds from a git checkout. The resource attribute <c>service.version</c> reads it, so
    /// each span, metric, and log names the build that wrote it. The assembly version is <c>1.0.0.0</c> in each build.
    /// </summary>
    public static string ServiceVersion { get; } =
        typeof(Telemetry).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public static readonly Counter<long> Errors = Meter.CreateCounter<long>(
        "app.errors",
        unit: "{error}",
        description: "Number of errors encountered");

    /// <summary>
    /// Duration of each MediatR request. <see cref="RequestTracingBehavior{TRequest,TResponse}"/> records
    /// it, tagged with <c>app.request.name</c>, and with <c>error.type</c> when the request throws.
    /// <para>
    /// The buckets are the seconds of <c>http.server.request.duration</c>. The SDK default buckets are for
    /// milliseconds, so each request under 5 seconds would fall in one bucket, from 0 to 5 seconds.
    /// </para>
    /// </summary>
    public static readonly Histogram<double> RequestDuration = Meter.CreateHistogram<double>(
        "app.request.duration",
        unit: "s",
        description: "Duration of a feature slice request",
        tags: null,
        advice: new InstrumentAdvice<double>
        {
            HistogramBucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10],
        });

    /// <summary>
    /// Record an error on the current activity.
    /// </summary>
    public static void RecordError(Activity? activity, Exception ex)
    {
        MarkFailed(activity, ex);
        Errors.Add(1, new KeyValuePair<string, object?>("exception.type", ex.GetType().Name));
    }

    /// <summary>
    /// Gives the span the error status and the exception, and does not count the error in <see cref="Errors"/>.
    /// Use it for a span inside a span that records the same exception with <see cref="RecordError"/>.
    /// </summary>
    public static void MarkFailed(Activity? activity, Exception ex)
    {
        activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
        activity?.AddException(ex);
    }

    /// <summary>
    /// Starts a child span of the current activity and tags it with the call site, so a span in the
    /// dashboard leads straight to the code that started it. Dispose it to end the span.
    /// </summary>
    /// <param name="tags">Span attributes. Metadata only - never user content.</param>
    /// <param name="spanName">The span name. Use a stable name with no ids or data in it.</param>
    /// <param name="kind">The span kind.</param>
    /// <param name="memberName">Filled by the compiler. Do not pass a value.</param>
    /// <param name="filePath">Filled by the compiler. Do not pass a value.</param>
    /// <param name="lineNumber">Filled by the compiler. Do not pass a value.</param>
    /// <returns>The span, or null when no listener samples it.</returns>
    public static Activity? Trace(
        (string Key, object? Value)[] tags,
        string spanName,
        ActivityKind kind = ActivityKind.Internal,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0)
    {
        return Source.StartActivity(
            spanName,
            kind,
            parentContext: default,
            tags: BuildTags(tags, memberName, filePath, lineNumber));
    }

    /// <summary>
    /// Adds an event with the call site to the current activity. Use it to mark a point inside a span,
    /// such as a lock that was acquired or a fallback that was taken. Does nothing when no activity
    /// is current.
    /// </summary>
    /// <param name="tags">Event attributes. Metadata only - never user content.</param>
    /// <param name="eventName">The event name. Use a stable name with no ids or data in it.</param>
    /// <param name="memberName">Filled by the compiler. Do not pass a value.</param>
    /// <param name="filePath">Filled by the compiler. Do not pass a value.</param>
    /// <param name="lineNumber">Filled by the compiler. Do not pass a value.</param>
    [SuppressMessage("Style", "IDE0028", Justification = "The constructor keeps the last value of a repeated key. A collection expression calls Add, which throws on a repeated key.")]
    public static void AddEvent(
        (string Key, object? Value)[] tags,
        string eventName,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0)
    {
        Activity.Current?.AddEvent(new ActivityEvent(
            eventName,
            tags: new ActivityTagsCollection(BuildTags(tags, memberName, filePath, lineNumber))));
    }

    /// <summary>
    /// Starts a span that is the root of a new trace, and links it back to the activity it displaced.
    /// <para>
    /// Use this for work that outlives, or is far larger than, the request that triggered it, and for
    /// work with no request at all, such as startup migrations. As a child, that work hides inside a
    /// transport span. With no parent, each of its queries exports as its own rootless trace. As a root
    /// it is one discoverable trace, and the link still records what caused it.
    /// </para>
    /// The scope restores the previous ambient activity on dispose, so the caller's trace continues.
    /// </summary>
    /// <param name="tags">Span attributes. Metadata only - never user content.</param>
    /// <param name="traceName">The span name, and therefore the trace name.</param>
    /// <param name="additionalLinks">Further causes to link, such as a context a client sent.</param>
    /// <param name="memberName">Filled by the compiler. Do not pass a value.</param>
    /// <param name="filePath">Filled by the compiler. Do not pass a value.</param>
    /// <param name="lineNumber">Filled by the compiler. Do not pass a value.</param>
    public static ActivityScope TraceRoot(
        (string Key, object? Value)[] tags,
        string traceName,
        IEnumerable<ActivityLink>? additionalLinks = null,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0)
    {
        // Detach before the span starts. StartActivity parents to Activity.Current, so clearing it
        // first is what makes the new span a root instead of a child.
        var previous = Activity.Current;
        Activity.Current = null;

        var activity = Source.StartActivity(
            traceName,
            ActivityKind.Internal,
            parentContext: default,
            tags: BuildTags(tags, memberName, filePath, lineNumber),
            links: [.. LinksTo(previous), .. additionalLinks ?? []]);

        // No listener sampled the span, so nothing was started and nothing displaced the ambient
        // activity. Put it back now rather than at dispose.
        if (activity is null)
            Activity.Current = previous;

        return new ActivityScope(activity, previous);
    }

    /// <summary>
    /// Captures the current trace context for a hop that headers cannot cover. Both values are null
    /// when no activity is current, and <see cref="TryParseTraceContext"/> then reports false.
    /// </summary>
    public static TraceContext CaptureCurrentTraceContext() =>
        new(Activity.Current?.Id, Activity.Current?.TraceStateString);

    /// <summary>
    /// Parses a captured <see cref="TraceContext"/> back into an <see cref="ActivityContext"/>.
    /// Returns false for a null, empty, or malformed context, so a caller that receives no context
    /// keeps working with an untraced parent.
    /// </summary>
    public static bool TryParseTraceContext(TraceContext? traceContext, out ActivityContext activityContext)
    {
        activityContext = default;
        if (traceContext is null || string.IsNullOrWhiteSpace(traceContext.TraceParent))
            return false;

        return ActivityContext.TryParse(
            traceContext.TraceParent, traceContext.TraceState, isRemote: true, out activityContext);
    }

    private static List<KeyValuePair<string, object?>> BuildTags(
        (string Key, object? Value)[] tags, string memberName, string filePath, int lineNumber)
    {
        var result = new List<KeyValuePair<string, object?>>(tags.Length + 3);
        foreach (var (key, value) in tags)
            result.Add(new KeyValuePair<string, object?>(key, value));

        // Same attribute names the query-tag enrichment writes, so one call-site filter finds both.
        result.Add(new KeyValuePair<string, object?>("code.function", memberName));
        result.Add(new KeyValuePair<string, object?>("code.file.path", filePath));
        result.Add(new KeyValuePair<string, object?>("code.line.number", lineNumber));
        return result;
    }

    private static ActivityLink[] LinksTo(Activity? activity)
    {
        if (activity is null)
            return [];

        var context = activity.Context;
        return context.TraceId != default && context.SpanId != default ? [new ActivityLink(context)] : [];
    }
}
