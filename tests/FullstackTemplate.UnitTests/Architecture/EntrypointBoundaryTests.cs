namespace FullstackTemplate.UnitTests.Architecture;

using FullstackTemplate.ArchitectureFixtures;
using Shouldly;

/// <summary>
/// The Server is one project, and an adapter lives in the folder of its feature, next to the core. So no project
/// reference and no folder keeps the transports out of the core. <see cref="BoundaryScanner"/> enforces these rules
/// by type instead. The rules run on the Server, which must pass, and on <c>FullstackTemplate.ArchitectureFixtures</c>,
/// which has one violation for each rule and each place that the scan reads, so a broken scan cannot pass with no
/// results.
/// </summary>
public class EntrypointBoundaryTests
{
    /// <summary>
    /// The host wiring of the Server, outside <c>Program</c>. <c>HostExtensions</c> adds OpenTelemetry, Serilog, and
    /// the health checks of the host, and it maps the health endpoints. So it uses <c>HttpContext</c>,
    /// <c>PathString</c>, and the routing types, the same as <c>Program</c>.
    /// </summary>
    private static readonly string[] ServerCompositionRoot =
    [
        "FullstackTemplate.Server.Resources.Extensions.HostExtensions",
    ];

    /// <summary>
    /// The transport types that the core of the Server can use. <c>ConfigureServices</c> gets a
    /// <c>WebApplicationBuilder</c>, but that type is in <c>Microsoft.AspNetCore.Builder</c>, so it needs no entry.
    /// </summary>
    private static readonly string[] ServerAllowedTransportTypes = [];

    private static readonly Lazy<BoundaryScanner> Server = new(() => new BoundaryScanner(
        typeof(FullstackTemplate.Server.Resources.PagedList).Assembly,
        "FullstackTemplate.Server",
        ServerCompositionRoot,
        ServerAllowedTransportTypes));

    private static readonly Lazy<BoundaryScanner> Fixtures = new(() => new BoundaryScanner(
        typeof(FixtureMarker).Assembly,
        FixtureMarker.RootNamespace,
        allowedTransportTypes: [FixtureMarker.AllowedTransportType]));

    [Test]
    public void core_does_not_use_a_transport_library()
    {
        // Act & Assert
        Server.Value.CoreThatUsesATransport().ShouldBeEmpty(
            "Move the transport code to an adapter in the feature folder, or map the transport type to a core type in the adapter.");
    }

    [Test]
    public void core_does_not_use_an_adapter_or_the_shared_plumbing()
    {
        // Act & Assert
        Server.Value.CoreThatUsesAnEntrypoint().ShouldBeEmpty(
            "A feature, a service, or the database must not depend on an entrypoint. Move the shared code to the core.");
    }

    [Test]
    public void adapters_do_not_use_the_database()
    {
        // Act & Assert
        Server.Value.AdaptersThatUseTheDatabase().ShouldBeEmpty(
            "An adapter sends a MediatR request. The handler reads and writes the database.");
    }

    [Test]
    public void only_an_entrypoint_creates_a_command_that_runs_again_when_raced()
    {
        // Act & Assert
        Server.Value.CoreThatCreatesARunAgainRequest().ShouldBeEmpty(
            "A run again discards each tracked change of the scope, also those of the handler that sent the command. " +
            "Send the command from an entrypoint, or call the domain method of the command in the handler.");
    }

    [Test]
    public void endpoints_are_colocated_named_and_typed()
    {
        // Act & Assert
        Server.Value.EndpointFaults().ShouldBeEmpty(
            "Each line names the fix. An endpoint is a public sealed [Feature]Endpoint in " +
            "Domain/[Entity]s/Features/[Feature]/[Feature].Http.cs, next to [Feature].cs. See docs/backend/endpoints.md.");
    }

