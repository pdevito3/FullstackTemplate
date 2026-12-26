namespace FullstackTemplate.SharedTestHelpers.EntityGraphs;

using FullstackTemplate.Server.Domain.Agents;
using FullstackTemplate.Server.Domain.Agents.Models;
using FullstackTemplate.Server.Domain.Invites;
using FullstackTemplate.Server.Domain.Invites.Models;
using FullstackTemplate.Server.Domain.Tenants;
using FullstackTemplate.Server.Domain.Tenants.Models;
using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Domain.Users.Models;
using FullstackTemplate.SharedTestHelpers.EntityGraphs.Core;
using FullstackTemplate.SharedTestHelpers.Fakes.Agent;
using FullstackTemplate.SharedTestHelpers.Fakes.Invite;
using FullstackTemplate.SharedTestHelpers.Fakes.Tenant;
using FullstackTemplate.SharedTestHelpers.Fakes.User;
using LeanFake;

/// <summary>
/// One blueprint per entity. Each factory calls the real domain factory, so every built entity
/// passes the same invariants as production code. Never set entity state any other way.
/// </summary>
/// <remarks>
/// <see cref="GraphGraftAttribute"/> generates <c>AddTenant</c>, <c>AddTenants</c>, <c>AddUser</c>, <c>AddUsers</c>,
/// <c>AddAgent</c>, <c>AddAgents</c>, <c>AddInvite</c>, and <c>AddInvites</c> in <c>BlueprintsGrafts</c>. Child methods compile only after their parent type.
/// Each factory passes the input <c>Id</c> to the creation model. The input <c>Id</c> is null by default, so the entity
/// makes the ID. Set it to give a fixed ID. The domain factory rejects an ID with the wrong prefix.
/// </remarks>
[GraphGraft]
public static class Blueprints
{
    public static readonly InputBlueprint<TestSeed, TenantInput, Tenant> Tenant = Blueprint
        .FromInput<TestSeed, TenantInput, Tenant>(
            () => new(),
            (input, _) => Server.Domain.Tenants.Tenant.Create(new TenantForCreation
            {
                Id = input.Id,
                Name = input.Name!,
            }))
        .Derive(i => i.Name, (_, _) => TenantRules.Name(Gen.Shared));

    /// <summary>A user is a child of a tenant. The tenant id comes from the parent, never from the test.</summary>
    public static readonly ChildInputBlueprint<TestSeed, Tenant, UserInput, User> User = Blueprint
        .ChildFromInput<TestSeed, Tenant, UserInput, User>(
            () => new(),
            (tenant, input, _) => Server.Domain.Users.User.Create(new UserForCreation
            {
                Id = input.Id,
                TenantId = tenant.Id,
                FirstName = input.FirstName!,
                LastName = input.LastName!,
                Identifier = input.Identifier!,
                Email = input.Email!,
                Username = input.Username!,
                Role = input.Role!,
            }))
        .Derive(i => i.FirstName, (_, _) => UserRules.FirstName(Gen.Shared))
        .Derive(i => i.LastName, (_, _) => UserRules.LastName(Gen.Shared))
        .Derive(i => i.Identifier, (_, _) => UserRules.Identifier(Gen.Shared))
        .Derive(i => i.Email, (_, _) => UserRules.Email(Gen.Shared))
        .Derive(i => i.Username, (_, _) => UserRules.Username(Gen.Shared))
        .Derive(i => i.Role, (_, _) => UserRules.Role(Gen.Shared));

    /// <summary>
    /// An agent is a child of a tenant. The tenant id comes from the parent, never from the test. An operator grants
    /// it, so a test can arrange a machine agent and any grant.
    /// </summary>
    public static readonly ChildInputBlueprint<TestSeed, Tenant, AgentInput, Agent> Agent = Blueprint
        .ChildFromInput<TestSeed, Tenant, AgentInput, Agent>(
            () => new(),
            (tenant, input, _) => Server.Domain.Agents.Agent.Create(new AgentForCreation
            {
                Id = input.Id,
                TenantId = tenant.Id,
                Name = input.Name!,
                ClientId = input.ClientId!,
                Mode = input.Mode!,
                Permissions = input.Permissions!,
            }, Caller.AllTenantsManager.Instance))
        .Derive(i => i.Name, (_, _) => AgentRules.Name(Gen.Shared))
        .Derive(i => i.ClientId, (_, _) => AgentRules.ClientId(Gen.Shared))
        .Derive(i => i.Mode, (_, _) => AgentRules.Mode(Gen.Shared))
        .Derive(i => i.Permissions, (_, _) => []);

    /// <summary>
    /// An invite is a child of a tenant. The invite keeps only the hash of its token, so a test that previews or
    /// claims the invite sets <see cref="InviteInput.Token"/> to know the token of the link.
    /// </summary>
    public static readonly ChildInputBlueprint<TestSeed, Tenant, InviteInput, Invite> Invite = Blueprint
        .ChildFromInput<TestSeed, Tenant, InviteInput, Invite>(
            () => new(),
            (tenant, input, _) => Server.Domain.Invites.Invite.Create(new InviteForCreation
            {
                Id = input.Id,
                TenantId = tenant.Id,
                Role = input.Role!,
                Email = input.Email,
                RequireEmailMatch = input.RequireEmailMatch!.Value,
            }, InviteToken.Of(input.Token!), input.CreatedAt!.Value))
        .Derive(i => i.Role, (_, _) => InviteRules.Role(Gen.Shared))
        .Derive(i => i.Email, (_, _) => InviteRules.Email(Gen.Shared))
        .Derive(i => i.RequireEmailMatch, (_, _) => InviteRules.RequireEmailMatch(Gen.Shared))
        .Derive(i => i.Token, (_, _) => InviteToken.New().Value)
        .Derive(i => i.CreatedAt, (_, ctx) => ctx.Now);
}
