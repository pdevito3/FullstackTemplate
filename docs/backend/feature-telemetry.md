# Feature telemetry

Each backend feature must give the on-call person enough data to answer questions about production. The data comes from traces, logs, and metrics only. The on-call person has no debugger, no breakpoints, and no time to deploy a new log line during an incident.

This doc gives the rules for what a feature emits. [telemetry.md](../telemetry.md) describes the helpers (`Telemetry.Trace`, `Here()`, `TraceRoot`, and more) and the host registration. Read both before you add or change a feature.

## What a feature gets with no code

The pipeline gives each feature these signals:

| Signal | From | Content |
|---|---|---|
| HTTP, gRPC, or MCP span | ASP.NET Core instrumentation | Route, status code, duration |
| Tool tags on the MCP span | `McpCallTelemetry` | `gen_ai.tool.name`, the `app.caller.*` tags, and the `error.type` of a failed tool call. A call that fails before its feature runs has only this span. |
| Feature slice span, for example `UpdateTenant.Command` | `RequestTracingBehavior` | Duration, `error.type`, the `Error` status for a server error |
| Caller tags on the feature span | `CallerIdentityBehavior` | `app.caller.kind`, and the `app.caller.subject`, `app.caller.client_id`, `app.caller.agent_id`, and `app.caller.tenant_id` that the caller has |
| Caller properties on each log of the handler | `CallerIdentityBehavior` | `CallerKind`, `CallerSubject`, `CallerClientId`, `CallerAgentId`, and `CallerTenantId` |
| `app.request.duration` | `RequestTracingBehavior` | A histogram for each feature, tagged with `app.request.name` and `error.type` |
| `app.errors` | `Telemetry.RecordError` | A counter of server errors, tagged with `exception.type` |
| `domain_event.handle` span | `DomainEventDispatcher` | One span for each domain event handler |
| Request log | `UseSerilogRequestLogging` | One log for each request, at `Error` for a status of 500 or more |
| SQL span | Npgsql instrumentation | One span for each query |

These signals tell that a request was slow or failed, and who sent it. They do not tell which entity the request changed, which query was slow, or what the handler decided. The rules below add that data.

A SQL span with no tag gives no help. Compare one trace before and after the rules:

```
Before:
PUT api/v{version}/users/{id}/roles
└─ UpdateUserRoles.Command           430ms   app.caller.kind=user  app.caller.tenant_id=ten_01J...
   ├─ <database>                     412ms
   └─ <database>                       8ms

After:
PUT api/v{version}/users/{id}/roles
└─ UpdateUserRoles.Command           430ms   app.caller.kind=user  app.caller.tenant_id=ten_01J...
                                              app.user_id=usr_01J...  app.user.roles=Admin,User
   ├─ SQL: users.update_roles.load   412ms   code.file.path=.../UpdateUserRoles.cs  code.line.number=39
   └─ SQL: <the save>                  8ms
Log: Gave role Admin to user usr_01J...   CallSite=UpdateUserRoles.cs:Handle@62  CallerTenantId=ten_01J...
```

## The support questions

Write telemetry to answer a question that a person asks during an incident. If no person will ask the question, do not emit the signal.

