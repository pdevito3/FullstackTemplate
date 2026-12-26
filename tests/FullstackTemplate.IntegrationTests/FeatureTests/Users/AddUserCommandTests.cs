namespace FullstackTemplate.IntegrationTests.FeatureTests.Users;

using FullstackTemplate.Server.Domain;
using FullstackTemplate.Server.Domain.EmailAddresses;
using FullstackTemplate.Server.Domain.Tenants;
using FullstackTemplate.Server.Domain.Tenants.Features;
using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Domain.Users.Features;
using FullstackTemplate.Server.Exceptions;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.Fakes.User;
using Microsoft.EntityFrameworkCore;
using Shouldly;

public class AddUserCommandTests : TestBase
{
    [Test]
    public async Task can_add_new_user_to_db()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var fakeUserDto = FakeUserForCreationDto.New.Create();

        // Act
        var command = new AddUser.Command(fakeUserDto);
        var userReturned = await testingServiceScope.SendAsync(command);

        // Assert
        var userInDb = await testingServiceScope.ExecuteDbContextAsync(db =>
            db.Users.FirstOrDefaultAsync(u => u.Id == userReturned.Id));

        userInDb.ShouldNotBeNull();
        userInDb.FirstName.ShouldBe(fakeUserDto.FirstName);
        userInDb.LastName.ShouldBe(fakeUserDto.LastName);
        userInDb.Email.Value.ShouldBe(fakeUserDto.Email);
        userInDb.Username.ShouldBe(fakeUserDto.Username);
        userInDb.Identifier.ShouldBe(fakeUserDto.Identifier);
        userInDb.TenantId.ShouldBe(TestFixture.DefaultTenant.Id);
    }

    [Test]
    public async Task can_add_a_user_whose_text_fills_each_column_with_characters_outside_the_basic_plane()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        static string Emoji(int count) => string.Concat(Enumerable.Repeat("\U0001F600", count));
        var fakeUserDto = FakeUserForCreationDto.New
            .WithFirstName(Emoji(User.FirstNameMaxLength))
            .WithLastName(Emoji(User.LastNameMaxLength))
            .WithIdentifier(Emoji(User.IdentifierMaxLength))
            .WithUsername(Emoji(User.UsernameMaxLength))
            .WithEmail(Emoji(EmailAddress.MaxLength - "@example.com".Length) + "@example.com")
            .Create();

        // Act
        var userReturned = await testingServiceScope.SendAsync(new AddUser.Command(fakeUserDto));

        // Assert
        var userInDb = await testingServiceScope.ExecuteDbContextAsync(db =>
            db.Users.FirstOrDefaultAsync(u => u.Id == userReturned.Id));

        userInDb.ShouldNotBeNull();
        userInDb.FirstName.ShouldBe(fakeUserDto.FirstName);
        userInDb.LastName.ShouldBe(fakeUserDto.LastName);
        userInDb.Identifier.ShouldBe(fakeUserDto.Identifier);
        userInDb.Username.ShouldBe(fakeUserDto.Username);
        userInDb.Email.Value.ShouldBe(fakeUserDto.Email);
    }

    [Test]
    public async Task can_add_user_with_admin_role()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var fakeUserDto = FakeUserForCreationDto.New
            .WithRole("Admin")
            .Create();

        // Act
        var command = new AddUser.Command(fakeUserDto);
        var userReturned = await testingServiceScope.SendAsync(command);

        // Assert
        var userInDb = await testingServiceScope.ExecuteDbContextAsync(db =>
            db.Users
                .Include(u => u.UserRoles)
                .Include(u => u.UserPermissions)
                .FirstOrDefaultAsync(u => u.Id == userReturned.Id));

        userInDb.ShouldNotBeNull();
        userInDb.UserRoles.Select(r => r.Role.Value).ShouldBe(["Admin"]);
        userInDb.UserPermissions.ShouldNotBeEmpty();
        userInDb.HasPermission(Permission.ManageTenant()).ShouldBeTrue();
    }

    [Test]
    public async Task can_add_user_with_user_role()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var fakeUserDto = FakeUserForCreationDto.New
            .WithRole("User")
            .Create();

        // Act
        var command = new AddUser.Command(fakeUserDto);
        var userReturned = await testingServiceScope.SendAsync(command);

        // Assert
        var userInDb = await testingServiceScope.ExecuteDbContextAsync(db =>
            db.Users
                .Include(u => u.UserRoles)
                .Include(u => u.UserPermissions)
                .FirstOrDefaultAsync(u => u.Id == userReturned.Id));

        userInDb.ShouldNotBeNull();
        userInDb.UserRoles.Select(r => r.Role.Value).ShouldBe(["User"]);
        userInDb.UserPermissions.ShouldBeEmpty();
    }

    [Test]
    public async Task cannot_add_user_to_another_tenant()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        await testingServiceScope.StartGraph(out _)
            .AddTenant(out var otherTenant)
            .BuildAsync();
        var fakeUserDto = FakeUserForCreationDto.New
            .WithTenantId(otherTenant.Id)
            .Create();

        // Act
        var act = () => testingServiceScope.SendAsync(new AddUser.Command(fakeUserDto));

        // Assert
        await act.ShouldThrowAsync<ForbiddenAccessException>();
    }

    [Test]
    public async Task user_with_no_user_record_cannot_add_user()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        testingServiceScope.SetUserWithDefaults(identifier: $"unknown-{Guid.NewGuid()}");
        var fakeUserDto = FakeUserForCreationDto.New.Create();

        // Act
        var act = () => testingServiceScope.SendAsync(new AddUser.Command(fakeUserDto));

        // Assert
        await act.ShouldThrowAsync<ForbiddenAccessException>();
    }

    [Test]
    public async Task cannot_add_user_to_an_unknown_tenant()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        testingServiceScope.SetMachineClient(TestFixture.TrustedMachineClientId);
        var fakeUserDto = FakeUserForCreationDto.New
            .WithTenantId(EntityId.New(Tenant.IdPrefix))
            .Create();

        // Act
        var act = () => testingServiceScope.SendAsync(new AddUser.Command(fakeUserDto));

        // Assert
        var exception = await act.ShouldThrowAsync<ValidationException>();
        exception.Message.ShouldContain("The tenant does not exist.");
        await ShouldHaveNoUserAsync(testingServiceScope, fakeUserDto.Identifier);
    }

    [Test]
    public async Task cannot_add_user_to_a_soft_deleted_tenant()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        testingServiceScope.SetMachineClient(TestFixture.TrustedMachineClientId);
        await testingServiceScope.StartGraph(out _)
            .AddTenant(out var tenant)
            .BuildAsync();
        await testingServiceScope.SendAsync(new DeleteTenant.Command(tenant.Id));
        var fakeUserDto = FakeUserForCreationDto.New
            .WithTenantId(tenant.Id)
            .Create();

        // Act
        var act = () => testingServiceScope.SendAsync(new AddUser.Command(fakeUserDto));

        // Assert
        var exception = await act.ShouldThrowAsync<ValidationException>();
        exception.Message.ShouldContain("The tenant does not exist.");
        await ShouldHaveNoUserAsync(testingServiceScope, fakeUserDto.Identifier);
    }

    [Test]
    public async Task queues_domain_event_on_create()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var fakeUserDto = FakeUserForCreationDto.New.Create();

        // Act
        var command = new AddUser.Command(fakeUserDto);
        var userReturned = await testingServiceScope.SendAsync(command);

        // Assert
        userReturned.ShouldNotBeNull();
        userReturned.Id.ShouldStartWith($"{User.IdPrefix}_");
    }

    [Test]
    public async Task can_add_a_user_with_the_identifier_of_a_deleted_user()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var deleted)
            .BuildAsync();
        await testingServiceScope.SendAsync(new DeleteUser.Command(deleted.Id));
        var fakeUserDto = FakeUserForCreationDto.New.WithIdentifier(deleted.Identifier).Create();

        // Act
        var userReturned = await testingServiceScope.SendAsync(new AddUser.Command(fakeUserDto));

        // Assert
        userReturned.Id.ShouldNotBe(deleted.Id);
        userReturned.Identifier.ShouldBe(deleted.Identifier);
    }

    [Test]
    public async Task cannot_add_a_user_with_the_identifier_of_a_live_user_in_another_tenant()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        await testingServiceScope.StartGraph(out _)
            .AddTenant(out _)
            .AddUser(out var otherTenantUser)
            .BuildAsync();
        var fakeUserDto = FakeUserForCreationDto.New.WithIdentifier(otherTenantUser.Identifier).Create();

        // Act
        var act = () => testingServiceScope.SendAsync(new AddUser.Command(fakeUserDto));

        // Assert
        var exception = await act.ShouldThrowAsync<ConflictException>();
        exception.Message.ShouldBe("A user with this identifier already exists.");
    }

    private static async Task ShouldHaveNoUserAsync(TestingServiceScope testingServiceScope, string identifier)
    {
        var userExists = await testingServiceScope.ExecuteDbContextAsync(db =>
            db.Users.IgnoreQueryFilters().AnyAsync(u => u.Identifier == identifier));
        userExists.ShouldBeFalse();
    }
}
