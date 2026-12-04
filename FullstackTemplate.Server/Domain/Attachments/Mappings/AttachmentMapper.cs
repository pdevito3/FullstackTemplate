namespace FullstackTemplate.Server.Domain.Attachments.Mappings;

using Dtos;
using Resources.Storage;
using Riok.Mapperly.Abstractions;

[Mapper]
public static partial class AttachmentMapper
{
    /// <summary>Signs the URLs of each file. Call it only after the caller passed the read check of the owner.</summary>
    public static async Task<AttachmentListDto> ToAttachmentListDtoAsync<TAttachment>(
        this IReadOnlyList<TAttachment> attachments, UploadRules rules, ObjectStorage storage, DateTimeOffset now)
        where TAttachment : IAttachment
    {
        var dtos = new List<AttachmentDto>(attachments.Count);
        foreach (var attachment in attachments)
            dtos.Add(await attachment.ToAttachmentDtoAsync(storage, now));
        return new AttachmentListDto { UploadRules = rules.ToUploadRulesDto(), Attachments = dtos };
    }

    /// <summary>Signs the URLs of the file. Call it only after the caller passed the read check of the owner.</summary>
    public static async Task<AttachmentDto> ToAttachmentDtoAsync(this IAttachment attachment, ObjectStorage storage,
        DateTimeOffset now)
    {
        var download = attachment.File.DownloadAt(now);
        var preview = attachment.File.PreviewAt(now);
        return attachment.ToAttachmentDtoWithoutUrls() with
        {
            DownloadUrl = await storage.GetPresignedUrlAsync(download),
            PreviewUrl = preview is null ? null : await storage.GetPresignedUrlAsync(preview),
            UrlsExpireAt = download.ExpiresAt,
        };
    }

    [MapperIgnoreSource(nameof(UploadRules.MaxSizeMegabytes))]
    [MapperIgnoreSource(nameof(UploadRules.FileTooLargeMessage))]
    [MapperIgnoreSource(nameof(UploadRules.TypeNotAllowedMessage))]
    public static partial UploadRulesDto ToUploadRulesDto(this UploadRules rules);

    [MapperIgnoreSource(nameof(FileType.Description))]
    [MapperIgnoreSource(nameof(FileType.CanPreview))]
    [MapperIgnoreSource(nameof(FileType.ExtensionMismatchMessage))]
    [MapperIgnoreSource(nameof(FileType.MediaTypeMismatchMessage))]
    [MapperIgnoreSource(nameof(FileType.Signatures))]
    private static partial FileTypeDto ToFileTypeDto(FileType type);

    [MapProperty(nameof(@IAttachment.File.Name), nameof(AttachmentDto.FileName))]
    [MapProperty(nameof(@IAttachment.File.MediaType), nameof(AttachmentDto.MediaType))]
    [MapProperty(nameof(@IAttachment.File.SizeBytes), nameof(AttachmentDto.SizeBytes))]
    [MapperIgnoreSource(nameof(IAttachment.TenantId))]
    [MapperIgnoreTarget(nameof(AttachmentDto.DownloadUrl))]
    [MapperIgnoreTarget(nameof(AttachmentDto.PreviewUrl))]
    [MapperIgnoreTarget(nameof(AttachmentDto.UrlsExpireAt))]
    private static partial AttachmentDto ToAttachmentDtoWithoutUrls(this IAttachment attachment);

    // The upload rules keep each size under 2 GB, so the size fits
    private static int ToInt32(long bytes) => checked((int)bytes);
}
