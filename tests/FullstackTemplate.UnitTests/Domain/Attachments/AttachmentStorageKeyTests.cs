namespace FullstackTemplate.UnitTests.Domain.Attachments;

using FullstackTemplate.Server.Domain;
using FullstackTemplate.Server.Domain.Attachments;
// example:start
using FullstackTemplate.Server.Examples.Workshops;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.Examples.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.Fakes.Attachments;
using FullstackTemplate.UnitTests.Examples.Workshops;
// example:end
using Shouldly;

public class AttachmentStorageKeyTests
{
    // A name that a key must not hold: a dot pair that walks up a path, a space, and text that a person chose
    private const string HostileFileName = "..evil name.png";

    // Each attachment entity, made from an upload with HostileFileName. A new IAttachment adds its entry here.
    private static readonly (Type Type, Func<string, IAttachment> Create)[] CreateEachAttachment =
    [
        // example:start
        (typeof(WorkshopAttachment), fileName =>
        {
            TestGraph.Start(out _, Clock.Fixed).AddVenue(out _).AddWorkshop(out _)
                .AddWorkshopAttachment(out var attachment, a =>
                {
                    a.FileName = fileName;
                    a.ClaimedMediaType = FileType.Png.MediaType;
                    a.Head = SampleFiles.Png;
                });
            return attachment;
        }),
        // example:end
    ];

    [Test]
    public void each_attachment_entity_has_a_key_test()
    {
        // Arrange
        // Reflection, a test: it finds each entity of the Server that is an attachment
        var attachmentTypes = typeof(IAttachment).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(IAttachment)))
            .Where(type => type.IsAssignableTo(typeof(BaseEntity)));

        // Act
        var missing = attachmentTypes
            .Where(type => !CreateEachAttachment.Any(entry => entry.Type == type))
            .Select(type => $"{type.FullName}: add its Create to {nameof(CreateEachAttachment)}, so that the test "
                + "proves that its storage key holds IDs only.")
            .ToList();

        // Assert
        missing.ShouldBeEmpty();
    }

    [Test]
    public void the_storage_key_of_each_attachment_holds_its_tenant_and_ids_only()
    {
        // Act
        var keysWithText = CreateEachAttachment
            .Select(entry => (entry.Type, Attachment: entry.Create(HostileFileName)))
            .Where(e => !e.Attachment.File.StorageKey.StartsWith(StoredFile.TenantPrefix(e.Attachment.TenantId), StringComparison.Ordinal)
                || e.Attachment.File.StorageKey.Contains("evil", StringComparison.Ordinal)
                || e.Attachment.File.StorageKey.Contains("..", StringComparison.Ordinal)
                || e.Attachment.File.StorageKey.Contains(' ', StringComparison.Ordinal))
            .Select(e => $"{e.Type.Name}: its key {e.Attachment.File.StorageKey} must start with "
                + $"{nameof(StoredFile)}.{nameof(StoredFile.TenantPrefix)} and hold IDs only. Build the path of "
                + $"{nameof(StoredFile)}.{nameof(StoredFile.Accept)} from the IDs of the entity, never from the file name.")
            .ToList();

        // Assert
        keysWithText.ShouldBeEmpty();
    }
}
