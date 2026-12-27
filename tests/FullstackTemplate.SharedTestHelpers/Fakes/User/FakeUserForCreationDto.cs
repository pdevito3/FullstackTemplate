namespace FullstackTemplate.SharedTestHelpers.Fakes.User;

using FullstackTemplate.Server.Domain.Users.Dtos;
using LeanFake;

[Fake<UserForCreationDto>(typeof(UserRules))]
public sealed partial class FakeUserForCreationDto
{
    private static string? TenantId(Gen g) => null;
}
