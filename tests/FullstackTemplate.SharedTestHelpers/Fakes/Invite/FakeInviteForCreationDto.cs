namespace FullstackTemplate.SharedTestHelpers.Fakes.Invite;

using FullstackTemplate.Server.Domain.Invites.Dtos;
using LeanFake;

[Fake<InviteForCreationDto>(typeof(InviteRules))]
public sealed partial class FakeInviteForCreationDto
{
    // A user invites to their own tenant, so the default request names no tenant.
    private static string? TenantId(Gen g) => null;
}