| Question | Signal that answers it | What the feature must do |
|---|---|---|
| Why did this request fail? | The trace of the request | Nothing for a thrown exception. If you catch an exception, see rule 6. |
| Which line of code failed or was slow? | `code.file.path` and `code.line.number` | Tag each query (rule 1). Write each log through `Here()`. |
| Which requests of a feature were slow, and why? | The exemplars of `app.request.duration`, then their traces. See [Exemplars](../telemetry.md#exemplars). | Nothing for the exemplars. Tag the ids (rule 2) and the queries (rule 1), so that the trace tells why. |
| Which tenants, users, or agents had this error? | The `app.caller.*` tags | Nothing. `CallerIdentityBehavior` adds them. |
| Which entities had this error? | Span tags such as `app.user_id` | Tag the feature span with the ids (rule 2). |
| What did tenant X do in the last hour? | A search for the tenant id: `dotnet aspire otel spans server --search <id> --apphost FullstackTemplate.AppHost` | Nothing for the caller tags. Tag the entity ids (rule 2). |
| What happened to entity X yesterday? | Logs with the id as a property | Log each state change (rule 3). |
| Did the code take a fallback, skip an item, or return a partial result? | `Warning` log, span event | Log each degraded path (rule 4). |
| Did the rate of an outcome change after a deploy? | A metric, compared by `service.version` | Add a business metric (rule 8). |
| Did the background job run, and what did it do? | The trace of each attempt and its logs, and the job in the jobs dashboard | Tag the ids and write one log (rule 9). |

## Rules

1. Tag each EF query with `TagWithOperationCallSite`.
   - Put the tag directly after the `DbSet`. If you build the query in parts, tag the first part.
   - The tag must be on the `IQueryable`, before `ToListAsync` or `FirstOrDefaultAsync`.
   - Use a constant name in the form `area.operation`, for example `users.update_roles.load`. Never put an id or a value in the name.
   - Before you add a name, search the code for it. Each name identifies one query.
   - The build refuses a query on a `DbSet` of `AppDbContext` that has no `TagWithOperationCallSite` (FSTTEL001). The build follows the query through `?:`, `??`, and a `switch` expression.
   - If a method returns an untagged query as an `IQueryable`, also through an `IQueryable` local that the method returns, the build checks each caller of the method and refuses a caller that does not tag the query (FSTTEL003). This check needs the whole project, so the IDE shows it only after a build.
   - Tag a query before you pass it to a method or return it from a lambda. The build refuses an untagged query that you pass to a method, such as `RemoveRange` of a `DbSet`, or return from a lambda (FSTTEL001), also when the code that gets the query tags it. The build also refuses an untagged query that a method returns as a type that is not `IQueryable`, such as `IEnumerable<T>`, because a caller cannot tag it.
   - The build does not see a query that starts from a `DbSet` in a local, a query from a method behind an interface, or a load through `Entry(...).Collection(...)`. Tag those queries yourself.
2. Tag the feature span with the ids of the entities that the feature reads or changes.
   - Do not tag the caller. `CallerIdentityBehavior` already adds the `app.caller.*` tags and the `Caller*` log properties.
   - Call `Activity.Current?.SetTag("app.user_id", user.Id)` in the handler. In a handler, `Activity.Current` is the feature slice span.
   - Set the tags before you start a child span. Inside a child span, `Activity.Current` is the child.
   - Tag the id as soon as the handler knows it. Then a later failure also has the id.
   - Also tag a value from a fixed set that changes the path of the code, for example `app.user.role`.
   - The build refuses a request handler that calls `SaveChangesAsync` or `SaveChanges` and has no `Activity.Current?.SetTag` with a constant name of the form `app.*_id` (FSTTEL002). A local that holds `Activity.Current` also counts.
3. Write an `Information` log for each state change or business decision that a person can need later.
   - Write one log for each outcome, not one log for each step.
   - Put the ids in named properties: `_logger.Here().Information("Changed the role of user {UserId} to {Role}", user.Id, role)`.
   - Use a message template. Do not use string interpolation.
   - Do not write a log that only repeats a span, such as "Handling UpdateUser" or "Query done".
   - The build refuses a request handler that calls `SaveChangesAsync` or `SaveChanges` and has no `_logger.Here().Information` call with a constant message template (FSTTEL002). The build checks only that the handler has the log, not that each outcome has one. The build does not see a save in another service that the handler calls.
4. Write a `Warning` log for each degraded path. Examples are a fallback, a skipped item, a partial result, and a retry that gave up.
   - For a normal branch inside a span, such as a cache miss or a lock that was acquired, add a span event with `Telemetry.AddEvent`. Do not write a log.
5. Do not log a client error. A client error is a domain exception for which `DomainError.IsClientError` is true, such as `NotFoundException` or `ValidationException`. The feature slice span already tags `error.type`, and the request log has the status code.
6. Let a server error propagate. `RequestTracingBehavior` records it. If you catch an exception and continue, do all of these steps:
   - Call `Telemetry.RecordError(activity, exception)`. If an outer span records the same exception, call `Telemetry.MarkFailed` instead, so that `app.errors` counts it one time.
   - Write an `Error` log with the exception as the first argument: `_logger.Here().Error(exception, "...")`.
7. Start a child span with `Telemetry.Trace` only for work that has its own duration. Examples are a group of external calls that make one unit, a batch loop, and a long calculation. One `HttpClient` call already has its own span.
8. Add a business metric when a person needs a rate or a trend, not a single event.
   - Examples: the tenants created, the logins rejected for each reason, and the items that a job processed.
   - Declare the instrument in `Domain/[EntityName]s/[EntityName]Metrics.cs`, on `Telemetry.Meter`. The host already exports this meter.
   - Name it `app.[entities].[past-tense verb]`, for example `app.users.role_changed`. Give the unit in braces, for example `{user}`.
   - Give it tags from a small fixed set of values only, such as a role, a reason, or an outcome.
   - Call `Add` or `Record` while the span that explains the measurement is current, for example in the handler or inside a `Telemetry.Trace` scope. Then each exemplar of the metric leads to that span. See [Exemplars](../telemetry.md#exemplars).
9. Give background work its own trace.
   - A BackWave job gets its trace with no code. The root of each attempt is the `process {queue}` span, and `JobHandler` puts the `app.caller.*` tags on it. In the handler, tag the ids of the entities on `Activity.Current`, which is the process span. Write one `Information` log with the result. Let an exception propagate, because BackWave records it, counts it, and runs the job again. See [background-jobs.md](background-jobs.md#telemetry).
   - The build does not check a job handler for the id tag and the log. FSTTEL002 checks MediatR handlers only.
   - Start other background work, such as a hosted service, with `Telemetry.TraceRoot`. Write one `Information` log with the result and the counts, for example "Deleted {Count} expired proofs". Catch the exception at the top of the work. Call `Telemetry.RecordError` and write an `Error` log, because no `RequestTracingBehavior` records it. See `MigrationHostedService.cs` and the DPoP replay cache cleanup in `DPoPAuthentication.cs`.
   - A hosted service that runs on a timer starts its trace only for a run that does work or fails. Most runs find nothing to do, and a trace for each of them hides the runs that matter. Check for work first, before the trace starts, and always run the check in a `SuppressInstrumentationScope`. With no current activity, the Npgsql command filter sends no span for a check query. But Npgsql also starts a span with no parent when it opens a physical connection, and `RequestTracingBehavior` starts a span for a MediatR request. The scope stops all of these spans. Start the trace when the check finds work. If the run fails before the trace starts, start it in the `catch` and record the error on it. A cancel at shutdown is not an error. See `BffSessionCleanupService.cs`, and `DPoPReplayCacheCleanupService` in `DPoPAuthentication.cs`.
10. If a trace must cross a hop that has no `traceparent` header, carry it with `TraceContext`. Examples are a message on a queue that is not BackWave, and a redirect. A BackWave job needs no `TraceContext`, because BackWave stores the context with the job and links each attempt to the save.
    - If the work on the other side continues the same story, make the context the parent of the new span.
    - If the work is a different story with a cause between the two, add the context as a link. `LoginTraceLink.cs` in the BFF uses a link.
11. Obey the privacy rule. Telemetry carries ids, operation names, counts, and values from a fixed set.
    - Never put personal data or user-entered text in a tag, a log property, or a metric tag. Examples are names, email addresses, and free text.
    - If a log property comes from the caller, such as a path or a header, clean it with `LogValue.Clean`.

## Cardinality

A span tag or a log property can hold an id. A metric tag must never hold an id. Each new value of a metric tag starts a new time series, and the metrics backend stores each time series. A tag with 100,000 user ids makes 100,000 time series.

The same rule applies to the names of spans, events, and queries. Each new name is a new group in the trace backend. For this reason, a name is constant and the id goes in a tag.

| Item | Ids | Example |
|---|---|---|
| Span name, event name, query name | Never | `tenant_lookup.removed`, `users.get_by_id` |
| Span tag, event tag | Yes | `app.tenant_id` |
| Log property | Yes | `{TenantId}` |
| Metric tag | Never | `error.type`, `app.user.role` |

## Names

| Item | Form | Example |
|---|---|---|
| Span, event, query | Lower case, dotted, `area.operation` | `invoice.render`, `migration.lock_acquired` |
| Id tag | `app.[entity]_id` | `app.tenant_id`, `app.user_id`, `app.agent_id` |
| Caller tag | `app.caller.[name]`. `CallerIdentityBehavior` owns these tags. | `app.caller.tenant_id` |
| Other tag | `app.[area].[name]` | `app.user.role`, `app.tenant_lookup.removed_count` |
| Metric | `app.[entities].[past-tense verb]` | `app.users.role_changed` |
| Log property | PascalCase | `{UserId}`, `{Count}` |

The build refuses a constant name that breaks this table (FSTTEL004) in these call sites:

- The span name of `Telemetry.Trace` and `Telemetry.TraceRoot`, and the event name of `Telemetry.AddEvent` and `new ActivityEvent(...)`.
- The tag keys in a `tags` array of a `Telemetry` call, as a collection expression or an array creation that the call writes inline or that a local of the same method holds, and the key of `Activity.SetTag`.
- The tag keys that go into a `TagList` or an `ActivityTagsCollection` through `Add`, `Insert`, an indexer with `=`, `+=`, or `??=`, an initializer, a collection expression, or the constructor. The constructor argument can be an array, a collection expression, or a `new List` or `new Dictionary` with an initializer, that the call writes inline or that a local of the same method holds. A `KeyValuePair` counts only as a `new KeyValuePair<string, object?>(...)` that the code writes at that place.
- The query name of `TagWithOperationCallSite`.
- The metric name of a `Meter.Create...` method, except the platform metrics `app.errors` and `app.request.duration` of `Telemetry`.
- The property names of a Serilog message template.

A tag key can also start with a namespace in `SemanticConventionNamespaces` of `FullstackTemplate.SourceGenerators/TelemetryNameAnalyzer.cs`, such as `error.type` or `server.address`. The list is a selection: the OpenTelemetry semantic-convention namespaces and the .NET, gRPC, and MCP namespaces that the packages of the Server emit. A key in another namespace gets FSTTEL004. The list leaves out `user`, `enduser`, and `session`, because this app names those tags `app.user_id` and `app.user.role`.

The build does not check a name in `ActivitySource.StartActivity`, in `Activity.AddTag`, in a metric tag in a `KeyValuePair` that is not in a `TagList`, in a `tags` array or a constructor argument in a field or a parameter, in a `tags` argument or a constructor argument that a method returns, that a `?:` gives, or that is a copy of another local, in a spread in a collection expression, as `TagList tags = [.. pairs];`, in a collection other than `List` or `Dictionary`, in a `new List` or a `new Dictionary` that takes its items as a constructor argument, in an item that the code assigns to a `tags` array later, as `tags[0] = ...`, in a key that the code adds later to a local that it gives to a constructor, as `pairs["UserId"] = id` or `pairs.Add(...)`, in a key in a deconstruction, as `(tags["UserId"], _) = (id, 1)`, in a property from `PropertyEnricher`, `LogContext.PushProperty`, or `ForContext`, or in a Microsoft.Extensions.Logging template. Obey the table there yourself.

Before you add a tag name, search the code for a tag with the same meaning. Use one name for one concept in all features.

## Log levels

| Level | Use it for | Example |
|---|---|---|
| `Error` | A server error that the code caught, or a failure that needs a person | "Could not apply the migrations of {DbContext}" |
| `Warning` | A degraded path. The request succeeded, but not in the normal way. | "Skipped {Count} rows with no tenant" |
| `Information` | A state change or a business decision | "Created tenant {TenantId} for new user {UserId}" |
| `Debug` | Data for a developer only. The default minimum level drops it. | "Sent the request again with the DPoP nonce" |

Production keeps `Information` and higher (`appsettings.json`). Thus a `Debug` log is not available during an incident.

## Example

`UpdateUserRoles` has this telemetry. A role change gives or removes access, so support needs to find it later.

`Domain/Users/UserMetrics.cs`:

<!-- code: FullstackTemplate.Server/Domain/Users/UserMetrics.cs -->
```csharp
namespace FullstackTemplate.Server.Domain.Users;

using System.Diagnostics.Metrics;
using Resources;

public static class UserMetrics
{
    public static readonly Counter<long> RoleChanged = Telemetry.Meter.CreateCounter<long>(
        "app.users.role_changed",
        unit: "{user}",
        description: "Number of roles given to users, tagged with the role");
}
```

`Domain/Users/Features/UpdateUserRoles/UpdateUserRoles.cs`, the telemetry lines and the lines around them:

<!-- code: FullstackTemplate.Server/Domain/Users/Features/UpdateUserRoles/UpdateUserRoles.cs -->
```csharp
private readonly ILogger _logger = Log.ForContext<Handler>();

public async Task<UserDto> Handle(Command request, CancellationToken cancellationToken)
{
    Activity.Current?.SetTag("app.user_id", request.Id);

    var caller = await permissionGuard.GetCallerAsync(cancellationToken);
    UserAction.UpdateRoles().GuardBeforeLoad(caller, request.Id);
    var newRoles = request.Roles.Select((r, i) => UserRole.Of(r, $"roles[{i}]")).ToHashSet();
    Activity.Current?.SetTag("app.user.roles", string.Join(",", newRoles.Select(r => r.Value).Order()));
    // ...
    var added = newRoles.Except(user.CurrentRoles()).ToList();
    var removed = user.CurrentRoles().Except(newRoles).ToList();
    // ...
    dbContext.ChangeUser(user, u => u.UpdateRoles(kept));

    await dbContext.SaveChangesAsync(ct);
    // ...

    foreach (var role in added)
    {
        _logger.Here().Information("Gave role {Role} to user {UserId}", role.Value, user.Id);
        UserMetrics.RoleChanged.Add(1, new KeyValuePair<string, object?>("app.user.role", role.Value));
    }

    foreach (var role in removed)
        _logger.Here().Information("Took role {Role} from user {UserId}", role.Value, user.Id);

    return user.ToUserDto(caller);
}
```

The example obeys these rules:

- The id is on the span, and the log has it as a property. The metric has the role only.
- A role is a value from a fixed set, so it is safe as a metric tag. The span tag joins the sorted names, so it has few values.
- The log and the metric come after the save. Thus they record only a change that the database kept.
- A role that the user keeps is not given or taken. Thus it writes no log and counts nothing.

<!-- example:start -->
`ScheduleWorkshop` tags the kind of a refusal. It logs and counts a status change only after the save, and only when the status changed. Both are in [ScheduleWorkshop.cs](../../FullstackTemplate.Server/Examples/Workshops/Features/ScheduleWorkshop/ScheduleWorkshop.cs). The counter is in [WorkshopMetrics.cs](../../FullstackTemplate.Server/Examples/Workshops/WorkshopMetrics.cs).
<!-- example:end -->

## Test the telemetry

If an alert, a dashboard, or a runbook uses a signal, write a test for it. A test stops a rename that breaks the alert. A log with no consumer needs no test.

- For a span tag, use a functional test. Start a parent activity, send the request, and filter `ExportedSpans()` by the trace id of the parent. See `tests/FullstackTemplate.FunctionalTests/FunctionalTests/Telemetry/TracingTests.cs`.
- For a metric, call `MeterProvider.ForceFlush()`, then read `TestingWebApplicationFactory.ExportedMetrics.Snapshot()`. See `MetricsTests.cs` in the same folder.
- A test class that reads all the exported spans must have `[NotInParallel]`.

## Make sure that it works in the stack

Do these steps after each change to the telemetry of a feature. The `aspire-telemetry` skill gives the commands.

1. Start the stack with the `aspire-cli` skill.
2. Send the request through the UI or the API. Also send one request that fails.
3. Find the trace with `dotnet aspire otel traces server --apphost FullstackTemplate.AppHost`. Get its trace id.
4. Read the spans with `dotnet aspire otel spans --trace-id <id> --apphost FullstackTemplate.AppHost`. Make sure that the feature span has the id tags, and that each SQL span has a `SQL:` name.
5. Read the logs with `dotnet aspire otel logs --trace-id <id> --apphost FullstackTemplate.AppHost`. Make sure that each log has a `CallSite` and has no personal data.
6. For a metric, open the Metrics page of the Aspire dashboard. The `dotnet aspire otel` CLI has no metrics command. For a histogram, make sure that the metric has exemplars, and that the exemplar of your request opens its trace. The dashboard shows no exemplars for a counter, so for a counter make sure instead that the span that explains the measurement is in the trace of your request.

## Pitfalls

| Symptom | Cause | Fix |
|---|---|---|
| A SQL span has the name of the database, not `SQL: ...` | The query has no tag, or the tag is after the materialization | Put `TagWithOperationCallSite` on the `IQueryable`, directly after the `DbSet` |
| Each span or query has a different name | The name has an id or a value in it | Use a constant name. Put the id in a tag. |
| The id tag is on a child span, not on the feature span | `SetTag` ran inside a `Telemetry.Trace` scope | Tag `Activity.Current` before you start the child span |
| A hosted service has no spans for its queries | No activity is current, so the Npgsql filter drops the queries | Start the work with `Telemetry.TraceRoot`. A BackWave job does not need it. |
| A log has no `CallSite` | The log did not go through `Here()` | Write `_logger.Here().Information(...)` |
| A 404 shows as a server error | The code caught a client error and called `RecordError` | Let the domain exception propagate |
| `app.errors` counts one failure two times | Two spans called `RecordError` for one exception | Call `MarkFailed` on the inner span |
| The metric has too many time series | A metric tag has an id | Remove the id. Put it on the span. |
| A histogram has no exemplars in the dashboard, or its exemplars point at the parent span | The code recorded the measurement with no sampled span current, or after the `Telemetry.Trace` scope ended | Record the measurement inside the span that explains it. |
| A log line is in the dashboard but not in production | The log is at `Debug` | Use `Information` for a state change |

## Cost

The trace backend and the log backend charge for each span, each log, or each gigabyte. Three controls keep the cost low:

- Constant names for spans, events, and queries.
- No log that repeats a span.
- Sampling. The host drops only a Client span with no parent, such as a poll of a job pump. It exports each other span. A production deployment can add head sampling in the SDK, or tail sampling in an OpenTelemetry Collector. A head sampler that replaces it must also drop these spans. Neither change needs a change to feature code.
