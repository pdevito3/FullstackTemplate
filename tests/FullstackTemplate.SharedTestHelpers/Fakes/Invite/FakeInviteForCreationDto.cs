namespace FullstackTemplate.SharedTestHelpers.Fakes.Invite;

using FullstackTemplate.Server.Domain.Invites.Dtos;
using LeanFake;

[Fake<InviteForCreationDto>(typeof(InviteRules))]
public sealed partial class FakeInviteForCreationDto
{
    private static string? TenantId(Gen g) => null;
}
