internal static partial class Templates
{
    public static string CommandTests(Spec s)
    {
        var n = s.Names;
        var (e, v, t) = (n.Entity, n.Var, s.Title.Name);
        var sameValues = s.Fields.Select(f => $"loaded.{f.Name}.ShouldBe(dto.{f.Name});");
        var step = s.ParentGraphStep;
        var (addParent, fake, parentArrange, parentTests) = ("", $"Fake{e}ForCreationDto.New", "", "");
        if (s.Parent is { } p && s.Ref is { } r)
        {
            addParent = $".Add{p.Entity}(out var {p.Var})";
            fake = $"Fake{e}ForCreationDto.New.With{r.Name}({p.Var}.Id)";
            parentArrange = $"""

                        await testingServiceScope.StartGraph(out _){addParent}.BuildAsync();
                """;
            parentTests = $$"""


                [Test]
                public async Task an_add_with_a_{{p.Snake}}_of_another_tenant_is_refused()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();
                    await testingServiceScope.StartGraph(out _).AddTenant(out _){{addParent}}.BuildAsync();

                    // Act
                    var act = () => testingServiceScope.SendAsync(new Add{{e}}.Command({{fake}}.Create()));

                    // Assert
                    var refusal = await act.ShouldThrowAsync<ValidationException>();
                    refusal.Property.ShouldBe("{{r.Json}}");
                    refusal.Message.ShouldBe({{Literal(Texts.ParentMissing(r))}});
                }

                [Test]
                public async Task an_add_with_a_malformed_{{p.Snake}}_id_is_refused()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();

                    // Act
                    var act = () => testingServiceScope.SendAsync(new Add{{e}}.Command(Fake{{e}}ForCreationDto.New.With{{s.Ref!.Name}}("a\0b").Create()));

                    // Assert
                    (await act.ShouldThrowAsync<ValidationException>()).Property.ShouldBe("{{r.Json}}");
                }
                """;
        }
        var usings = Usings([n.Ns, $"{n.Ns}.Dtos", $"{n.Ns}.Features", $"{n.Server}.Exceptions",
            $"{n.App}.IntegrationTests.Databases", $"{n.App}.SharedTestHelpers.EntityGraphs",
            $"{n.App}.SharedTestHelpers.Fakes.{n.Plural}", $"{n.App}.SharedTestHelpers.Utilities", s.Parent?.BlueprintNamespace,
            "Microsoft.EntityFrameworkCore", "Shouldly"]);
        return $$"""
            namespace {{n.App}}.IntegrationTests.FeatureTests.{{n.Plural}};

            {{usings}}

            public class {{e}}CommandTests : TestBase
            {
                [Test]
                public async Task an_added_{{n.Snake}}_loads_with_its_values()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();{{parentArrange}}
                    var dto = {{fake}}.Create();

                    // Act
                    var added = await testingServiceScope.SendAsync(new Add{{e}}.Command(dto));

                    // Assert
                    var loaded = await testingServiceScope.SendAsync(new Get{{e}}.Query(added.Id));
            {{Block(sameValues, 8)}}
                }

                [Test]
                public async Task a_member_with_{{n.PermissionName}}_gets_the_update_and_the_delete_on_the_record_and_on_the_list()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();{{parentArrange}}

                    // Act
                    var added = await testingServiceScope.SendAsync(new Add{{e}}.Command({{fake}}.Create()));
                    var loaded = await testingServiceScope.SendAsync(new Get{{e}}.Query(added.Id));
                    var listed = await testingServiceScope.SendAsync(new Get{{e}}List.Query({{e}}ParametersDto.From(null, null, null, null)));

                    // Assert
                    added.AllowedActions.ShouldBe(["Update", "Delete"]);
                    loaded.AllowedActions.ShouldBe(["Update", "Delete"]);
                    listed.ShouldNotBeEmpty();
                    foreach (var row in listed)
                        row.AllowedActions.ShouldBe(["Update", "Delete"]);
                }

                [Test]
                public async Task a_member_without_{{n.PermissionName}}_cannot_add_update_or_delete_and_gets_no_action()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();
                    await testingServiceScope.StartGraph(out var seed)
                        .AddUser(out var member, u => u.Role = "User")
                        .Under(seed.Tenant){{addParent}}.Add{{e}}(out var {{v}})
                        .BuildAsync();
                    testingServiceScope.SetUserWithDefaults(identifier: member.Identifier);
                    var loaded = await testingServiceScope.SendAsync(new Get{{e}}.Query({{v}}.Id));

                    // Act
                    var add = () => testingServiceScope.SendAsync(new Add{{e}}.Command({{fake}}.Create()));
                    var update = () => testingServiceScope.SendAsync(new Update{{e}}.Command({{v}}.Id, ForUpdate(loaded)));
                    var delete = () => testingServiceScope.SendAsync(new Delete{{e}}.Command({{v}}.Id));
                    var listed = await testingServiceScope.SendAsync(new Get{{e}}List.Query({{e}}ParametersDto.From(null, null, null, null)));

                    // Assert
                    loaded.AllowedActions.ShouldBeEmpty();
                    listed.ShouldNotBeEmpty();
                    foreach (var row in listed)
                        row.AllowedActions.ShouldBeEmpty();
                    const string refusal = "You cannot {{n.PermissionWords}}. Ask a tenant admin for access.";
                    (await add.ShouldThrowAsync<ForbiddenAccessException>()).Message.ShouldBe(refusal);
                    (await update.ShouldThrowAsync<ForbiddenAccessException>()).Message.ShouldBe(refusal);
                    (await delete.ShouldThrowAsync<ForbiddenAccessException>()).Message.ShouldBe(refusal);
                }

                [Test]
                public async Task an_update_with_an_old_version_gives_the_stale_version()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();
                    await testingServiceScope.StartGraph(out _){{step}}.Add{{e}}(out var {{v}}).BuildAsync();
                    var loaded = await testingServiceScope.SendAsync(new Get{{e}}.Query({{v}}.Id));
                    await testingServiceScope.SendAsync(new Update{{e}}.Command({{v}}.Id, ForUpdate(loaded) with { {{t}} = "First" }));

                    // Act
                    var act = () => testingServiceScope.SendAsync(
                        new Update{{e}}.Command({{v}}.Id, ForUpdate(loaded) with { {{t}} = "Second" }));

                    // Assert
                    await act.ShouldThrowAsync<StaleVersionException>();
                    (await testingServiceScope.SendAsync(new Get{{e}}.Query({{v}}.Id))).{{t}}.ShouldBe("First");
                }

                [Test]
                public async Task an_update_with_the_same_values_keeps_the_version()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();
                    await testingServiceScope.StartGraph(out _){{step}}.Add{{e}}(out var {{v}}).BuildAsync();
                    var loaded = await testingServiceScope.SendAsync(new Get{{e}}.Query({{v}}.Id));

                    // Act
                    var updated = await testingServiceScope.SendAsync(new Update{{e}}.Command({{v}}.Id, ForUpdate(loaded)));

                    // Assert
                    updated.Version.ShouldBe(loaded.Version);
                }

                [Test]
                public async Task a_deleted_{{n.Snake}}_is_not_found()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();
                    await testingServiceScope.StartGraph(out _){{step}}.Add{{e}}(out var {{v}}).BuildAsync();

                    // Act
                    await testingServiceScope.SendAsync(new Delete{{e}}.Command({{v}}.Id));

                    // Assert
                    var get = () => testingServiceScope.SendAsync(new Get{{e}}.Query({{v}}.Id));
                    await get.ShouldThrowAsync<NotFoundException>();
                    (await IsDeletedAsync({{v}}.Id)).ShouldBeTrue();
                }

                [Test]
                public async Task a_{{n.Snake}}_of_another_tenant_is_not_found()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();
                    await testingServiceScope.StartGraph(out _).AddTenant(out _){{step}}.Add{{e}}(out var {{v}}).BuildAsync();

                    // Act
                    var get = () => testingServiceScope.SendAsync(new Get{{e}}.Query({{v}}.Id));
                    var delete = () => testingServiceScope.SendAsync(new Delete{{e}}.Command({{v}}.Id));

                    // Assert
                    await get.ShouldThrowAsync<NotFoundException>();
                    await delete.ShouldThrowAsync<NotFoundException>();
                    (await IsDeletedAsync({{v}}.Id)).ShouldBeFalse();
                }

                [Test]
                public async Task a_delete_that_a_rival_update_beat_after_the_load_runs_again_and_both_save()
                {
                    // Arrange
                    var pause = PauseAtQuery.After("{{n.SnakePlural}}.delete.load");
                    await using var services = pause.BuildServices();
                    var testingServiceScope = new TestingServiceScope();
                    await testingServiceScope.StartGraph(out _){{step}}.Add{{e}}(out var {{v}}).BuildAsync();
                    var loaded = await testingServiceScope.SendAsync(new Get{{e}}.Query({{v}}.Id));

                    // Act
                    var delete = new TestingServiceScope(services).SendAsync(new Delete{{e}}.Command({{v}}.Id));
                    await pause.ReachedAsync();
                    await new TestingServiceScope().SendAsync(new Update{{e}}.Command({{v}}.Id, ForUpdate(loaded) with { {{t}} = "Rival" }));
                    pause.Release();

                    // Assert
                    await delete;
                    var row = await LoadIgnoringFiltersAsync({{v}}.Id);
                    row.IsDeleted.ShouldBeTrue();
                    row.{{t}}.ShouldBe("Rival");
                }{{Block([parentTests], 4)}}

                private static Task<{{e}}> LoadIgnoringFiltersAsync(string id)
                    => new TestingServiceScope().ExecuteDbContextAsync(db =>
                        db.{{n.Plural}}.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == id));

                private static Task<bool> IsDeletedAsync(string id)
                    => new TestingServiceScope().ExecuteDbContextAsync(db =>
                        db.{{n.Plural}}.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync());

            {{Block([ForUpdateDtoHelper(s)], 4)}}
            }
            """;
    }

