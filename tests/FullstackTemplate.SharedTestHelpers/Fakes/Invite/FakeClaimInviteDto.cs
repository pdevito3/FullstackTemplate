namespace FullstackTemplate.SharedTestHelpers.Fakes.Invite;

using FullstackTemplate.Server.Domain.Invites.Dtos;
using LeanFake;
using User;

[Fake<ClaimInviteDto>(typeof(UserRules))]
public sealed partial class FakeClaimInviteDto;
