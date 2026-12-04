namespace FullstackTemplate.FunctionalTests.FunctionalTests.Access;

using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FullstackTemplate.Server.Domain;
using FullstackTemplate.Server.Domain.Attachments;
using FullstackTemplate.Server.Domain.Invites;
using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Resources.Entrypoints;
using FullstackTemplate.Server.Resources.Entrypoints.Http;
using FullstackTemplate.Server.Resources.Entrypoints.Mcp;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.Fakes.Attachments;
using FullstackTemplate.SharedTestHelpers.Fakes.User;
// example:start
using FullstackTemplate.Server.Examples.Workshops;
using FullstackTemplate.SharedTestHelpers.Examples.EntityGraphs;
// example:end
using global::Grpc.AspNetCore.Server;
using global::Grpc.Core;
using global::Google.Protobuf;
using global::Google.Protobuf.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenApi;
using Shouldly;
using TestUtilities;
using TestUtilities.AccessSweep;

public class EndpointAccessSweepTests : TestBase
{
    // An entry that matches no entrypoint does no harm, so that the removal of a feature does not break the sweep
    internal static readonly IReadOnlyDictionary<string, Open> OpenToEachMember = new Dictionary<string, Open>
    {
        ["GetTenant"] = new("Each member reads the own tenant. The tenant filter hides each other tenant."),
        ["GetTenantList"] = new("Each member lists the own tenant. The tenant filter hides each other tenant."),
        ["/fullstacktemplate.tenants.v1.TenantsService/GetTenant"] = new("The gRPC method of GetTenant."),
        ["/fullstacktemplate.tenants.v1.TenantsService/ListTenants"] = new("The gRPC method of GetTenantList."),
        ["GetCurrentUser"] = new("Each signed-in caller reads the own identity. It takes no ID and reads no tenant rows."),
        ["GetInvitePreview"] = new("The token in the body is the access, so each signed-in caller with the token of a pending invite reads the preview. An unknown token gives 404."),
        ["ClaimInvite"] = new("The token in the body is the access, and only a caller with no user record can claim (INV-6).", OnlyWithNoUser: true),
        ["get_tenant"] = new("ToolAccessKind.Read. Each member reads the own tenant, and the tenant filter hides the others."),
        ["list_tenants"] = new("ToolAccessKind.Read. Each member lists the own tenant, and the tenant filter hides the others."),
        // example:start
        ["GetVenue"] = new("Each member reads the venues of the own tenant. The tenant filter hides each other tenant."),
        ["GetVenueList"] = new("Each member lists the venues of the own tenant. The tenant filter hides each other tenant."),
        ["GetWorkshop"] = new("Each member reads the workshops of the own tenant. The allowed actions show what the caller can do."),
        ["GetWorkshopList"] = new("Each member lists the workshops of the own tenant. The tenant filter hides each other tenant."),
        ["GetWorkshopAttachments"] = new("Each member reads the files of the workshops of the own tenant. The tenant filter on the workshop hides each other tenant."),
        ["list_workshops"] = new("ToolAccessKind.Read. Each member lists the workshops of the own tenant, and the tenant filter hides the others."),
        ["GetSecureWeatherForecast"] = new("Demo data with no tenant rows. Each signed-in caller gets the same forecast."),
        ["GetWeatherForecast"] = new("Demo of a public endpoint. It has no tenant rows.", Anonymous: true),
        // example:end
        // new-feature:open-to-each-member
    };

    private static readonly Dictionary<string, string> InfrastructureRoutes = new()
    {
        ["/health"] = "The readiness probe of the host. It shows no tenant data.",
        ["/alive"] = "The liveness probe of the host. It shows no tenant data.",
        [$"{EntrypointRegistration.McpPath}/"] = "The MCP transport. The MCP test sweeps each tool behind it.",
        [McpResourceMetadata.Path] = "The public OAuth metadata of the MCP endpoint (RFC 9728). It shows no tenant data.",
    };

    // The sample body of an update sends version 0, so the control call of an update gets the stale-version code
    private static readonly SurfaceCodes HttpCodes = new("403", "404", "409", "409", "401", code => code[0] == '2');
    // /mcp refuses a call with no token before a tool runs. TenantMcpToolTests checks that 401.
    private static readonly SurfaceCodes McpCodes = new("permission_denied", "not_found", "aborted", "already_exists", null, code => code == "ok");
    private static readonly SurfaceCodes GrpcCodes = new(
        nameof(StatusCode.PermissionDenied), nameof(StatusCode.NotFound), nameof(StatusCode.Aborted), nameof(StatusCode.AlreadyExists),
        nameof(StatusCode.Unauthenticated), code => code == nameof(StatusCode.OK));

