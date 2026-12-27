namespace FullstackTemplate.SharedTestHelpers.Fakes.Agent;

using FullstackTemplate.Server.Domain.Agents.Dtos;
using LeanFake;

[Fake<AgentForCreationDto>(typeof(AgentRules))]
public sealed partial class FakeAgentForCreationDto
{
    private static string? TenantId(Gen g) => null;

    private static IReadOnlyList<string> Permissions(Gen g) => [];
}
