# Concurrency

Two requests can change the same rows at the same time. Each command picks one of three tools for this race: a version, a run again, or a lock. Pick the tool before you write the handler.

| Tool | Use it when | A lost race gives |
|------|-------------|-------------------|
| A version | The user saw data and decided on it, for example in an edit form | 409 stale version. The caller loads the record again and repeats the change |
| A run again | The command sends no version, and the server decides it from the rows alone | Nothing. The command runs again on the new rows. After 20 lost runs, 409 concurrent change |
| A lock | The rule of the command reads rows that the command does not write | Nothing. The second request waits for the first |

A create of a new aggregate root writes no row that another request can change, so it needs no version and no run again. It needs a lock only when its rule reads other rows, such as a booking that checks its clinic. A unique value that two creates add at the same time gets a 409 from the unique index (see [Error responses](../backend.md#error-responses)). When the index has `ForStaleVersion`, the create gets the stale-version 409.

## Versions

Each entity has `Version`, the Postgres `xmin` of its row. `MapVersionToXmin` maps it for each entity, so a new entity needs no configuration for it. EF Core adds `WHERE xmin = @loaded` to each update. When another save changed the row after the load, the save throws a `StaleVersionException`. The reasons for this design are in [ADR 0008](../adr/0008-optimistic-concurrency-with-xmin.md).

- A save that adds, changes, or removes an owned child also updates the owner row. Thus the version of the root guards the whole aggregate. An owned child is the dependent of a `Cascade` foreign key (see [entity-configurations.md](entity-configurations.md)). Change a child only through its loaded owner. The save throws when the owner of a changed child is not tracked. A child that moves to another owner, or to no owner, also updates the row of the owner that it leaves, so load that owner too.
- The read DTO of a root shows `version`. A PUT body that replaces the fields of an edit form has a required `version`, and the entity method calls `GuardVersion` first (see [domain-entities.md](domain-entities.md#versions)).
- `Version` is an opaque number. Compare it only for equality. A list cannot filter or sort on `version`, and `ApplyFilters` and `ApplySortOrder` return 400 for it. They also return 400 for `allowedActions`, because the handler adds it after the page loads. Postgres has no order for `xid`, so a range or a sort fails. An equality filter works in Postgres, but a list has no use for it, so it also gives 400.

Do not catch a `StaleVersionException` of a command that sends a version, and do not send the command again with the new version. The caller did not see the change of the other request, so a retry overwrites it.

A unique index can also tell that another user changed the record, for example an index that permits one current revision for each document. Give such an index `ForStaleVersion` (see [entity-configurations.md](entity-configurations.md#unique-indexes)). When the index stops a save, `AppDbContext` throws a `StaleVersionException`. The caller gets the same 409 as for an old version, with the same `type`, `title`, `detail`, and `errors`. Thus the SPA handles the two in the same way. A command with `IRunsAgainWhenRaced` runs again after such a save, the same as after a failed `xmin` check.

<!-- example:start -->
`UpdateWorkshop` and `ScheduleWorkshop` send a version. `Workshop.Update` checks it with `GuardVersion` ([Workshop.cs](../../FullstackTemplate.Server/Examples/Workshops/Workshop.cs)), and `WorkshopScheduling.Decide` checks it before its other rules ([WorkshopScheduling.cs](../../FullstackTemplate.Server/Examples/Workshops/WorkshopScheduling.cs)).
<!-- example:end -->

## Run again

A command for one intent, such as a new permission, a role change, or a delete, sends no version. The `xmin` check of the owner row still stops its race between the load and the save. But the caller decided nothing on the old rows, so a 409 that says "Reload it" does not help the caller. Mark the command with `IRunsAgainWhenRaced` instead:

<!-- code: FullstackTemplate.Server/Domain/Users/Features/AddUserPermission/AddUserPermission.cs -->
```csharp
public sealed record Command(string Id, [property: RequiredField] string Permission) : IRequest<UserDto>, IRunsAgainWhenRaced;
```

`RaceRetryBehavior` catches the `StaleVersionException` of a marked command. It calls `AppDbContext.DiscardLostRace`, which clears the tracked entities and the recorded audit actions. Then it waits for a short random time and runs the handler again in the same DI scope. The lost save rolled back, so the database has none of its changes. The caller, the validation, and the request span stay those of the first run. Each lost run that runs again adds a `race.lost` event with `app.race.run` to the request span. After 20 lost runs, the behavior adds a `race.exhausted` event with `app.race.run` and throws a `ConcurrentChangeException`.

Obey these rules for a marked command. Tests enforce rules 1, 2, and 4.

1. The request has no `Version`, also in a DTO in it. With a version, a lost race is a stale version on each run. The behavior then runs the command 20 times, and the caller gets a concurrent change, not the stale version that it must get. `RunAgainRequestTests` fails on such a request.
2. Send the command only from an entrypoint (HTTP, gRPC, or MCP), not from a handler or a domain event handler. `DiscardLostRace` clears each tracked change of the DI scope, also the changes of the handler that sent the command. `EntrypointBoundaryTests` fails when core code creates or copies a marked command.
3. Do the work that leaves the process, such as a log of the change, a metric, or a call to another service, after the save. The handler runs again from the start, so the work before the save runs one time for each run.
4. The handler saves one time. A second run after a lost second save would apply the first save again. `EntrypointBoundaryTests` counts the save calls in the code of the handler. It does not see a save in a loop or in a service that the handler calls.
5. The handler gives the same end state when it runs again after its own commit, such as an add of a permission that is already there. In the window of [Lost reply of a commit](#lost-reply-of-a-commit), a save that committed can fail its `xmin` check, and the command runs again. A delete then gets 404 for a delete that worked. Do not mark a command that adds to a value, such as an increment.

The tests do not see these breaks of the rules. Check them in the review:

- A version that is not a `uint` and is not named `Version`, such as a `RowVersion` string. `RunAgainRequestTests` looks for the name `Version` and for a `uint` named `*Version`.
- A background job in the shared plumbing or the composition root that sends a marked command. `EntrypointBoundaryTests` reads only the core types. `DiscardLostRace` then clears the tracked changes of the job.

Each marked command has a race test (see [Race tests](../backend.md#race-tests)). The test pauses the command after its load, commits a rival write to the same aggregate, and checks that both changes saved.

<!-- example:start -->
`CancelWorkshop` and `CompleteWorkshop` run again when raced: [CancelWorkshop.cs](../../FullstackTemplate.Server/Examples/Workshops/Features/CancelWorkshop/CancelWorkshop.cs). A move to the status that the workshop has returns it with no change, so a run after its own commit gives the same end state: [Workshop.cs](../../FullstackTemplate.Server/Examples/Workshops/Workshop.cs). `ScheduleWorkshop` sends a version, so it does not run again, and a rival save gives it the stale-version 409. The race tests are in [WorkshopCommandTests.cs](../../tests/FullstackTemplate.IntegrationTests/Examples/Workshops/WorkshopCommandTests.cs).
<!-- example:end -->

## Lock

A version guards the rows that a command writes. A rule over a set of rows can break with no conflict on any one row. For example, "two open bookings of a room do not overlap", or "a clinic with an open appointment cannot be deactivated". A booking reads the clinic and writes an appointment. A deactivation counts the open appointments and writes the clinic. Each reads the rows that the other writes, so no version catches the race, and a run again does not help.

`RootLock` in `Databases/` is a Postgres session advisory lock on one aggregate root. The template has two rules of this kind. The first rule: `DeleteTenant` deletes each row that the tenant owns, and `AddAgent` and `AddUser` add an agent or a user to the tenant. The add of each new tenant-owned aggregate root takes the shared lock in the same way. `TenantLockTests` fails when a type adds a tenant-owned root, or saves after such an add, outside the work of `RunSharedAsync`. A child add changes the version of its owner instead, and the delete loads each owner before its children. Without the lock, an agent or a user that is saved during `DeleteTenant` stays live in the deleted tenant. A live user in a deleted tenant keeps its identifier, so that person cannot sign up again. Each one runs its reads, its checks, and its save in the work of the lock:

<!-- code: FullstackTemplate.Server/Domain/Agents/Features/AddAgent/AddAgent.cs -->
```csharp
var added = await RootLock.Tenant.RunSharedAsync(dbContext, tenantId, async ct =>
{
    // ...
    var agent = Agent.Create(request.Dto.ToAgentForCreation(tenantId), caller);
    // ...
    await dbContext.Agents.AddAsync(agent, ct);
    await dbContext.SaveChangesAsync(ct);
    return agent;
}, cancellationToken);
```

For a new rule, add a field such as `RootLock.Clinic` with a new number and the area name, and obey these rules:

1. Take the shared lock (`RunSharedAsync`) in each write that can add to the set, such as a booking or an agent add. Take the exclusive lock (`RunExclusiveAsync`) in each write that needs the set to stay as it read it, such as a deactivation or a tenant delete. Bookings then do not wait on each other, and a deactivation waits for the bookings that started before it.
2. Do the first read of the rule in the work, and save in the work. The lock is free after the work. Check the root again in the work, also when the handler checked it before. For example, `AddAgent` checks that the tenant exists in the work, also for the tenant of the caller.
3. Do not change an entity or record an action before the work. `RootLock` throws if the context has changes. A run again after a transient failure clears the tracker, so it would save without them.
4. Do the work that leaves the process after the work, such as a log or a metric. The work can run more than one time.
5. Send a command that takes a lock only from an entrypoint (HTTP, gRPC, or MCP). A run again after a transient failure detaches each tracked entity of the DI scope, also the entities of a handler that sent the command. `EntrypointBoundaryTests` fails when core code creates such a command.
6. Take one `RootLock` in a command. A command that holds one lock and waits for a second lock can deadlock with a command that takes the two locks in the other order. `EntrypointBoundaryTests` fails on a second `RootLock` call in the code of the handler.
7. Write a race test that waits with `PauseAtQuery.WaitUntilBlockedAsync` until the rival waits on the lock. See `TenantDeleteRaceTests.cs`. `RaceTestTests` fails when no test with `PauseAtQuery` names a feature that takes the exclusive lock.

`RootLock` does these steps for you:

- The lock has two keys: the number of the kind of the root, and the first 4 bytes of the SHA-256 hash of the ID of the root. The one-key locks of the EF migrations then do not share a key with it. The hash is in .NET, so an ID that Postgres text cannot hold, such as an ID with a NUL, still gets a lock.
- A session lock ends when its connection drops. So the lock, the work, and the unlock run in one call of `Database.CreateExecutionStrategy().ExecuteAsync`, on one open connection. A transient failure then runs the whole work again on a new connection, not only the save. Each run again adds a `lock.run_again` event with `app.lock.run` to the request span. The request span also has the `app.lock.mode` tag, `shared` or `exclusive`.
- If the unlock fails, it ends the session with `pg_terminate_backend(pg_backend_pid())` and writes a warning log. The pool frees the session locks of a connection only when the next request uses the connection, so the lock would stay on the idle connection until then.
- The SQL spans of the lock are named for the root, such as `SQL: tenants.lock_exclusive`. The duration of that span is the wait for the lock.
- EF runs a strategy inside a strategy one time, with no retry and no check. So a save in the work looks for its audit entries itself after a transient failure (see [Lost reply of a commit](#lost-reply-of-a-commit)). If they are there, the save returns success, and the work continues. Thus a delete does not get 404, and an add does not get 409, for a save that worked. If they are not there, the whole work runs again.

The second rule is UM-4 of [user-invites.md](../specs/user-invites.md): a tenant keeps at least one user who can manage it, that is, a user who holds every permission. `UpdateUserRoles`, `RemoveUserPermission`, and `DeleteUser` read the managers of the tenant and write one user. Two managers who change each other at the same time each read the other as a manager, and each save passes its version check. So each of these commands takes the exclusive `RootLock.Tenant` of the tenant of the user, and runs the load of the user and `KeepManagerAsync` (the load of the managers and `TenantManagers.Decide`) in the work. A permission add takes no lock and can only make a manager. When it lands between the load of the user and the load of the managers, the two do not agree, so `KeepManagerAsync` throws `StaleVersionException` and the command runs again. `LastManagerTests` has the race tests.

A command that is marked `IRunsAgainWhenRaced` can take a lock. A lost race throws out of the work, the lock is freed, and the command runs again and takes the lock again. `DeleteTenant` does this.

`InitiateUserAndTenant` takes no lock. It adds a new tenant, so no delete of that tenant can run at the same time.

`DeleteTenant` queues `UserDeleted` for each user, so a handler in another domain can change its link to the user. A feature that adds a link to a user takes the shared `RootLock.Tenant` of the tenant of that user, not a lock of its own. `DeleteTenant` and `DeleteUser` take the exclusive lock of the same tenant. Thus each command holds one lock, as rule 6 says. See rule 11 of [domain-events.md](domain-events.md#rules).

These options do not fit:

- **A `SERIALIZABLE` transaction around the checks and the save.** One save is one transaction ([ADR 0010](../adr/0010-domain-events-in-the-save-transaction.md)), and `AppDbContext` refuses a save inside a transaction that the handler opens.
- **`SELECT ... FOR SHARE` on the root row.** A row lock ends with its transaction, so it needs the same transaction around the checks and the save.
- **A write to the shared root row in each write that adds to the set, so that its version catches the race.** Each booking of a clinic then conflicts with each other booking of that clinic, and the caller gets a 409 for a booking that had no problem.

## Lost reply of a commit

After a lost acknowledgment of a commit, the execution strategy of EF sends the save again. Before it does, the save looks for its audit entries. If they are there, the save committed, so it returns success and sets the `Version` of each saved entity. Thus the save does not run two times, and the caller does not get a 409 for a save that worked. A save that writes no audit entry, such as a save of only a `[NotAudited]` table, has nothing to look for, and it can still get a 409. A save in the work of a `RootLock` also looks (see [Lock](#lock)). See [ADR 0010](../adr/0010-domain-events-in-the-save-transaction.md).
