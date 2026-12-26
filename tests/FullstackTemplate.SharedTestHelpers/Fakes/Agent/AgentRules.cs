namespace FullstackTemplate.SharedTestHelpers.Fakes.Agent;

using FullstackTemplate.Server.Domain.Agents;
using LeanFake;

/// <summary>
/// The one definition of a realistic agent. Each method is named for the property that it fills.
/// The shape fakes and the entity graph blueprint use these methods, so a change here reaches all of them.
/// </summary>
public static class AgentRules
{
    public static string Name(Gen g) => $"{g.Commerce.ProductName()} assistant";

    public static string ClientId(Gen g) => $"{g.Internet.DomainWord()}-{g.Random.Guid():N}";

    public static string Mode(Gen _) => AgentMode.Delegated().Value;
}