    [Test]
    public void mcp_tools_are_colocated_named_and_described()
    {
        // Act & Assert
        Server.Value.ToolFaults().ShouldBeEmpty(
            "Each line names the fix. A tool type is a public static [Feature]Tool in " +
            "Domain/[Entity]s/Features/[Feature]/[Feature].Mcp.cs, next to [Feature].cs. See docs/backend/endpoints.md.");
    }

    [Test]
    public void no_route_id_has_a_constraint()
    {
        // Act & Assert
        Server.Value.RouteIdsWithAConstraint().ShouldBeEmpty(
            "Remove the constraint from the ID in the route, such as {id:int}. The handler gives the 404 with its " +
            "problem details, and a validator checks the shape.");
    }

    [Test]
    public void handlers_check_the_permission_before_the_first_query()
    {
        // Act & Assert
        Server.Value.HandlersThatQueryBeforeTheCheck().ShouldBeEmpty(
            "A caller without the permission must get a 403 for any ID, not a 404 that tells it the row does not exist. " +
            "Move the Require call of Caller or IPermissionGuard above the first read of a DbSet in Handle.");
    }

    [Test]
    public void adapters_do_not_check_a_permission()
    {
        // Act & Assert
        Server.Value.AdaptersThatCheckAPermission().ShouldBeEmpty(
            "An adapter sends a MediatR request and checks nothing, so each entrypoint gets the same check. Remove the " +
            "Caller or IPermissionGuard use from the adapter, and require the permission in the handler.");
    }

    [Test]
    public void adapters_do_not_catch_an_exception()
    {
        // Act & Assert
        Server.Value.AdaptersThatCatch().ShouldBeEmpty(
            "An adapter lets each exception go, so each entrypoint gives the same response. Remove the try and catch " +
            "from the adapter. The exception handler of the transport maps each domain exception to its response.");
    }

    [Test]
    public void a_command_that_runs_again_saves_once()
    {
        // Act & Assert
        Server.Value.RunAgainHandlersThatSaveMoreThanOnce().ShouldBeEmpty(
            "Make each change of the command, then call SaveChangesAsync one time at the end of the handler. A run again " +
            "discards the tracked changes, so a first save that committed runs again.");
    }

    [Test]
    public void a_handler_takes_at_most_one_root_lock()
    {
        // Act & Assert
        Server.Value.HandlersThatTakeMoreThanOneLock().ShouldBeEmpty(
            "Do all the work that needs the lock in one RootLock.Tenant.RunSharedAsync or RunExclusiveAsync call.");
    }

    [Test]
    public void only_an_entrypoint_creates_a_command_whose_handler_takes_a_lock()
    {
        // Act & Assert
        Server.Value.CoreThatCreatesALockingRequest().ShouldBeEmpty(
            "MediatR runs the handler in the scope of the sender, so a sender that holds a lock or a transaction waits " +
            "on itself. Send the command from an entrypoint, or call the domain method in the handler.");
    }

    [Test]
    public void each_kind_of_server_type_is_found()
    {
        // Act
        var adapters = Server.Value.AdapterNames();

        // Assert
        adapters.ShouldContain("FullstackTemplate.Server.Domain.Tenants.Features.AddTenantEndpoint");
        adapters.ShouldContain("FullstackTemplate.Server.Domain.Tenants.Features.AddTenantTool");
        adapters.ShouldContain("FullstackTemplate.Server.Domain.Tenants.Grpc.V1.TenantsGrpcService");
        adapters.ShouldContain("FullstackTemplate.Server.Domain.Tenants.Grpc.V1.TenantGrpcMappings");
        Server.Value.GrpcContractNamespaces().ShouldContain("FullstackTemplate.Server.Domain.Tenants.Grpc.V1");

        var core = Server.Value.CoreNames();
        core.ShouldContain("FullstackTemplate.Server.Databases.AppDbContext");
        core.ShouldContain("FullstackTemplate.Server.Domain.Tenants.Features.AddTenant");
        core.ShouldContain("FullstackTemplate.Server.Domain.Users.CurrentUserService");
        core.ShouldNotContain("FullstackTemplate.Server.Domain.Tenants.Grpc.V1.TenantsReflection");
    }

