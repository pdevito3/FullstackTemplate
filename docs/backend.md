# Backend

`FullstackTemplate.Server` is the backend API. It uses .NET 10, CQRS with MediatR, and EF Core on PostgreSQL. The rules for each pattern are in `docs/backend/`.

## Domain structure

Each domain entity has this folder structure:

```
FullstackTemplate.Server/Domain/
└── [EntityName]s/
    ├── [EntityName].cs              # Domain entity
    ├── Dtos/                        # DTOs (read/write)
    ├── Features/
    │   └── [FeatureName]/           # One folder for each feature
    │       ├── [FeatureName].cs     # The CQRS command or query, and its handler
    │       ├── [FeatureName].Http.cs  # The HTTP endpoint, if the feature has one
    │       ├── [FeatureName].Grpc.cs  # The gRPC method, if the feature has one
    │       └── [FeatureName].Mcp.cs   # The MCP tool, if the feature has one
    ├── Grpc/v1/                     # The gRPC contract and service root, if the domain has gRPC
    ├── Mappings/                    # Mapperly mappers
    ├── Models/                      # Internal models
    └── DomainEvents/                # Domain events
```

Each entrypoint file is optional. A feature has only the entrypoints that its callers need. The shared plumbing of the entrypoints is in `Resources/Entrypoints/`. See [endpoints.md](backend/endpoints.md).

Keep each C# file at 1000 lines or less. This rule covers all C# files in the solution, not only the feature files. Split a larger file by part, as a feature puts its handler and each entrypoint in their own files. This rule does not apply to generated files, such as the EF migrations and the model snapshot.

## Main concepts

- **Rich domain entities** have private setters, factory methods, and their own business logic.
- **CQRS with MediatR**: commands do the writes, and queries do the reads.
- **Vertical slices**: each feature is one folder. Its core file has the request and the handler. Its adapter files expose the feature over HTTP, gRPC, and MCP.
- **Mapperly** generates the DTO mapping code at compile time.
- **QueryKit** does the filters and sorts for list endpoints. They run on the DTO projection, so a caller can query only the fields that the contract shows. `CustomQueryKitConfiguration` limits the length and the nesting depth of a filter, and the number of fields of a sort.
- **Value objects** (`EmailAddress`, `UserRole`, and more) use SmartEnum when they have fixed options.
- **Domain events** queue in the entity. `SaveChangesAsync` runs their handlers in the save transaction. See [domain-events.md](backend/domain-events.md).
- **Audit log**: each save writes an audit entry for each data change and each recorded action, in the save transaction. See [audit-log.md](backend/audit-log.md).
- **Background jobs**: a handler queues a job with `QueueJob`, and the job commits with the save. BackWave runs it after the commit, at least one time, as the tenant of the job. See [background-jobs.md](backend/background-jobs.md).
- **Attachments**: an entity keeps each file as a `StoredFile` in object storage, and declares the types and the size that it takes in its `UploadRules`. See [attachments.md](backend/attachments.md).
- **Prefixed string IDs**: each entity has a `public const string IdPrefix`, for example `usr`. `EntityId.New` makes IDs like `usr_0199f0c1a2b37c4d8e9f0a1b2c3d4e5f` (the prefix and a UUIDv7). The build gives an error when an entity has no prefix, an invalid prefix, or a prefix that another entity uses. It also gives an error when a constructor does not call `base(IdPrefix)` with the prefix of its own type, or when an entity derives from another entity. A UUIDv7 ID shows the creation time to the millisecond, so the creation time of a record is not secret.

## Add a new feature

For a new entity that a tenant owns, run `scripts/new-feature.cs`. It writes the entity, its configuration and migration, the DTOs, the add, get, list, update, and delete features, the entrypoints, the permission, and the tests. Then write the domain rules. The `backend-feature` skill gives the command and the steps after it. The `new-feature` job of CI runs the script for two samples, then builds and tests the result, so a change to a rule that breaks the output of the script fails CI.

For another change, do these steps in sequence. Each step has a doc in `docs/backend/`.

