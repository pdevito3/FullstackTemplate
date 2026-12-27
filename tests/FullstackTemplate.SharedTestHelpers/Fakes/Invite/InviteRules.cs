namespace FullstackTemplate.SharedTestHelpers.Fakes.Invite;

using FullstackTemplate.Server.Domain.Users;
using LeanFake;

/// <summary>
/// The one definition of a realistic invite. Each method is named for the property that it fills.
/// The shape fakes and the entity graph blueprint use these methods, so a change here reaches all of them.
/// </summary>
public static class InviteRules
{
    public static string Role(Gen g) => g.PickRandom(UserRole.ListNames());

    public static string Email(Gen g) => g.Internet.Email();

    // The default of the spec: the link is the secret, so an invite does not require an email match
    public static bool RequireEmailMatch(Gen g) => false;
}
