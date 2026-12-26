namespace FullstackTemplate.SharedTestHelpers.Examples.Fakes;

using FullstackTemplate.Server.Examples.Workshops;
using FullstackTemplate.SharedTestHelpers.Fakes.Attachments;
using LeanFake;

public static class WorkshopAttachmentRules
{
    public static string FileName(Gen g) => $"{g.Hacker.Noun()} notes.pdf";

    public static string ClaimedMediaType() => "application/pdf";

    public static byte[] Head() => SampleFiles.Pdf;

    public static long SizeBytes(Gen g) => g.Random.Long(1, WorkshopAttachment.UploadRules.MaxSizeBytes);
}
