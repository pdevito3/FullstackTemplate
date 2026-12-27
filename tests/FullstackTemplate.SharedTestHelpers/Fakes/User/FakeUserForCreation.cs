namespace FullstackTemplate.SharedTestHelpers.Fakes.User;

using FullstackTemplate.Server.Domain.Users.Models;
using LeanFake;

[Fake<UserForCreation>(typeof(UserRules))]
public sealed partial class FakeUserForCreation
{
    private static string? Id(Gen g) => null;

    private static string TenantId(Gen g) => TestContext.DefaultTenantId;
}
