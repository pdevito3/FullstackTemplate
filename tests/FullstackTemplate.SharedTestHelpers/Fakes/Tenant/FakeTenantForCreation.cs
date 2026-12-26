namespace FullstackTemplate.SharedTestHelpers.Fakes.Tenant;

using FullstackTemplate.Server.Domain.Tenants.Models;
using LeanFake;

[Fake<TenantForCreation>(typeof(TenantRules))]
public sealed partial class FakeTenantForCreation
{
    // A null ID makes the domain factory generate a new ID.
    private static string? Id(Gen g) => null;
}