1. Create the domain entity ([domain-entities.md](backend/domain-entities.md)).
2. Add the entity configuration, then add a migration ([entity-configurations.md](backend/entity-configurations.md)).
3. Create the DTOs and the Mapperly mapper ([dtos-and-mappings.md](backend/dtos-and-mappings.md)).
4. Add the commands and queries ([features-and-cqrs.md](backend/features-and-cqrs.md)). Give each command a permission check. Also give a permission check to each query that reads data that needs a permission. If no permission fits, add one (see [Permissions](#permissions)).
5. Add the endpoint, and the gRPC method and the MCP tool if the feature needs them ([endpoints.md](backend/endpoints.md)).
6. Add the domain events and their handlers ([domain-events.md](backend/domain-events.md)), and the jobs for the work after the commit ([background-jobs.md](backend/background-jobs.md)).
7. Add the telemetry that production support needs: query tags, id tags on the feature span, logs, and metrics ([feature-telemetry.md](backend/feature-telemetry.md)).
8. Regenerate the API contract with the `api-contract` skill (see [OpenAPI document](#openapi-document)).

## OpenAPI document

`Microsoft.AspNetCore.OpenApi` makes the OpenAPI document. Swagger UI shows it at `/swagger`. The Server maps `/swagger` and `/openapi/v1.json` only in Development. A Debug build also writes the document to `openapi/FullstackTemplate.Server.json`. Other configurations do not write it, because the Server csproj sets `OpenApiGenerateDocuments` to false for them. The frontend generates its API contract from this file (see [frontend.md](frontend.md#api-contract)).

The build starts the host without an auth provider or a database. `Resources/Entrypoints/Http/OpenApi/OpenApiBuildTime.cs` gives the host placeholder auth values for this run. This run does no OIDC discovery, so the committed file has no OAuth2 security scheme, but the runtime document at `/openapi/v1.json` has it. If startup code needs an external system, skip it when `OpenApiBuildTime.IsActive` is true.

The document transformers in `Resources/Entrypoints/Http/OpenApi/` set these rules:

- Each endpoint must have a name (`.WithName`). If an endpoint has no name, the Debug build fails.
- A property that is not nullable is required. A nullable property is optional, also when it refers to another DTO, such as `AddressDto? ShipTo`.
- A `PagedList<T>` response documents the `X-Pagination` header with the `PaginationMetadata` schema. `PaginationHeaderFilter` sets this header on each `PagedList<T>` result. It is an endpoint filter on the versioned group, so each endpoint that `EndpointDiscovery` maps has it.
- An endpoint that returns a `PagedList<T>` must have a name that ends in `List`. Other endpoints must not have a name that ends in `List`. If not, the Debug build fails. The frontend list clients use this name to return the full response.
- An endpoint that requires authentication documents a 401 with no body. An endpoint with `[AllowAnonymous]` or no authorization metadata gets no 401. The endpoints have no authorization policies, so the transformer cannot know which endpoints return 403. A 403 comes from the handler (see [Permissions](#permissions)). Declare a 403 with `.ProducesProblem(StatusCodes.Status403Forbidden)` on each endpoint whose handler can throw `ForbiddenAccessException`.
- Requests and success responses use only `application/json`. Error responses with a `ProblemDetails` body use only `application/problem+json`, as the Server sends them. The document types numbers only as numbers. The Server still accepts the lenient forms (`text/json` and `application/*+json` request bodies, and numbers in JSON strings), but the contract states only the canonical form.
- A DTO property with `[NamesOf<T>]` lists the names of `T` as an enum. For a list of names, the items have the enum. For any other schema, such as a nullable string, the Debug build fails. The Server still reads a name in any case, for example `admin` for `Admin`, but the contract states only the exact name.
- A request DTO property with `[SchemaMaxLength]`, `[SchemaMinimum]`, or `[SchemaMaximum]` gets the value of the named domain constant as its `maxLength`, `minimum`, or `maximum`. The attribute names a `const` or a `static readonly` field, for example `[SchemaMaxLength(typeof(User), nameof(User.FirstNameMaxLength))]`. A max length on a schema that is not a string, or a minimum or a maximum on a schema that is not a number, fails the Debug build. It is not a request rule. Do not use `[Range]` or `[MaxLength]` for a domain limit, because `RequestValidationBehavior` runs them and gives a 400 before the domain rule gives its 422.

## Service registration

`builder.Services.AddApplicationServices()` registers services automatically. The default lifetime is scoped. A marker interface changes the lifetime.

```csharp
// Scoped (no marker)
public interface IMyService { }
public class MyService : IMyService { }

// Singleton
public class MySingletonService : IMySingletonService, ISingletonService { }

// Transient
public class MyTransientService : IMyTransientService, ITransientService { }
```

## API versioning

The code is in `Resources/Entrypoints/Http/ApiVersioningExtension.cs`. The URL has the version segment `/api/v{version}/...`. `EndpointDiscovery` maps each `IEndpoint` on the group `api/v{version:apiVersion}`, and each endpoint declares its version:

```csharp
versionedGroup
    .MapGet("/customers/{id}", Handle)
    .WithName("GetCustomer")
    .MapToApiVersion(ApiVersions.V1);
```

Each endpoint serves only the versions that it declares. A request for a different version, such as `/api/v2/tenants`, gets 404. `SupportedVersions` in `ApiVersioningExtension.cs` is the list of all versions. Each version in this list gets its own OpenAPI document (`/openapi/v1.json`, `/openapi/v2.json`) and its own Swagger UI entry. A document contains only the operations of its version.

To add version 2:

1. Add `V2 = new(2, 0)` to `ApiVersions` in `Resources/Entrypoints/Http/ApiVersions.cs`, and add `ApiVersions.V2` to `SupportedVersions`.
2. Add a v2 endpoint class with `.MapToApiVersion(ApiVersions.V2)` in the feature folder. Keep the v1 endpoint for the clients that use v1. An endpoint that does not change can serve both versions with two `MapToApiVersion` calls.
3. Build the Server. The Debug build writes the v2 document to `openapi/FullstackTemplate.Server_v2.json`.
4. Run `pnpm generate:api`. `frontend/kubb.config.ts` reads each document in `openapi/`, and writes the v2 contract to `src/api/generated-v2`. `frontend/src/lib/api-client.ts` connects the client of each generated folder to `apiClient`.

To remove a version, remove it from `SupportedVersions`. Then delete its document in `openapi/` and its `src/api/generated-vN` folder. The build does not delete a document. If you keep the document, the `api-contract` job of the `CI` workflow fails.

## Error responses

All error responses use RFC 7807 problem details. The text of each message follows [messages.md](messages.md). `Exceptions/DomainError.cs` classifies the domain exceptions, and `Resources/Entrypoints/DomainProblemDetails.cs` maps them to HTTP. gRPC and MCP map the same classes (see [endpoints.md](backend/endpoints.md)):

| Exception | Status |
|-----------|--------|
| `ValidationException`, `FluentValidation.ValidationException` | 422. `detail` has the message. `errors` has the messages for each named property |
| `NotFoundException` | 404 |
| `ForbiddenAccessException` | 403. `detail` has the message |
| `GoneException`, for a record that exists but can no longer be used, such as an invite that expired or that someone claimed | 410. `detail` has the message |
| `ConflictException` from a duplicate check in a handler, and `ConstraintConflictException`, which `AppDbContext` throws when a unique index (Postgres `23505`) or an exclusion constraint (`23P01`) stops a save | 409 with the default `type`. `title` is "The request conflicts with a record that exists." `detail` has the message, and `errors` has it under the named field. A `ConstraintConflictException` has the field and the message of its constraint. It does not show the constraint or the values |
| `StaleVersionException`, which `GuardVersion` throws for an old version in the request, and `AppDbContext` throws when another save changed the row after the load, or when a unique index with `ForStaleVersion` stops a save | 409 with `type` `urn:fullstacktemplate:problem:stale-version`. `title` is "The record changed after you loaded it." `detail` has the message, and `errors` has it under `version` |
| `ConcurrentChangeException`, which `RaceRetryBehavior` throws when a command with no version lost the race on each run | 409 with `type` `urn:fullstacktemplate:problem:concurrent-change`. `title` is "Other users changed the record at the same time." `detail` has the message, and `errors` is empty |
| `RequestValidationException`, from a DataAnnotations rule in `RequestValidationBehavior` | 400. `errors` has the messages for each camelCase field |
| `QueryInputException`, for a query value that the Server cannot apply: a `filters` or `sortOrder` value that QueryKit cannot apply, a value with a character that Postgres cannot take, or a malformed `cursor` | 400. `errors` has the message under the name of the parameter. For a `filters` or `sortOrder` value, `QueryKitInputExtensions` writes a message that tells the caller what to change: the character where the parse failed, the field that the list does not have with the fields that it has, the field that a value does not fit, the limit that the filter or the sort broke, the sounds-like operators that the list cannot run, the in operators with one value in place of a list, or a comparison with null that only `==` and `!=` can make. `QueryKitInputExtensions` refuses two forms of null that QueryKit parses and the query cannot run: a case-insensitive operator with null, such as `==* null`, and `== null` or `!= null` on a field that holds a list. A filter or a sort uses only the fields of the list. QueryKit reads a member of a field too, such as `startsAt.ticks`, and EF cannot translate most of them, so `QueryKitInputExtensions` refuses a part of a field. The message never holds the value of a comparison. The feature slice span gets the type of the exception, with the place of a parse fault or the limit that the filter broke. The span does not get the text of the filter or a field name, because a caller can type any text as a field name |
| Any other exception | 500 |

If a request value does not bind, or a DataAnnotations rule fails, the Server returns 400 with a `ValidationProblemDetails` body. This body has the `errors` field, keyed by the camelCase name of each field. Declare `.ProducesValidationProblem()` on each endpoint that can return 400, so that the OpenAPI document states this shape. This includes each list endpoint, because of the QueryKit row in the table.

A 422 comes from a domain rule or a FluentValidation rule. Its body also has the `ValidationProblemDetails` shape. Declare `.ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)` on each write endpoint (POST, PUT, PATCH, and DELETE). Also declare it when the endpoint has no request body, because a domain rule can fail in any write.

A 409 comes from a duplicate unique value, an overlap that an exclusion constraint stops, or a record that changed after the caller loaded it. Its body also has the `ValidationProblemDetails` shape. The `type` tells the cases apart. The type `urn:fullstacktemplate:problem:stale-version` (`DomainProblemDetails.StaleVersionType`) means that the caller must load the record again and repeat the change. The type `urn:fullstacktemplate:problem:concurrent-change` (`DomainProblemDetails.ConcurrentChangeType`) means that the caller can send the same request again. Any other type means that the caller must change the value of the field in `errors`.

Each entrypoint shows the three kinds of 409, and the 410, differently:

| Kind | HTTP | gRPC | MCP `code` |
|------|------|------|------------|
| Conflict with a record that exists | 409 with the default `type` | `AlreadyExists` | `already_exists` |
| Stale version | 409 with the stale version `type` | `Aborted` | `aborted` |
| Concurrent change | 409 with the concurrent change `type` | `Aborted` | `aborted` |
| Record that can no longer be used | 410 | `FailedPrecondition` | `failed_precondition` |

Declare `.ProducesValidationProblem(StatusCodes.Status409Conflict)` on each write endpoint that changes an existing record, because each one can lose a race with another save. Also declare it on each write endpoint that can add or change a unique value.

In a list handler, call `ApplyFilters` and `ApplySortOrder` from `Resources/QueryKitInputExtensions.cs`, not the QueryKit methods. They throw a `QueryInputException` with the name of the parameter. If an operator does not fit the type of a property, QueryKit fails with a .NET exception. Then the response gets a fixed message, and the trace gets the exception.

Do not catch these exceptions in an endpoint. Throw them from the entity or the handler.

Before you add a row with a unique value, check for the value in the handler and throw a `ConflictException` on the property. The check gives a clear message. The check must count the same rows as the unique index. If the index has a filter, such as `is_deleted = false`, keep the same filter in the check. Two requests can pass the check at the same time, so the unique index stops the second save, and the mapping above gives 409. Give each new unique index its request field and its message with `ForRequestField` in its entity configuration. An index that stops a save only when another user changed the record gets `ForStaleVersion` instead. Give an exclusion constraint, or an index that only a migration adds, its request field and its message in the `NotInModel` dictionary of `ConstraintErrors` (see [entity-configurations.md](backend/entity-configurations.md#unique-indexes)). For a stale-version index that only a migration adds, use `new ConstraintError.StaleVersion()` in place of the request field and the message. Put the message in a constant on the entity, for example `Tenant.NameInUseMessage`, and use the same constant in the check. Then the loser of the race gets the same message as a request that the check stops. A test fails if a constraint has no entry. EF Core 10 cannot index a column of a value object, so add such an index in a migration (see [entity-configurations.md](backend/entity-configurations.md#index-a-column-of-a-value-object)).

## Permissions

A command, or a query that reads data that needs a permission, checks a permission in its handler with `IPermissionGuard` (see [features-and-cqrs.md](backend/features-and-cqrs.md#permission-checks)). A permission is a value of `Permission` in `Domain/Users/Permission.cs`. A user has a permission when they have a `UserPermission` row for it.

| Permission | Handlers that require it |
|------------|--------------------------|
| `manage_users` | `AddUser`, `UpdateUser` for another user, `DeleteUser` |
| `manage_user_access` | `UpdateUserRoles`, `AddUserPermission`, `RemoveUserPermission` |
| `manage_tenant` | `UpdateTenant`, `DeleteTenant` |
| `manage_agents` | `AddAgent`, `DeleteAgent`, `AddAgentPermission`, `RemoveAgentPermission` |
| `read_audit_log` | `GetAuditEntryPage` |
| `read_audit_log_sensitive` | None. `GetAuditEntryPage` shows the sensitive values of the audit log only to a caller with it. |
| `read_users` | `GetUserList`, `GetUser` for another user, `GetUserByIdentifier` for another user or for another identifier that no user has. `UpdateUser`, `UpdateUserRoles`, `AddUserPermission`, and `RemoveUserPermission` for another user, because they return the user. |
| `read_agents` | `GetAgentList`, `GetAgent`. `AddAgentPermission` and `RemoveAgentPermission`, because they return the agent. |

<!-- example:start -->
The example permission `manage_workshops` is required by `AddVenue`, `AddWorkshop`, `UpdateWorkshop`, `ScheduleWorkshop`, `CancelWorkshop`, and `CompleteWorkshop`. Its migration gives it to the admins that exist: [20261029095936_AddWorkshopsExample.cs](../FullstackTemplate.Server/Databases/Migrations/Examples/20261029095936_AddWorkshopsExample.cs). After the load, the last four commands also check the row: the caller must be the organizer of the workshop, the member who added it, or have `manage_tenant`. A delegated agent is not a member, so it is never the organizer. It changes a workshop only with `manage_tenant`. Thus the example adds no second permission.
<!-- example:end -->

A user has any number of roles. A role is a chunk of permissions: `UserRole.GetPermissions` gives each permission to `Admin` and no permission to `User`. `AddUserPermission` and `RemoveUserPermission` write an override, a permission that the user holds or does not hold whatever their roles, and the last one for a permission wins. The user holds the union of the permissions of their roles, with the permissions that an override adds and without the ones that it removes. `User` computes this set on each change of the roles or the overrides and writes it as the rows of `user_permissions`, and the rows decide. A change of the roles keeps the overrides. The guard does not read the roles.

A caller can give or take away a permission only if they have it. Thus a user with only `manage_users` cannot add or delete an `Admin`, and a user with only `manage_user_access` cannot give or take away `manage_tenant` or change the role of an `Admin`. As a result, a user with only some of the permissions cannot take access away from an admin. `manage_tenant` gives both the rename and the delete of the tenant, so give it only to a user who can delete the tenant.

### The callers that pass

| Caller | Result of a permission check |
|--------|------------------------------|
| A user with a user record | Passes if the user has the permission |
| The user that the command is about, for `Caller.RequireSelfOr` or the `unlessOwnRecord` permissions of `UserAction` | Passes. `UserAction.Update` needs `manage_users` and `read_users` only for another user, so that a user can update their own record. `UpdateRoles`, `AddPermission`, and `RemovePermission` need `read_users` only for another user. The update DTO has no role, so a user cannot give themselves access. `GetUser` and `GetUserByIdentifier` use the same exception, so that a user can read their own record. |
| A delegated agent | Passes if both its user and its grant have the permission. It does not get the exception of `Caller.RequireSelfOr`. |
| A machine agent | Passes if its grant has the permission |
| A client in `Tenancy:ManageAllTenantsClientIds`, or system work in a system scope | Passes for each permission. The tenant filter still applies. |
| A client in `Tenancy:ReadAllTenantsClientIds` | 403 |
| An unknown client: a client that is not first-party, on no list, and with no agent for the token | 403 |
| A user of a first-party client with no user record, or an anonymous principal | 403. `GetUserByIdentifier` gives a user with no user record and no tenant 404 when it finds no user, because that user sees no rows. It also gives 404 to a user who reads their own identifier when it finds no user, also when a delete commits during the request. Thus a new or a removed user knows to start a tenant. |

[Agents](authentication.md#agents) tells how the server identifies an agent and how a tenant registers it.

`AddTenant` and `InitiateUserAndTenant` act outside one tenant. They do not check a permission. They check in the handler that the caller can manage all tenants (see [multi-tenancy.md](multi-tenancy.md#row-scope-and-capability)). Do not make this capability a permission, because an admin could then give it to themselves.

### Where the permissions come from

The guard reads the user and their permission rows from the database in each handler that checks. It does not cache them and does not read them from the token. As a result, a removed permission or a deleted user is denied on the next request on each server instance. The cost is one indexed query in each handler that checks. The reasons are in [ADR 0009](adr/0009-permission-checks-in-the-handler.md).

### Add a permission

`scripts/new-feature.cs` does steps 1, 2, 6, and 7 for the permission of a new entity. For another permission:

1. Add a constant to `Permission.Names` in `Permission.cs`, a value of `PermissionEnum` with that constant as its name, and a static method that returns it, for example `Permission.ManageOrders()`. Use a snake case name, for example `manage_orders`.
2. Add an EF Core migration that gives the permission to the admins and the tenant managers that exist (see [Migrations](#migrations)). Call `migrationBuilder.GrantPermissionToManagers("manage_orders")` in `Up`. A tenant manager holds every permission, so a grant to the Admin role only can leave a tenant with no manager (UM-4). Write the name as a string, so that the migration does not change when `Permission` changes. New admins get the permission from the Admin role. If the users with another permission also need the new one, call `GrantPermissionToHoldersOf` too, as `GrantReadPermissions` does.
3. Call `permissionGuard.RequireAsync(Permission.ManageOrders(), cancellationToken)` first in each handler that needs it.
4. Declare the 403 on each HTTP endpoint of these handlers. Give each MCP tool of these handlers `[ToolAccess(Permission.Names.ManageOrders)]` (see [endpoints.md](backend/endpoints.md#tool-access)).
5. Add an integration test for a user with the permission and a user without it.
6. Add the name of the permission to `AllNames` in `PermissionTests`. The list names all the permissions, so `list_names_returns_all_permission_names` and `get_all_returns_all_permissions` fail until you add it.
7. Add the words of the permission to `PERMISSION_LABELS` in `frontend/src/domain/users/components/permission-overrides.ts`, then update the API contract (see the `api-contract` skill). The SPA does not build until the two have the same permissions.

To remove a permission, remove its value and add a migration that calls `DeletePermission`. A row with a name that `Permission` does not know stops each load of its user.

## Database

`Databases/AppDbContext.cs` has these features:

- **Soft delete**: the context filters out entities with `IsDeleted` automatically.
- **Last modified**: the context sets `LastModifiedOn` on each row that a save writes. The audit log records who made each change and when. `LastModifiedOn` stays because a save that changes an owned child writes it on the owner, so the owner row and its version change (see [Concurrency](#concurrency)).
- **Tenant filter**: see [multi-tenancy.md](multi-tenancy.md).
- **Domain events**: the context runs the handlers before it sends the SQL, so the handler changes commit with the save.
- **Audit log**: the context adds the audit entries of the save before it sends the SQL. Only the save and `BulkInsertAsync` can write an audited table. See [audit-log.md](backend/audit-log.md).
- **Optimistic concurrency**: each update checks the version of the row. See [Concurrency](#concurrency).

Entity configurations are in `Databases/EntityConfigurations/`. Database names use snake case.

The context adds the soft delete filter, the `xmin` version, the ID field mapping, and the tenant filter with EF Core conventions. Thus a context that configures an entity after `base.OnModelCreating`, for example in a test, also gets them for that entity.

A paged list query must have a fixed sort order. Without one, a row can show on two pages or on no page. When the caller gives no sort, sort by a natural key and then by `Id`. After a custom sort, also sort by `Id`. Add an index on the default sort, so that the database can read the page in order. See `GetUserList.cs` and `UserConfiguration.cs` for an example.

### Concurrency

Each command picks a version, a run again, or a lock for a race with another request. See [concurrency.md](backend/concurrency.md).

### Migrations

```bash
dotnet ef migrations add MyMigration --context AppDbContext --project FullstackTemplate.Server --startup-project FullstackTemplate.Server --output-dir Databases/Migrations
dotnet ef database update --context AppDbContext --project FullstackTemplate.Server --startup-project FullstackTemplate.Server
```

The Server has two contexts, so each `dotnet ef` command needs `--context`. `AppDbContext` has the domain. `DataProtectionKeysDbContext` has only the key ring of Data Protection in the schema `data_protection`, and its migrations are in `Databases/DataProtection/Migrations`.

The server applies migrations at startup, with a Postgres advisory lock. Under the lock, the migrator of BackWave first updates the schema `backwave` of the job store. That schema has no EF context and no EF migrations. Then `ObjectDeleteRequestsDrain` moves the rows of the old object delete queue onto BackWave, and then the EF Core migrations run. Keep the lock. Without it, two Server processes that start at the same time apply the same EF Core migration, and one of them stops. `ServerRoleTests` starts two processes at the same time to prove it.

`ModelSnapshotTests` fails when the committed model snapshot is not the snapshot that the next migration writes. This includes a model change with no DDL, such as a new navigation, which `dotnet ef migrations has-pending-model-changes` does not find. The test ignores the `using` lines and the `ProductVersion` annotation. To correct the failure, add a migration in the change that changed the model. For a change with no DDL, the `Up` and `Down` of the migration are empty. An update of EF Core or Npgsql that changes the generated code also fails the test. Correct it the same way.

## Object storage

The Server keeps the bytes of files in one S3 bucket. The database keeps the metadata of each file and the key of its object. `Resources/Storage/ObjectStorage.cs` lists the objects under a prefix, deletes objects or each object under a prefix, and signs a URL that reads an object. `Resources/Storage/ObjectWriter.cs` puts an object. `Resources/Storage/ObjectStorageRegistration.cs` adds the S3 client. Only `AttachmentStorage.AddAsync` puts an object. The build bans each call to a member of `ObjectWriter` or of a type in the `Amazon.S3` namespace in each other place (RS0030).

| Where | Storage |
|-------|---------|
| `dotnet aspire start` | The `storage` resource of the AppHost. It is Floci, an S3 emulator, on port 24780. When Floci is ready, `FullstackTemplate.AppHost/Storage/seed/01-create-bucket.sh` makes the bucket `files`. The AppHost gives the Server `AWS_ENDPOINT_URL`, the region, test credentials, and `ObjectStorage__BucketName` |
| The integration and functional tests | `FlociTestStorage` in `tests/FullstackTemplate.SharedTestHelpers/Utilities/` starts a Floci container with the same image, and makes a new bucket for each run |
| Production | S3 of AWS, or a service with the S3 API. A publish of the AppHost has no `storage` resource. Set `ObjectStorage__BucketName`: the Server does not start without it. Give each database its own bucket, also a copy of the database for staging, because [the sweep of the bucket](backend/attachments.md#the-sweep-of-the-bucket) deletes each object of a tenant of its database that no row of its database names. With no `AWS_ENDPOINT_URL`, the SDK reads the region and the credentials from its default chain. Give the credentials `s3:PutObject`, `s3:GetObject`, and `s3:DeleteObject` on the objects, and `s3:ListBucket` on the bucket for the delete of a tenant and for the sweep of the bucket. Block all public access to the bucket |

Floci checks the signature of a signed request (`FLOCI_AUTH_VALIDATE_SIGNATURES`). It does not refuse a request with no signature, so a local bucket is open to each caller that can get to its port. S3 of AWS refuses such a request when the bucket blocks public access.

To keep the files of an entity in storage, follow [attachments.md](backend/attachments.md). It gives the upload rules, the presigned URLs, the order of the writes, and the steps to add attachments to an entity.

## Tests

| Project | Scope |
|---------|-------|
| `tests/FullstackTemplate.UnitTests` | Domain logic and small units, with no database |
| `tests/FullstackTemplate.IntegrationTests` | Feature handlers against a real PostgreSQL container |
| `tests/FullstackTemplate.FunctionalTests` | HTTP, gRPC, and MCP endpoints against one shared app and database |
| `tests/FullstackTemplate.SharedTestHelpers` | Fakes and builders for all test projects |

The tests use [TUnit](https://tunit.dev) on Microsoft.Testing.Platform, with Shouldly for assertions. Write `[Test]` for each test, `[Arguments(...)]` for an inline case, and `[MethodDataSource(nameof(...))]` for cases from a method or property.

Mark the parts of each test with `// Arrange`, `// Act`, and `// Assert`, in this order. Put each marker on the line before the first statement of its part. The check reads the order of the markers, and that no statement comes before the first marker. It does not read where a part ends. A test with no setup can start at `// Act`. One line can join two parts with `&` or `and`, as in `// Act & Assert` or `// Arrange and act`. Use `// Act & Assert` when the assertion runs the act, as in `Subject.Compute(x).ShouldBe(y)` or `Should.ThrowAsync`. A test with no act step, such as a check of a constant, a type, or a default, puts `// Act & Assert` on its assertion, because the assertion reads the value. A note can follow the marker, as in `// Act - the second save`. A test has a block body, because an expression body cannot hold the markers. Check: `TestMarkerTests` reads each `[Test]` in `tests/` and fails on each test that breaks the rule.

The functional tests share one `TestingWebApplicationFactory`. Each test gets its own `FactoryClient`.

A test never takes today from the UTC date. Take it from the zone of the place in the data, with `ZonedDate.TodayAt(zone, ctx.Now)`. From 00:00 UTC to local midnight in the Americas, the UTC date is one day after the local date. A test that takes today from the UTC date then fails for some hours each day, for example when the domain refuses its date as in the future. The unit, integration, functional, and shared helper projects ban `DateTime.Today`, `DateTime.Now`, `DateTimeOffset.Now`, and `DateOnly.FromDateTime` in `tests/BannedSymbols.txt` (RS0030). The Bff tests do not get the ban, because they cannot see `ZonedDate` and use a fake `TimeProvider`. For a fixed date, use `new DateOnly(year, month, day)`. For the date of a fixed instant, use `zone.ToLocal(instant).Date`. Suppress RS0030 only when neither fits, and give a reason.

TUnit runs all tests in parallel, also the tests of one class. The integration and functional tests share one fixture for each assembly, which `AssemblyHooks.cs` starts and stops. Each test must create its own data and must not depend on rows from other tests. If a test reads state of the whole process, such as all exported spans, put `[NotInParallel]` on its class.

A list has an integration test that filters its text field with `@=*` for `50%`, `a_b`, `c\d`, and text with a quote at an end, and finds only the row with that text. Build each filter value with `QueryKitText.Quote`. A raw `ILike` with `LikePattern` has the same test. See `tests/FullstackTemplate.IntegrationTests/Databases/LikePatternTests.cs`.

To run one test class, use `--treenode-filter`. The form is `/<assembly>/<namespace>/<class>/<test>`:

```bash
dotnet test --project tests/FullstackTemplate.UnitTests --treenode-filter '/*/*/CSharpReplPreludeTests/*'
```

The test app has no `--filter-class` option. A run with an unknown option exits with code 5, and `total: 0` is its only sign in the summary. A filter that matches no test exits with code 8. Read the exit code, because a pipe to `grep` or `tail` hides it.

To run the tests in a web UI, open the **Labcoat UI** link of the `tests` resource in the Aspire dashboard. [Labcoat](https://github.com/eriklieben/labcoat) builds and runs the test projects, and shows each failure with its source.

To use Labcoat without the stack, run `dotnet labcoat` from the repository root.

Local runs reuse one Postgres container and create a new database for each run. If the `CI` variable is set, each run gets a new container.

### Freeze the released contracts

The contract freeze makes tests fail on a change that breaks a released contract: a removed job wire name (see [background-jobs.md](backend/background-jobs.md)), a removed or renamed audit action name (see [audit-log.md](backend/audit-log.md)), and a lost, retyped, or new required MCP tool argument (see [MCP versions](backend/endpoints.md#mcp-versions)). The freeze is off in the template, because the template can break its contracts. Turn it on before the first production release of the app:

1. Set `FreezeContracts` to `true` in `Directory.Build.props`.
2. Run `dotnet run scripts/freeze-contracts.cs`. It runs the tests of the `ContractFreeze` category, and each test writes its baseline file from the code. The script refuses to run when the `CI` variable is set, because a CI run that writes the baselines from the code cannot fail. If your shell sets `CI`, run `env -u CI dotnet run scripts/freeze-contracts.cs`.
3. Commit the baseline files with the property.

When the freeze is off, the freeze tests skip and say how to turn it on. When it is on, a missing baseline file fails, so a deleted file cannot turn the freeze off. An empty baseline also fails, except the audit action baseline of an app that has no audit action. A new job, audit action, or tool makes its test fail until you commit its line in the baseline. A local run writes the line into the file. A test run with the `CI` variable set writes no file, and the failure gives the line to add. The script needs Docker, because it runs the MCP test in the functional tests. To accept a breaking change, run the script again and commit the new baseline. To add a freeze test, put `[FrozenContract]` on it and read and write its baseline with `ContractFreeze` in `tests/FullstackTemplate.SharedTestHelpers`.

### Race tests

A race test puts two requests in one fixed order. Write a race test for each of these:

- A command that sends no version and runs again after it loses a race (see [concurrency.md](backend/concurrency.md#run-again)).
- A command that takes a lock.
- A rule that counts or checks other rows, such as open appointments, stock, or overlaps.
- A unique value that two requests can add at the same time.

Use `PauseAtQuery` from `tests/FullstackTemplate.SharedTestHelpers/Utilities/`. It holds the first command whose SQL has a query tag, the name that `TagWithOperationCallSite` gives the query. Find the tag in the `TagWithOperationCallSite` call of the handler. As a result, the test names a step of the handler, not a row.

1. Pause the request under test after the tag of the load that the rival must follow. Use `PauseAtQuery.After(tag)`. `PauseAtQuery.Before(tag)` holds the command before it runs.
2. Send the request under test through `pause.BuildServices()`, from `PauseAtQueryServices.cs` of the integration tests. Send the rival through a usual `TestingServiceScope`. Set the caller on each scope with `SetUserWithDefaults`. When the request under test holds a `RootLock`, add a tenant for the test and set callers of that tenant. Parallel tests take the exclusive lock of the default tenant, and Postgres queues a shared lock behind a waiting exclusive lock, so the rival would wait for the held request.
3. Wait for `pause.ReachedAsync()`, then commit the rival. If the rival must wait on a lock of the request under test, start the rival and wait for `pause.WaitUntilBlockedAsync(rival)`.
4. Call `pause.Release()`. Then assert the result of each request, and the end state of each row that either request writes.

```csharp
var pause = PauseAtQuery.After("tenants.update.load");
await using var services = pause.BuildServices();
var underTest = new TestingServiceScope(services);
var rival = new TestingServiceScope();
underTest.SetUserWithDefaults(identifier: admin.Identifier);
rival.SetUserWithDefaults(identifier: admin.Identifier);

var update = underTest.SendAsync(new UpdateTenant.Command(tenant.Id,
    new TenantForUpdateDto { Name = "Northwind", Version = tenant.Version }));
await pause.ReachedAsync();
await rival.SendAsync(new UpdateTenant.Command(tenant.Id,
    new TenantForUpdateDto { Name = "Contoso", Version = tenant.Version }));
pause.Release();
await Should.ThrowAsync<StaleVersionException>(update);
```

Do not use `Task.WhenAll` alone for a race test. The order of two parallel requests comes from the scheduler, so the test can pass when the fix is gone.

Each wait of `PauseAtQuery` fails after 30 seconds with a message that names the tag. As a result, a test that does not get to the step fails, and the run does not hang.

Make the fix fail one time on purpose. Remove the run again, the lock, or the version check, and make sure that the race test fails. Then put the fix back. See `ConcurrencyTests.cs` and `RunAgainWhenRacedTests.cs` in `tests/FullstackTemplate.IntegrationTests/Databases/` for examples.
