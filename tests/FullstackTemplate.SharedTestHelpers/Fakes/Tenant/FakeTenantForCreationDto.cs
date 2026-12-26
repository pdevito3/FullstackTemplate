namespace FullstackTemplate.SharedTestHelpers.Fakes.Tenant;

using FullstackTemplate.Server.Domain.Tenants.Dtos;
using LeanFake;

[Fake<TenantForCreationDto>(typeof(TenantRules))]
public sealed partial class FakeTenantForCreationDto;
