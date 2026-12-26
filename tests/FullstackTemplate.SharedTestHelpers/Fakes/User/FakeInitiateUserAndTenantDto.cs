namespace FullstackTemplate.SharedTestHelpers.Fakes.User;

using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Domain.Users.Dtos;
using LeanFake;
using Tenant;

[Fake<InitiateUserAndTenantDto>(typeof(UserRules))]
public sealed partial class FakeInitiateUserAndTenantDto
{
    private static string TenantName(Gen g) => TenantRules.Name(g);

    private static string Role(Gen g) => UserRole.Admin().Value;
}
