internal static partial class Templates
{
    private static string ParentGraphUsing(Spec s)
        => s.Parent is { } p && p.BlueprintNamespace != $"{s.Names.App}.SharedTestHelpers.EntityGraphs" ? $"""

            using {p.BlueprintNamespace};
            """ : "";

    private static string FunctionalArrange(Spec s) => $$"""
        private async Task<{{s.Names.Entity}}> Add{{s.Names.Entity}}AndSignInAsync(string role)
        {
            await StartGraph()
                .AddTenant(out var tenant)
                .AddUser(out var user, u => u.Role = role)
                .Under(tenant){{s.ParentGraphStep}}.Add{{s.Names.Entity}}(out var {{s.Names.Var}})
                .BuildAsync();
            SignInAs(user.Identifier);
            return {{s.Names.Var}};
        }
        """;

    public static string HttpTests(Spec s)
    {
        var n = s.Names;
        var (e, v, t) = (n.Entity, n.Var, s.Title.Name);
        var (keep, fake) = s.Ref is { } r ? ($"var {v} = ", $"Fake{e}ForCreationDto.New.With{r.Name}({v}.{r.Name})") : ("", $"Fake{e}ForCreationDto.New");
        return $$"""
            namespace {{n.App}}.FunctionalTests.FunctionalTests.{{n.Plural}};

            using System.Net;
            using System.Net.Http.Json;
            using {{n.Server}}.Domain.{{n.Plural}};
            using {{n.Server}}.Domain.{{n.Plural}}.Dtos;
            using {{n.Server}}.Resources.Entrypoints;
            using {{n.App}}.SharedTestHelpers.EntityGraphs;{{ParentGraphUsing(s)}}
            using {{n.App}}.SharedTestHelpers.Fakes.{{n.Plural}};
            using Microsoft.AspNetCore.Mvc;
            using Shouldly;
            using TestUtilities;

            public class {{e}}HttpTests : TestBase
            {
                private const string Route = $"{ApiRoutes.Base}/{{n.KebabPlural}}";

                [Test]
                public async Task an_admin_adds_updates_and_deletes_{{n.A}}_{{n.Snake}}()
                {
                    // Arrange
                    {{keep}}await Add{{e}}AndSignInAsync("Admin");
                    var added = await FactoryClient.PostJsonRequestAsync(Route, {{fake}}.Create());
                    added.StatusCode.ShouldBe(HttpStatusCode.Created);
                    var created = (await added.Content.ReadFromJsonAsync<{{e}}Dto>()).ShouldNotBeNull();
                    added.Headers.Location.ShouldNotBeNull().ToString().ShouldEndWith($"/{{n.KebabPlural}}/{created.Id}");

                    // Act
                    var updated = await FactoryClient.PutJsonRequestAsync($"{Route}/{created.Id}", ForUpdate(created) with { {{t}} = "Changed" });
                    var deleted = await FactoryClient.DeleteRequestAsync($"{Route}/{created.Id}");
                    var read = await FactoryClient.GetRequestAsync($"{Route}/{created.Id}");

                    // Assert
                    created.AllowedActions.ShouldBe(["Update", "Delete"]);
                    updated.StatusCode.ShouldBe(HttpStatusCode.OK);
                    var changed = (await updated.Content.ReadFromJsonAsync<{{e}}Dto>()).ShouldNotBeNull();
                    changed.{{t}}.ShouldBe("Changed");
                    changed.AllowedActions.ShouldBe(["Update", "Delete"]);
                    deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
                    read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
                }

                [Test]
                public async Task a_member_reads_and_lists_with_no_action_but_cannot_add()
                {
                    // Arrange
                    var {{v}} = await Add{{e}}AndSignInAsync("User");

                    // Act
                    var read = await FactoryClient.GetRequestAsync($"{Route}/{{{v}}.Id}");
                    var list = await FactoryClient.GetRequestAsync(Route);
                    var add = await FactoryClient.PostJsonRequestAsync(Route, {{fake}}.Create());

                    // Assert
                    read.StatusCode.ShouldBe(HttpStatusCode.OK);
                    (await read.Content.ReadFromJsonAsync<{{e}}Dto>()).ShouldNotBeNull().AllowedActions.ShouldBeEmpty();
                    list.StatusCode.ShouldBe(HttpStatusCode.OK);
                    var row = (await list.Content.ReadFromJsonAsync<List<{{e}}Dto>>()).ShouldNotBeNull().ShouldHaveSingleItem();
                    row.Id.ShouldBe({{v}}.Id);
                    row.AllowedActions.ShouldBeEmpty();
                    add.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
                }

                [Test]
                public async Task an_update_with_an_old_version_gives_409()
                {
                    // Arrange
                    var {{v}} = await Add{{e}}AndSignInAsync("Admin");
                    var loaded = (await (await FactoryClient.GetRequestAsync($"{Route}/{{{v}}.Id}"))
                        .Content.ReadFromJsonAsync<{{e}}Dto>()).ShouldNotBeNull();
                    var first = await FactoryClient.PutJsonRequestAsync($"{Route}/{{{v}}.Id}", ForUpdate(loaded) with { {{t}} = "First" });
                    first.StatusCode.ShouldBe(HttpStatusCode.OK);

                    // Act
                    var second = await FactoryClient.PutJsonRequestAsync($"{Route}/{{{v}}.Id}", ForUpdate(loaded) with { {{t}} = "Second" });

                    // Assert
                    second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
                    (await second.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull().Type.ShouldBe(DomainProblemDetails.StaleVersionType);
                }

            {{Block([FunctionalArrange(s)], 4)}}

                private void SignInAs(string identifier) => FactoryClient.SignInAsAppUser(identifier);

            {{Block([ForUpdateDtoHelper(s)], 4)}}
            }
            """;
    }

