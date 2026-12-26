internal static partial class Templates
{
    private static string InputType(Field f) => f.Kind switch
    {
        Kind.Text => "string?",
        _ => f.Type + "?",
    };

    public static string GraphInput(Spec s) => $$"""
        namespace {{s.Names.App}}.SharedTestHelpers.EntityGraphs;

        public sealed class {{s.Names.Entity}}Input
        {
            public string? Id { get; set; }
        {{Block(s.CreationFields.Select(f => $$"""

            public {{InputType(f)}} {{f.Name}} { get; set; }
            """), 4)}}
        }
        """;

    public static string Blueprint(Spec s)
    {
        var n = s.Names;
        var given = s.CreationFields.Select(f => f.Kind switch
        {
            Kind.Text when f.Optional => $"{f.Name} = input.{f.Name},",
            Kind.Text or Kind.TimeZone => $"{f.Name} = input.{f.Name}!,",
            _ => $"{f.Name} = input.{f.Name}!.Value,",
        });
        // A graph can have a frozen clock. A date rule gets its time, so that the fake date and the clock agree.
        var derives = s.CreationFields.Select(f => f.Kind is Kind.Date or Kind.ZonedDate or Kind.Instant
            ? $".Derive(i => i.{f.Name}, (_, ctx) => {n.Entity}Rules.{f.Name}(Gen.At(ctx.Now)))"
            : $".Derive(i => i.{f.Name}, (_, _) => {n.Entity}Rules.{f.Name}(Gen.Shared))").ToList();
        derives[^1] += ";";
        var (owner, ownerVar) = s.Parent is { } p ? (p.Entity, p.Var) : ("Tenant", "tenant");
        string[] values = s.Parent is null ? ["Id = input.Id,", "TenantId = tenant.Id,", .. given] : ["Id = input.Id,", .. given];
        var first = s.Parent is null ? "" : $"{ownerVar}, ";
        var usings = Usings(["Core", $"Fakes.{n.Plural}", "LeanFake", n.Ns, $"{n.Ns}.Models",
            s.Parent?.Namespace ?? $"{n.Server}.Domain.Tenants"]);
        return $$"""
            namespace {{n.App}}.SharedTestHelpers.EntityGraphs;

            {{usings}}

            [GraphGraft]
            public static class {{n.Entity}}Blueprints
            {
                [Graft(Plural = "{{n.Plural}}")]
                public static readonly ChildInputBlueprint<TestSeed, {{owner}}, {{n.Entity}}Input, {{n.Entity}}> {{n.Entity}} = Blueprint
                    .ChildFromInput<TestSeed, {{owner}}, {{n.Entity}}Input, {{n.Entity}}>(
                        () => new(),
                        ({{ownerVar}}, input, _) => Server.Domain.{{n.Plural}}.{{n.Entity}}.Create({{first}}new {{n.Entity}}ForCreation
                        {
            {{Block(values, 16)}}
                        }))
            {{Block(derives, 8)}}
            }
            """;
    }

    private static string RuleBody(Spec s, Field f)
    {
        var e = s.Names.Entity;
        return f.Kind switch
        {
            Kind.Text when f.Optional => $"Fit(g.Lorem.Sentence(), {e}.{f.Name}MaxLength)",
            Kind.Text => $"Fit(g.Commerce.ProductName(), {e}.{f.Name}MaxLength)",
            Kind.Int => $"g.Random.Int({e}.{f.Name}Minimum, {e}.{f.Name}Maximum)",
            Kind.Bool => "g.Random.Bool()",
            Kind.Date or Kind.ZonedDate => "g.Date.FutureDateOnly()",
            Kind.TimeZone => "g.PickRandom(TimeZones)",
            Kind.Instant => "g.Date.FutureOffset()",
            Kind.ParentId => throw new InvalidOperationException("A reference has no rule: the graph adds its parent."),
        };
    }

    public static string Rules(Spec s)
    {
        var n = s.Names;
        var rules = s.CreationFields.Select(f => $"public static {f.Type.TrimEnd('?')} {f.Name}(Gen g) => {RuleBody(s, f)};");
        var zones = s.HasZone
            ? """
                private static readonly string[] TimeZones =
                    ["Pacific/Tongatapu", "Asia/Tokyo", "Europe/Berlin", "America/Chicago", "America/Los_Angeles", "Pacific/Honolulu"];


                """
            : "";
        return $$"""
            namespace {{n.App}}.SharedTestHelpers.Fakes.{{n.Plural}};

            using {{n.Server}}.Domain.{{n.Plural}};
            using LeanFake;

            /// <summary>
            /// The one definition of a realistic {{n.Words}}. Each method is named for the property that it fills.
            /// The shape fakes and the entity graph blueprint use these methods, so a change here reaches all of them.
            /// </summary>
            public static class {{n.Entity}}Rules
            {
            {{Block([zones + string.Join("""



                """, rules)], 4)}}

                private static string Fit(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
            }
            """;
    }

    public static string FakeForCreationDto(Spec s)
    {
        var n = s.Names;
        return $$"""
            namespace {{n.App}}.SharedTestHelpers.Fakes.{{n.Plural}};

            using {{n.Server}}.Domain.{{n.Plural}}.Dtos;
            using LeanFake;

            [Fake<{{n.Entity}}ForCreationDto>(typeof({{n.Entity}}Rules))]
            public sealed partial class Fake{{n.Entity}}ForCreationDto;
            """;
    }
}
