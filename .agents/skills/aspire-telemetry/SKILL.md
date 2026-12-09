---
name: aspire-telemetry
description: Queries and writes the app's OpenTelemetry logs, spans, traces, and metrics. Use when you debug a failure or a slow request with the Aspire dashboard or the `dotnet aspire otel` CLI, when you go from a log or a span to its code, or when you add a span, a span event, a log, or a metric.
---

# Aspire Telemetry

The server and the BFF send logs, traces, and metrics to the Aspire dashboard. Each log written with `Here()`, and each span from the telemetry helpers, has a call site. Use the call site to go from the telemetry to the code.

The design is in `docs/telemetry.md`. Read it before you change a helper or the registration.

## Read telemetry

The stack must be running. The `aspire-cli` skill tells how to start it. Run each command from the root of your checkout. All rows need `--apphost FullstackTemplate.AppHost`, so that each command reads your stack and not the stack of another worktree.

| You need | Command |
|---|---|
| Errors of one resource | `dotnet aspire otel logs server --severity Error` |
| Failed traces | `dotnet aspire otel traces server --has-error true` |
| All signals of one request | `dotnet aspire otel logs --trace-id <id>` and `dotnet aspire otel spans --trace-id <id>` |
| A text or attribute search | `dotnet aspire otel logs --search "<text>"` |
| All requests of one tenant, user, or agent | `dotnet aspire otel spans server --search <id>`. The `app.caller.*` tags of each feature slice span have the id. |
| The slowest requests of one feature | `dotnet aspire otel spans server --search "GetUser.Query" --limit 1000 --format Json \| jq 'sort_by(-.durationMs) \| .[:5][] \| {traceId, durationMs, attributes}'`. See [From a slow feature to the cause](#from-a-slow-feature-to-the-cause). |
| Fields for a script | Add `--format Json` |
| Console output (stdout) of a resource | `dotnet aspire logs server` |

Resource names are the AppHost names, for example `server` and `bff`. Run `dotnet aspire otel logs --help` for the full flag list.

Some work sends no telemetry on purpose, so a missing item is not a fault:

- A file of the built SPA that the BFF serves, such as a script or a style, has no span. When its status is under 400, its request log is `Verbose`, below the minimum level. A page load (the `index.html` of a page, or the redirect of a page to the Vite dev server) keeps its log and its span.
- A run of a hosted service on a timer that finds no work, such as a `bff.sessions.cleanup` run with no ended session or a `dpop.replay_cache.cleanup` run with no expired proof, has no span and no log.
- The MCP SDK logs from `Warning` only. Read the request log and the span of the tool call.
- A log line has no `MachineName`, `ThreadId`, `Application`, or `Environment` property. Read the host, the service, and the environment in the resource attributes.

The Aspire MCP tools give the same data: `list_structured_logs`, `list_traces`, `list_trace_structured_logs`, and `list_console_logs`.

For a dashboard with no AppHost, such as the standalone `aspire-dashboard` container, add `--dashboard-url http://localhost:18888`.

### From telemetry to code

1. Find the failed log or span.
2. Read its `code.file.path` and `code.line.number` attributes. A log also has `CallSite`, for example `MigrationHostedService.cs:StartAsync@31`.
3. Open the file at that line.
4. If the item has no call site, get its trace id. Then read the other spans and logs of the trace to find an item that has one.

These spans have a call site: the spans from `Telemetry.Trace` and `Telemetry.TraceRoot`, the events from `Telemetry.AddEvent`, and the Npgsql spans of queries tagged with `TagWithOperationCallSite`. A feature slice span has no call site. Its name (for example `GetUser.Query`) is the feature class.

### From a slow feature to the cause

`app.request.duration` tells that a feature is slow. Its exemplars connect a measurement to the feature slice span of one slow request. The section "Exemplars" of `docs/telemetry.md` gives the dashboard steps and what each part of the trace tells.

The CLI has no metrics command, so it does not give exemplars. Use the spans instead. Without `--limit`, the CLI returns only the 200 most recent spans.

1. Sort the feature slice spans by duration: `dotnet aspire otel spans server --search "GetUser.Query" --limit 1000 --format Json | jq 'sort_by(-.durationMs) | .[:5][] | {traceId, durationMs, attributes}'`.
2. Read the trace of the slowest: `dotnet aspire otel spans --trace-id <traceId>`.
3. Find the child that takes the time, such as a `SQL: area.operation` span. Open its `code.file.path` at `code.line.number`.
4. Read the id tags and the `app.caller.*` tags of the feature slice span to tell which entity and which caller had the slow request.
5. If no child covers the time, the time is in C# code with no span. Tell the user, and add a `Telemetry.Trace` span around that work only if they ask for a change.

## Write telemetry

For a backend feature, use the `feature-telemetry` skill. It tells which signals a feature must emit. This section gives the helper for each signal.

Pick the signal from the question that it answers:

| Question | Write |
|---|---|
| How long did this work take? | `using var activity = Telemetry.Trace([("app.tenant_id", id)], "area.operation");` |
| When did a point inside a span occur? | `Telemetry.AddEvent([], "area.event");` |
| What did the app decide, and why? | `_logger.Here().Information("Created tenant {TenantId}", tenant.Id);` |
| Work with no request and no job (startup, a hosted service) | `using var trace = Telemetry.TraceRoot([], "area.operation");`. A hosted service on a timer checks for work in a `SuppressInstrumentationScope`, and starts it only for a run that does work or fails |
| Which code ran this query? | `.TagWithOperationCallSite("area.operation")` on the EF query |
| An exception that is a server error | `Telemetry.RecordError(activity, exception);` |

Each feature slice already has a span and the `app.request.duration` metric from `RequestTracingBehavior`. Add a child span only for work with its own duration.

Obey these rules:

- Tags and log properties carry ids, names of operations, and counts. User-entered content and personal data, such as names and email addresses, stay out of all telemetry.
- Span names, event names, and operation names are stable dotted names with no ids in them.
- Log messages use message templates with named properties, not string interpolation.
- Each log call goes through `Here()`, so that the log has a call site.

## Make sure that it works

1. Run the request or the startup work.
2. Find the new span, event, or log with `dotnet aspire otel spans --search "<name>" --apphost FullstackTemplate.AppHost` or `dotnet aspire otel logs --search "<text>" --apphost FullstackTemplate.AppHost`.
3. Make sure that it has the `code.*` attributes and that it is in the correct trace.
4. For a test, read `docs/telemetry.md` (section "Tests") for the listener and exporter fixtures.
