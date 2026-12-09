namespace FullstackTemplate.UnitTests.Domain.Attachments;

using FullstackTemplate.Server.Domain.Attachments;
using FullstackTemplate.SharedTestHelpers.Fakes.Attachments;
using Shouldly;

public class ObjectKeyTests
{
    [Test]
    public void a_key_of_the_tenant_ids_and_words_keeps_its_text_and_its_tenant()
    {
        // Act
        var key = new ObjectKey("tenants/ten_1/workshops/wks_2/attachments/wat-3");

        // Assert
        key.Value.ShouldBe("tenants/ten_1/workshops/wks_2/attachments/wat-3");
        key.TenantId.ShouldBe("ten_1");
    }

    [Test]
    [Arguments("tenants/ten_1/customers/ada@example.com")]
    [Arguments("tenants/ten_1/files/Report.pdf")]
    [Arguments("tenants/ten_1/files/ada lovelace")]
    [Arguments("tenants/ten_1/../ten_2/f1")]
    [Arguments("tenants/ten_1//f1")]
    [Arguments("tenants/ten_1/")]
    [Arguments("tenants/ten_1")]
    [Arguments("files/ten_1/f1")]
    [Arguments(null)]
    public void a_key_with_text_that_is_not_an_id_or_a_word_is_refused(string? value)
    {
        // Act
        var act = () => new ObjectKey(value!);

        // Assert
        act.ShouldThrow<ArgumentException>();
    }

    [Test]
    public void a_stored_file_refuses_a_path_with_a_file_name()
    {
        // Arrange
        var upload = SampleFiles.Upload("kiln.png", SampleFiles.Png);

        // Act
        var accept = () => StoredFile.Accept(upload, new UploadRules(8, FileType.Png), "ten_1", "things/a1/kiln.png");

        // Assert
        accept.ShouldThrow<ArgumentException>();
    }
}
