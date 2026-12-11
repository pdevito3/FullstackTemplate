# Attachments

An attachment is a file that a record keeps, such as the photo of a repair or the PDF of a contract. The bytes go to object storage. The row of the attachment keeps the name, the type, the size, and the key of the object. The parts that each use shares are in `FullstackTemplate.Server/Domain/Attachments/` and `frontend/src/components/attachments/`. Each entity that takes files adds its own attachment entity, its upload rules, its endpoints, and a Files section on its page.

For the bucket in each environment, see [Object storage](../backend.md#object-storage).

## When to use attachments

- Use an attachment for a file that a user uploads and that the app gives back as it is: a photo, a scan, or a PDF.
- For a file that the app reads, such as a CSV import, read the content in the request. An attachment keeps bytes that the app does not read.
- For a file of the app itself, such as a logo, put it in the SPA.
- Each attachment belongs to one record of one tenant.

## The parts

| Part | What it does |
|------|--------------|
| [`FileType`](../../FullstackTemplate.Server/Domain/Attachments/FileType.cs) | The registry of the types that an upload can have: the name, the media type, the extensions, the first bytes, and whether the page can show it |
| [`UploadRules`](../../FullstackTemplate.Server/Domain/Attachments/UploadRules.cs) | The allowed types and the largest size of one use. It checks an upload and writes the messages from its own limits |
| [`ReceivedFile`](../../FullstackTemplate.Server/Domain/Attachments/ReceivedFile.cs) | The file of an upload request: the stream, the name, and the claimed media type. Its constructor refuses a stream that cannot seek. The size is the length of the stream |
| [`FileUpload`](../../FullstackTemplate.Server/Domain/Attachments/FileUpload.cs) | What the client sent: the name, the claimed media type, the size, and the first bytes. `ReadAsync` reads it from a `ReceivedFile` |
| [`StoredFile`](../../FullstackTemplate.Server/Domain/Attachments/StoredFile.cs) | The value object of an attachment entity. `Accept` checks the upload. `DownloadAt` and `PreviewAt` give the presigned GETs |
| [`IAttachment`](../../FullstackTemplate.Server/Domain/Attachments/IAttachment.cs) | The interface of each attachment entity |
| [`AttachmentStorage`](../../FullstackTemplate.Server/Domain/Attachments/AttachmentStorage.cs) | The add and the delete, in the order of [The order of the writes](#the-order-of-the-writes) |
| [`AttachmentMapper`](../../FullstackTemplate.Server/Domain/Attachments/Mappings/AttachmentMapper.cs) | The `AttachmentDto` with signed URLs, and the `AttachmentListDto` with the upload rules |
| [`MapStoredFile`](../../FullstackTemplate.Server/Databases/EntityConfigurations/StoredFileMapping.cs) | The columns `file_name`, `media_type`, `size_bytes`, and `storage_key` |
| [`AttachmentsSection`](../../frontend/src/components/attachments/attachments-section.tsx) | The Files section of a page: the heading, the hint, the upload button, the Cancel upload button, the list, and the delete |
| [`refreshBeforeUrlsExpire`](../../frontend/src/lib/attachment-list-refresh.ts) | The query options that load the list again before its URLs expire |

## Add attachments to an entity

The steps use a `Repair` that keeps photos. The code is in [AttachmentExampleTests.cs](../../tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs). Change the names.

### On the Server

1. **The entity.** Add `Domain/<Owner>s/<Owner><Noun>.cs`, such as `Domain/Repairs/RepairPhoto.cs`, as a tenant-owned root that implements `IAttachment`. Declare its upload rules, and make the key from IDs only. Done when a unit test shows the key and a refused type.

   <!-- code: tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs -->
   ```csharp
   public sealed class RepairPhoto : BaseEntity, ITenantable, IAttachment
   {
       public const string IdPrefix = "repph";

       /// <summary>The photos of a repair: images that show in the page, up to 5 MB.</summary>
       public static readonly UploadRules UploadRules = new(5, FileType.Png, FileType.Jpeg, FileType.WebP);

       [NotSensitive] public string TenantId { get; private set; } = default!;
       [NotSensitive] public string RepairId { get; private set; } = default!;
       // A file name can name a person, such as "Jane Doe front door.jpg"
       [Sensitive] public StoredFile File { get; private set; } = default!;
       [NotSensitive] public DateTimeOffset UploadedAt { get; private set; }

       public static RepairPhoto Create(Repair repair, FileUpload upload, DateTimeOffset uploadedAt)
       {
           var photo = new RepairPhoto
           {
               TenantId = repair.TenantId,
               RepairId = repair.Id,
               UploadedAt = uploadedAt.ToUniversalTime(),
           };
           photo.File = StoredFile.Accept(upload, UploadRules, photo.TenantId,
               $"repairs/{photo.RepairId}/photos/{photo.Id}");
           return photo;
       }
       // ...
   }
   ```

2. **The configuration and the migration.** Map the tenant and the owner as each tenant-owned root does ([entity-configurations.md](entity-configurations.md)). Map the file with `MapStoredFile`, and index the order of the list. Add the `DbSet` and a migration. In the migration, also index the column `storage_key`, because the sweep of the bucket looks up its keys in each storage key column. EF Core 10 cannot index a column of a value object, so create the index with `migrationBuilder.CreateIndex`, as [Index a column of a value object](entity-configurations.md#index-a-column-of-a-value-object) shows. Done when `ModelSnapshotTests` and `StorageKeyIndexTests` pass.

   <!-- code: tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs -->
   ```csharp
   // A photo is its own root, so an upload does not change the version of the repair
   builder.HasOne<Repair>()
       .WithMany()
       .HasForeignKey(e => e.RepairId)
       .OnDelete(DeleteBehavior.ClientNoAction);

   builder.ComplexProperty(e => e.File, file => file.MapStoredFile());

   builder.HasIndex(e => new { e.RepairId, e.UploadedAt, e.Id });
   ```

3. **The action.** Add a `Manage<Noun>s` action, such as `ManagePhotos`, to the action type of the owner ([domain-entities.md](domain-entities.md#allowed-actions)). Make it apply in each status of the owner, because a file stays useful after the record closes. The table of actions fills `allowedActions` of the read DTO of the owner, so the SPA shows the upload and the delete only to a caller who can send them. Done when a unit test shows the action in the last status of the owner, and none for a caller with no permission.

   <!-- code: tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs -->
   ```csharp
   // The photos of a repair stay useful after it closes, so the action applies in each status
   public static readonly RepairActionEnum ManagePhotos = new AnyStatusType(nameof(ManagePhotos), 1);
   // ...
   private sealed class AnyStatusType(string name, int value) : RepairActionEnum(name, value)
   {
       public override bool AppliesTo(Repair repair) => true;
   }
   ```

4. **The add.** The command takes a `ReceivedFile`, not an `IFormFile`. Call `GuardCaller` of the action before the load of the owner, and the access check of the owner, such as `GuardChangeBy`, after it. Then read the first bytes and make the entity. Give the save of the row to `AttachmentStorage.AddAsync`. The save takes the shared lock of the tenant, as each add of a tenant-owned root does ([concurrency.md](concurrency.md#lock)). Give the lock the token that `AddAsync` gives the save, not the token of the request, so that the add stops at its time limit.

   <!-- code: tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs -->
   ```csharp
   var caller = await permissionGuard.GetCallerAsync(cancellationToken);
   RepairAction.ManagePhotos().GuardCaller(caller);
   // ...
   repair.GuardChangeBy(caller);

   // The rules run before the upload, so a file that they refuse never gets to storage
   var upload = await FileUpload.ReadAsync(request.File, cancellationToken);
   var photo = RepairPhoto.Create(repair, upload, timeProvider.GetUtcNow());

   // The upload is before the lock, because the work of the lock can run more than one time
   await attachments.AddAsync(photo, request.File, async addToken =>
       await RootLock.Tenant.RunSharedAsync(dbContext, repair.TenantId, async ct =>
       {
           await dbContext.Set<Repair>()
               .TagWithOperationCallSite("repairs.photos.add.check_repair")
               .AsNoTracking()
               .GetById(repair.Id, ct);

           await dbContext.Set<RepairPhoto>().AddAsync(photo, ct);
           await dbContext.SaveChangesAsync(ct);
           return photo;
       }, addToken), cancellationToken);

   return await photo.ToAttachmentDtoAsync(storage, timeProvider.GetUtcNow());
   ```

5. **The upload endpoint.** Only the endpoint knows `IFormFile` (`EntrypointBoundaryTests`). It makes the `ReceivedFile` from the form file and disposes it. Kubb then writes a client that takes `body: { file }`.

   <!-- code: tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs -->
   ```csharp
   // The API takes a bearer token, not a cookie, so a form post of another site cannot send it
   .DisableAntiforgery()
   // ...
   public static async Task<CreatedAtRoute<AttachmentDto>> Handle(
       string id,
       IFormFile file,
       IMediator mediator,
       CancellationToken cancellationToken)
   {
       await using var received = new ReceivedFile(file.OpenReadStream(), file.FileName, file.ContentType);
       var result = await mediator.Send(new AddRepairPhoto.Command(id, received), cancellationToken);
       return TypedResults.CreatedAtRoute(result, "GetRepairPhotos", new { id });
   }
   ```

6. **The list.** Load the owner through the tenant filter, then its attachments. The list response gives the upload rules of the entity, so the SPA copies no limit.

   <!-- code: tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs -->
   ```csharp
   return await photos.ToAttachmentListDtoAsync(RepairPhoto.UploadRules, storage, timeProvider.GetUtcNow());
   ```

7. **The delete.** Guard the action and the owner as the add does. Load the attachment under its owner, so that a route with another owner finds nothing. Then call `DeleteAsync`.

   <!-- code: tests/FullstackTemplate.UnitTests/Docs/AttachmentExampleTests.cs -->
   ```csharp
   RepairAction.ManagePhotos().GuardCaller(caller);

   var repair = await dbContext.Set<Repair>()
       .TagWithOperationCallSite("repairs.photos.delete.load_repair")
       .AsNoTracking()
       .GetById(request.RepairId, cancellationToken);
   repair.GuardChangeBy(caller);

   // A photo of another repair is not found here, so the route cannot delete it
   var photo = await dbContext.Set<RepairPhoto>()
       .TagWithOperationCallSite("repairs.photos.delete.load")
       .Where(p => p.RepairId == repair.Id)
       .GetById(request.PhotoId, cancellationToken);

   await attachments.DeleteAsync(photo, cancellationToken);
   ```

8. **The tests.** Give the entity graph a blueprint that makes the upload with `SampleFiles` of `SharedTestHelpers/Fakes/Attachments/`. Add the entity to `TenantDeleteOwnedRowsTests`, each endpoint to `EndpointAccessSweepTests`, and the columns to `StringColumnLengthTests`: `file_name` goes in `CallerColumns`, and `media_type` and `storage_key` go in `ServerWrittenColumns`. The sweep sends a file of each type of the registry until the rules of the route take one, so it needs no copy of the rules. Write functional tests for an upload, a type that the rules refuse, a file whose bytes do not match its name, a file over the largest size, and the rules in the list. Done when `dotnet test --solution FullstackTemplate.slnx` passes.
9. **The contract.** Regenerate it with the `api-contract` skill.

### In the SPA

1. **The hooks.** Write the list query with `refreshBeforeUrlsExpire`. The upload and the delete invalidate the list. The delete invalidates it also after a refusal, because another user can have deleted the file. The upload takes an `Upload` from `components/attachments/types.ts` and gives its `signal` to the client, so that the Cancel button of the section can stop it.

   ```ts
   export const repairPhotosQueryOptions = (repairId: string) =>
     queryOptions({
       queryKey: RepairKeys.photos(repairId),
       queryFn: ({ signal }) => getRepairPhotos({ path: { id: repairId }, signal }),
       ...refreshBeforeUrlsExpire,
     })

   mutationFn: ({ file, signal }: Upload) => addRepairPhoto({ path: { id: repairId }, body: { file }, signal }),
   ```

2. **The section.** Give `AttachmentsSection` the three hooks. It shows the hint, such as "PNG, JPEG, or WebP. Up to 5 MB.", and it lets the file chooser offer only the types of the rules. It shows the toasts and moves the focus after a delete. While an upload is on the way, it shows a Cancel upload button. A cancel stops the request and shows no message.

   ```tsx
   <AttachmentsSection
     list={photos}
     upload={add}
     remove={remove}
     canManage={repair.allowedActions.includes('ManagePhotos')}
     emptyText="This repair has no photos."
   />
   ```

3. **The tests.** In the mock of the list, give upload rules that differ from the rules of the Server, so that a test shows that the SPA reads them. Done when `pnpm test:e2e` shows the hint, a refused type, and the toast of the message of the Server.

The components declare the fields that they read in `components/attachments/types.ts`, because Kubb writes a DTO type only when an endpoint returns it. The generated `AttachmentListDto` of a use must fit them, so a change to the DTO fails the build at the page that passes it.

## The two byte paths

- **Up, through the Server.** The SPA posts the file as a multipart form to the BFF, and the BFF forwards it. The Server keeps a form file over 64 KB in a temporary file, not in memory. The handler reads only the first `FileType.HeadLength` bytes, and puts the stream back at its start. The put then sends the whole file to storage from the same stream.
- **Down, from storage.** The browser reads the bytes with a presigned GET URL. The Server has no endpoint that sends the bytes of a stored file.

## The type and size rules

Each attachment entity declares its own `UploadRules`: the largest size in MB and the allowed types. `StoredFile.Accept` refuses an upload with a `ValidationException` in this order:

1. The file is empty, or larger than the largest size (`sizeBytes`).
2. Its first bytes are not a type of the rules (`mediaType`). The name and the claim of the client do not change this.
3. The extension of the name is not an extension of that type (`fileName`). A PNG with the name `invoice.pdf` is refused.
4. The client claimed another media type (`mediaType`). No type, and `application/octet-stream`, are no claim.

The stored media type is the type of the bytes, not the claim of the client. A download sends that type.

The messages come from the rules: `FileTooLargeMessage` and `TypeNotAllowedMessage` name the limits of the use. Keep each limit of a use only in its rules. A test reads the limit and the message from the rules, such as `UploadRules.MaxSizeBytes + 1`. The SPA builds its hint and its `accept` list from the rules of the list response ([server-state.md](../frontend/server-state.md#rules), rule 8). The `accept` list only helps the user. The Server decides.

Kestrel of the BFF and of the Server refuses a request body over 30,000,000 bytes before the rules run. The BFF then gives the 413 the problem detail `RequestTooLargeProblem.Detail`. So the constructor of `UploadRules` refuses a largest size over `UploadRules.LargestMaxSizeMegabytes`. A file of that size and its form fit in the limit, so the user gets the message of the rules. `UploadRequestLimitTests` fails when the constant grows past the request limit of the Server or the BFF.

To add a type to the registry, give it the fixed first bytes that each of its files starts with. Do not add a type that has no such bytes, such as CSV or SVG. Do not add a type whose bytes another type also starts with: a DOCX and an XLSX file both start with the bytes of a ZIP file. Set `canPreview` only for a raster image. `FileTypeTests` checks each signature with the samples of `SampleFiles`, so add a sample from the specification of the format, and give it to `SampleFiles.Of`.

## Presigned URLs

1. Sign a URL only after the handler loads the record through the tenant filter and passes its access check. Anyone who has the URL can read the object until the URL expires.
2. A URL works for `StoredFile.UrlLifetime`, 15 minutes. The list gives `urlsExpireAt` of each file, and `refreshBeforeUrlsExpire` loads the list again a minute before the first URL expires.
3. Put the type and the disposition in the signed URL. `DownloadAt` signs `PresignedGet.Attachment`, so the browser saves the file under its name. `PreviewAt` signs `PresignedGet.Inline` only for a type that the page can show, and gives null for each other type. The page does not show SVG or HTML, because a browser runs their scripts.

A presigned URL works only while the credentials that signed it are valid. When they expire, S3 refuses the URL with `ExpiredToken`, also before `urlsExpireAt`. The credentials of a role are temporary: an ECS task, an EC2 instance profile, IRSA on EKS, and AWS SSO all give credentials that last from about one hour to some hours, and the SDK then gets new ones. So a URL that the Server signs shortly before the old credentials expire stops early. See [the S3 docs on presigned URLs](https://docs.aws.amazon.com/AmazonS3/latest/userguide/using-presigned-url.html). In production, do these things:

- Keep the life of a URL much shorter than the life of the credentials. The 15 minutes of `StoredFile.UrlLifetime` are short next to a role session of an hour or more. Then few URLs stop early, and the next load of the list signs new URLs with the new credentials.
- If a URL must not stop early, do not sign it with session credentials. Serve the bucket through CloudFront, and sign CloudFront URLs with the key pair of a key group. Do not give the Server long-lived access keys only to make URLs last longer.

## The order of the writes

A row with no object is a file that no one can download. An object with no row costs only its storage. So `AttachmentStorage` writes in this order:

- **Add.** It puts the object, then runs the save of the row. The put and the save together stop after `Attachments:AddTimeout` (5 minutes), also when the caller does not cancel, and the add then throws a `TimeoutException`. If the put or the save throws, the add keeps the object, and [the sweep of the bucket](#the-sweep-of-the-bucket) deletes it if no row names it. A put can store the bytes and still throw, for example after a lost reply. A save can throw while its COMMIT is still in flight, and the COMMIT can then land. A check for the row at once does not see such a row, and its delete would take the object of a file that is in the list. The sweep waits for the grace, so it sees the row.
- **Delete.** It saves the delete of the row. It does not call storage. The save also queues a `DeleteObject` job for the object, so the job commits with the row delete, or neither commits.
- **Tenant delete.** The save of `DeleteTenant` queues one `DeleteTenantObjects` job. The job deletes each object under the prefix `StoredFile.TenantPrefix` of the tenant. The attachments of the tenant get no job of their own. The job also deletes each object of the tenant that no row names. A put that lands after the job stays until [the sweep of the bucket](#the-sweep-of-the-bucket).

`AppDbContext` queues the jobs in each save, for each deleted `IAttachment` and each deleted `Tenant`, so a new delete path needs no code for its objects. The jobs are BackWave jobs on the queue `object-deletes` (see [ADR 0013](../adr/0013-background-jobs-on-backwave.md)). The Server runs a worker group for this queue only, so a storage outage does not hold up the jobs of other queues. A worker claims a job soon after the commit, and BackWave gives each job to one worker at a time.

- A delete of an object that is gone succeeds, so a job that runs two times does no harm.
- `DeleteObject` refuses a key that is not under the prefix of its tenant. `DeleteTenantObjects` builds its prefix from the tenant ID only. So a job cannot delete an object of another tenant. A stored job that fails these checks goes to the quarantine of BackWave and does not run.
- One attempt calls storage for at most `ObjectStorage:Deletes:AttemptTimeout` (1 minute). A storage that does not answer then fails the attempt with a `TimeoutException`.
- A failed attempt waits `FirstRetryDelay` (30 seconds), and the delay doubles with each attempt up to `MaxRetryDelay` (1 hour). BackWave records the exception on the process span of the attempt, counts it in `backwave.jobs.failed`, and writes the log `Retry scheduled after a failed attempt`.
- After `MaxAttempts` (10) failed attempts, the job is dead-lettered, and no worker runs it again. BackWave writes the error log `Job dead-lettered after exhausting its retry ceiling.` and counts the job in `backwave.jobs.dead_lettered`. A person must correct the cause and requeue the job. See [Find and run again a dead job](#find-and-run-again-a-dead-job).
- The job keeps the trace context of the save that queued it. Each attempt is a trace of its own, and its process span links to the trace of the delete.

The object stays until the job deletes it. A presigned URL that the Server signed before the delete reads the object until then. While storage fails, it reads the object until the object goes or the URL expires, at most 15 minutes (`StoredFile.UrlLifetime`).

Give the save to `AddAsync` as a function, so that the put runs one time, also when the lock runs its work again.

### Find and run again a dead job

Nothing pages a person for a dead job. Watch the error log `Job dead-lettered after exhausting its retry ceiling.` with the `wire_name` `delete-object` or `delete-tenant-objects`, or the metric `backwave.jobs.dead_lettered` with the tag `messaging.destination.name` = `object-deletes`. With the defaults, a job is dead about 3 hours after its first failure. So a storage outage of more than 3 hours makes the jobs of that time dead.

1. Open the BackWave dashboard at `/backwave` of the app, as an operator.
2. Filter the jobs on the queue `object-deletes` and the state `DeadLettered`. The tag `tenant` gives the tenant of each job.
3. Open a job. Its failure detail gives the cause. Its trace link gives the trace of the delete.
4. Correct the cause first, for example the credentials or the bucket policy.
5. Requeue the job. It gets all its attempts again.

A requeue is safe, because a delete of an object that is gone succeeds.

### The sweep of the bucket

Each object under `tenants/` must be the `StoredFile` of a row. An add can leave an object that no row names: the put or the save throws, the process stops between the put and the save, or a put that the client stopped lands after the delete of the objects of its tenant. The recurring job `SweepObjects` in `Domain/ObjectDeletes/` deletes these objects.

- BackWave runs the job each day at 03:00 UTC (`ObjectStorage:Sweep:Schedule`, a cron expression in UTC), on the queue `object-sweep`. Each start of the Server defines the schedule after the migrations. After a stop of all workers, the missed days give one run. A run does not start while the last run still runs.
- A run lists each object under `tenants/`, 1000 keys at a time. For each page, it loads the tenants of the keys and the keys that a live row names in a `StoredFile` column. Then it deletes each other object of the page. `StoredFileMapping.StorageKeyColumns` finds each such column in the EF model, also on a derived entity type and inside another value object, so a new stored file needs no change in the sweep. A collection of stored files stops the sweep, because it cannot read their keys.
- It keeps an object that is not older than the grace: `Attachments:AddTimeout` (5 minutes, at most 1 hour) plus `ObjectStorage:Sweep:Margin` (1 hour). An add stops its put and its save at `AddTimeout`. The margin covers a difference of the clocks of the Server and of storage, and a COMMIT that is still in flight when the add stops. It must be more than 15 minutes. The S3 client of the Server does not set its clock to the clock of storage, so storage refuses each call of a Server whose clock is more than 15 minutes off. Give each process the same `Attachments:AddTimeout`, because the process that runs the sweep takes the grace from its own settings.
- A soft-deleted row does not name its key. So the sweep also deletes the object of a deleted row whose job did not delete it, for example a dead job, and the object of a deleted row that had no job. Only the `File` of an `IAttachment` gets a job.
- Only the soft delete and the tenant scope decide which rows name a key. The look-up ignores each other named query filter of the model, also one on the owner of a row, such as one that hides archived rows, because a hidden row is still live and its object must stay.
- It keeps an object whose key names no tenant of the database, and writes the Warning log `Kept {ObjectCount} objects whose keys name no tenant of this database`. A deleted tenant is a tenant of the database. Give each database its own bucket: a copy of the database that uses the same bucket, such as a staging copy, deletes each object of a row that the copy does not have.
- It does not run when the database has a migration that the Server does not know, for example while an older Server runs during a deploy or after a rollback. An older Server does not see the storage key columns of a newer one. It then writes the Warning log `Skipped the sweep of the bucket` with the names of the migrations.
- Each run is a trace of its own. Its process span has the tags `app.object_sweep.listed_count`, `app.object_sweep.kept_count`, and `app.object_sweep.deleted_count`. The run ends with the Information log `Swept the bucket`, and the metric `app.objects.swept` counts the deleted objects.
- A key that storage refuses to delete, as with Object Lock or a deny policy, does not stop the run. The run writes the Error log `Storage refused the delete of {RefusedCount} objects`, goes on to the next page, and fails at the end, so BackWave runs it again.
- One call to storage stops after `ObjectStorage:Deletes:AttemptTimeout` (1 minute). A failed run runs again with the policy of its worker group, and a run that deleted some objects does no harm when it runs again.

Do not put an object under `tenants/` that no `StoredFile` of a row names, because the sweep deletes it. `AttachmentStorage.AddAsync` is the one put of the Server. The build bans each call to a member of `ObjectWriter` or of a type in the `Amazon.S3` namespace in each other place (RS0030).

## Tenant isolation

- Make the key from IDs only. Do not put a file name in a key, because the user types it. `StoredFile.Accept` starts the key with `tenants/{tenantId}/`, so a tenant delete finds each file of the tenant. It refuses a path segment with a character other than a lower-case letter, a digit, `_`, or `-` (see `ObjectKey`).
- Load the owner through the tenant filter before a sign, an add, or a delete. A record of another tenant then gives 404.
- The add takes the shared lock of the tenant, so that a row does not land in a tenant that a delete removes.

## Limits

- The object of a deleted row is readable through an old URL until its job deletes it. See [The order of the writes](#the-order-of-the-writes). A `StoredFile` that is not the `File` of an `IAttachment` gets no job, so its object stays until the sweep deletes it.
- The objects of a dead job stay until the next run of the sweep after their grace, or until a person requeues the job. No alert or health check shows a dead job.
- An object that no row names stays until the next run of [the sweep of the bucket](#the-sweep-of-the-bucket) after its grace, at most about a day and an hour. This is the object of an add that fails, of a dead job, or of a put that lands after the delete of its tenant.
- Each run of the sweep lists the whole bucket under `tenants/`: one LIST request for each 1000 objects, and one look-up in each storage key column for each page.
- A COMMIT that stays in flight longer than `ObjectStorage:Sweep:Margin`, for example on a synchronous standby that is down, can land after the sweep deleted its object. The list then shows a file that no one can download.
- The sweep keeps each object while the database has a migration that the Server does not know. A database that ran a migration that the app later deleted, such as the migrations of the examples, stops the sweep until a person deletes the row of that migration from `__EFMigrationsHistory`.
- A URL stops before `urlsExpireAt` when the credentials that signed it expire. See [Presigned URLs](#presigned-urls).
- A cancel or a time limit stops the wait of the SPA, not the work of the Server. If all the bytes arrived, the Server can still store the file, and a second try then adds a second file. The list shows it at its next load.

<!-- example:start -->
## The example

The workshop example stores the files of a workshop: [`WorkshopAttachment`](<../../FullstackTemplate.Server/Examples/Workshops/WorkshopAttachment.cs>), [`AddWorkshopAttachment`](<../../FullstackTemplate.Server/Examples/Workshops/Features/AddWorkshopAttachment/AddWorkshopAttachment.cs>), [`GetWorkshopAttachments`](<../../FullstackTemplate.Server/Examples/Workshops/Features/GetWorkshopAttachments/GetWorkshopAttachments.cs>), and [`DeleteWorkshopAttachment`](<../../FullstackTemplate.Server/Examples/Workshops/Features/DeleteWorkshopAttachment/DeleteWorkshopAttachment.cs>). Its page wires `AttachmentsSection` in [`workshop-attachments.tsx`](<../../frontend/src/examples/workshops/components/workshop-attachments.tsx>). Its tests are in [`WorkshopAttachmentTests`](<../../tests/FullstackTemplate.FunctionalTests/Examples/Workshops/WorkshopAttachmentTests.cs>) and [`workshop-files.spec.ts`](<../../frontend/tests/features/examples/workshops/workshop-files.spec.ts>).
<!-- example:end -->