    private static string SampleValue(Spec s, Field f, bool forMcp, string entity) => f.Kind switch
    {
        Kind.Text => $"""
            "Sample {f.Words}"
            """,
        Kind.Int => $"{entity}.{f.Name}Minimum",
        Kind.Bool => "true",
        Kind.Date or Kind.ZonedDate => forMcp ? """
            "2026-01-02"
            """ : "new DateOnly(2026, 1, 2)",
        Kind.TimeZone => """
            "America/Chicago"
            """,
        Kind.ParentId => f.Camel,
        Kind.Instant => forMcp ? """
            "2027-01-15T08:00:00Z"
            """ : "Timestamp.FromDateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000))",
    };

    public static string McpTests(Spec s)
    {
        var n = s.Names;
        var (e, v, t) = (n.Entity, n.Var, s.Title.Name);
        var arguments = s.Fields.Select(f => $"""["{f.Json}"] = {SampleValue(s, f, forMcp: true, e)},""");
        var (keep, parentId, parameter) = s.Ref is { } r ? ($"var {v} = ", $"{v}.{r.Name}", $"string {r.Camel}") : ("", "", "");
        var removes = s.Fields.Where(f => f.CreateOnly).Select(f => $"""

            update.Remove("{f.Json}");
            """);
        return $$"""
            namespace {{n.App}}.FunctionalTests.FunctionalTests.{{n.Plural}};

            using {{n.Server}}.Domain.{{n.Plural}};
            using {{n.App}}.SharedTestHelpers.EntityGraphs;{{ParentGraphUsing(s)}}
            using Shouldly;
            using TestUtilities;

            public class {{e}}McpToolTests : TestBase
            {
                private static readonly string[] Tools =
                    ["add_{{n.Snake}}", "get_{{n.Snake}}", "list_{{n.SnakePlural}}", "update_{{n.Snake}}"];

                [Test]
                [Arguments("User", new[] { "get_{{n.Snake}}", "list_{{n.SnakePlural}}" })]
                [Arguments("Admin", new[] { "add_{{n.Snake}}", "get_{{n.Snake}}", "list_{{n.SnakePlural}}", "update_{{n.Snake}}" })]
                public async Task tools_list_shows_only_the_tools_that_the_caller_can_use(string role, string[] expected)
                {
                    // Arrange
                    await Add{{e}}AndSignInAsync(role);
                    await using var client = await CreateMcpClientAsync();

                    // Act
                    var tools = await client.ListToolsAsync();

                    // Assert
                    tools.Select(t => t.Name).Where(Tools.Contains).ShouldBe(expected, ignoreOrder: true);
                }

                [Test]
                public async Task a_member_reads_and_lists_with_the_tools()
                {
                    // Arrange
                    var {{v}} = await Add{{e}}AndSignInAsync("User");
                    await using var client = await CreateMcpClientAsync();

                    // Act
                    var read = await client.CallToolAsync("get_{{n.Snake}}", new Dictionary<string, object?> { ["id"] = {{v}}.Id });
                    var list = await client.CallToolAsync("list_{{n.SnakePlural}}", new Dictionary<string, object?>());

                    // Assert
                    read.IsError.ShouldNotBe(true);
                    read.StructuredContent.ShouldNotBeNull().GetProperty("{{s.Title.Json}}").GetString().ShouldBe({{v}}.{{t}});
                    list.IsError.ShouldNotBe(true);
                    list.StructuredContent.ShouldNotBeNull().GetProperty("items").EnumerateArray().ShouldHaveSingleItem()
                        .GetProperty("id").GetString().ShouldBe({{v}}.Id);
                }

                [Test]
                public async Task a_member_cannot_add_with_the_tool()
                {
                    // Arrange
                    {{keep}}await Add{{e}}AndSignInAsync("User");
                    await using var client = await CreateMcpClientAsync();

                    // Act
                    var result = await client.CallToolAsync("add_{{n.Snake}}", AddArguments({{parentId}}));

                    // Assert
                    result.ShouldBeToolError("permission_denied");
                }

                [Test]
                public async Task an_admin_adds_and_updates_with_the_tools()
                {
                    // Arrange
                    {{keep}}await Add{{e}}AndSignInAsync("Admin");
                    await using var client = await CreateMcpClientAsync();
                    var added = (await client.CallToolAsync("add_{{n.Snake}}", AddArguments({{parentId}}))).StructuredContent.ShouldNotBeNull();
                    var update = AddArguments({{parentId}});{{Block(removes, 8)}}
                    update["id"] = added.GetProperty("id").GetString();
                    update["{{s.Title.Json}}"] = "Changed";
                    update["version"] = added.GetProperty("version").GetUInt32();

                    // Act
                    var result = await client.CallToolAsync("update_{{n.Snake}}", update);

                    // Assert
                    result.IsError.ShouldNotBe(true);
                    result.StructuredContent.ShouldNotBeNull().GetProperty("{{s.Title.Json}}").GetString().ShouldBe("Changed");
                }

                private static Dictionary<string, object?> AddArguments({{parameter}}) => new()
                {
            {{Block(arguments, 8)}}
                };

            {{Block([FunctionalArrange(s)], 4)}}

                private void SignInAs(string identifier) => FactoryClient.SignInAsAppUser(identifier);
            }
            """;
    }

