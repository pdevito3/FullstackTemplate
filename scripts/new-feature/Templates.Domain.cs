/// <summary>
/// The text of each file. A block of lines goes into a template at column 0 and carries its own indent.
/// </summary>
internal static partial class Templates
{
    private static string Block(IEnumerable<string> lines, int indent)
    {
        var pad = new string(' ', indent);
        return string.Join("\n", lines.SelectMany(line => line.Split('\n')).Select(line => line.Length == 0 ? "" : pad + line));
    }

    private static string Mark(Field f) => f.NeedsMark ? (f.Sensitive ? "[Sensitive] " : "[NotSensitive] ") : "";

    /// <summary>
    /// The text as a C# string literal. A text with a quote gets a raw string literal, because FSTSTR001 refuses \" in
    /// the code that the script writes. The delimiter has one quote more than the longest run of quotes in the text.
    /// </summary>
    private static string Literal(string text)
    {
        if (!text.Contains('"'))
            return '"' + text.Replace(@"\", @"\\") + '"';
        if (text.StartsWith('"') || text.EndsWith('"') || text.Contains('\n'))
            throw new FeatureException($"A raw string on one line cannot hold the text: {text}");
        int longest = 0, run = 0;
        foreach (var c in text)
        {
            run = c == '"' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        var quotes = new string('"', Math.Max(3, longest + 1));
        return quotes + text + quotes;
    }

    private static string Missing(Spec s, Field f) => Literal(Texts.Missing(s, f));

    private static string TooLong(Spec s, Field f, string owner) => "$" + Literal(Texts.TooLong(s, f, $"{{{owner}{f.Name}MaxLength}}"));

    private static string BadCharacter(Spec s, Field f) => Literal(Texts.BadCharacter(s, f));

    private static string OutOfRange(Spec s, Field f, string owner)
        => "$" + Literal(Texts.OutOfRange(s, f, $"{{{owner}{f.Name}Minimum}}", $"{{{owner}{f.Name}Maximum}}"));

    private static bool IsRequiredString(Field f) => f.Kind is Kind.TimeZone or Kind.ParentId || f is { Kind: Kind.Text, Optional: false };

    private static string ModelProperty(Field f) => IsRequiredString(f)
        ? $"public string {f.Name} {{ get; init; }} = default!;"
        : $"public {f.Type} {f.Name} {{ get; init; }}";

    private static string Assign(Field f, string source) => f.Kind switch
    {
        Kind.Instant => $"{f.Name} = {source}.{f.Name}.ToUniversalTime()",
        Kind.TimeZone => $"{f.Name} = TimeZoneId.Of({source}.{f.Name})",
        _ => $"{f.Name} = {source}.{f.Name}",
    };

    private static IEnumerable<string> CopyForUpdate(Spec s, string source)
        => s.Updatable.Select(f => $"{f.Name} = {source}.{f.Name},").Append($"Version = {source}.Version,");

    private static string Usings(params IEnumerable<string?>[] groups)
        => string.Join("\n", groups.SelectMany(g => g).OfType<string>().Distinct()
            .OrderBy(u => u == "System" || u.StartsWith("System.", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(u => u, StringComparer.Ordinal)
            .Select(u => $"using {u};"));

    public static string Entity(Spec s)
    {
        var (n, p) = (s.Names, s.Parent);
        var constants = s.Fields.SelectMany(f => f.Kind switch
        {
            Kind.Text => [$"public const int {f.Name}MaxLength = 200;"],
            Kind.Int => new[] { $"public const int {f.Name}Minimum = 0;", $"public const int {f.Name}Maximum = 10_000;" },
            _ => [],
        });
        var properties = s.Fields.Select(f => f.Kind == Kind.TimeZone
            ? $"{Mark(f)}public TimeZoneId {f.Name} {{ get; private set; }} = default!;"
            : IsRequiredString(f)
                ? $"{Mark(f)}public string {f.Name} {{ get; private set; }} = default!;"
                : $"{Mark(f)}public {f.Type} {f.Name} {{ get; private set; }}");
        var create = s.Fields.Select(f => f.Kind == Kind.ParentId ? $"{f.Name} = {p!.Var}.Id," : Assign(f, $"{n.Var}ForCreation") + ",");
        var update = s.Updatable.Select(f => Assign(f, $"{n.Var}ForUpdate") + ";");
        var same = string.Join("\n            && ", s.Updatable.Select(f => f.Kind == Kind.Instant
            ? $"{n.Var}ForUpdate.{f.Name}.ToUniversalTime() == {f.Name}"
            : $"{n.Var}ForUpdate.{f.Name} == {f.Name}"));
        var rules = s.Fields.SelectMany(f => Rules(s, f, n.Var));
        var parameters = p is null ? $"{n.Entity}ForCreation {n.Var}ForCreation" : $"{p.Entity} {p.Var}, {n.Entity}ForCreation {n.Var}ForCreation";
        var tenant = p is null ? $"{n.Var}ForCreation.TenantId" : $"{p.Var}.TenantId";
        var usings = Usings(["DomainEvents", "Exceptions", "Models", "Tenants", s.HasZone ? "TimeZones" : null, p?.Namespace]);

        return $$"""
            namespace {{n.Ns}};

            {{usings}}

            public class {{n.Entity}} : BaseEntity, ITenantable
            {
                public const string IdPrefix = "{{n.Prefix}}";
            {{Block(constants, 4)}}

                [NotSensitive] public string TenantId { get; private set; } = default!;
            {{Block(properties, 4)}}

                public static {{n.Entity}} Create({{parameters}})
                {
                    var {{n.Var}} = new {{n.Entity}}
                    {
                        TenantId = {{tenant}},
            {{Block(create, 12)}}
                    };
                    if ({{n.Var}}ForCreation.Id is not null)
                        {{n.Var}}.SetId({{n.Var}}ForCreation.Id);

                    Validate{{n.Entity}}({{n.Var}});
                    {{n.Var}}.QueueDomainEvent(new {{n.Entity}}Created({{n.Var}}.Id));

                    return {{n.Var}};
                }

                public {{n.Entity}} Update({{n.Entity}}ForUpdate {{n.Var}}ForUpdate)
                {
                    GuardVersion({{n.Var}}ForUpdate.Version);
                    if (HasValuesOf({{n.Var}}ForUpdate))
                        return this;

            {{Block(update, 8)}}

                    Validate{{n.Entity}}(this);
                    QueueDomainEvent(new {{n.Entity}}Updated(Id));

                    return this;
                }

                public bool HasValuesOf({{n.Entity}}ForUpdate {{n.Var}}ForUpdate)
                    => {{same}};

                private static void Validate{{n.Entity}}({{n.Entity}} {{n.Var}})
                {
                    ValidationException.Must(EntityId.IsValid({{n.Var}}.TenantId, Tenant.IdPrefix), "tenantId", "Please provide a valid tenant ID.");
            {{Block(rules, 8)}}
                }

                protected {{n.Entity}}() : base(IdPrefix) { } // For EF Core
            }
            """;
    }

    private static IEnumerable<string> Rules(Spec s, Field f, string target)
    {
        var value = $"{target}.{f.Name}";
        var longer = $"""
            ValidationException.ThrowWhenLongerThan({value}, {f.Name}MaxLength, "{f.Json}",
                {TooLong(s, f, "")});
            """;
        var character = $"""
            ValidationException.ThrowWhenHasCharacterPostgresCannotStore({value}, "{f.Json}",
                {BadCharacter(s, f)});
            """;
        return f.Kind switch
        {
            Kind.Text when f.Optional =>
            [
                $"if ({value} is not null)",
                "{",
                Block([longer, character], 4),
                "}",
            ],
            Kind.Text => [$"""ValidationException.ThrowWhenNullOrWhitespace({value}, "{f.Json}", {Missing(s, f)});""", longer, character],
            Kind.Int =>
            [
                $"""
                ValidationException.Must({value} is >= {f.Name}Minimum and <= {f.Name}Maximum, "{f.Json}",
                    {OutOfRange(s, f, "")});
                """,
            ],
            Kind.Date or Kind.ZonedDate or Kind.Instant => [$"""ValidationException.MustNot({value} == default, "{f.Json}", {Missing(s, f)});"""],
            Kind.Bool or Kind.TimeZone or Kind.ParentId => [],
        };
    }

    public static string Event(Spec s, string what) => $$"""
        namespace {{s.Names.Ns}}.DomainEvents;

        public sealed record {{s.Names.Entity}}{{what}}(string {{s.Names.Entity}}Id) : DomainEvent;
        """;

    public static string ForCreation(Spec s) => $$"""
        namespace {{s.Names.Ns}}.Models;

        public sealed record {{s.Names.Entity}}ForCreation
        {
            /// <summary>A fixed ID with the prefix of the entity. When it is null, the entity makes a new ID.</summary>
            public string? Id { get; init; }
        {{(s.Parent is null ? "    public string TenantId { get; init; } = default!;\n" : "")}}{{Block(s.CreationFields.Select(ModelProperty), 4)}}
        }
        """;

    public static string ForUpdate(Spec s) => $$"""
        namespace {{s.Names.Ns}}.Models;

        public sealed record {{s.Names.Entity}}ForUpdate
        {
        {{Block(s.Updatable.Select(ModelProperty), 4)}}
            public uint Version { get; init; }
        }
        """;

    public static string Dto(Spec s) => $$"""
        namespace {{s.Names.Ns}}.Dtos;

        public sealed record {{s.Names.Entity}}Dto
        {
            public string Id { get; init; } = default!;
        {{Block(s.Fields.Select(ModelProperty), 4)}}
            public uint Version { get; init; }

            /// <summary>The actions that the caller can send for this {{s.Names.Words}} now. A button in the SPA reads this list.</summary>
            [NamesOf<{{s.Names.Entity}}Action>]
            public IReadOnlyList<string> AllowedActions { get; init; } = [];
        }
        """;

    /// <summary>
    /// The action table of the entity. No rule of an action reads the record, so the table reads only the caller, as
    /// <c>AgentAction</c> does (docs/backend/domain-entities.md#allowed-actions).
    /// </summary>
    public static string Action(Spec s)
    {
        var n = s.Names;
        var e = n.Entity;
        return $$"""
            namespace {{n.Ns}};

            using Ardalis.SmartEnum;
            using Exceptions;
            using Users;

            /// <summary>
            /// A command that a caller can send for {{n.A}} {{n.Words}} record. Each action names the permissions that it needs, so
            /// <see cref="AllowedFor"/> and <see cref="GuardCaller"/> read one table and cannot disagree. Each member reads the
            /// {{n.WordsPlural}} of the own tenant, so an action needs no read permission.
            /// </summary>
            public partial class {{e}}Action : ValueObject, IFixedNames
            {
                private readonly {{e}}ActionEnum _action;

                private {{e}}Action({{e}}ActionEnum action) => _action = action;

                public string Value => _action.Name;

                public override string ToString() => Value;

                public static List<string> ListNames() => {{e}}ActionEnum.List.OrderBy(x => x.Value).Select(x => x.Name).ToList();

                public static {{e}}Action Update() => new({{e}}ActionEnum.Update);
                public static {{e}}Action Delete() => new({{e}}ActionEnum.Delete);

                /// <summary>Call it before the load, so a caller without the permission gets a 403 for any ID.</summary>
                /// <exception cref="ForbiddenAccessException">The caller lacks a permission. The message names the first one.</exception>
                public void GuardCaller(Caller caller) => caller.Require(_action.Needs);

                internal static IReadOnlyList<{{e}}Action> AllowedFor(Caller caller)
                    => {{e}}ActionEnum.List
                        .OrderBy(action => action.Value)
                        .Where(action => action.Needs.All(caller.Has))
                        .Select(action => new {{e}}Action(action))
                        .ToList();

                private sealed class {{e}}ActionEnum : SmartEnum<{{e}}ActionEnum>
                {
                    public static readonly {{e}}ActionEnum Update = new(nameof(Update), 0, [Permission.{{n.Permission}}()]);

                    public static readonly {{e}}ActionEnum Delete = new(nameof(Delete), 1, [Permission.{{n.Permission}}()]);

                    private {{e}}ActionEnum(string name, int value, Permission[] needs) : base(name, value) => Needs = needs;

                    public Permission[] Needs { get; }
                }
            }
            """;
    }

    private static string RequestProperty(Spec s, Field f)
    {
        var e = s.Names.Entity;
        return f.Kind switch
        {
            Kind.Text when f.Optional => $$"""
                [SchemaMaxLength(typeof({{e}}), nameof({{e}}.{{f.Name}}MaxLength))]
                public string? {{f.Name}} { get; init; }
                """,
            Kind.Text => $$"""
                [RequiredField]
                [SchemaMaxLength(typeof({{e}}), nameof({{e}}.{{f.Name}}MaxLength))]
                public string {{f.Name}} { get; init; } = default!;
                """,
            Kind.Int => $$"""
                [SchemaMinimum(typeof({{e}}), nameof({{e}}.{{f.Name}}Minimum))]
                [SchemaMaximum(typeof({{e}}), nameof({{e}}.{{f.Name}}Maximum))]
                public required int {{f.Name}} { get; init; }
                """,
            Kind.ParentId => $$"""
                [RequiredField]
                [SchemaMaxLength(typeof(EntityId), nameof(EntityId.MaxLength))]
                public string {{f.Name}} { get; init; } = default!;
                """,
            Kind.TimeZone => $$"""
                [RequiredField]
                [SchemaMaxLength(typeof(TimeZoneId), nameof(TimeZoneId.MaxLength))]
                public string {{f.Name}} { get; init; } = default!;
                """,
            _ => $"public required {f.Type} {f.Name} {{ get; init; }}",
        };
    }

    public static string ForCreationDto(Spec s) => $$"""
        namespace {{s.Names.Ns}}.Dtos;

        {{Usings(["Resources", s.HasZone ? "TimeZones" : null])}}

        public sealed record {{s.Names.Entity}}ForCreationDto
        {
        {{Block([string.Join("""



            """, s.Fields.Select(f => RequestProperty(s, f)))], 4)}}
        }
        """;

    public static string ForUpdateDto(Spec s) => $$"""
        namespace {{s.Names.Ns}}.Dtos;

        using Resources;

        public sealed record {{s.Names.Entity}}ForUpdateDto
        {
        {{Block([string.Join("""



            """, s.Updatable.Select(f => RequestProperty(s, f)))], 4)}}

            /// <summary>The version of the {{s.Names.Words}} that the caller loaded. A stale version gives 409.</summary>
            public required uint Version { get; init; }
        }
        """;

    public static string ParametersDto(Spec s) => $$"""
        namespace {{s.Names.Ns}}.Dtos;

        using Resources;

        public sealed class {{s.Names.Entity}}ParametersDto : BasePaginationParameters
        {
            public string? Filters { get; set; }

            public string? SortOrder { get; set; }

            public static {{s.Names.Entity}}ParametersDto From(
                int? pageNumber, int? pageSize, string? filters, string? sortOrder)
            {
                var parameters = new {{s.Names.Entity}}ParametersDto
                {
                    Filters = string.IsNullOrEmpty(filters) ? null : filters,
                    SortOrder = string.IsNullOrEmpty(sortOrder) ? null : sortOrder,
                };
                parameters.SetPage(pageNumber, pageSize);
                return parameters;
            }
        }
        """;

    public static string Mapper(Spec s)
    {
        var (e, v) = (s.Names.Entity, s.Names.Var);
        var toCreation = s.Ref is { } reference
            ? $"""
                [MapperIgnoreTarget(nameof({e}ForCreation.Id))]
                [MapperIgnoreSource(nameof({e}ForCreationDto.{reference.Name}))]
                public static partial {e}ForCreation To{e}ForCreation(this {e}ForCreationDto dto);
                """
            : $"""
                [MapperIgnoreTarget(nameof({e}ForCreation.Id))]
                public static partial {e}ForCreation To{e}ForCreation(this {e}ForCreationDto dto, string tenantId);
                """;
        var zone = s.HasZone ? """


                private static string MapTimeZone(TimeZoneId timeZone) => timeZone.Value;
            """ : "";
        var rows = Naming.Identifier(Naming.Camel(s.Names.Plural));
        return $$"""
            namespace {{s.Names.Ns}}.Mappings;

            {{Usings(["Dtos", "Models", "Riok.Mapperly.Abstractions", s.HasZone ? "TimeZones" : null, "Users"])}}

            [Mapper]
            public static partial class {{e}}Mapper
            {
                /// <summary>The DTO with the actions that <paramref name="caller"/> can send for the {{s.Names.Words}}.</summary>
                public static {{e}}Dto To{{e}}Dto(this {{e}} {{v}}, Caller caller)
                    => {{v}}.To{{e}}DtoWithoutActions() with { AllowedActions = NamesOf({{e}}Action.AllowedFor(caller)) };

                /// <summary>Gives each row of a list the actions that <paramref name="caller"/> can send for it.</summary>
                public static void AddAllowedActions(this List<{{e}}Dto> {{rows}}, Caller caller)
                {
                    var allowedActions = NamesOf({{e}}Action.AllowedFor(caller));
                    for (var i = 0; i < {{rows}}.Count; i++)
                        {{rows}}[i] = {{rows}}[i] with { AllowedActions = allowedActions };
                }

                // It takes the configuration of To{{e}}DtoWithoutActions.
                public static partial IQueryable<{{e}}Dto> To{{e}}DtoWithoutActionsQueryable(this IQueryable<{{e}}> queryable);

            {{Block([toCreation], 4)}}

                public static partial {{e}}ForUpdate To{{e}}ForUpdate(this {{e}}ForUpdateDto dto);

                [MapperIgnoreSource(nameof({{e}}.TenantId))]
                [MapperIgnoreSource(nameof({{e}}.LastModifiedOn))]
                [MapperIgnoreSource(nameof({{e}}.IsDeleted))]
                [MapperIgnoreSource(nameof({{e}}.DomainEvents))]
                [MapperIgnoreTarget(nameof({{e}}Dto.AllowedActions))]
                private static partial {{e}}Dto To{{e}}DtoWithoutActions(this {{e}} {{v}});

                private static List<string> NamesOf(IEnumerable<{{e}}Action> actions) => actions.Select(a => a.Value).ToList();{{zone}}
            }
            """;
    }

    public static string Configuration(Spec s)
    {
        var e = s.Names.Entity;
        var columns = s.Fields.Select(f => f.Kind switch
        {
            Kind.Text when f.Optional => $"""
                builder.Property(e => e.{f.Name})
                    .HasMaxLength({e}.{f.Name}MaxLength);
                """,
            Kind.Text => $"""
                builder.Property(e => e.{f.Name})
                    .IsRequired()
                    .HasMaxLength({e}.{f.Name}MaxLength);
                """,
            Kind.ParentId => $$"""
                builder.Property(e => e.{{f.Name}})
                    .IsRequired()
                    .HasMaxLength(EntityId.MaxLength)
                    .UseCollation(EntityId.Collation);

                builder.HasOne<{{s.Parent!.Entity}}>()
                    .WithMany()
                    .HasForeignKey(e => e.{{f.Name}})
                    .OnDelete(DeleteBehavior.ClientNoAction);
                """,
            Kind.TimeZone => $$"""
                builder.ComplexProperty(e => e.{{f.Name}}, timeZone =>
                {
                    timeZone.Property(t => t.Value)
                        .HasColumnName("{{f.Snake}}")
                        .HasMaxLength(TimeZoneId.MaxLength)
                        .IsRequired();
                });
                """,
            _ => null,
        }).OfType<string>();
        var usings = Usings(["Domain", $"Domain.{s.Names.Plural}", "Domain.Tenants", s.HasZone ? "Domain.TimeZones" : null,
            s.Parent?.Namespace, "Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore.Metadata.Builders"]);
        return $$"""
            namespace {{s.Names.Server}}.Databases.EntityConfigurations;

            {{usings}}

            public sealed class {{e}}Configuration : IEntityTypeConfiguration<{{e}}>
            {
                public void Configure(EntityTypeBuilder<{{e}}> builder)
                {
                    builder.HasKey(e => e.Id);
                    builder.Property(e => e.Id)
                        .HasMaxLength(EntityId.MaxLength)
                        .UseCollation(EntityId.Collation);

                    builder.Property(e => e.TenantId)
                        .IsRequired()
                        .HasMaxLength(EntityId.MaxLength)
                        .UseCollation(EntityId.Collation);

                    builder.HasOne<Tenant>()
                        .WithMany()
                        .HasForeignKey(e => e.TenantId)
                        .OnDelete(DeleteBehavior.ClientNoAction);

            {{Block([string.Join("""



                """, columns)], 8)}}

                    builder.HasIndex(e => new { e.TenantId, e.{{s.Title.Name}}, e.Id });
                }
            }
            """;
    }

    public static string AddFeature(Spec s)
    {
        var (n, v) = (s.Names, s.Names.Var);
        var start = new List<string>();
        var body = new List<string>();
        if (s.Parent is { } p && s.Ref is { } r)
        {
            start.AddRange([$"""Activity.Current?.SetTag("app.{p.Snake}_id", request.Dto.{r.Name});""", ""]);
            body.AddRange([
                $$"""
                // A malformed ID matches no row, and Postgres cannot read some of them, such as one with U+0000
                var {{p.Var}} = EntityId.IsValid(request.Dto.{{r.Name}}, {{p.Entity}}.IdPrefix)
                    ? await dbContext.{{p.Plural}}
                        .TagWithOperationCallSite("{{n.SnakePlural}}.add.load_{{p.Snake}}")
                        .FirstOrDefaultAsync(x => x.Id == request.Dto.{{r.Name}}, ct)
                    : null;
                if ({{p.Var}} is null)
                    throw new ValidationException("{{r.Json}}", {{Literal(Texts.ParentMissing(r))}});
                """,
                "",
                $"var {v} = {n.Entity}.Create({p.Var}, request.Dto.To{n.Entity}ForCreation());",
            ]);
        }
        else
        {
            body.Add($"var {v} = {n.Entity}.Create(request.Dto.To{n.Entity}ForCreation(tenantId));");
        }
        start.AddRange([
            "var caller = await permissionGuard.GetCallerAsync(cancellationToken);",
            $"caller.Require(Permission.{n.Permission}());",
        ]);
        body.AddRange([
            $"""Activity.Current?.SetTag("app.{n.Snake}_id", {v}.Id);""",
            "",
            $"await dbContext.{n.Plural}.AddAsync({v}, ct);",
            "await dbContext.SaveChangesAsync(ct);",
            $"return {v};",
        ]);
        var usings = Usings(["System.Diagnostics", "Databases", "Dtos", "Exceptions", "Mappings", "MediatR",
            "Microsoft.EntityFrameworkCore", "Resources", "Serilog", "Users", s.Parent?.Namespace]);
        return $$"""
            namespace {{n.Ns}}.Features;

            {{usings}}

            public static class Add{{n.Entity}}
            {
                public sealed record Command({{n.Entity}}ForCreationDto Dto) : IRequest<{{n.Entity}}Dto>;

                public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard)
                    : IRequestHandler<Command, {{n.Entity}}Dto>
                {
                    private readonly ILogger _logger = Log.ForContext<Handler>();

                    public async Task<{{n.Entity}}Dto> Handle(Command request, CancellationToken cancellationToken)
                    {
            {{Block(start, 12)}}

                        var tenantId = dbContext.CurrentTenantScope.TenantId
                            ?? throw new ForbiddenAccessException({{Literal(Texts.AddToOtherTenant(s))}});
                        Activity.Current?.SetTag("app.tenant_id", tenantId);

                        // The shared lock keeps a tenant delete out until the save, so the {{n.Words}} does not land in a deleted tenant.
                        var added = await RootLock.Tenant.RunSharedAsync(dbContext, tenantId, async ct =>
                        {
                            var tenantExists = await dbContext.Tenants
                                .TagWithOperationCallSite("{{n.SnakePlural}}.add.tenant_exists")
                                .AnyAsync(t => t.Id == tenantId, ct);
                            if (!tenantExists)
                                throw new NotFoundException("The tenant does not exist.");

            {{Block(body, 16)}}
                        }, cancellationToken);

                        _logger.Here().Information("Added {{n.Words}} {{{n.Entity}}Id}", added.Id);

                        return added.To{{n.Entity}}Dto(caller);
                    }
                }
            }
            """;
    }

    public static string GetFeature(Spec s)
    {
        var n = s.Names;
        return $$"""
            namespace {{n.Ns}}.Features;

            using System.Diagnostics;
            using Databases;
            using Dtos;
            using Mappings;
            using MediatR;
            using Users;

            public static class Get{{n.Entity}}
            {
                public sealed record Query(string Id) : IRequest<{{n.Entity}}Dto>;

                public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard)
                    : IRequestHandler<Query, {{n.Entity}}Dto>
                {
                    public async Task<{{n.Entity}}Dto> Handle(Query request, CancellationToken cancellationToken)
                    {
                        Activity.Current?.SetTag("app.{{n.Snake}}_id", request.Id);

                        var caller = await permissionGuard.GetCallerAsync(cancellationToken);

                        var {{n.Var}} = await dbContext.{{n.Plural}}
                            .TagWithOperationCallSite("{{n.SnakePlural}}.get_by_id")
                            .GetById(request.Id, cancellationToken);
                        return {{n.Var}}.To{{n.Entity}}Dto(caller);
                    }
                }
            }
            """;
    }

    public static string ListFeature(Spec s)
    {
        var n = s.Names;
        var rows = Naming.Identifier(Naming.Camel(n.Plural));
        return $$"""
            namespace {{n.Ns}}.Features;

            using Databases;
            using Dtos;
            using Mappings;
            using MediatR;
            using Microsoft.EntityFrameworkCore;
            using Resources;
            using Users;

            public static class Get{{n.Entity}}List
            {
                public sealed record Query({{n.Entity}}ParametersDto Parameters) : IRequest<PagedList<{{n.Entity}}Dto>>;

                public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard)
                    : IRequestHandler<Query, PagedList<{{n.Entity}}Dto>>
                {
                    public async Task<PagedList<{{n.Entity}}Dto>> Handle(Query request, CancellationToken cancellationToken)
                    {
                        var caller = await permissionGuard.GetCallerAsync(cancellationToken);

                        var queryKitConfig = new CustomQueryKitConfiguration();

                        var query = dbContext.{{n.Plural}}
                            .TagWithOperationCallSite("{{n.SnakePlural}}.list")
                            .AsNoTracking()
                            .To{{n.Entity}}DtoWithoutActionsQueryable();

                        if (!string.IsNullOrWhiteSpace(request.Parameters.Filters))
                            query = query.ApplyFilters(request.Parameters.Filters, queryKitConfig);

                        query = string.IsNullOrWhiteSpace(request.Parameters.SortOrder)
                            ? query.OrderBy(x => x.{{s.Title.Name}}).ThenBy(x => x.Id)
                            : query.ApplySortOrder(request.Parameters.SortOrder, queryKitConfig).ThenBy(x => x.Id);

                        var {{rows}} = await PagedList.CreateAsync(
                            query,
                            request.Parameters.PageNumber,
                            request.Parameters.PageSize,
                            cancellationToken);
                        {{rows}}.AddAllowedActions(caller);
                        return {{rows}};
                    }
                }
            }
            """;
    }

    public static string UpdateFeature(Spec s)
    {
        var n = s.Names;
        return $$"""
            namespace {{n.Ns}}.Features;

            using System.Diagnostics;
            using Databases;
            using Dtos;
            using Mappings;
            using MediatR;
            using Resources;
            using Serilog;
            using Users;

            public static class Update{{n.Entity}}
            {
                public sealed record Command(string Id, {{n.Entity}}ForUpdateDto Dto) : IRequest<{{n.Entity}}Dto>;

                public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard)
                    : IRequestHandler<Command, {{n.Entity}}Dto>
                {
                    private readonly ILogger _logger = Log.ForContext<Handler>();

                    public async Task<{{n.Entity}}Dto> Handle(Command request, CancellationToken cancellationToken)
                    {
                        Activity.Current?.SetTag("app.{{n.Snake}}_id", request.Id);

                        var caller = await permissionGuard.GetCallerAsync(cancellationToken);
                        {{n.Entity}}Action.Update().GuardCaller(caller);

                        var {{n.Var}} = await dbContext.{{n.Plural}}
                            .TagWithOperationCallSite("{{n.SnakePlural}}.update.load")
                            .GetById(request.Id, cancellationToken);

                        var {{n.Var}}ForUpdate = request.Dto.To{{n.Entity}}ForUpdate();
                        var changes = !{{n.Var}}.HasValuesOf({{n.Var}}ForUpdate);
                        {{n.Var}}.Update({{n.Var}}ForUpdate);
                        await dbContext.SaveChangesAsync(cancellationToken);

                        if (changes)
                            _logger.Here().Information("Updated {{n.Words}} {{{n.Entity}}Id}", {{n.Var}}.Id);

                        return {{n.Var}}.To{{n.Entity}}Dto(caller);
                    }
                }
            }
            """;
    }

    public static string DeleteFeature(Spec s)
    {
        var n = s.Names;
        return $$"""
            namespace {{n.Ns}}.Features;

            using System.Diagnostics;
            using Databases;
            using MediatR;
            using Resources;
            using Serilog;
            using Users;

            public static class Delete{{n.Entity}}
            {
                public sealed record Command(string Id) : IRequest, IRunsAgainWhenRaced;

                public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard) : IRequestHandler<Command>
                {
                    private readonly ILogger _logger = Log.ForContext<Handler>();

                    public async Task Handle(Command request, CancellationToken cancellationToken)
                    {
                        Activity.Current?.SetTag("app.{{n.Snake}}_id", request.Id);

                        var caller = await permissionGuard.GetCallerAsync(cancellationToken);
                        {{n.Entity}}Action.Delete().GuardCaller(caller);

                        var {{n.Var}} = await dbContext.{{n.Plural}}
                            .TagWithOperationCallSite("{{n.SnakePlural}}.delete.load")
                            .GetById(request.Id, cancellationToken);

                        dbContext.{{n.Plural}}.Remove({{n.Var}});
                        await dbContext.SaveChangesAsync(cancellationToken);

                        _logger.Here().Information("Deleted {{n.Words}} {{{n.Entity}}Id}", {{n.Var}}.Id);
                    }
                }
            }
            """;
    }
}