    [Test]
    public void rule_1_finds_each_kind_of_transport_use()
    {
        // Act & Assert
        Fixtures.Value.CoreThatUsesATransport().ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithAsyncTransportUse",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithGenericConstraint`1",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithHttpResult",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithMethodGenericConstraint",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithNamedAttributeArgument",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithReturnAttribute",
        ]);
    }

    [Test]
    public void rule_2_finds_core_that_uses_an_entrypoint()
    {
        // Act & Assert
        Fixtures.Value.CoreThatUsesAnEntrypoint().ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithAdapter",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithGrpcContract",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithSharedPlumbing",
        ]);
    }

    [Test]
    public void rule_3_finds_adapters_that_use_the_database()
    {
        // Act & Assert
        Fixtures.Value.AdaptersThatUseTheDatabase().ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Adapters.EndpointWithDatabase",
            "FullstackTemplate.ArchitectureFixtures.Adapters.GrpcServiceWithDatabase",
            "FullstackTemplate.ArchitectureFixtures.Adapters.ToolWithDatabase",
            "FullstackTemplate.ArchitectureFixtures.Contract.Grpc.V1.HandWrittenGrpcMappings",
            "FullstackTemplate.ArchitectureFixtures.Resources.Entrypoints.PlumbingWithDatabase",
        ]);
    }

    [Test]
    public void rule_4_finds_core_that_creates_a_command_that_runs_again()
    {
        // Act & Assert
        Fixtures.Value.CoreThatCreatesARunAgainRequest().ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithAsyncRunAgainCommand",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithRunAgainCommand",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithRunAgainCopy",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithRunAgainStructInPlace",
            "FullstackTemplate.ArchitectureFixtures.Core.CoreWithRunAgainStructOfDefault",
            "FullstackTemplate.ArchitectureFixtures.Core.RunAgainCommandWithFactory",
        ]);
    }

    private static bool InTheThingsFixtures(string problem)
        => problem.StartsWith("FullstackTemplate.ArchitectureFixtures.Domain.Things.", StringComparison.Ordinal);

    [Test]
    public void rule_5_finds_an_endpoint_out_of_place_or_out_of_shape()
    {
        // Act & Assert
        Fixtures.Value.EndpointFaults().Where(InTheThingsFixtures).ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LooseThingEndpoint: make Accept return a Task of a typed result, such as Task<Ok<TDto>> or Task<Results<Ok<TDto>, NotFound>>",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LooseThingEndpoint: make Handle return a Task of a typed result, such as Task<Ok<TDto>> or Task<Results<Ok<TDto>, NotFound>>",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LooseThingEndpoint: make the endpoint sealed",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LooseThingEndpoint: move the adapter to Features/LooseThing/LooseThing.Http.cs",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LooseThingEndpoint: put the static class LooseThing with its request and handler in Features/LooseThing/LooseThing.cs, in the namespace FullstackTemplate.ArchitectureFixtures.Domain.Things.Features",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ThingRoutes: make Count return a Task of a typed result, such as Task<Ok<TDto>> or Task<Results<Ok<TDto>, NotFound>>",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ThingRoutes: make the lambda of Map return a Task of a typed result, such as Task<Ok<TDto>> or Task<Results<Ok<TDto>, NotFound>>",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ThingRoutes: name the adapter [Feature]Endpoint",
        ]);
    }

    [Test]
    public void rule_6_finds_a_tool_out_of_place_or_out_of_shape()
    {
        // Act & Assert
        Fixtures.Value.ToolFaults().Where(InTheThingsFixtures).ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ShapelessThingTool.Handle: add [Description] to the parameter filter",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ShapelessThingTool.Handle: add [Description] to the parameter ids",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ShapelessThingTool.Handle: add [Description] to the tool",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ShapelessThingTool.Handle: return one object, such as McpPage<TDto>, not a list",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ShapelessThingTool.Handle: set UseStructuredContent = true on [McpServerTool]",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ShapelessThingTool: move the adapter to Features/ShapelessThing/ShapelessThing.Mcp.cs",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ShapelessThingTool: put the static class ShapelessThing with its request and handler in Features/ShapelessThing/ShapelessThing.cs, in the namespace FullstackTemplate.ArchitectureFixtures.Domain.Things.Features",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ThingTools: name the adapter [Feature]Tool",
        ]);
    }

    [Test]
    public void rule_7_finds_a_route_id_with_a_constraint()
    {
        // Act & Assert
        Fixtures.Value.RouteIdsWithAConstraint().ShouldBe(["/things/{id:int}/loose", "/things/{id}/parts/{partId:guid}"]);
    }

    [Test]
    public void rule_8_finds_a_handler_that_queries_before_the_check()
    {
        // Act & Assert
        Fixtures.Value.HandlersThatQueryBeforeTheCheck().ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Core.Handlers.LoadBeforeTheCheck",
            "FullstackTemplate.ArchitectureFixtures.Core.Handlers.SetBeforeAGuardMethod",
        ]);
    }

    [Test]
    public void rule_9_finds_an_adapter_that_checks_a_permission()
    {
        // Act & Assert
        Fixtures.Value.AdaptersThatCheckAPermission().ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Adapters.Rules.EndpointWithPermissionCheck",
            "FullstackTemplate.ArchitectureFixtures.Adapters.Rules.ToolWithCaller",
        ]);
    }

    [Test]
    public void rule_10_finds_an_adapter_that_catches_or_filters_an_exception()
    {
        // Act & Assert
        Fixtures.Value.AdaptersThatCatch().ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Adapters.Rules.EndpointWithBareCatch",
            "FullstackTemplate.ArchitectureFixtures.Adapters.Rules.EndpointWithCatch",
            "FullstackTemplate.ArchitectureFixtures.Adapters.Rules.ToolWithFilter",
        ]);
    }

    [Test]
    public void rule_11_finds_a_command_that_runs_again_and_saves_twice()
    {
        // Act & Assert
        Fixtures.Value.RunAgainHandlersThatSaveMoreThanOnce()
            .ShouldBe(["FullstackTemplate.ArchitectureFixtures.Core.Handlers.SaveTwice/Handler"]);
    }

    [Test]
    public void rule_12_finds_a_handler_with_two_locks()
    {
        // Act & Assert
        Fixtures.Value.HandlersThatTakeMoreThanOneLock()
            .ShouldBe(["FullstackTemplate.ArchitectureFixtures.Core.Handlers.TwoLocks/Handler"]);
    }

    [Test]
    public void rule_13_finds_core_that_creates_a_locking_command()
    {
        // Act & Assert
        Fixtures.Value.CoreThatCreatesALockingRequest()
            .ShouldBe(["FullstackTemplate.ArchitectureFixtures.Core.Handlers.CoreWithLockingCommand"]);
    }

    [Test]
    public void the_fixtures_sort_each_kind_of_type()
    {
        // Act
        var adapters = Fixtures.Value.AdapterNames();

        // Assert
        adapters.ShouldContain("FullstackTemplate.ArchitectureFixtures.Adapters.CleanEndpoint");
        adapters.ShouldContain("FullstackTemplate.ArchitectureFixtures.Contract.Grpc.V1.HandWrittenGrpcMappings");
        adapters.ShouldNotContain("FullstackTemplate.ArchitectureFixtures.Contract.Grpc.V1.GeneratedMessage");
        Fixtures.Value.GrpcContractNamespaces().ShouldBe(["FullstackTemplate.ArchitectureFixtures.Contract.Grpc.V1"]);

        // A clean core type, and a core type that uses only the allowed transport type, are not in rule 1
        var core = Fixtures.Value.CoreNames();
        core.ShouldContain("FullstackTemplate.ArchitectureFixtures.Core.CleanCore");
        core.ShouldContain("FullstackTemplate.ArchitectureFixtures.Core.CoreWithAllowedTransportType");
    }
}