    public static string ListQueryTests(Spec s)
    {
        var n = s.Names;
        var (e, t, json) = (n.Entity, s.Title.Name, s.Title.Json);
        var usings = Usings([$"{n.Ns}.Dtos", $"{n.Ns}.Features", $"{n.App}.SharedTestHelpers.EntityGraphs",
            $"{n.App}.SharedTestHelpers.Utilities", s.Parent?.BlueprintNamespace, "Shouldly"]);
        return $$"""""
            namespace {{n.App}}.IntegrationTests.FeatureTests.{{n.Plural}};

            {{usings}}

            public class {{e}}ListQueryTests : TestBase
            {
                [Test]
                public async Task a_filter_finds_the_text_with_no_regard_to_case_and_reads_each_like_character_and_quote_as_plain_text()
                {
                    // Arrange
                    var testingServiceScope = new TestingServiceScope();
                    var marker = Guid.NewGuid().ToString("N");
                    await testingServiceScope.StartGraph(out _){{s.ParentGraphStep}}
                        .Add{{n.Plural}}(out _,
                            x => x.{{t}} = $"North {marker}",
                            x => x.{{t}} = $"{marker} 50% full",
                            x => x.{{t}} = $"{marker} 500 full",
                            x => x.{{t}} = $"{marker} a_b",
                            x => x.{{t}} = $"{marker} axb",
                            x => x.{{t}} = $"{marker} c\\d",
                            x => x.{{t}} = $"{marker} cd",
                            x => x.{{t}} = $"""
                                "{marker} quoted
                                """,
                            x => x.{{t}} = $"""
                                {marker} quoted"
                                """,
                            x => x.{{t}} = $"{marker} quoted",
                            x => x.{{t}} = $""""
                                {marker} say """hi"""
                                """")
                        .BuildAsync();

                    // Act
                    var byCase = await ContainingAsync(testingServiceScope, $"north {marker.ToUpperInvariant()}");
                    var percent = await ContainingAsync(testingServiceScope, $"{marker} 50%");
                    var underscore = await ContainingAsync(testingServiceScope, $"{marker} a_b");
                    var backslash = await ContainingAsync(testingServiceScope, $"{marker} c\\d");
                    var quoteAtStart = await ContainingAsync(testingServiceScope, $"""
                        "{marker} quoted
                        """);
                    var quoteAtEnd = await ContainingAsync(testingServiceScope, $"""
                        {marker} quoted"
                        """);
                    var quoteRun = await ContainingAsync(testingServiceScope, $""""
                        {marker} say """hi"""
                        """");

                    // Assert
                    byCase.ShouldBe([$"North {marker}"]);
                    percent.ShouldBe([$"{marker} 50% full"]);
                    underscore.ShouldBe([$"{marker} a_b"]);
                    backslash.ShouldBe([$"{marker} c\\d"]);
                    quoteAtStart.ShouldBe([$"""
                        "{marker} quoted
                        """]);
                    quoteAtEnd.ShouldBe([$"""
                        {marker} quoted"
                        """]);
                    quoteRun.ShouldBe([$""""
                        {marker} say """hi"""
                        """"]);
                }

                private static async Task<List<string>> ContainingAsync(TestingServiceScope scope, string text)
                {
                    var filters = $"{{json}} @=* {QueryKitText.Quote(text)}";
                    var page = await scope.SendAsync(new Get{{e}}List.Query({{e}}ParametersDto.From(null, null, filters, null)));
                    return page.Select(x => x.{{t}}).ToList();
                }
            }
            """"";
    }

