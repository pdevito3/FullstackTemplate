namespace FullstackTemplate.FunctionalTests.FunctionalTests.Access;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

public class EndpointAuthorizationMetadataTests
{
    // The Server has no fallback policy, so a route with no authorization metadata is open to each caller
    private static readonly Dictionary<string, string> RoutesWithNoAccessMetadata = new()
    {
        ["/health"] = "The readiness probe of the host. It shows no tenant data.",
        ["/alive"] = "The liveness probe of the host. It shows no tenant data.",
    };

    // gRPC maps these routes for an unknown service or method. They only give the Unimplemented status.
    private const string GrpcUnimplementedRouteSuffix = "{unimplementedMethod:grpcunimplemented}";

    [Test]
    public void each_endpoint_requires_authorization_or_allows_anonymous_callers()
    {
        // Arrange
        var endpoints = TestingWebApplicationFactory.Instance.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToList();

        // Act
        var open = endpoints
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is null && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Where(e => !RoutesWithNoAccessMetadata.ContainsKey(e.RoutePattern.RawText ?? ""))
            .Where(e => e.RoutePattern.RawText?.EndsWith(GrpcUnimplementedRouteSuffix, StringComparison.Ordinal) != true)
            .Select(e => $"{e.DisplayName} ({e.RoutePattern.RawText}): it states no access, so each caller with no token can "
                + "call it. Add .RequireAuthorization() or .AllowAnonymous() to the Map call of the endpoint, or [Authorize] "
                + "to its gRPC service.")
            .ToList();

        // Assert
        endpoints.ShouldNotBeEmpty();
        open.ShouldBeEmpty();
    }
}
