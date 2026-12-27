namespace FullstackTemplate.SharedTestHelpers.Fakes.User;

using FullstackTemplate.Server.Domain.Users.Models;
using LeanFake;

[Fake<UserForUpdate>(typeof(UserRules))]
public sealed partial class FakeUserForUpdate
{
    private static uint Version(Gen g) => 0;
}
