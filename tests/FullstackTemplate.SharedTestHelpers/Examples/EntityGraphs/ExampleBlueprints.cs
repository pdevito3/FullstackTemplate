namespace FullstackTemplate.SharedTestHelpers.Examples.EntityGraphs;

using FullstackTemplate.Server.Domain.Tenants;
using FullstackTemplate.Server.Examples.Venues;
using FullstackTemplate.Server.Examples.Venues.Models;
using FullstackTemplate.Server.Examples.Workshops;
using FullstackTemplate.Server.Examples.Workshops.Models;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.EntityGraphs.Core;
using FullstackTemplate.SharedTestHelpers.Fakes.Attachments;
using LeanFake;
using Fakes;

[GraphGraft]
public static class ExampleBlueprints
{
    public static readonly ChildInputBlueprint<TestSeed, Tenant, VenueInput, Venue> Venue = Blueprint
        .ChildFromInput<TestSeed, Tenant, VenueInput, Venue>(
            () => new(),
            (tenant, input, _) => Server.Examples.Venues.Venue.Create(new VenueForCreation
            {
                Id = input.Id,
                TenantId = tenant.Id,
                Name = input.Name!,
                TimeZone = input.TimeZone!,
            }))
        .Derive(i => i.Name, (_, _) => VenueRules.Name(Gen.Shared))
        .Derive(i => i.TimeZone, (_, _) => VenueRules.TimeZone(Gen.Shared));

    public static readonly ChildInputBlueprint<TestSeed, Venue, WorkshopInput, Workshop> Workshop = Blueprint
        .ChildFromInput<TestSeed, Venue, WorkshopInput, Workshop>(
            () => new(),
            (venue, input, _) => Server.Examples.Workshops.Workshop.Create(venue, new WorkshopForCreation
            {
                Id = input.Id,
                Title = input.Title!,
                StartsAt = input.StartsAt!.Value,
                Capacity = input.Capacity!.Value,
                OrganizerId = input.OrganizerId,
            }))
        .Derive(i => i.Title, (_, _) => WorkshopRules.Title(Gen.Shared))
        .Derive(i => i.StartsAt, (_, ctx) => WorkshopRules.StartsAt(ctx.Parent.TimeZone, ctx.Now))
        .Derive(i => i.Capacity, (_, _) => WorkshopRules.Capacity(Gen.Shared));

    public static readonly ChildInputBlueprint<TestSeed, Workshop, WorkshopAttachmentInput, WorkshopAttachment> WorkshopAttachment = Blueprint
        .ChildFromInput<TestSeed, Workshop, WorkshopAttachmentInput, WorkshopAttachment>(
            () => new(),
            (workshop, input, _) => Server.Examples.Workshops.WorkshopAttachment.Create(workshop, new WorkshopAttachmentForCreation
            {
                Id = input.Id,
                File = SampleFiles.Upload(input.FileName!, input.Head!, input.ClaimedMediaType, input.SizeBytes!.Value),
                UploadedAt = input.UploadedAt!.Value,
            }))
        .Derive(i => i.FileName, (_, _) => WorkshopAttachmentRules.FileName(Gen.Shared))
        .Derive(i => i.ClaimedMediaType, (_, _) => WorkshopAttachmentRules.ClaimedMediaType())
        .Derive(i => i.Head, (_, _) => WorkshopAttachmentRules.Head())
        .Derive(i => i.SizeBytes, (_, _) => WorkshopAttachmentRules.SizeBytes(Gen.Shared))
        .Derive(i => i.UploadedAt, (_, ctx) => ctx.Now);
}