    public static string TenantDeleteRaceTests(Spec s)
    {
        var n = s.Names;
        var e = n.Entity;
        var (parent, fake) = s.Parent is { } p
            ? ($"""

                            .Under(tenant).Add{p.Entity}(out var {p.Var})
                """, $"Fake{e}ForCreationDto.New.With{s.Ref!.Name}({p.Var}.Id)")
            : ("", $"Fake{e}ForCreationDto.New");
        var usings = Usings([$"{n.Ns}.Features", $"{n.Server}.Domain.Tenants.Features", $"{n.Server}.Exceptions",
            $"{n.Server}.Resources", $"{n.App}.IntegrationTests.Databases", $"{n.App}.SharedTestHelpers.EntityGraphs",
            $"{n.App}.SharedTestHelpers.Fakes.{n.Plural}", $"{n.App}.SharedTestHelpers.Utilities", s.Parent?.BlueprintNamespace,
            "Microsoft.EntityFrameworkCore", "Shouldly"]);
        return $$"""
            namespace {{n.App}}.IntegrationTests.FeatureTests.{{n.Plural}};

            {{usings}}

            /// <summary>
            /// A tenant delete deletes the {{n.WordsPlural}} of the tenant. An add at the same time must not leave a live
            /// {{n.Words}} in the deleted tenant, so each takes the lock of the tenant, and the second waits for the first.
            /// See <c>docs/backend/concurrency.md</c>.
            /// </summary>
            public class {{e}}TenantDeleteRaceTests : TestBase
            {
                [Test]
                public async Task an_add_during_a_tenant_delete_waits_and_then_finds_no_tenant()
                {
                    // Arrange
                    var pause = PauseAtQuery.After("tenants.delete.load_{{n.SnakePlural}}");
                    await using var services = pause.BuildServices();
                    await new TestingServiceScope().StartGraph(out _)
                        .AddTenant(out var tenant)
                        .AddUser(out var admin, u => u.Role = "Admin"){{parent}}
                        .BuildAsync();
                    var underTest = new TestingServiceScope(services);
                    var rival = new TestingServiceScope();
                    underTest.SetUserWithDefaults(identifier: admin.Identifier);
                    rival.SetUserWithDefaults(identifier: admin.Identifier);

                    // Act
                    var delete = underTest.SendAsync(new DeleteTenant.Command(tenant.Id));
                    await pause.ReachedAsync();
                    var add = rival.SendAsync(new Add{{e}}.Command({{fake}}.Create()));
                    await pause.WaitUntilBlockedAsync(add);
                    pause.Release();

                    // Assert
                    await delete;
                    (await Should.ThrowAsync<NotFoundException>(add)).Message.ShouldBe("The tenant does not exist.");
                    (await LiveCountAsync(tenant.Id)).ShouldBe(0);
                }

                [Test]
                public async Task a_tenant_delete_during_an_add_waits_and_then_deletes_the_new_{{n.Snake}}()
                {
                    // Arrange
                    var pause = PauseAtQuery.After("{{n.SnakePlural}}.add.tenant_exists");
                    await using var services = pause.BuildServices();
                    await new TestingServiceScope().StartGraph(out _)
                        .AddTenant(out var tenant)
                        .AddUser(out var admin, u => u.Role = "Admin"){{parent}}
                        .BuildAsync();
                    var underTest = new TestingServiceScope(services);
                    var rival = new TestingServiceScope();
                    underTest.SetUserWithDefaults(identifier: admin.Identifier);
                    rival.SetUserWithDefaults(identifier: admin.Identifier);

                    // Act
                    var add = underTest.SendAsync(new Add{{e}}.Command({{fake}}.Create()));
                    await pause.ReachedAsync();
                    var delete = rival.SendAsync(new DeleteTenant.Command(tenant.Id));
                    await pause.WaitUntilBlockedAsync(delete);
                    pause.Release();

                    // Assert
                    await add;
                    await delete;
                    (await LiveCountAsync(tenant.Id)).ShouldBe(0);
                }

                private static Task<int> LiveCountAsync(string tenantId)
                    => new TestingServiceScope().ExecuteDbContextAsync(db =>
                        db.{{n.Plural}}.IgnoreQueryFilters([QueryFilterNames.Tenant]).CountAsync(x => x.TenantId == tenantId));
            }
            """;
    }
}
