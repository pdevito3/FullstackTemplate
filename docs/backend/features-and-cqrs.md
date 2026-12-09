# Features and CQRS

Each feature is one folder in `Domain/[EntityName]s/Features/`, for example `Features/AddUser/`. Its core file, `AddUser.cs`, has a static class with a MediatR request and its handler. The adapter files next to it (`AddUser.Http.cs`, and `.Grpc.cs` or `.Mcp.cs` when the feature has them) send this request. See [endpoints.md](endpoints.md). A command changes state. A query only reads. The examples come from `Domain/Users/Features/`.

## Rules

1. Put the request and the handler of one feature in one core file, in a folder with the same name. Name the folder, the file, and the class for the action, for example `AddUser`, `GetUserList`, or `UpdateUserRoles`. Use the namespace `FullstackTemplate.Server.Domain.[EntityName]s.Features` for each file in the folder. A namespace with the feature name would clash with the class name. The exception is `[FeatureName].Grpc.cs`: it uses the namespace of the gRPC service, for example `...Tenants.Grpc.V1`, so that it can extend the partial service class. See [endpoints.md](endpoints.md#grpc).
2. Make the request a `sealed record` named `Command` or `Query`.
3. Make the handler a `sealed class` named `Handler`. Inject services with a primary constructor.
4. Pass the `CancellationToken` to each async call.
5. Tag each EF query with `TagWithOperationCallSite`, and give the feature the telemetry that support needs. See [feature-telemetry.md](feature-telemetry.md). The build refuses an untagged query (FSTTEL001 and FSTTEL003).
6. In a command, put the business logic in the entity. The handler loads the entity, calls an entity method, and calls `SaveChangesAsync`. When one rule set has two callers, or a rule reads more than one aggregate, see [One rule set for two callers](#one-rule-set-for-two-callers).
7. In a query, do not change data. Use `AsNoTracking()` for lists.
8. Return a DTO. Never return an entity.
9. In a command that changes the data of a tenant, make a permission check the first statement of the handler. Do the same in a query that reads data that needs a permission, such as the other users or the agents. See [Permission checks](#permission-checks).

## Validation

No MediatR behavior runs FluentValidation validators. Do not add a `Validator` class to a feature, because it does not run.

- Put the rules for one entity in the entity. See [domain-entities.md](domain-entities.md).
- Put a check that needs the database, such as a unique value, in the handler. Throw a `ConflictException` on the request field, which gives 409. See [backend.md](../backend.md#error-responses).
- Create or change the entity before the check that needs the database, and query with the value of the entity. Then the entity refuses a value that Postgres cannot take, such as a text with U+0000, with a 422 before a query sends it. A query that gets such a value fails, and the API gives 500. When a check must run before the entity exists, such as the lookup of the tenant ID of the request, query only when `EntityId.IsValid` passes for the ID. A read value that goes to a query without an entity, such as a filter value, must pass `PostgresText.CanStore`. If it fails, throw a `QueryInputException` with the name of the parameter. The build refuses a query lambda in a handler that compares a text or a list of texts of the request before `EntityId.IsValid` or `PostgresText.CanStore` checks it (FSTQRY001). The build checks `==`, `!=`, `string.Equals`, `object.Equals`, `StartsWith`, `EndsWith`, `Contains`, `EF.Functions.Like`, and `EF.Functions.ILike`, also on a text after `Trim`, a case change, or a cast, in an interpolated string, in a `+`, in `string.Concat`, `string.Format`, or `string.Join`, in an array, in each branch of `??` or `?:`, or in a `LikePattern` call. A compare with `null` by `==`, `!=`, or `Equals` sends no text, so the build accepts it. A check of `request.Filter ?? ""` or `request.Filter?.Trim() ?? ""` counts as a check of `request.Filter`. A check of the same expression that the query compares covers each text in it, for example `PostgresText.CanStore(request.Filter ?? request.Identifier)` before `u.Identifier == (request.Filter ?? request.Identifier)`. That check does not count for a compare of `request.Identifier` alone. The build compares the tokens of the two expressions. White space does not matter, but `a ?? (string)b` and `a ?? b` are different expressions, and the build does not see a change to a local in them between the check and the query. A check of `request.Names[0]` counts only for `request.Names[0]`. For a list, check each item first, for example `request.Ids.All(id => EntityId.IsValid(id, Order.IdPrefix))`, or a `foreach` loop that checks each item. A check of each item also counts for a compare of one item with any index, such as `request.Names[0]`. A check of a lambda parameter does not count if the code assigns the parameter again or takes a writable `ref` to it. The build also accepts a `for` loop that checks `request.Ids[i]` if the loop reaches each item. Use `for (var i = 0; i < request.Ids.Length; i++)` or `for (var i = request.Ids.Length - 1; i >= 0; i--)`, with `Length` or `Count` of the same list. The step can also be `i += 1` or `i -= 1`. Do not change `i` in the body, and do not take a writable `ref` to it. Another form gets FSTQRY001, also a `while` loop, a `do` loop, and `Enumerable.Range(0, request.Ids.Length).All(...)`. The build compares only the members in the size of a loop, so `request.Table[0].Count` counts as the size of `request.Table[1]`. A loop to `Count` of a dictionary with an `int` key also counts for a key that the loop does not reach, such as `request.ByNumber[99]`. A check of `request.Names[i]` in a loop that skips an item still counts for a compare of `request.Names[i]` with the same tokens in another loop, or in another block with a new local `i`. The build does not read a `break`, a `continue`, or a condition around the check in a loop. It also does not see that a compare in the check loop, such as `request.Names[i + 1]`, runs before the check of that item. The build does not follow the text into another method or a local, and it does not see a write through a `ref` that a conditional gives. The build also does not check that the code uses the result of the check. A check in `All`, `TrueForAll`, or `Select` counts for each item. In another call, such as `Any`, `Exists`, `Where`, `First`, `Find`, `Count`, or `ForEach`, only a lambda that negates the check with `!`, `== false`, `!= true`, `is false`, or `is not true` counts for each item, as in `if (request.Ids.Any(id => !PostgresText.CanStore(id))) return false;`. `Any`, `Where`, and `First` need only one item to pass the check, so `request.Ids.Any(PostgresText.CanStore)` does not count for the list or for an item. A check inside a condition in such a lambda also counts, so the build accepts the fault `Any(id => !PostgresText.CanStore(id) && id.Length > 5)`, and it refuses the correct `Any(id => !(PostgresText.CanStore(id) && id.Length < 100))` and `Any(id => PostgresText.CanStore(id) ? false : true)`. The build accepts `request.Ids.Select(PostgresText.CanStore).Any(ok => ok)`, although it needs only one item to pass. It refuses `request.Ids.All(id => PostgresText.CanStore(id ?? ""))`, because a check of `id ?? ""` does not count for the item, and `request.Items.All(item => PostgresText.CanStore(item.Name))` before a compare of `request.Items[0].Name`. It does not read `new List<string> { request.Identifier }.Contains(u.Id)`, `new HashSet<string> { request.Identifier }.Contains(u.Id)`, `new[] { request.Identifier }[0]`, an item of an array as `u.Identifier == request.Ids[0]`, `Substring`, `Replace`, or `ToString` on a request text, `request.Ids.ToList()` in `Contains` or `string.Join`, `request.Ids.First()`, or `request.Ids.ElementAt(0)`.

## Command

<!-- code: FullstackTemplate.Server/Domain/Users/Features/UpdateUser/UpdateUser.cs -->
```csharp
public static class UpdateUser
{
    public sealed record Command(string Id, UserForUpdateDto Dto) : IRequest<UserDto>;

    public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard) : IRequestHandler<Command, UserDto>
    {
        private readonly ILogger _logger = Log.ForContext<Handler>();

        public async Task<UserDto> Handle(Command request, CancellationToken cancellationToken)
        {
            Activity.Current?.SetTag("app.user_id", request.Id);

            var caller = await permissionGuard.GetCallerAsync(cancellationToken);
            UserAction.Update().GuardBeforeLoad(caller, request.Id);

            var user = await dbContext.Users
                .TagWithOperationCallSite("users.update.load")
                .Include(u => u.UserRoles)
                .Include(u => u.PermissionOverrides)
                .Include(u => u.UserPermissions)
                .GetById(request.Id, cancellationToken);

            user.GuardAllows(UserAction.Update(), caller);

            var forUpdate = request.Dto.ToUserForUpdate();
            user.Update(forUpdate);
            // ...
            await dbContext.SaveChangesAsync(cancellationToken);

            _logger.Here().Information("Updated user {UserId}", user.Id);

            return user.ToUserDto(caller);
        }
    }
}
```

`GetById` throws a `NotFoundException` when no row has the ID. The API then returns 404. An ID that `EntityId.IsValid` refuses for the entity, such as an ID with U+0000, gets the same exception with no query. `user.Update` throws a `StaleVersionException` when the DTO has an old version, and `SaveChangesAsync` throws it when another request saved the row after the load. Both give 409. Do not catch it in the handler. A command that sends no version runs again instead, and a rule over other rows takes a lock. See [concurrency.md](concurrency.md) for the three cases.

A create command calls `Entity.Create`, then `AddAsync`, then `SaveChangesAsync`. A delete command calls `Remove`. The context changes the delete to a soft delete. When a record of another domain links to the entity and must change with the delete, the command calls `Remove(entity.Delete())`, which queues the delete event. `User.Delete` takes the proof of `TenantManagers.Decide` (UM-4). See rule 11 of [domain-events.md](domain-events.md#rules). A command that has no result implements `IRequest`, not `IRequest<T>`.

## The order of the checks

A request can fail more than one check. The first check that fails gives the response, and the SPA and the tests read that response. Thus each command makes its checks in this order:

1. **401.** The request has no valid token. The authentication runs before the handler.
2. **400, the binding and the request validation.** A route value, a query value, or the body does not bind, for example a body with no `version`. Or a value of the request breaks an attribute such as `[RequiredField]`, which `RequestValidationBehavior` checks for each entrypoint. Both run before the handler, so a caller without the permission also gets 400. MCP is the exception. Its tool filter checks the permission of `[ToolAccess]` before the arguments bind, so a caller without the permission gets `permission_denied`.
3. **403, the permission that needs no row, and 422 for a value that it parses.** This check is the first statement of the handler (rule 1 of [Permission checks](#permission-checks)). A self check with the ID of the request, such as `RequireSelfOr` in `GetUser`, is in this step. When the check reads a value of the request, the handler parses the value in this step. For example, `AddUserPermission` parses the permission that it gives, so an unknown permission gets 422 before the 404. A query parses its filter and its sort after this check, and a value that is not valid gets 400.
4. **404, the load.** `GetById` gives 404 for an unknown ID, for an ID of another tenant, and for an ID that `EntityId.IsValid` refuses.
5. **403, the part of the permission rule that needs the row,** for example `GuardAllows`, or `RequireSelfOr` in `GetUserByIdentifier`, which needs the ID from the row.
6. **409, the version.** A method that applies an edit form calls `GuardVersion` first (rule 8 of [domain-entities.md](domain-entities.md#rules)).
7. **422, the state of the record.** A guard refuses the action in the current state, for example a final state. The guard reads only the row. If the command loads another aggregate, load it after this check. A command that uses the decision shape (see [One rule set for two callers](#one-rule-set-for-two-callers)) is the exception, and the shape wins. Its loader fills the case after step 5. `Decide` makes the checks of the steps 6 to 9, and its rules keep that order: the version, the state, the no-op, then the rules on the new values. The write takes the proof of `Decide`, so `Decide` must check the version and the state, and the case must hold the other aggregate before `Decide` runs. Thus a missing other aggregate gives 404 before the 409 and the 422 of `Decide`, because the loader fails first.
8. **The no-op.** If the method has a no-op, it goes here. A request that changes nothing returns success, and the method returns before it changes a value or queues an event. Examples are a move of a visit to its own day, `AddUserPermission` for a permission that the user has, and `UpdateUserRoles` for the roles that the user has. `User.Update` and `Tenant.Update` have no no-op. They apply each field and run the rules on the new values.
9. **422 and 409, the rules on the new values.** The entity validation, a rule that reads other aggregates, and a check that needs the database, such as a unique name, run last. A rule that compares a value to the clock, such as a day that must not be in the past, is in this step, after the no-op. See [Validation](#validation).
10. **409, the save.** `SaveChangesAsync` gives 409 when another request saved the row after the load. A command that runs again gives 409 only after it loses each run. See [concurrency.md](concurrency.md#run-again).

The version comes before the state. A stale form must reload and show the new state. A 422 about a state that the user did not see tells the user nothing. The state comes before the no-op, so that a same-value request to a record in a final state gets the 422, not a success. The no-op comes before the rules on the new values. The record has the value already, so a rule that changed after the save of the value must not refuse a request that changes nothing.

A command with no version skips step 6. A query makes steps 1 to 5. A caller with no tenant fails each permission check, so it gets 403 in step 3. A query with no permission check reads through the tenant filter, so that caller gets 404 or an empty list. `GetUserByIdentifier` also gives 404 to a user with no user record and no tenant. That user sees no rows, so the 404 tells it nothing, and a new user learns from it to start a tenant. It also gives 404 to a user who reads their own identifier when it finds no row. The user knows that identifier, so the 404 tells them nothing about other users, and a delete that commits during the request gets the same answer as the next request.

The form that moves a visit shows the day and the status, so `Reschedule` applies a field of an edit form and takes the version:

<!-- code: tests/FullstackTemplate.UnitTests/Docs/CheckOrderExampleTests.cs -->
```csharp
public Visit Reschedule(VisitForReschedule forReschedule)
{
    GuardVersion(forReschedule.Version);
    GuardIfCancelled();
    if (forReschedule.Day == Day)
        return this;

    ValidationException.Must(forReschedule.Day >= forReschedule.Today, "day", "Pick today or a later day.");
    Day = forReschedule.Day;
    QueueDomainEvent(new VisitRescheduled(Id));

    return this;
}
```

`tests/FullstackTemplate.UnitTests/Docs/CheckOrderExampleTests.cs` has this example. Its tests fail when a step moves. `UserCheckOrderTests` checks the steps 2, 3, 4, 6, and 9 on the user endpoints. `AgentCheckOrderTests` checks step 3 on `AddAgentPermission` and on the first grant of `AddAgent`. `AddAgentCommandTests` checks that the 403 for a machine agent comes before the tenant lock and the tenant query of `AddAgent`. If a feature must use a different order, write the order and the reason in its spec, and add a test that proves the order.

<!-- example:start -->
The workshop commands are a real sample of the steps 4 to 9. `UpdateWorkshop`, `ScheduleWorkshop`, `CancelWorkshop`, and `CompleteWorkshop` load the workshop (step 4), then call `Workshop.GuardChangeBy` (step 5). `ScheduleWorkshop` then loads the venue for its case. `Workshop.Update` checks the version, the status, and the no-op, then runs the validation (steps 6 to 9). `WorkshopScheduling.Decide` checks the version, the status, and the no-op of a scheduled workshop, then the rules of the start. Its `StaleVersion` refusal takes its field and its message from `StaleVersionException`. `WorkshopCheckOrderTests` sends one request that breaks two steps and asserts the response of the first: [WorkshopCheckOrderTests.cs](../../tests/FullstackTemplate.FunctionalTests/Examples/Workshops/WorkshopCheckOrderTests.cs). `WorkshopSchedulingTests` checks the order of `Decide`: [WorkshopSchedulingTests.cs](../../tests/FullstackTemplate.UnitTests/Examples/Workshops/WorkshopSchedulingTests.cs).
<!-- example:end -->

## One rule set for two callers

Rule 6 puts a rule in the entity. That holds for a rule that reads only its own entity. When one rule set has two callers, use the decision shape. An example is a list of the free days and the command that books one day. When a rule reads facts from more than one aggregate, use the shape also. After the permission check, the list handler does one load and one decision for each candidate. The command handler does one load, one decision, and one save.

The shape has five parts:

1. **A case record.** It holds each fact that the rules read. One loader fills it, and both callers use that loader. A command loads its row and makes the row checks of step 5 of [The order of the checks](#the-order-of-the-checks) before the loader runs. The example below is a create, which has no row of its own, so its loader takes the ID of the room. The constructor of the case checks only that the facts belong together, for example that each booking is for the room.
2. **An ordered list of rules** in one static class. Each rule takes the case and returns a refusal, or null when the rule passes. `Decide` returns the first refusal. The order is part of the contract, because the SPA and the tests read the first error.
3. **A closed refusal type.** Each kind of refusal is a sealed record with the field and the message. The private constructor of the base record stops a plain derived record. C# keeps the copy constructor of a record protected, so a test checks that each kind is nested in the base record. The handler maps each kind to an exception. `Taken` gives a `ConflictException` (409), and `NotOffered` gives a `ValidationException` (422). The rules throw no exception. A kind can take its field and its message from the constants of the exception that the handler maps it to.
4. **A proof type** that only `Decide` makes. Its constructor is `internal`, and in the Server only `Decide` calls it. For a private constructor, put `Decide` in the proof type. The write method takes the proof, so the write cannot run without the check.
5. **Two callers, one decision.** The list calls `Decide` for each candidate and keeps the offered ones. The command calls `Decide` one time and throws the refusal.

<!-- code: tests/FullstackTemplate.UnitTests/Docs/DecisionShapeExampleTests.cs -->
```csharp
public sealed record Room(string Id, int DaysAhead);

public sealed class Booking
{
    private Booking(string roomId, DateOnly day) => (RoomId, Day) = (roomId, day);

    public string RoomId { get; }
    public DateOnly Day { get; }

    public static Booking Create(BookableDay day) => new(day.RoomId, day.Day);
}

public sealed record BookingCase
{
    public BookingCase(Room room, IReadOnlyCollection<Booking> bookings, DateOnly today)
    {
        if (bookings.Any(b => b.RoomId != room.Id))
            throw new ArgumentException("Give only the bookings of the room.", nameof(bookings));
        (Room, Bookings, Today) = (room, bookings, today);
    }

    public Room Room { get; }
    public IReadOnlyCollection<Booking> Bookings { get; }
    public DateOnly Today { get; }
}

public abstract record Refusal
{
    private Refusal(string field, string message) => (Field, Message) = (field, message);

    public string Field { get; }
    public string Message { get; }

    public sealed record NotOffered(string Field, string Message) : Refusal(Field, Message);
    public sealed record Taken(string Field, string Message) : Refusal(Field, Message);
}

public sealed class BookableDay
{
    internal BookableDay(string roomId, DateOnly day) => (RoomId, Day) = (roomId, day);

    public string RoomId { get; }
    public DateOnly Day { get; }
}

public abstract record Decision
{
    private Decision() { }

    public sealed record Offered(BookableDay Day) : Decision;
    public sealed record Refused(Refusal Refusal) : Decision;
}

public static class BookingRules
{
    private static readonly Func<BookingCase, DateOnly, Refusal?>[] Rules = [InWindow, Free];

    public static Decision Decide(BookingCase booking, DateOnly day)
        => Rules.Select(rule => rule(booking, day)).FirstOrDefault(r => r is not null) is { } refusal
            ? new Decision.Refused(refusal)
            : new Decision.Offered(new BookableDay(booking.Room.Id, day));

    private static Refusal.NotOffered? InWindow(BookingCase booking, DateOnly day)
        => day < booking.Today || day > booking.Today.AddDays(booking.Room.DaysAhead)
            ? new Refusal.NotOffered("day", $"Pick a day from today to {booking.Room.DaysAhead} days ahead.")
            : null;

    private static Refusal.Taken? Free(BookingCase booking, DateOnly day)
        => booking.Bookings.Any(b => b.Day == day)
            ? new Refusal.Taken("day", "Someone booked this day. Pick another day.")
            : null;
}

public static class BookingHandlers
{
    public static IReadOnlyList<DateOnly> FreeDays(BookingCase booking, IEnumerable<DateOnly> candidates)
        => candidates.Where(day => BookingRules.Decide(booking, day) is Decision.Offered).ToList();

    public static Booking Book(BookingCase booking, DateOnly day) => BookingRules.Decide(booking, day) switch
    {
        Decision.Offered offered => Booking.Create(offered.Day),
        Decision.Refused { Refusal: Refusal.Taken taken } => throw new ConflictException(taken.Field, taken.Message),
        Decision.Refused { Refusal: Refusal.NotOffered notOffered }
            => throw new ValidationException(notOffered.Field, notOffered.Message),
        _ => throw new UnreachableException(),
    };
}
```

`FreeDays` and `Book` are the bodies of the two handlers after the load. Each handler calls the same loader, for example an extension method `LoadBookingCaseAsync(roomId, cancellationToken)` on `AppDbContext`. The command handler then adds the booking and calls `SaveChangesAsync` one time. C# cannot see that `Decision` is closed, so the switch needs the `_` arm. A new kind of refusal gets its own arm, and until it has one, the command throws `UnreachableException`. Write the refusal kind as a span tag or a metric tag. See [feature-telemetry.md](feature-telemetry.md).

The case holds the facts at the time of the load. Two requests can pass `Free` at the same time and both save. Back a rule such as `Free` with a unique index or an exclusion constraint, so that the second save gives 409. See [backend.md](../backend.md#error-responses).

A rule that reads only its own entity stays a guard in the entity. See [domain-entities.md](domain-entities.md#guards). Do not add an `IRule` interface, a rule registry, or DI for the rules. One list in one file shows the order.

Each use of the shape has four tests. `tests/FullstackTemplate.UnitTests/Docs/DecisionShapeExampleTests.cs` has this example and its tests:

- A table-driven unit test for each rule. Each row gives the case, the kind of refusal, the field, and the message.
- An order test. A case that breaks each rule gets the refusal of the first rule. Make the case pass the rules one at a time, and the refusal of the next rule comes back.
- A test that ties the callers together. The command accepts each candidate that the list offers. In an app, make this an integration test, because it also tests the loader.
- A test that each kind of the refusal type and of the decision type is nested in its base record. C# cannot close a record hierarchy, so this test does it.

<!-- example:start -->
The workshop example uses the shape for a rule that reads two aggregates, the workshop and the time zone of its venue. It has one caller, the command that schedules a workshop. The rules and the proof type are in [WorkshopScheduling.cs](../../FullstackTemplate.Server/Examples/Workshops/WorkshopScheduling.cs), and the handler switches on the decision in [ScheduleWorkshop.cs](../../FullstackTemplate.Server/Examples/Workshops/Features/ScheduleWorkshop/ScheduleWorkshop.cs).
<!-- example:end -->

`TenantManagers` uses the shape for UM-4, a rule that reads the other users of the tenant. It has three callers, `UpdateUserRoles`, `RemoveUserPermission`, and `DeleteUser`. Each calls `KeepManagerAsync` of [ManagerCaseLoader.cs](../../FullstackTemplate.Server/Domain/Users/ManagerCaseLoader.cs), which loads the case, switches on the decision, and gives the `ManagerKept` proof that `User.UpdateRoles`, `User.RemovePermission`, and `User.Delete` take: [TenantManagers.cs](../../FullstackTemplate.Server/Domain/Users/TenantManagers.cs).

## List query

A list query projects to the DTO first. Then it applies the QueryKit filter and sort to the DTO. As a result, a caller can filter and sort only on the fields that the contract shows, and not on a field such as `LastModifiedOn`.

Each DTO field must translate to SQL. If a DTO field comes from a computed entity property, map it with an expression-bodied method. Then Mapperly puts the expression into the projection (see `UserMapper.MapFullName`).

`ApplyFilters` and `ApplySortOrder` wrap QueryKit. When the input is not valid, they throw a `QueryInputException` with the name of the parameter, which gives 400.

<!-- code: FullstackTemplate.Server/Domain/Users/Features/GetUserList/GetUserList.cs -->
```csharp
public static class GetUserList
{
    public sealed record Query(UserParametersDto Parameters) : IRequest<PagedList<UserDto>>;

    public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard)
        : IRequestHandler<Query, PagedList<UserDto>>
    {
        public async Task<PagedList<UserDto>> Handle(Query request, CancellationToken cancellationToken)
        {
            var caller = await permissionGuard.GetCallerAsync(cancellationToken);
            caller.Require(Permission.ReadUsers());

            var queryKitConfig = new CustomQueryKitConfiguration();

            // The filter and the sort run on the DTO, so a caller can query only the fields that the contract shows
            var query = dbContext.Users
                .TagWithOperationCallSite("users.list")
                .AsNoTracking()
                .ToUserDtoWithoutActionsQueryable();

            if (!string.IsNullOrWhiteSpace(request.Parameters.Filters))
                query = query.ApplyFilters(request.Parameters.Filters, queryKitConfig);

            // Paging needs a fixed order, or a row can show on two pages or on none
            query = string.IsNullOrWhiteSpace(request.Parameters.SortOrder)
                ? query.OrderBy(u => u.LastName).ThenBy(u => u.FirstName).ThenBy(u => u.Id)
                : query.ApplySortOrder(request.Parameters.SortOrder, queryKitConfig).ThenBy(u => u.Id);

            var users = await PagedList.CreateAsync(
                query,
                request.Parameters.PageNumber,
                request.Parameters.PageSize,
                cancellationToken);
            users.AddAllowedActions(caller);
            return users;
        }
    }
}
```

### Search text

A list has no `search` parameter. A caller finds text through `filters`, with the QueryKit operator `@=*` (contains, ignore case), for example `title @=* "text"`. EF Core escapes the pattern of the QueryKit contains, starts-with, and ends-with operators, so a filter for `50%` or `a_b` finds only the rows with that text. `ApplyFilters` refuses a filter that fails `PostgresText.CanStore`, with the `filters` parameter. See [Validation](#validation).

QueryKit has no escape in a quoted value. Text with a `"` goes in a raw string with one space of padding on each side, for example `title @=* """ say "hi" """`. The delimiter is one quote longer than the longest run of quotes in the text, and at least three quotes long. QueryKit removes the padding, so a quote at the start or the end of the text stays in the text. Give the MCP description of `filters` this rule, as the lists that `scripts/new-feature.cs` writes do. `QueryKitText.Quote` in the shared test helpers and `quoteText` in `frontend/src/lib/querykit-text.ts` write it.

<!-- example:start -->
The workshop list test finds titles with `%`, `_`, `\`, and quotes through a filter: [`WorkshopListQueryTests`](../../tests/FullstackTemplate.IntegrationTests/Examples/Workshops/WorkshopListQueryTests.cs).
<!-- example:end -->

A raw `EF.Functions.ILike` outside QueryKit, such as a name check that ignores case or a prefix match, uses `LikePattern`: `LikePattern.Exactly` for a name check, `LikePattern.StartingWith` for a prefix, and `LikePattern.Containing` for a contains, each with `LikePattern.EscapeCharacter` as the third argument. `LikePattern` escapes `%`, `_`, and `\`. A name check gives a clear error, but only a unique index on the name stops two requests that save the same name at one time.

`BannedSymbols.txt` bans the two-argument `ILike` and `Like` (RS0030). They send `ESCAPE ''`, so the backslash of an escaped pattern escapes nothing.

## Permission checks

A handler checks the permission of the caller with one call to `IPermissionGuard`. The call is the first check of `Handle`, so a reader of the handler sees the rule. There is no marker interface and no pipeline behavior for access.

<!-- code: FullstackTemplate.Server/Domain/Tenants/Features/DeleteTenant/DeleteTenant.cs -->
```csharp
public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard)
    : IRequestHandler<Command>
{
    private readonly ILogger _logger = Log.ForContext<Handler>();

    public async Task Handle(Command request, CancellationToken cancellationToken)
    {
        Activity.Current?.SetTag("app.tenant_id", request.Id);

        await permissionGuard.RequireAsync(Permission.ManageTenant(), cancellationToken);

        // ...
    }
}
```

`IPermissionGuard` has these methods:

| Method | Passes when |
|--------|-------------|
| `RequireAsync(permission, cancellationToken)` | The caller has the permission |

`GetCallerAsync(cancellationToken)` does not throw. It gives the `Caller`, with `Permissions`, a read-only set of each permission that the caller has, and `Has(permission)`. Use it in two cases:

- A rule needs the set, for example an entity method that lets only a caller with a given permission lower a critical defect. Give `caller.Permissions` to the entity method.
- The handler makes more than one check. Load the `Caller` once, then call `caller.Require(permission)` or `caller.Require(permissions)` for each check. `RequireAsync` does the same check, so there is no second rule.
- The user acts on their own record. Load the `Caller`, then call `caller.RequireSelfOr(userId, permission)`. It passes when the caller is the user with `userId`, or when the caller has the permission. `GetUser` does this.

If the check fails, the guard throws `ForbiddenAccessException`. HTTP returns 403 with problem details, gRPC returns `PermissionDenied`, and MCP returns a `permission_denied` tool error. A request with no valid token gets 401 before the handler runs. Declare the 403 on the endpoint with `.ProducesProblem(StatusCodes.Status403Forbidden)`.

Obey these rules:

1. Put the check before the first load. Then a caller without the permission gets 403 for each ID, and does not learn which IDs exist. `EntrypointBoundaryTests` fails when the body of `Handle` reads a `DbSet` before its first `Require` call. It does not see a load in a helper method that `Handle` calls first. A self check that needs the ID from the load, as in `GetUserByIdentifier`, checks the permission before the load unless the caller reads its own value, and calls `RequireSelfOr` after the load. A user who reads their own identifier gets 404 when the row is gone, because the user already knows the value. `EndpointAccessSweepTests` in the functional tests checks this rule for each HTTP endpoint, MCP tool, and gRPC method. It finds each one, so a new endpoint is in the sweep with no new test. A call with no user must get 401, or `Unauthenticated` on gRPC. An MCP tool gets no such call, because `/mcp` refuses it before a tool runs. A member with no permissions must get 403 for the ID of a real record of the tenant and for an unknown ID. If the endpoint has a route value `{id}` or `{identifier}`, a tool argument `id` or `identifier`, or a gRPC request field `id` or `identifier`, an admin with all permissions must also get 404 for the ID of a record of another tenant, the same as for an unknown ID. A last control call sends the admin with the IDs of records of the own tenant. It must not get 404, so that an ID of the wrong kind cannot pass. The sweep does not check a reference to a record in a request body, a query value, or another field, for example `tenantId`. Give such a reference its own cross-tenant test in the tests of the feature. If the sweep fails, its message names each endpoint, the caller, the expected status, and the actual status. If each member can use an endpoint with no permission, as with `GetTenant`, add the endpoint to `OpenToEachMember` in the sweep with the reason. If only a caller with no user record gets a success, as with `ClaimInvite`, give its entry `OnlyWithNoUser: true`. Each member call must then get the conflict code. If the endpoint must also take a call with no user, give its entry `Anonymous: true`. The call with no user must then get a success. If the endpoint names a record, that call sends an unknown ID, so it can also get 404. Thus the sweep does not prove an anonymous success for such an endpoint. Test it in the tests of the feature. Only the names `id` and `identifier` name a record in the sweep. If a route value such as `{slug}` names a record of a tenant, add the name to `RecordIds.NamesARecord` in the sweep, with a real value and an unknown value in `RecordIds`. Then the admin calls check it for the other tenant. A value that each caller can read with no user, such as the token of a public share link, does not need this. Give it the value of a real record. Then the call with no user must get a success. The Server has no fallback policy, so an endpoint with no `.RequireAuthorization()` takes anonymous calls, and the call with no user shows it.
2. Do not throw `ForbiddenAccessException` for a missing permission yourself, and do not read `User.UserRoles` for access. A user holds the permissions in `user_permissions`: the union of the permissions of each role, with the permissions that an override in `user_permission_overrides` adds and without the ones that it removes. `AddUserPermission` and `RemoveUserPermission` write an override, and the last one for a permission wins. A change of the roles keeps the overrides.
3. A caller can give or take away only the permissions that it has. When a command changes the permissions of a user, also require each permission that it gives or takes away. `AddUser` gives the permissions of the role. `AddUserPermission` and `RemoveUserPermission` give or take away one permission. `UpdateUserRoles` gives the permissions of each role that the user gets. It also requires each permission of the user, as `RemoveUserPermission` does. `DeleteUser` takes away each permission of the user. `RemoveUserPermission` also requires each permission of the user, so that a caller cannot take a permission away from a user who holds more than the caller.
4. A query checks a read permission when it reads data that needs one, for example the other users (`read_users`), the agents (`read_agents`), or the audit log (`read_audit_log`). A query whose rows each member can see, such as the tenant of the caller, has no check. In both cases, the tenant filter still limits the rows that the query reads. A command that returns the record of another user or of an agent also checks the read permission, because its response shows the same data as the query. For example, `RemoveUserPermission` requires `read_users`, and `AddAgentPermission` requires `read_agents`. `AddUser` and `AddAgent` need no read permission, because their response has only values from the request, the caller, and the new record.
5. Do not add a permission check to an adapter. The HTTP endpoint, the gRPC method, and the MCP tool send the same request, so the check in the handler applies to each of them. `EntrypointBoundaryTests` fails on it.

<!-- example:start -->
`AddVenue` checks `manage_workshops` first: [`AddVenue.Handler.Handle`](../../FullstackTemplate.Server/Examples/Venues/Features/AddVenue/AddVenue.cs).
<!-- example:end -->

For the permissions, the callers that pass, and how to add a permission, see [backend.md](../backend.md#permissions).
