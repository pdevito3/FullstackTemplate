namespace FullstackTemplate.IntegrationTests.FeatureTests.Users;

using FullstackTemplate.Server.Domain.Users.Features;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.Fakes.User;
using Microsoft.EntityFrameworkCore;
using Shouldly;

public class UpdateUserCommandTests : TestBase
{
    [Test]
    public async Task can_update_existing_user()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var fakeUser)
            .BuildAsync();

        var updateDto = FakeUserForUpdateDto.New
            .WithFirstName("UpdatedFirst")
            .WithLastName("UpdatedLast")
            .Create() with { Version = fakeUser.Version };

        // Act
        var command = new UpdateUser.Command(fakeUser.Id, updateDto);
        var userReturned = await testingServiceScope.SendAsync(command);

        // Assert
        var userInDb = await testingServiceScope.ExecuteDbContextAsync(db =>
            db.Users.FirstOrDefaultAsync(u => u.Id == fakeUser.Id));

        userInDb.ShouldNotBeNull();
        userInDb.FirstName.ShouldBe("UpdatedFirst");
        userInDb.LastName.ShouldBe("UpdatedLast");
        userReturned.FirstName.ShouldBe("UpdatedFirst");
        userReturned.LastName.ShouldBe("UpdatedLast");
    }

    [Test]
    public async Task can_update_user_email()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var fakeUser)
            .BuildAsync();

        var updateDto = FakeUserForUpdateDto.New
            .WithEmail("newemail@example.com")
            .Create() with { Version = fakeUser.Version };

        // Act
        var command = new UpdateUser.Command(fakeUser.Id, updateDto);
        var userReturned = await testingServiceScope.SendAsync(command);

        // Assert
        var userInDb = await testingServiceScope.ExecuteDbContextAsync(db =>
            db.Users.FirstOrDefaultAsync(u => u.Id == fakeUser.Id));

        userInDb.ShouldNotBeNull();
        userInDb.Email.Value.ShouldBe("newemail@example.com");
    }
}