    private static Assembly ServerAssembly => typeof(EndpointDiscovery).Assembly;

    private static IServiceProvider Services => TestingWebApplicationFactory.Instance.Services;

    [Test]
    public async Task each_http_endpoint_denies_a_member_with_no_permission_and_hides_the_records_of_other_tenants()
    {
        // Arrange
        var scenario = await SweepScenario.AddAsync();
        var document = await OpenApiDocumentTests.LoadDocumentAsync();
        var routes = Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => !IsGrpcRoute(e))
            .ToList();
        var versioned = routes
            .Where(e => e.RoutePattern.RawText?.StartsWith(EndpointDiscovery.VersionedRoutePrefix, StringComparison.Ordinal) == true)
            .ToList();
        var endpoints = versioned
            .Select(e => HttpEntrypoint.From(e, document))
            // A delete runs last, so that a gap in it cannot remove a record that a later call needs
            .OrderBy(e => e.IsDelete)
            .ThenBy(e => e.Method, StringComparer.Ordinal)
            .ThenBy(e => e.Target.Key, StringComparer.Ordinal)
            .ToList();
        var unsweptRoutes = routes.Except(versioned)
            .Where(e => !InfrastructureRoutes.ContainsKey(e.RoutePattern.RawText ?? ""))
            .Select(e => $"{e.DisplayName} ({e.RoutePattern.RawText}): it is outside the versioned group "
                + $"{EndpointDiscovery.VersionedRoutePrefix}, so the sweep does not call it. Map it as an {nameof(IEndpoint)}, "
                + $"or add it to {nameof(InfrastructureRoutes)} with the reason.");
        // Reflection, a test: it reads the type of each handler. The handler of a lambda is on a closure type inside
        // the endpoint type.
        var mappedEndpointTypes = versioned
            .SelectMany(e => TypeAndOuterTypes(e.Metadata.OfType<MethodInfo>().FirstOrDefault()?.DeclaringType))
            .ToHashSet();
        var unmappedEndpointTypes = EndpointDiscovery.EndpointTypes(ServerAssembly)
            .Where(type => !mappedEndpointTypes.Contains(type))
            .Select(type => $"{type.FullName}: it is an {nameof(IEndpoint)}, but the sweep found no versioned endpoint "
                + "with its handler, so the discovery missed it.");

        // Act
        var report = await SweepAsync(scenario, endpoints, e => e.Target, HttpCodes, SendHttpAsync,
            [.. unsweptRoutes, .. unmappedEndpointTypes]);