    public static string GrpcTests(Spec s)
    {
        var n = s.Names;
        var (e, v, t) = (n.Entity, n.Var, s.Title.Name);
        var domain = $"Domain{e}";
        var values = s.Fields.Select(f => $"{f.Name} = {SampleValue(s, f, forMcp: false, domain)},");
        var updated = s.Updatable.ToList();
        var (returns, keep, parentId, parameter, addParent, returnParent) = s.Parent is { } p && s.Ref is { } r
            ? ("Task<string>", "var parentId = ", "parentId", $"string {r.Camel}", $"""

                            .Under(tenant).Add{p.Entity}(out var {p.Var})
                """,
                $"""

                            return {p.Var}.Id;
                    """)
            : ("Task", "", "", "", "", "");
        var usings = new List<string>
        {
            $"{n.Server}.Domain.{n.Plural}.Grpc.V1",
            $"{n.App}.SharedTestHelpers.EntityGraphs",
        };
        if (s.Parent is { } graph && graph.BlueprintNamespace != usings[^1])
            usings.Add(graph.BlueprintNamespace);
        if (HasInstant(s))
            usings.Add("global::Google.Protobuf.WellKnownTypes");
        usings.AddRange(["global::Grpc.Core", "Shouldly", "TestUtilities"]);
        var usesDomain = s.Fields.Any(f => f.Kind == Kind.Int);
        return $$""""
            namespace {{n.App}}.FunctionalTests.FunctionalTests.{{n.Plural}};

            {{string.Join("\n", usings.Select(u => $"using {u};"))}}{{(usesDomain ? $"""

                using {domain} = {n.Ns}.{e};
                """ : "")}}

            public class {{e}}GrpcTests : TestBase
            {
                [Test]
                public async Task an_admin_adds_reads_lists_updates_and_deletes_with_grpc()
                {
                    // Arrange
                    {{keep}}await Add{{e}}AndSignInAsync("Admin");
                    using var channel = CreateGrpcChannel();
                    var client = new {{n.GrpcService}}.{{n.GrpcService}}Client(channel);
                    var added = (await client.Add{{e}}Async(AddRequest({{parentId}}))).{{e}};

                    // Act
                    var read = await client.Get{{e}}Async(new Get{{e}}Request { Id = added.Id });
                    var list = await client.List{{n.Plural}}Async(new List{{n.Plural}}Request { Filters = $"""
                        id == "{added.Id}"
                        """ });
                    var updated = await client.Update{{e}}Async(UpdateRequest(added, "Changed"));
                    await client.Delete{{e}}Async(new Delete{{e}}Request { Id = added.Id });

                    // Assert
                    read.{{e}}.ShouldBe(added);
                    list.{{n.Plural}}.ShouldContain(added);
                    updated.{{e}}.{{t}}.ShouldBe("Changed");
                    var exception = await Should.ThrowAsync<RpcException>(
                        async () => await client.Get{{e}}Async(new Get{{e}}Request { Id = added.Id }));
                    exception.StatusCode.ShouldBe(StatusCode.NotFound);
                }

                [Test]
                public async Task a_member_cannot_add_with_grpc()
                {
                    // Arrange
                    {{keep}}await Add{{e}}AndSignInAsync("User");
                    using var channel = CreateGrpcChannel();
                    var client = new {{n.GrpcService}}.{{n.GrpcService}}Client(channel);

                    // Act
                    var exception = await Should.ThrowAsync<RpcException>(async () => await client.Add{{e}}Async(AddRequest({{parentId}})));

                    // Assert
                    exception.StatusCode.ShouldBe(StatusCode.PermissionDenied);
                }

                [Test]
                public async Task an_update_with_an_old_version_is_aborted()
                {
                    // Arrange
                    {{keep}}await Add{{e}}AndSignInAsync("Admin");
                    using var channel = CreateGrpcChannel();
                    var client = new {{n.GrpcService}}.{{n.GrpcService}}Client(channel);
                    var added = (await client.Add{{e}}Async(AddRequest({{parentId}}))).{{e}};
                    await client.Update{{e}}Async(UpdateRequest(added, "First"));

                    // Act
                    var exception = await Should.ThrowAsync<RpcException>(
                        async () => await client.Update{{e}}Async(UpdateRequest(added, "Second")));

                    // Assert
                    exception.StatusCode.ShouldBe(StatusCode.Aborted);
                }

                private static Add{{e}}Request AddRequest({{parameter}}) => new()
                {
            {{Block(values, 8)}}
                };

                private static Update{{e}}Request UpdateRequest({{e}} {{v}}, string {{s.Title.Camel}})
                {
                    var request = new Update{{e}}Request
                    {
                        Id = {{v}}.Id,
            {{Block(updated.Where(f => !f.Optional).Select(f => $"{f.Name} = {v}.{f.Name},"), 12)}}
                        Version = {{v}}.Version,
                    };
            {{Block(updated.Where(f => f.Optional).Select(f => $"""
                if ({v}.Has{f.Name})
                    request.{f.Name} = {v}.{f.Name};
                """), 8)}}
                    request.{{t}} = {{s.Title.Camel}};
                    return request;
                }

                private async {{returns}} Add{{e}}AndSignInAsync(string role)
                {
                    await StartGraph()
                        .AddTenant(out {{(s.Parent is null ? "_" : "var tenant")}})
                        .AddUser(out var user, u => u.Role = role){{addParent}}
                        .BuildAsync();
                    FactoryClient.SignInAsAppUser(user.Identifier);{{returnParent}}
                }
            }
            """";
    }
}
