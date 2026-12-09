internal static partial class Templates
{
    private static IEnumerable<string> InvalidInputs(Spec s)
    {
        var e = s.Names.Entity;
        foreach (var f in s.Fields)
        {
            var set = $"x => x.{f.Name} =";
            switch (f.Kind)
            {
                case Kind.Text:
                    if (!f.Optional)
                        yield return $"""yield return () => ({set} "", "{f.Json}", {Missing(s, f)});""";
                    yield return $"""
                        yield return () => ({set} new string('a', {e}.{f.Name}MaxLength + 1), "{f.Json}",
                            {TooLong(s, f, e + ".")});
                        """;
                    yield return $"""yield return () => ({set} "a\0b", "{f.Json}", {BadCharacter(s, f)});""";
                    break;
                case Kind.Int:
                    yield return $"""
                        yield return () => ({set} {e}.{f.Name}Minimum - 1, "{f.Json}",
                            {OutOfRange(s, f, e + ".")});
                        """;
                    yield return $"""
                        yield return () => ({set} {e}.{f.Name}Maximum + 1, "{f.Json}",
                            {OutOfRange(s, f, e + ".")});
                        """;
                    break;
                case Kind.Date or Kind.ZonedDate or Kind.Instant:
                    yield return $"""yield return () => ({set} default({f.Type}), "{f.Json}", {Missing(s, f)});""";
                    break;
            }
        }
    }

    public static string UnitTests(Spec s)
    {
        var n = s.Names;
        var (e, v, t) = (n.Entity, n.Var, s.Title.Name);
        var copy = CopyForUpdate(s, v);
        var step = s.ParentGraphStep;
        var (addFirst, parentAssert) = s.Parent is { } p
            ? ($".Add{p.Entity}(out var {p.Var})", $"""

                        {v}.{s.Ref!.Name}.ShouldBe({p.Var}.Id);
                """)
            : ("", "");
        var zoneTest = s.HasZone ? $$"""


            [Test]
            public void a_{{n.Snake}}_refuses_a_time_zone_that_the_server_does_not_know()
            {
                // Arrange
                var graph = TestGraph.Start(out _){{step}};

                // Act
                var act = () => graph.Add{{e}}(out _, x => x.TimeZone = "Mars/Olympus_Mons");

                // Assert
                act.ShouldThrow<Exception>().GetBaseException().ShouldBeOfType<ValidationException>().Property.ShouldBe("timeZone");
            }
            """ : "";
        var usings = Usings([$"{n.Server}.Domain.{n.Plural}", $"{n.Server}.Domain.{n.Plural}.DomainEvents",
            $"{n.Server}.Domain.{n.Plural}.Models", $"{n.Server}.Exceptions", $"{n.App}.SharedTestHelpers.EntityGraphs",
            s.Parent?.BlueprintNamespace, "Shouldly"]);
        return $$"""
            namespace {{n.App}}.UnitTests.Domain.{{n.Plural}};

            {{usings}}

            public class {{e}}Tests
            {
                [Test]
                public void a_new_{{n.Snake}}_is_in_the_tenant_of_its_parent()
                {
                    // Act
                    TestGraph.Start(out var seed){{addFirst}}.Add{{e}}(out var {{v}});

                    // Assert
                    {{v}}.TenantId.ShouldBe(seed.Tenant.Id);{{parentAssert}}
                    {{v}}.DomainEvents.ShouldBe([new {{e}}Created({{v}}.Id)]);
                }

                public static IEnumerable<Func<(Action<{{e}}Input> Customize, string Field, string Message)>> InvalidInputs()
                {
            {{Block(InvalidInputs(s), 8)}}
                }

                [Test]
                [MethodDataSource(nameof(InvalidInputs))]
                public void a_{{n.Snake}}_refuses_an_invalid_value(Action<{{e}}Input> customize, string field, string message)
                {
                    // Arrange
                    var graph = TestGraph.Start(out _){{step}};

                    // Act
                    var act = () => graph.Add{{e}}(out _, customize);

                    // Assert
                    var refusal = act.ShouldThrow<Exception>().GetBaseException().ShouldBeOfType<ValidationException>();
                    refusal.Property.ShouldBe(field);
                    refusal.Message.ShouldBe(message);
                }

                [Test]
                public void an_update_with_another_version_is_refused()
                {
                    // Arrange
                    TestGraph.Start(out _){{step}}.Add{{e}}(out var {{v}});

                    // Act
                    var act = () => {{v}}.Update(ForUpdate({{v}}) with { {{t}} = "Changed", Version = {{v}}.Version + 1 });

                    // Assert
                    act.ShouldThrow<StaleVersionException>();
                    {{v}}.{{t}}.ShouldNotBe("Changed");
                }

                [Test]
                public void an_update_with_the_same_values_changes_nothing()
                {
                    // Arrange
                    TestGraph.Start(out _){{step}}.Add{{e}}(out var {{v}});
                    var events = {{v}}.DomainEvents.Count;

                    // Act
                    {{v}}.Update(ForUpdate({{v}}));

                    // Assert
                    {{v}}.DomainEvents.Count.ShouldBe(events);
                }

                [Test]
                public void an_update_sets_the_values_and_queues_the_update_event()
                {
                    // Arrange
                    TestGraph.Start(out _){{step}}.Add{{e}}(out var {{v}});

                    // Act
                    {{v}}.Update(ForUpdate({{v}}) with { {{t}} = "Changed" });

                    // Assert
                    {{v}}.{{t}}.ShouldBe("Changed");
                    {{v}}.DomainEvents.ShouldContain(new {{e}}Updated({{v}}.Id));
                }

                [Test]
                public void an_update_refuses_an_invalid_value()
                {
                    // Arrange
                    TestGraph.Start(out _){{step}}.Add{{e}}(out var {{v}});

                    // Act
                    var act = () => {{v}}.Update(ForUpdate({{v}}) with { {{t}} = "" });

                    // Assert
                    act.ShouldThrow<ValidationException>().Property.ShouldBe("{{s.Title.Json}}");
                }{{Block([zoneTest], 4)}}

                private static {{e}}ForUpdate ForUpdate({{e}} {{v}}) => new()
                {
            {{Block(copy, 8)}}
                };
            }
            """;
    }

    public static string ActionTests(Spec s)
    {
        var n = s.Names;
        var (e, v) = (n.Entity, n.Var);
        var usings = Usings([$"{n.Server}.Domain.{n.Plural}", $"{n.Server}.Domain.{n.Plural}.Mappings",
            $"{n.Server}.Domain.Users", $"{n.Server}.Exceptions", $"{n.App}.SharedTestHelpers.EntityGraphs",
            s.Parent?.BlueprintNamespace, "Shouldly"]);
        return $$"""
            namespace {{n.App}}.UnitTests.Domain.{{n.Plural}};

            {{usings}}

            public class {{e}}ActionTests
            {
                private const string UserDenial = "You cannot {{n.PermissionWords}}. Ask a tenant admin for access.";
                private const string AgentDenial = "This agent has no grant to {{n.PermissionWords}}. A tenant admin can grant it.";

                private static readonly {{e}}Action[] Actions = [{{e}}Action.Update(), {{e}}Action.Delete()];

                private static Caller.Member MemberWith(params Permission[] permissions) => new("usr_caller", permissions);

                private static Caller.DelegatedAgent AgentWithout{{n.Permission}}()
                    => new("clinic-assistant", Permission.GetAll(), Permission.GetAll().Where(p => !p.Equals(Permission.{{n.Permission}}())));

                private static readonly Caller[] Callers =
                [
                    Caller.AllTenantsManager.Instance,
                    new Caller.Outsider(OutsiderKind.Anonymous),
                    MemberWith(),
                    MemberWith(Permission.{{n.Permission}}()),
                    MemberWith([.. Permission.GetAll()]),
                    AgentWithout{{n.Permission}}(),
                ];

                public static IEnumerable<Func<({{e}}Action Action, Caller Caller, string? Denial)>> Cases()
                {
                    foreach (var action in Actions)
                    {
                        yield return () => (action, MemberWith(), UserDenial);
                        yield return () => (action, MemberWith(Permission.{{n.Permission}}()), null);
                        yield return () => (action, new Caller.Outsider(OutsiderKind.Anonymous), "Sign in to do this.");
                        yield return () => (action, AgentWithout{{n.Permission}}(), AgentDenial);
                    }
                }

                [Test]
                [MethodDataSource(nameof(Cases))]
                public void an_action_is_allowed_only_when_its_guard_passes({{e}}Action action, Caller caller, string? denial)
                {
                    // Arrange
                    var {{v}} = New{{e}}();

                    // Act
                    var allowedActions = {{v}}.To{{e}}Dto(caller).AllowedActions;
                    var act = () => action.GuardCaller(caller);

                    // Assert
                    if (denial is null)
                    {
                        act.ShouldNotThrow();
                        allowedActions.ShouldContain(action.Value);
                    }
                    else
                    {
                        act.ShouldThrow<ForbiddenAccessException>().Message.ShouldBe(denial);
                        allowedActions.ShouldNotContain(action.Value);
                    }
                }

                [Test]
                public void the_list_and_the_guards_agree_for_each_caller_and_action()
                {
                    // Arrange
                    var {{v}} = New{{e}}();

                    foreach (var caller in Callers)
                    {
                        // Act
                        var allowedActions = {{v}}.To{{e}}Dto(caller).AllowedActions;

                        // Assert
                        foreach (var action in Actions)
                            allowedActions.Contains(action.Value).ShouldBe(Passes(() => action.GuardCaller(caller)), $"{action} for {caller}");
                    }
                }

                [Test]
                public void a_row_of_the_list_query_gets_the_actions_of_the_record()
                {
                    // Arrange
                    var {{v}} = New{{e}}();

                    foreach (var caller in Callers)
                    {
                        var rows = new[] { {{v}} }.AsQueryable().To{{e}}DtoWithoutActionsQueryable().ToList();

                        // Act
                        rows.AddAllowedActions(caller);

                        // Assert
                        rows.Single().AllowedActions.ShouldBe({{v}}.To{{e}}Dto(caller).AllowedActions, $"for {caller}");
                    }
                }

                [Test]
                public void the_list_keeps_the_order_of_the_table()
                {
                    // Arrange
                    var {{v}} = New{{e}}();

                    // Act
                    var allowedActions = {{v}}.To{{e}}Dto(Caller.AllTenantsManager.Instance).AllowedActions;

                    // Assert
                    allowedActions.ShouldBe(["Update", "Delete"]);
                }

                private static {{e}} New{{e}}()
                {
                    TestGraph.Start(out _){{s.ParentGraphStep}}.Add{{e}}(out var {{v}});
                    return {{v}};
                }

                private static bool Passes(Action act)
                {
                    try
                    {
                        act();
                        return true;
                    }
                    catch (ForbiddenAccessException)
                    {
                        return false;
                    }
                }
            }
            """;
    }

    private static string ForUpdateDtoHelper(Spec s, string indentName = "loaded")
    {
        var copy = CopyForUpdate(s, indentName);
        return $$"""
            private static {{s.Names.Entity}}ForUpdateDto ForUpdate({{s.Names.Entity}}Dto {{indentName}}) => new()
            {
            {{Block(copy, 4)}}
            };
            """;
    }
}