        // Assert
        report.WriteCoverageTable();
        report.ShouldHaveNoGaps();
    }

    [Test]
    public async Task each_mcp_tool_denies_a_member_with_no_permission_and_hides_the_records_of_other_tenants()
    {
        // Arrange
        var scenario = await SweepScenario.AddAsync();
        var tools = Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection ?? [];
        var entrypoints = tools.Select(McpEntrypoint.From).OrderBy(t => t.Target.Key, StringComparer.Ordinal).ToList();
        var registeredMethods = entrypoints.Select(t => t.MethodName).ToHashSet();
        // Reflection, a test: it finds each method with [McpServerTool] in the Server
        var unregisteredTools = ServerAssembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .Select(McpEntrypoint.NameOfMethod)
            .Where(name => !registeredMethods.Contains(name))
            .Select(name => $"{name}: it has [McpServerTool], but the MCP server has no tool for it, so the sweep did not call it.");
        FactoryClient.SignInAsAppUser(scenario.Own.Member.Identifier);
        await using var client = await CreateMcpClientAsync();

        // Act
        var report = await SweepAsync(scenario, entrypoints, t => t.Target, McpCodes,
            (tool, ids) => CallToolAsync(client, tool, ids), [.. unregisteredTools]);

        // Assert
        report.WriteCoverageTable();
        report.ShouldHaveNoGaps();
    }

    [Test]
    public async Task each_mcp_tool_lets_a_caller_with_only_its_tool_access_see_and_call_it()
    {
        // Arrange
        var tools = (Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection ?? [])
            .Where(tool => tool.Metadata.OfType<ToolAccessAttribute>().Any())
            .OrderBy(tool => tool.ProtocolTool.Name, StringComparer.Ordinal)
            .ToList();
        var gaps = new List<string>();

        // Act
        foreach (var tool in tools)
        {
            var entrypoint = McpEntrypoint.From(tool);
            var access = tool.Metadata.OfType<ToolAccessAttribute>().Single();
            // Each tool gets a tenant of its own, because the test gives its member a permission
            var scenario = await SweepScenario.AddAsync();
            var (signInWithAccess, signInWithNoAccess) = CallersOf(access, scenario.Own);
            var accessName = access.PermissionName ?? access.Kind.ToString();
            var fix = "Give [ToolAccess] of the tool the permission that its handler checks, so that tools/list and the "
                + "call agree with the handler.";

            if (signInWithNoAccess is not null)
            {
                signInWithNoAccess();
                await using var client = await CreateMcpClientAsync();
                if ((await client.ListToolsAsync()).Any(listed => listed.Name == tool.ProtocolTool.Name))
                    gaps.Add($"{tool.ProtocolTool.Name}: a caller with no {accessName} sees it in tools/list. {fix}");
            }

            await signInWithAccess();
            await using (var client = await CreateMcpClientAsync())
            {
                if (!(await client.ListToolsAsync()).Any(listed => listed.Name == tool.ProtocolTool.Name))
                    gaps.Add($"{tool.ProtocolTool.Name}: a caller with only {accessName} does not see it in tools/list. {fix}");
                // With unknown IDs, so that only the permission check of the handler can deny the call. A rule on
                // the record, such as the organizer of a workshop, runs after the load, which gives not_found.
                var outcome = await CallToolAsync(client, entrypoint, scenario.Unknown);
                if (outcome.Code == McpCodes.Forbidden)
                    gaps.Add($"{tool.ProtocolTool.Name}: a caller with only {accessName} gets {outcome.Code} from the "
                        + $"handler ({outcome.Detail}). {fix}");
            }
        }

        // Assert
        tools.ShouldNotBeEmpty();
        gaps.ShouldBeEmpty();
    }

    // A caller with only the access of the tool, and a caller with no such access. Each member of a tenant can read, so a
    // read tool has no caller with no access. The member of the tenant has no permission until the first sign-in gives
    // it the one permission of the tool.
    private (Func<Task> WithAccess, Action? WithNoAccess) CallersOf(ToolAccessAttribute access, TenantRecords tenant)
    {
        void SignInAsMember() => FactoryClient.SignInAsAppUser(tenant.Member.Identifier);

        if (access.PermissionName is { } permission)
        {
            return (async () =>
            {
                await ExecuteDbContextAsync(async db =>
                {
                    var member = await db.Set<User>().Include(u => u.UserPermissions).SingleAsync(u => u.Id == tenant.Member.Id);
                    member.AddPermission(Permission.Of(permission));
                    await db.SaveChangesAsync();
                });
                SignInAsMember();
            }, SignInAsMember);
        }

        return access.Kind switch
        {
            ToolAccessKind.Read => (() =>
            {
                SignInAsMember();
                return Task.CompletedTask;
            }, null),
            ToolAccessKind.ManageAllTenants => (() =>
            {
                FactoryClient.SetFakeBearerToken(new Dictionary<string, object>
                {
                    ["client_id"] = TestingWebApplicationFactory.TrustedMachineClientId,
                });
                return Task.CompletedTask;
            }, () => FactoryClient.SignInAsAppUser(tenant.Admin.Identifier)),
            _ => throw new ArgumentOutOfRangeException(nameof(access), access.Kind, null),
        };
    }

    private static async Task<Outcome> CallToolAsync(McpClient client, McpEntrypoint tool, RecordIds ids)
    {
        try
        {
            var result = await client.CallToolAsync(tool.Target.Key, tool.ArgumentsFor(ids));
            if (result.IsError != true)
                return new Outcome("ok", "");
            var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            var code = result.StructuredContent is { ValueKind: JsonValueKind.Object } content
                && content.TryGetProperty("code", out var property) ? property.GetString() : null;
            return new Outcome(code ?? "tool error", text);
        }
        catch (McpException exception)
        {
            return new Outcome("protocol error", exception.Message);
        }
    }

    [Test]
    public async Task each_grpc_method_denies_a_member_with_no_permission_and_hides_the_records_of_other_tenants()
    {
        // Arrange
        var scenario = await SweepScenario.AddAsync();
        // Reflection, a test: it finds the generated base class of each gRPC service of the Server, and reads the
        // descriptor of the service from the static class that Grpc.Tools generates next to it.
        var descriptors = ServerAssembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .Select(type => type.BaseType?.GetCustomAttribute<BindServiceMethodAttribute>())
            .OfType<BindServiceMethodAttribute>()
            .Select(binding => (Google.Protobuf.Reflection.ServiceDescriptor)binding.BindType.GetProperty("Descriptor")!.GetValue(null)!)
            .DistinctBy(service => service.FullName)
            .SelectMany(service => service.Methods)
            .ToDictionary(method => $"/{method.Service.FullName}/{method.Name}");
        var mapped = Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<GrpcMethodMetadata>() is not null)
            .ToList();
        var methods = mapped
            .Where(e => descriptors.ContainsKey(GrpcEntrypoint.NameOf(e)))
            .Select(e => GrpcEntrypoint.From(e, descriptors[GrpcEntrypoint.NameOf(e)]))
            .OrderBy(m => m.Target.Key, StringComparer.Ordinal)
            .ToList();
        var mappedMethods = mapped.Select(GrpcEntrypoint.NameOf).ToHashSet();
        var methodsWithNoDescriptor = mappedMethods
            .Where(name => !descriptors.ContainsKey(name))
            .Select(name => $"gRPC {name}: it is mapped, but no service of the Server implements it, so the sweep has no "
                + "descriptor to build its request. Implement it in the Server, or sweep it in its own test.");
        var unmappedMethods = descriptors.Keys
            .Where(name => !mappedMethods.Contains(name))
            .Select(name => $"gRPC {name}: the Server implements its service, but no endpoint maps it, so the sweep did not call it.");
        using var channel = CreateGrpcChannel();
        var invoker = channel.CreateCallInvoker();

        // Act
        var report = await SweepAsync(scenario, methods, m => m.Target, GrpcCodes, async (method, ids) =>
        {
            try
            {
                await invoker.AsyncUnaryCall(method.RawMethod, null, new CallOptions(), method.RequestFor(ids));
                return new Outcome(nameof(StatusCode.OK), "");
            }
            catch (RpcException exception)
            {
                return new Outcome(exception.StatusCode.ToString(), exception.Status.Detail);
            }
        }, [.. unmappedMethods, .. methodsWithNoDescriptor]);

        // Assert
        report.WriteCoverageTable();
        report.ShouldHaveNoGaps();
    }

    // Reflection, a test: it walks the outer types of a nested type
    private static IEnumerable<Type> TypeAndOuterTypes(Type? type)
    {
        for (; type is not null; type = type.DeclaringType)
            yield return type;
    }

    // gRPC also maps a route that answers Unimplemented for a method that no service has
    private static bool IsGrpcRoute(RouteEndpoint endpoint)
        => endpoint.Metadata.GetMetadata<GrpcMethodMetadata>() is not null
            || endpoint.RoutePattern.Parameters.Any(p => p.ParameterPolicies.Any(policy => policy.Content == "grpcunimplemented"));

    private async Task<SweepReport> SweepAsync<T>(
        SweepScenario scenario,
        IReadOnlyList<T> entrypoints,
        Func<T, SweepTarget> targetOf,
        SurfaceCodes codes,
        Func<T, RecordIds, Task<Outcome>> send,
        IReadOnlyList<string> discoveryGaps)
    {
        var report = new SweepReport();
        report.Gaps.AddRange(discoveryGaps);
        report.Gaps.AddRange(AccessRules.DuplicateKeyGaps(entrypoints.Select(targetOf)));
        foreach (var entrypoint in entrypoints)
        {
            var target = targetOf(entrypoint);
            var outcomes = new Dictionary<SweepCall, Outcome>();
            try
            {
                foreach (var call in AccessRules.CallsFor(codes, target))
                {
                    var (caller, ids) = await scenario.PartiesOfAsync(call);
                    if (caller is null)
                        FactoryClient.DefaultRequestHeaders.Authorization = null;
                    else
                        FactoryClient.SignInAsAppUser(caller.Identifier);
                    outcomes[call] = await send(entrypoint, ids);
                }
            }
            catch (SweepSetupException exception)
            {
                report.Gaps.Add($"{AccessRules.NameOf(target)}: {exception.Message}");
                continue;
            }

            report.Rows.Add($"{AccessRules.NameOf(target)}: " + string.Join(", ", outcomes.Select(o => $"{o.Key}={o.Value.Code}")));
            report.Gaps.AddRange(AccessRules.Gaps(codes, target, outcomes, OpenToEachMember));
        }
        return report;
    }

    private sealed class SweepReport
    {
        public List<string> Rows { get; } = [];
        public List<string> Gaps { get; } = [];

        public void WriteCoverageTable()
            => Console.WriteLine($"Swept {Rows.Count} entrypoints:{Environment.NewLine}{string.Join(Environment.NewLine, Rows)}");

        public void ShouldHaveNoGaps()
        {
            if (Gaps.Count > 0)
                throw new InvalidOperationException(
                    $"The sweep found {Gaps.Count} access {(Gaps.Count == 1 ? "gap" : "gaps")}:{Environment.NewLine}{string.Join(Environment.NewLine, Gaps)}");
        }
    }

    private sealed record TenantRecords(User Member, User Admin, RecordIds Ids);

    private sealed record SweepScenario(TenantRecords Own, TenantRecords Other, RecordIds Unknown)
    {
        public static async Task<SweepScenario> AddAsync()
        {
            var own = await AddTenantAsync();
            var other = await AddTenantAsync();
            return new SweepScenario(own, other, own.Ids.Unknown());
        }

        public async Task<(User? Caller, RecordIds Ids)> PartiesOfAsync(SweepCall call)
        {
            switch (call)
            {
                case SweepCall.NoUser:
                    return (null, Unknown);
                case SweepCall.MemberWithOwnTenantIds:
                    return (Own.Member, Own.Ids);
                case SweepCall.MemberWithUnknownIds:
                    return (Own.Member, Unknown);
                case SweepCall.AdminWithOtherTenantIds:
                    return (Own.Admin, Other.Ids);
                case SweepCall.AdminWithUnknownIds:
                    return (Own.Admin, Unknown);
                case SweepCall.AdminWithOwnTenantIds:
                    // The control call can change or delete its records, so it gets a tenant of its own
                    var control = await AddTenantAsync();
                    return (control.Admin, control.Ids);
                default:
                    throw new ArgumentOutOfRangeException(nameof(call), call, null);
            }
        }
    }

    /// <param name="IdsByKind">
    /// One record ID for each kind. The kind is the first route segment, or the domain folder of a tool or a gRPC
    /// service, for example <c>users</c>.
    /// </param>
    /// <param name="InviteToken">The token of a pending invite. The sweep puts it in a body property named <c>token</c>.</param>
    private sealed record RecordIds(IReadOnlyDictionary<string, string> IdsByKind, string Identifier, string InviteToken)
    {
        private static readonly string PermissionName = Permission.ListNames()[0];

        public RecordIds Unknown() => new(
            IdsByKind.ToDictionary(kind => kind.Key, kind => EntityId.New(kind.Value[..kind.Value.IndexOf('_')])),
            $"unknown-{Guid.NewGuid():N}",
            Server.Domain.Invites.InviteToken.New().Value);

        /// <summary>The body properties that name a record. A token names no record of a tenant, so it is not in <see cref="NamesARecord"/>.</summary>
        public IReadOnlyDictionary<string, string> BodyValues => new Dictionary<string, string> { ["token"] = InviteToken };

        // A route value that names a record under the record of {id}. Its value is under "<kind>/<name>" in IdsByKind.
        private static readonly HashSet<string> ChildRecordNames =
        [
            // example:start
            "attachmentId",
            // example:end
        ];

        public static bool NamesARecord(string name) => name is "id" or "identifier" || ChildRecordNames.Contains(name);

        public string? ValueFor(string name, string kind) => name switch
        {
            "id" => IdsByKind.TryGetValue(kind, out var id)
                ? id
                : throw new SweepSetupException($"It has an id of the kind '{kind}', which the sweep does not know. "
                    + $"Make a record of this kind in {nameof(AddTenantAsync)} and add its ID under '{kind}'."),
            "identifier" => Identifier,
            _ when ChildRecordNames.Contains(name) => IdsByKind.TryGetValue($"{kind}/{name}", out var childId)
                ? childId
                : throw new SweepSetupException($"It has the route value {{{name}}} under '{kind}', which the sweep does not know. "
                    + $"Make a record of this kind in {nameof(AddTenantAsync)} and add its ID under '{kind}/{name}'."),
            "permission" => PermissionName,
            _ => null,
        };
    }

    private static async Task<TenantRecords> AddTenantAsync()
    {
        var inviteToken = InviteToken.New().Value;
        TestGraph.Start(out _)
            .AddTenant(out var tenant)
            .AddUsers(out var users, u => u.Role = "User", u => u.Role = "Admin", u => u.Role = "User")
            .Under(tenant)
            // example:start
            .AddVenue(out var venue)
            .AddWorkshop(out var workshop)
            .AddWorkshopAttachment(out var attachment)
            .Under(tenant)
            // example:end
            .AddInvite(out var invite, i => i.Token = inviteToken)
            .Under(tenant)
            // new-feature:sweep-graph
            .AddAgent(out var agent);
        var (member, admin, otherUser) = (users[0], users[1], users[2]);
        foreach (var permission in member.UserPermissions.ToList())
            member.RemovePermissionIgnoringLastManager(permission.Permission);
        admin.AddPermissions(Permission.GetAll());
        // example:start
        var offered = (ScheduleDecision.Offered)WorkshopScheduling.Decide(new ScheduleCase(workshop, venue, DateTimeOffset.UtcNow, workshop.Version));
        workshop.Schedule(offered.Start);
        // example:end

        await InsertAsync(tenant);
        await InsertAsync(users);
        await InsertAsync(agent);
        await InsertAsync(invite);
        // example:start
        await InsertAsync(venue);
        await InsertAsync(workshop);
        await InsertAsync(attachment);
        // example:end
        // new-feature:sweep-inserts

        var idsByKind = new Dictionary<string, string>
        {
            ["users"] = otherUser.Id,
            ["agents"] = agent.Id,
            ["tenants"] = tenant.Id,
            ["invites"] = invite.Id,
            // example:start
            ["venues"] = venue.Id,
            ["workshops"] = workshop.Id,
            ["workshops/attachmentId"] = attachment.Id,
            // example:end
            // new-feature:sweep-ids
        };
        return new TenantRecords(member, admin, new RecordIds(idsByKind, otherUser.Identifier, inviteToken));
    }

    // ...Domain.AuditEntries.Features gives audit-entries, and ...Domain.Tenants.Features gives tenants
    private static string KindOfNamespace(string? ns)
    {
        var segments = (ns ?? "").Split('.');
        var root = Array.FindIndex(segments, s => s is "Domain" or "Examples");
        if (root < 0 || root + 1 >= segments.Length)
            return $"{ns} (no Domain or Examples folder)";
        var kind = new StringBuilder();
        foreach (var c in segments[root + 1])
        {
            if (char.IsUpper(c) && kind.Length > 0)
                kind.Append('-');
            kind.Append(char.ToLowerInvariant(c));
        }
        return kind.ToString();
    }

    private async Task<Outcome> SendHttpAsync(HttpEntrypoint endpoint, RecordIds ids)
    {
        // The upload rules of a route are in its handler, not in the OpenAPI document. So a route that takes a file
        // gets a file of each type of the registry until its rules take the type.
        var fileTypes = endpoint.TakesFile ? FileType.All : [FileType.All[0]];
        Outcome? outcome = null;
        foreach (var fileType in fileTypes)
        {
            using var request = endpoint.RequestFor(ids, fileType);
            using var response = await FactoryClient.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            outcome = new Outcome(((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), body.Length > 300 ? body[..300] : body);
            if (!RefusesTheFileType(response, body))
                break;
        }
        return outcome!;
    }

    private static bool RefusesTheFileType(HttpResponseMessage response, string body)
        => response.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity
            && JsonNode.Parse(body)?["errors"]?["mediaType"] is not null;

    private sealed record HttpParameter(string Name, string In, bool Required, JsonNode? Schema);

    private sealed record HttpEntrypoint(
        SweepTarget Target,
        string Method,
        string Path,
        string Kind,
        IReadOnlyList<HttpParameter> Parameters,
        JsonNode? Body,
        JsonNode? FormBody,
        JsonNode Document)
    {
        public bool IsDelete => Method == HttpMethods.Delete;

        public bool TakesFile => FormBody is not null && SchemaSample.RequiredOf(FormBody, Document)
            .Any(name => SchemaSample.IsFile(FormBody["properties"]![name]!, Document));

        public static HttpEntrypoint From(RouteEndpoint endpoint, JsonNode document)
        {
            var route = endpoint.RoutePattern.RawText![EndpointDiscovery.VersionedRoutePrefix.Length..];
            var method = string.Join(",", endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [HttpMethods.Get]);
            var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? $"{method} {route}";
            var target = new SweepTarget(name, $"{method} /{EndpointDiscovery.VersionedRoutePrefix}{route}",
                endpoint.RoutePattern.Parameters.Any(p => RecordIds.NamesARecord(p.Name)));
            var kind = route.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

            var operation = OpenApiDocumentTests.Operations(document)
                .Select(o => (Path: o.Name[(o.Method.Length + 1)..], o.Operation))
                .FirstOrDefault(o => o.Operation["operationId"]?.GetValue<string>() == name);
            if (operation.Operation is null)
                return new HttpEntrypoint(target, method, "", kind, [], null, null, document);

            var parameters = (operation.Operation["parameters"]?.AsArray() ?? [])
                .Select(p => new HttpParameter(
                    p!["name"]!.GetValue<string>(),
                    p["in"]!.GetValue<string>(),
                    p["required"]?.GetValue<bool>() == true,
                    p["schema"]))
                .ToList();
            var content = operation.Operation["requestBody"]?["content"];
            return new HttpEntrypoint(target with { Label = $"{method} {operation.Path}" },
                method, operation.Path, kind, parameters, content?["application/json"]?["schema"],
                content?["multipart/form-data"]?["schema"], document);
        }

        /// <param name="ids">The records that the route values name.</param>
        /// <param name="fileType">The type of the file of a form. A route with no file does not read it.</param>
        public HttpRequestMessage RequestFor(RecordIds ids, FileType fileType)
        {
            if (Method.Contains(',', StringComparison.Ordinal))
                throw new SweepSetupException($"It maps the methods {Method}, and the sweep sends one method. Map one method on each endpoint.");
            if (Path.Length == 0)
                throw new SweepSetupException($"The v1 OpenAPI document has no operation named {Target.Key}.");

            var path = Path;
            foreach (var parameter in Parameters.Where(p => p.In == "path"))
            {
                var value = ids.ValueFor(parameter.Name, Kind)
                    ?? throw new SweepSetupException($"The sweep does not know the route value {{{parameter.Name}}}. "
                        + $"Give it the value of a real record in {nameof(RecordIds)}.{nameof(RecordIds.ValueFor)}. If the value "
                        + $"names a record of a tenant, as a slug can, also add it to {nameof(RecordIds)}.{nameof(RecordIds.NamesARecord)} "
                        + $"and give {nameof(RecordIds)}.{nameof(RecordIds.Unknown)} a value that names no record.");
                path = path.Replace($"{{{parameter.Name}}}", Uri.EscapeDataString(value), StringComparison.Ordinal);
            }

            var query = Parameters
                .Where(p => p is { In: "query", Required: true })
                .Select(p => $"{p.Name}={Uri.EscapeDataString(QueryValueOf(p))}")
                .ToList();
            var request = new HttpRequestMessage(new HttpMethod(Method),
                path.TrimStart('/') + (query.Count > 0 ? $"?{string.Join('&', query)}" : ""));
            if (Body is not null)
                request.Content = new StringContent(BodyFor(ids)?.ToJsonString() ?? "null", Encoding.UTF8, "application/json");
            if (FormBody is not null)
                request.Content = FormFor(FormBody, fileType);
            return request;
        }

        private JsonNode? BodyFor(RecordIds ids)
        {
            var body = SchemaSample.Of(Body!, Document);
            if (body is JsonObject properties)
                foreach (var (name, value) in ids.BodyValues.Where(v => properties.ContainsKey(v.Key)))
                    properties[name] = value;
            return body;
        }

        private MultipartFormDataContent FormFor(JsonNode schema, FileType fileType)
        {
            var form = new MultipartFormDataContent();
            foreach (var name in SchemaSample.RequiredOf(schema, Document))
            {
                var property = schema["properties"]![name]!;
                if (SchemaSample.IsFile(property, Document))
                {
                    // The upload rules check the first bytes, so the file starts as a real file of its type
                    var file = new ByteArrayContent(SampleFiles.Of(fileType));
                    file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(fileType.MediaType);
                    form.Add(file, name, $"sweep{fileType.Extensions[0]}");
                }
                else
                {
                    form.Add(new StringContent(SchemaSample.Of(property, Document)?.ToString() ?? ""), name);
                }
            }
            return form;
        }

        private string QueryValueOf(HttpParameter parameter)
            => SchemaSample.Of(parameter.Schema ?? new JsonObject(), Document) is JsonValue value
                ? value.ToString()
                : throw new SweepSetupException($"The sweep sends only a plain value for the query value {parameter.Name}.");
    }

    private sealed record McpEntrypoint(SweepTarget Target, JsonNode InputSchema, string Kind, string MethodName)
    {
        public static McpEntrypoint From(McpServerTool tool)
        {
            var schema = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!;
            var properties = schema["properties"]?.AsObject().Select(p => p.Key) ?? [];
            // Reflection, a test: it reads the method of the tool and its namespace. The SDK puts the method first in
            // its metadata.
            var method = tool.Metadata.OfType<MethodInfo>().First();
            var target = new SweepTarget(tool.ProtocolTool.Name, $"MCP tool {tool.ProtocolTool.Name}",
                properties.Any(RecordIds.NamesARecord));
            return new McpEntrypoint(target, schema, KindOfNamespace(method.DeclaringType?.Namespace), NameOfMethod(method));
        }

        // Reflection, a test: it names a tool method by its type
        public static string NameOfMethod(MethodInfo method) => $"{method.DeclaringType?.FullName}.{method.Name}";

        public Dictionary<string, object?> ArgumentsFor(RecordIds ids)
            => SchemaSample.RequiredOf(InputSchema, InputSchema).ToDictionary(
                name => name,
                name => ids.ValueFor(name, Kind) is { } value
                    ? JsonSerializer.SerializeToElement(value)
                    : (object?)JsonSerializer.SerializeToElement(
                        SchemaSample.Of(InputSchema["properties"]![name]!, InputSchema)));
    }

    private sealed record GrpcEntrypoint(
        SweepTarget Target, MethodType Type, Method<byte[], byte[]> RawMethod, MessageDescriptor Request, string Kind)
    {
        private static readonly Marshaller<byte[]> Bytes = Marshallers.Create(bytes => bytes, bytes => bytes);

        public static string NameOf(Endpoint endpoint) => endpoint.Metadata.GetRequiredMetadata<GrpcMethodMetadata>().Method.FullName;

        public static GrpcEntrypoint From(Endpoint endpoint, MethodDescriptor descriptor)
        {
            // Reflection, a test: the kind comes from the namespace of the service type
            var metadata = endpoint.Metadata.GetRequiredMetadata<GrpcMethodMetadata>();
            var method = metadata.Method;
            var request = descriptor.InputType;
            var target = new SweepTarget(method.FullName, $"gRPC {method.FullName}",
                request.Fields.InDeclarationOrder().Any(f => RecordIds.NamesARecord(f.Name)));
            return new GrpcEntrypoint(target, method.Type,
                new Method<byte[], byte[]>(MethodType.Unary, method.ServiceName, method.Name, Bytes, Bytes),
                request,
                KindOfNamespace(metadata.ServiceType.Namespace));
        }

        public byte[] RequestFor(RecordIds ids)
        {
            if (Type != MethodType.Unary)
                throw new SweepSetupException($"It is a {Type} method, and the sweep sends only unary calls.");
            var message = Request.Parser.ParseFrom(ByteString.Empty);
            foreach (var field in message.Descriptor.Fields.InDeclarationOrder())
            {
                if (ids.ValueFor(field.Name, Kind) is not { } value)
                    continue;
                if (field.FieldType != FieldType.String)
                    throw new SweepSetupException($"The field {field.Name} is {field.FieldType}, but the sweep sets it with a text.");
                field.Accessor.SetValue(message, value);
            }
            return message.ToByteArray();
        }
    }
}
