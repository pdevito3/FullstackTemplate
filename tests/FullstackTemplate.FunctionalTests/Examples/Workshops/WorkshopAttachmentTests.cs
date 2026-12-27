namespace FullstackTemplate.FunctionalTests.Examples.Workshops;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amazon.S3.Model;
using FullstackTemplate.Server.Domain.Attachments;
using FullstackTemplate.Server.Domain.Attachments.Dtos;
using FullstackTemplate.Server.Domain.Tenants;
using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Examples.Workshops;
using FullstackTemplate.Server.Examples.Workshops.Dtos;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.Examples.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.Examples.Fakes;
using FullstackTemplate.SharedTestHelpers.Fakes.Attachments;
using Microsoft.AspNetCore.Mvc;
using Shouldly;
using TestUtilities;

public class WorkshopAttachmentTests : TestBase
{
    private const string RowRefusal = "Only the organizer of this workshop or a tenant admin can change it.";

    // A client with no token: a presigned URL is the only proof that it needs
    private static readonly HttpClient Storage = new();

    [Test]
    public async Task the_download_url_of_an_uploaded_file_gives_its_bytes_as_an_attachment_with_its_name()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("Admin");
        var bytes = SampleFiles.OfLength(SampleFiles.Pdf, 4096);

        // Act
        var result = await UploadAsync(workshop.Id, bytes, "résumé (final).pdf", "application/pdf");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.Created);
        result.Headers.Location.ShouldNotBeNull().ToString().ShouldEndWith($"/workshops/{workshop.Id}/attachments");
        var attachment = (await result.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();
        attachment.FileName.ShouldBe("résumé (final).pdf");
        attachment.MediaType.ShouldBe("application/pdf");
        attachment.SizeBytes.ShouldBe(bytes.Length);
        attachment.PreviewUrl.ShouldBeNull();

        var download = await Storage.GetAsync(attachment.DownloadUrl);
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync()).ShouldBe(bytes);
        download.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/pdf");
        download.Content.Headers.ContentDisposition.ShouldNotBeNull().ToString()
            .ShouldBe("attachment; filename*=UTF-8''r%C3%A9sum%C3%A9%20%28final%29.pdf");
    }

    [Test]
    public async Task the_preview_url_of_an_uploaded_image_shows_it_inline()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("Admin");
        var bytes = SampleFiles.OfLength(SampleFiles.Png, 512);

        // Act
        var result = await UploadAsync(workshop.Id, bytes, "kiln.png", "image/png");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.Created);
        var attachment = (await result.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();
        var preview = await Storage.GetAsync(attachment.PreviewUrl.ShouldNotBeNull());
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await preview.Content.ReadAsByteArrayAsync()).ShouldBe(bytes);
        preview.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("image/png");
        preview.Content.Headers.ContentDisposition.ShouldNotBeNull().DispositionType.ShouldBe("inline");
    }

    [Test]
    public async Task the_list_gives_the_files_of_the_workshop_in_upload_order()
    {
        // Arrange
        var (workshop, other) = await AddTwoWorkshopsAndSignInAsync();
        await UploadAsync(workshop.Id, PdfOf(10), "first.pdf", "application/pdf");
        await UploadAsync(workshop.Id, PdfOf(10), "second.pdf", "application/pdf");
        await UploadAsync(other.Id, PdfOf(10), "elsewhere.pdf", "application/pdf");

        // Act
        var result = await ListAsync(workshop.Id);

        // Assert
        result.Attachments.Select(a => a.FileName).ShouldBe(["first.pdf", "second.pdf"]);
    }

    [Test]
    public async Task a_delete_removes_the_file_from_the_list_and_from_storage()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("Admin");
        var upload = await UploadAsync(workshop.Id, PdfOf(100), "notes.pdf", "application/pdf");
        var attachment = (await upload.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();

        // Act
        var result = await FactoryClient.DeleteRequestAsync(ApiRoutes.Workshops.Attachment(workshop.Id, attachment.Id));

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ListAsync(workshop.Id)).Attachments.ShouldBeEmpty();
        (await StatusOnceGoneAsync(attachment.DownloadUrl)).ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task a_tenant_delete_deletes_the_files_of_the_tenant_from_storage_and_keeps_the_files_of_another_tenant()
    {
        // Arrange
        var (_, otherWorkshop) = await AddWorkshopAndSignInAsync("Admin");
        var otherUpload = await UploadAsync(otherWorkshop.Id, PdfOf(100), "other.pdf", "application/pdf");
        var otherAttachment = (await otherUpload.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();
        var (tenant, workshop) = await AddWorkshopAndSignInAsync("Admin");
        var upload = await UploadAsync(workshop.Id, PdfOf(100), "notes.pdf", "application/pdf");
        var attachment = (await upload.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();

        // Act
        var result = await FactoryClient.DeleteRequestAsync(ApiRoutes.Tenants.Delete(tenant.Id));

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await StatusOnceGoneAsync(attachment.DownloadUrl)).ShouldBe(HttpStatusCode.NotFound);
        (await ObjectKeysOfAsync(tenant, workshop)).ShouldBeEmpty();
        (await Storage.GetAsync(otherAttachment.DownloadUrl)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task a_member_of_another_tenant_cannot_find_the_files_of_a_workshop()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("Admin");
        var upload = await UploadAsync(workshop.Id, PdfOf(100), "notes.pdf", "application/pdf");
        var attachment = (await upload.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();
        await AddWorkshopAndSignInAsync("Admin");

        // Act
        var list = await FactoryClient.GetRequestAsync(ApiRoutes.Workshops.Attachments(workshop.Id));
        var add = await UploadAsync(workshop.Id, PdfOf(10), "intruder.pdf", "application/pdf");
        var delete = await FactoryClient.DeleteRequestAsync(ApiRoutes.Workshops.Attachment(workshop.Id, attachment.Id));

        // Assert
        list.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        add.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        delete.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Storage.GetAsync(attachment.DownloadUrl)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task a_file_of_another_workshop_is_not_found_under_this_workshop()
    {
        // Arrange
        var (workshop, other) = await AddTwoWorkshopsAndSignInAsync();
        var upload = await UploadAsync(other.Id, PdfOf(10), "elsewhere.pdf", "application/pdf");
        var attachment = (await upload.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();

        // Act
        var result = await FactoryClient.DeleteRequestAsync(ApiRoutes.Workshops.Attachment(workshop.Id, attachment.Id));

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ListAsync(other.Id)).Attachments.ShouldHaveSingleItem().Id.ShouldBe(attachment.Id);
    }

    [Test]
    public async Task a_member_with_manage_workshops_who_is_not_the_organizer_cannot_add_or_delete_files()
    {
        // Arrange
        var (_, otherManager, workshop) = await AddOrganizedWorkshopAsync();
        var upload = await UploadAsync(workshop.Id, PdfOf(10), "notes.pdf", "application/pdf");
        var attachment = (await upload.Content.ReadFromJsonAsync<AttachmentDto>()).ShouldNotBeNull();
        FactoryClient.SignInAsAppUser(otherManager.Identifier);

        // Act
        var add = await UploadAsync(workshop.Id, PdfOf(10), "other.pdf", "application/pdf");
        var delete = await FactoryClient.DeleteRequestAsync(ApiRoutes.Workshops.Attachment(workshop.Id, attachment.Id));

        // Assert
        add.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await add.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull().Detail.ShouldBe(RowRefusal);
        delete.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await delete.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull().Detail.ShouldBe(RowRefusal);
        (await ListAsync(workshop.Id)).Attachments.ShouldHaveSingleItem().Id.ShouldBe(attachment.Id);
    }

    [Test]
    public async Task a_member_with_no_permission_reads_the_files_but_cannot_add_one()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("User");

        // Act
        var list = await FactoryClient.GetRequestAsync(ApiRoutes.Workshops.Attachments(workshop.Id));
        var add = await UploadAsync(workshop.Id, PdfOf(10), "notes.pdf", "application/pdf");

        // Assert
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        add.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task a_file_larger_than_the_rules_of_a_workshop_allow_is_refused_and_does_not_get_to_storage()
    {
        // Arrange
        var (tenant, workshop) = await AddWorkshopAndSignInAsync("Admin");
        var rules = WorkshopAttachment.UploadRules;

        // Act
        var result = await UploadAsync(workshop.Id, PdfOf(checked((int)rules.MaxSizeBytes + 1)), "handout.pdf", "application/pdf");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var problem = (await result.Content.ReadFromJsonAsync<ValidationProblemDetails>()).ShouldNotBeNull();
        problem.Errors["sizeBytes"].ShouldBe([rules.FileTooLargeMessage]);
        (await ObjectKeysOfAsync(tenant, workshop)).ShouldBeEmpty();
    }

    [Test]
    public async Task a_file_whose_bytes_do_not_match_its_name_is_refused_and_does_not_get_to_storage()
    {
        // Arrange
        var (tenant, workshop) = await AddWorkshopAndSignInAsync("Admin");

        // Act
        var result = await UploadAsync(workshop.Id, SampleFiles.OfLength(SampleFiles.Png, 512), "handout.pdf", "application/pdf");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var problem = (await result.Content.ReadFromJsonAsync<ValidationProblemDetails>()).ShouldNotBeNull();
        problem.Errors["fileName"].ShouldBe([FileType.Png.ExtensionMismatchMessage]);
        (await ObjectKeysOfAsync(tenant, workshop)).ShouldBeEmpty();
    }

    [Test]
    public async Task a_file_of_a_type_that_a_workshop_does_not_take_is_refused()
    {
        // Arrange
        var (tenant, workshop) = await AddWorkshopAndSignInAsync("Admin");

        // Act
        var result = await UploadAsync(workshop.Id, SampleFiles.Html, "kiln.png", "image/png");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var problem = (await result.Content.ReadFromJsonAsync<ValidationProblemDetails>()).ShouldNotBeNull();
        problem.Errors["mediaType"].ShouldBe([WorkshopAttachment.UploadRules.TypeNotAllowedMessage]);
        (await ObjectKeysOfAsync(tenant, workshop)).ShouldBeEmpty();
    }

    [Test]
    public async Task the_list_gives_the_upload_rules_of_a_workshop()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("User");
        var rules = WorkshopAttachment.UploadRules;

        // Act
        var result = await ListAsync(workshop.Id);

        // Assert
        ((long)result.UploadRules.MaxSizeBytes).ShouldBe(rules.MaxSizeBytes);
        result.UploadRules.FileTypes.Select(t => t.Name).ShouldBe(rules.FileTypes.Select(t => t.Name));
        result.UploadRules.FileTypes.Select(t => t.MediaType).ShouldBe(rules.FileTypes.Select(t => t.MediaType));
        result.UploadRules.FileTypes.Select(t => string.Join(" ", t.Extensions))
            .ShouldBe(rules.FileTypes.Select(t => string.Join(" ", t.Extensions)));
    }

    [Test]
    public async Task an_empty_file_is_refused()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("Admin");

        // Act
        var result = await UploadAsync(workshop.Id, [], "empty.pdf", "application/pdf");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var problem = (await result.Content.ReadFromJsonAsync<ValidationProblemDetails>()).ShouldNotBeNull();
        problem.Errors["sizeBytes"].ShouldBe(["The file is empty. Choose a file that has content."]);
    }

    [Test]
    public async Task a_failed_save_shows_no_file_and_leaves_its_object_to_the_sweep()
    {
        // Arrange
        var (tenant, workshop) = await AddWorkshopAndSignInAsync("Admin");
        TestingWebApplicationFactory.Instance.FailingSaves
            .ArmWhere(e => e is WorkshopAttachment a && a.WorkshopId == workshop.Id);

        // Act
        var result = await UploadAsync(workshop.Id, PdfOf(100), "notes.pdf", "application/pdf");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        (await ListAsync(workshop.Id)).Attachments.ShouldBeEmpty();
        (await ObjectKeysOfAsync(tenant, workshop)).ShouldHaveSingleItem(
            "A save can throw while its COMMIT lands, so only the sweep of the bucket deletes an object that no row names.");
    }

    [Test]
    public async Task a_save_that_fails_after_its_commit_keeps_the_object_of_the_saved_row()
    {
        // Arrange
        var (_, workshop) = await AddWorkshopAndSignInAsync("Admin");
        TestingWebApplicationFactory.Instance.FailingSaves
            .ArmAfterCommitWhere(e => e is WorkshopAttachment a && a.WorkshopId == workshop.Id);
        var bytes = PdfOf(100);

        // Act
        var result = await UploadAsync(workshop.Id, bytes, "notes.pdf", "application/pdf");

        // Assert
        result.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        var saved = (await ListAsync(workshop.Id)).Attachments.ShouldHaveSingleItem();
        var download = await Storage.GetAsync(saved.DownloadUrl);
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync()).ShouldBe(bytes);
    }

    private async Task<HttpResponseMessage> UploadAsync(string workshopId, byte[] bytes, string fileName, string contentType)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "file", fileName);
        return await FactoryClient.PostAsync(ApiRoutes.Workshops.Attachments(workshopId), form);
    }

    private async Task<AttachmentListDto> ListAsync(string workshopId)
    {
        var result = await FactoryClient.GetRequestAsync(ApiRoutes.Workshops.Attachments(workshopId));
        result.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await result.Content.ReadFromJsonAsync<AttachmentListDto>()).ShouldNotBeNull();
    }

    private static async Task<List<string>> ObjectKeysOfAsync(Tenant tenant, Workshop workshop)
    {
        var storage = TestingWebApplicationFactory.Instance.Storage;
        using var client = storage.CreateClient();
        var page = await client.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = storage.BucketName,
            Prefix = $"tenants/{tenant.Id}/workshops/{workshop.Id}/",
        });
        return page.S3Objects?.Select(o => o.Key).ToList() ?? [];
    }

    /// <summary>
    /// The status of a URL once storage no longer has its object, or the last status after 30 seconds. The delete
    /// worker deletes the object after the row delete, at its next run.
    /// </summary>
    private static async Task<HttpStatusCode> StatusOnceGoneAsync(string url)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (true)
        {
            var status = (await Storage.GetAsync(url)).StatusCode;
            if (status == HttpStatusCode.NotFound || DateTimeOffset.UtcNow > deadline)
                return status;
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
    }

    private static byte[] PdfOf(int length) => SampleFiles.OfLength(SampleFiles.Pdf, length);

    private async Task<(Tenant Tenant, Workshop Workshop)> AddWorkshopAndSignInAsync(string role)
    {
        await StartGraph()
            .AddTenant(out var tenant)
            .AddUser(out var user, u => u.Role = role)
            .Under(tenant).AddVenue(out _).AddWorkshop(out var workshop)
            .BuildAsync();
        FactoryClient.SignInAsAppUser(user.Identifier);
        return (tenant, workshop);
    }

    private async Task<(Workshop Workshop, Workshop Other)> AddTwoWorkshopsAndSignInAsync()
    {
        await StartGraph()
            .AddTenant(out var tenant)
            .AddUser(out var user, u => u.Role = "Admin")
            .Under(tenant).AddVenue(out var venue).AddWorkshop(out var workshop)
            .Under(venue).AddWorkshop(out var other)
            .BuildAsync();
        FactoryClient.SignInAsAppUser(user.Identifier);
        return (workshop, other);
    }

    private async Task<(User Organizer, User OtherManager, WorkshopDto Workshop)> AddOrganizedWorkshopAsync()
    {
        TestGraph.Start(out _)
            .AddTenant(out var tenant)
            .AddUsers(out var users, u => u.Role = "User", u => u.Role = "User")
            .Under(tenant).AddVenue(out var venue);
        users[0].AddPermission(Permission.ManageWorkshops());
        users[1].AddPermission(Permission.ManageWorkshops());
        await InsertAsync(tenant);
        await InsertAsync(users);
        await InsertAsync(venue);

        FactoryClient.SignInAsAppUser(users[0].Identifier);
        var result = await FactoryClient.PostJsonRequestAsync(ApiRoutes.Workshops.Create,
            FakeWorkshopForCreationDto.New.WithVenueId(venue.Id).Create());
        result.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (users[0], users[1], (await result.Content.ReadFromJsonAsync<WorkshopDto>()).ShouldNotBeNull());
    }
}
