#!/usr/bin/env dotnet
// Writes a new tenant-owned entity: the entity, its EF configuration and migration, the DTOs and the mapper, the add,
// get, list, update, and delete features, the entrypoints, the permission, and the unit, integration, and functional
// tests. See .agents/skills/backend-feature/SKILL.md.
//
//   dotnet run scripts/new-feature.cs -- SupplyItem --fields "Name:text, Notes:text?, Quantity:int, IsActive:bool"
//   dotnet run scripts/new-feature.cs -- SupplyItem --fields "..." --entrypoints http,grpc,mcp --plural SupplyItems --prefix sup
//   dotnet run scripts/new-feature.cs -- Delivery --fields "Title:text, SupplyItem:ref, DueOn:zoned-date"
//
// A second run with the same input changes nothing. A run that would change a file that exists stops before it writes.

// CS1573 asks for a param tag on each parameter once one parameter has a tag. A record here documents only the
// parameters whose name does not tell their meaning.
#:property NoWarn=$(NoWarn);CS1573

// Nothing publishes this script, so it needs no native AOT packages.
#:property PublishAot=false

#:include new-feature/Templates.Domain.cs
#:include new-feature/Templates.Entrypoints.cs
#:include new-feature/Templates.TestData.cs
#:include new-feature/Templates.UnitTests.cs
#:include new-feature/Templates.IntegrationTests.cs
#:include new-feature/Templates.FunctionalTests.cs

using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;

try
{
    var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
    var repo = Repo.Load(root);
    var messagesOnly = args.Contains("--messages");
    var spec = Spec.Parse([.. args.Where(a => a != "--messages")], repo.App, repo.ProtoPackage);
    if (messagesOnly)
    {
        foreach (var line in Texts.All(spec))
            Console.WriteLine(line);
        return 0;
    }

    spec = spec.CheckedIn(repo);
    var plan = Plan.For(spec, repo);
    repo.RequireModelThatMatches(spec);
    var result = repo.Apply(plan, spec);
    var migration = repo.AddMigration(spec);
    if (result.Written.Count > 0 && migration.Count == 0)
        repo.RequireNoPendingModelChangesAfterWrite(spec, result);

    Console.WriteLine(result.Written.Count + migration.Count == 0
        ? $"The {spec.Names.Words} feature is already in the app. The script changed nothing."
        : $"Wrote {result.Written.Count} files and {migration.Count} migration files.");
    foreach (var file in result.Written.Concat(migration))
        Console.WriteLine($"  {file}");
    Console.WriteLine($"""

        Next:
        1. Write the domain rules in {spec.Names.EntityFile}: the limits, the messages, and the [Sensitive] marks.
        2. Update the API contract of the SPA. See .agents/skills/api-contract/SKILL.md.
        3. dotnet build {repo.App}.slnx
        4. dotnet test --solution {repo.App}.slnx
        """);
    if (spec.Parent is { } parent)
        Console.WriteLine($"""
            5. Decide what the delete of {parent.Entity} does with its {spec.Names.WordsPlural}: refuse, delete them too, or clear
               the reference. Load and save in RootLock.Tenant.RunExclusiveAsync, so that an add cannot link to it in the
               middle. See docs/backend/domain-events.md and docs/backend/concurrency.md.
            """);
    return 0;
}
catch (FeatureException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"The script stopped: {exception.Message}");
    return 1;
}

internal sealed class FeatureException(string message) : Exception(message);

internal enum Kind { Text, Int, Bool, Date, Instant, ZonedDate, TimeZone, ParentId }

[Flags]
internal enum Entrypoints { None = 0, Http = 1, Grpc = 2, Mcp = 4 }

internal sealed record Field(string Name, Kind Kind, bool Optional, bool Sensitive)
{
    public string Camel => Naming.Identifier(Naming.Camel(Name));
    public string Json => Naming.Camel(Name);
    public string Snake => Naming.Snake(Name);
    public string Words => Naming.Words(Kind == Kind.ParentId ? Name[..^"Id".Length] : Name);

    public string Label => char.ToUpperInvariant(Words[0]) + Words[1..];

    public bool NeedsMark => Kind is not (Kind.Int or Kind.Bool);

    public bool CreateOnly => Kind is Kind.ParentId or Kind.TimeZone;

    public string Type => Kind switch
    {
        Kind.Text => Optional ? "string?" : "string",
        Kind.Int => "int",
        Kind.Bool => "bool",
        Kind.Date or Kind.ZonedDate => "DateOnly",
        Kind.Instant => "DateTimeOffset",
        Kind.TimeZone or Kind.ParentId => "string",
    };
}

internal sealed record Parent(string Entity, string Namespace, string Plural, string BlueprintNamespace)
{
    public string Var => Naming.Identifier(Naming.Camel(Entity));
    public string Snake => Naming.Snake(Entity);
}

internal sealed record Names(string App, string Entity, string Plural, string Prefix, string ProtoPackage)
{
    public string Server => $"{App}.Server";
    public string Ns => $"{Server}.Domain.{Plural}";
    public string Var => Naming.Identifier(Naming.Camel(Entity));
    public string Snake => Naming.Snake(Entity);
    public string SnakePlural => Naming.Snake(Plural);
    public string KebabPlural => SnakePlural.Replace('_', '-');
    public string Words => Naming.Words(Entity);
    public string WordsPlural => Naming.Words(Plural);
    public string A => Naming.Article(Words);
    public string Permission => $"Manage{Plural}";
    public string PermissionName => $"manage_{SnakePlural}";
    public string PermissionWords => $"manage {WordsPlural}";
    public string Folder => $"{Server}/Domain/{Plural}";
    public string EntityFile => $"{Folder}/{Entity}.cs";
    public string GrpcPackage => $"{ProtoPackage}.{SnakePlural}.v1";
    public string GrpcService => $"{Plural}Service";
    public string Migration => $"Add{Plural}";
}

internal sealed record Spec(Names Names, IReadOnlyList<Field> Fields, Entrypoints Entrypoints, Parent? Parent = null)
{
    public Field Title => Fields[0];
    public bool Has(Entrypoints entrypoint) => Entrypoints.HasFlag(entrypoint);
    public Field? Ref => Fields.FirstOrDefault(f => f.Kind == Kind.ParentId);
    public bool HasZone => Fields.Any(f => f.Kind == Kind.TimeZone);

    public IEnumerable<Field> Updatable => Fields.Where(f => !f.CreateOnly);

    public IEnumerable<Field> CreationFields => Fields.Where(f => f.Kind != Kind.ParentId);

    public string ParentGraphStep => Parent is { } p ? $".Add{p.Entity}(out _)" : "";

    private static readonly HashSet<string> Reserved =
    [
        with(StringComparer.Ordinal),
        "Id", "TenantId", "Version", "LastModifiedOn", "IsDeleted", "DomainEvents", "IdPrefix", "Create", "Update", "Delete", "AllowedActions",
    ];

    private const string Usage = """
        Usage: dotnet run scripts/new-feature.cs -- <Entity> --fields "<Name:kind>, ..." [options]

        <Entity>       The PascalCase name of the entity, for example SupplyItem.
        --fields       The properties. A kind is text, text?, int, bool, date, zoned-date, instant, or ref. The first
                       property must be text: the list sorts by it. Add :public to text, date,
                       zoned-date, or instant when the value cannot hold personal data. Each other value of these
                       kinds is [Sensitive] in the audit log.
                       A zoned-date is a day in the time zone of the entity, so the script adds the property TimeZone.
                       Carrier:ref is the property CarrierId: the ID of a Carrier of the same tenant. An entity has
                       at most one ref, and the add sets it.
                       Example: "Name:text:public, Carrier:ref, Quantity:int, IsActive:bool, DueOn:zoned-date"
        --entrypoints  A list of http, grpc, and mcp, or none. The default is http.
        --plural       The plural of the entity. The default adds s, es, or ies.
        --prefix       The prefix of the ID: 1 to 17 lower-case letters. The default is the first 3 letters.
        --messages     Print each text of the feature that a person reads, and change no file.
        """;

    public static Spec Parse(string[] args, string app, string protoPackage)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
            throw new FeatureException(Usage);

        var entity = args[0];
        string? fields = null, plural = null, prefix = null, entrypoints = null;
        for (var i = 1; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length)
                throw new FeatureException($"""
                    The option {args[i]} has no value.

                    {Usage}
                    """);
            var value = args[i + 1];
            switch (args[i])
            {
                case "--fields": fields = value; break;
                case "--plural": plural = value; break;
                case "--prefix": prefix = value; break;
                case "--entrypoints": entrypoints = value; break;
                default: throw new FeatureException($"""
                    The option {args[i]} is not known.

                    {Usage}
                    """);
            }
        }

        RequirePascalCase(entity, "The entity name");
        plural ??= Naming.Plural(entity);
        RequirePascalCase(plural, "The plural");
        if (plural == entity)
            throw new FeatureException("The plural must not be the same as the entity name. Give --plural.");
        prefix ??= new string(entity.ToLowerInvariant().Take(3).ToArray());
        if (!Regex.IsMatch(prefix, "^[a-z]{1,17}$"))
            throw new FeatureException($"The ID prefix '{prefix}' must have 1 to 17 lower-case letters. Give --prefix.");

        var parsed = ParseFields(fields ?? throw new FeatureException($"""
            Give the properties with --fields.

            {Usage}
            """));
        if (parsed.Any(f => f.Name == entity))
            throw new FeatureException($"A property must not have the name of the entity, {entity}.");
        if (parsed.Any(f => f.Kind == Kind.ParentId && f.Name == $"{entity}Id"))
            throw new FeatureException($"An entity cannot refer to itself. Remove {entity}:ref.");
        var points = ParseEntrypoints(entrypoints ?? "http");
        if (points.HasFlag(Entrypoints.Grpc) && parsed.FirstOrDefault(f => f.Kind is Kind.Date or Kind.ZonedDate) is { } date)
            throw new FeatureException(
                $"The property {date.Name} is a date, and protobuf has no date type. Use instant, or leave out grpc.");

        return new Spec(new Names(app, entity, plural, prefix, protoPackage), parsed, points);
    }

    public Spec CheckedIn(Repo repo)
    {
        var n = Names;
        if (repo.HidesServerNamespace(n.Plural))
            throw new FeatureException(
                $"The namespace Domain.{n.Plural} would hide the namespace {n.Server}.{n.Plural} in the domain code. Give another --plural.");
        if (repo.TypeOwner(n.Entity, n.EntityFile) is { } typeOwner)
            throw new FeatureException($"The type {n.Entity} is in use in {typeOwner}. Give another entity name.");
        if (repo.IdPrefixOwner(n.Prefix, n.EntityFile) is { } owner)
            throw new FeatureException($"The ID prefix '{n.Prefix}' is in use in {owner}. Give another with --prefix.");
        if (Ref is not { } reference)
            return this;

        var parent = repo.FindParent(reference.Name[..^"Id".Length]);
        if (parent.Entity == "User")
            throw new FeatureException("A ref to User is not possible: the delete of a user must handle each record that "
                + "links to it (docs/backend/domain-events.md). Add the UserId property by hand after the run.");
        if (parent.Namespace.Contains(".Examples.", StringComparison.Ordinal))
            throw new FeatureException($"{parent.Entity} is an example, and scripts/remove-examples.cs deletes it. "
                + "Give a ref to an entity of the app.");
        if (LocalNames.Contains(parent.Var))
            throw new FeatureException($"The code that the script writes has a variable '{parent.Var}', so a ref to "
                + $"{parent.Entity} would not build. Add the {reference.Name} property by hand after the run.");
        return this with { Parent = parent };
    }

    // The variables of the code that the script writes, in the scopes where the variable of the parent goes
    private static readonly HashSet<string> LocalNames =
    [
        with(StringComparer.Ordinal),
        "act", "add", "added", "admin", "caller", "ct", "delete", "dto", "graph", "listed", "loaded", "member", "parentId", "pause",
        "refusal", "request", "rival", "row", "seed", "services", "tenant", "tenantExists", "tenantId", "testingServiceScope",
        "underTest", "update", "user",
    ];

    private static List<Field> ParseFields(string text)
    {
        var fields = new List<Field>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pieces = part.Split(':', StringSplitOptions.TrimEntries);
            if (pieces.Length is < 2 or > 3)
                throw new FeatureException($"The property '{part}' must be Name:kind or Name:kind:public.");
            var (given, kindText) = (pieces[0], pieces[1]);
            RequirePascalCase(given, $"The property name '{given}'");
            var optional = kindText.EndsWith('?');
            var kind = kindText.TrimEnd('?') switch
            {
                "text" => Kind.Text,
                "int" => Kind.Int,
                "bool" => Kind.Bool,
                "date" => Kind.Date,
                "zoned-date" => Kind.ZonedDate,
                "instant" => Kind.Instant,
                "ref" => Kind.ParentId,
                _ => throw new FeatureException(
                    $"The kind '{kindText}' of {given} is not known. Use text, text?, int, bool, date, zoned-date, instant, or ref."),
            };
            var name = kind == Kind.ParentId ? $"{given}Id" : given;
            if (Reserved.Contains(name))
                throw new FeatureException($"The property name {name} is reserved. Each entity has a member with this name.");
            if (fields.Any(f => f.Name == name))
                throw new FeatureException($"The property {name} is in the list two times.");

            if (optional && kind == Kind.ParentId)
                throw new FeatureException($"A ref cannot be optional. Remove the '?' from {given}.");
            if (optional && kind != Kind.Text)
                throw new FeatureException($"Only text can be optional. Make {name} text?, or remove the '?'.");

            var isPublic = pieces.Length == 3
                ? pieces[2] == "public"
                    ? true
                    : throw new FeatureException($"The mark '{pieces[2]}' of {name} is not known. Use public.")
                : false;
            if (isPublic && kind is Kind.Int or Kind.Bool or Kind.ParentId)
                throw new FeatureException($"A value of the kind {kindText} needs no mark. Remove :public from {given}.");

            fields.Add(new Field(name, kind, optional,
                Sensitive: kind is Kind.Text or Kind.Date or Kind.ZonedDate or Kind.Instant && !isPublic));
        }

        if (fields.Count == 0 || fields[0] is not { Kind: Kind.Text, Optional: false })
            throw new FeatureException("The first property must be required text, such as Name:text. The list sorts by it.");
        if (fields.Count(f => f.Kind == Kind.ParentId) > 1)
            throw new FeatureException("An entity can have one ref. Make the other references by hand after the run.");

        if (fields.FindIndex(f => f.Kind == Kind.ZonedDate) is var first and >= 0)
        {
            if (fields.Any(f => f.Name == "TimeZone"))
                throw new FeatureException("A zoned-date adds the property TimeZone. Give the other property another name.");
            fields.Insert(first, new Field("TimeZone", Kind.TimeZone, Optional: false, Sensitive: false));
        }
        return fields;
    }

    private static Entrypoints ParseEntrypoints(string text)
    {
        if (text == "none")
            return Entrypoints.None;
        var result = Entrypoints.None;
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result |= part switch
            {
                "http" => Entrypoints.Http,
                "grpc" => Entrypoints.Grpc,
                "mcp" => Entrypoints.Mcp,
                _ => throw new FeatureException($"The entrypoint '{part}' is not known. Use http, grpc, mcp, or none."),
            };
        }
        return result;
    }

    private static void RequirePascalCase(string name, string what)
    {
        if (!Regex.IsMatch(name, "^(?:[A-Z][a-z0-9]+)+$"))
            throw new FeatureException(
                $"{what} '{name}' must be PascalCase with no two capitals in a row, for example SupplyItem or SkuCode.");
    }
}

internal static class Naming
{
    private static readonly HashSet<string> Keywords =
    [
        with(StringComparer.Ordinal),
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
        "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    ];

    public static string Camel(string pascal) => char.ToLowerInvariant(pascal[0]) + pascal[1..];

    public static string Identifier(string name) => Keywords.Contains(name) ? "@" + name : name;

    public static string Snake(string pascal) => Regex.Replace(pascal, "(?<=[a-z0-9])(?=[A-Z])", "_").ToLowerInvariant();

    public static string Words(string pascal) => Snake(pascal).Replace('_', ' ');

    private static readonly string[] SoundStartsWithConsonant = ["uni", "use", "usa", "usu", "uti", "ure", "uri", "eu", "one", "once"];
    private static readonly string[] SoundStartsWithVowel = ["hour", "honest", "honor", "honour", "heir"];

    public static string Article(string words)
    {
        bool StartsWithAny(string[] prefixes) => prefixes.Any(p => words.StartsWith(p, StringComparison.Ordinal));
        if (StartsWithAny(SoundStartsWithVowel))
            return "an";
        if (StartsWithAny(SoundStartsWithConsonant))
            return "a";
        return "aeiou".Contains(words[0]) ? "an" : "a";
    }

    public static string Plural(string pascal)
    {
        if (Regex.IsMatch(pascal, "[^aeiou]y$"))
            return pascal[..^1] + "ies";
        return Regex.IsMatch(pascal, "(?:s|x|z|ch|sh)$") ? pascal + "es" : pascal + "s";
    }
}

/// <summary>A file that the feature owns. The script writes it only when it is missing.</summary>
internal sealed record FileWrite(string Path, string Text);

/// <summary>
/// Lines for a file that many features share, such as AppDbContext. The script puts them above the line
/// <c>// new-feature:{Slot}</c>, with its indent. When the file holds <see cref="Probe"/>, the lines are in already.
/// </summary>
/// <param name="WhenFileExists">The file is an example that scripts/remove-examples.cs can delete.</param>
internal sealed record Insertion(string Path, string Slot, string Probe, IReadOnlyList<string> Lines, bool WhenFileExists = false);

internal sealed record Plan(IReadOnlyList<FileWrite> Files, IReadOnlyList<Insertion> Insertions)
{
    public static Plan For(Spec spec, Repo repo)
    {
        var n = spec.Names;
        var files = new List<FileWrite>();
        void Add(string path, string text) => files.Add(new FileWrite(path, text.ReplaceLineEndings("\n").TrimEnd('\n') + "\n"));

        var server = n.Folder;
        Add(n.EntityFile, Templates.Entity(spec));
        Add($"{server}/{n.Entity}Action.cs", Templates.Action(spec));
        Add($"{server}/DomainEvents/{n.Entity}Created.cs", Templates.Event(spec, "Created"));
        Add($"{server}/DomainEvents/{n.Entity}Updated.cs", Templates.Event(spec, "Updated"));
        Add($"{server}/Models/{n.Entity}ForCreation.cs", Templates.ForCreation(spec));
        Add($"{server}/Models/{n.Entity}ForUpdate.cs", Templates.ForUpdate(spec));
        Add($"{server}/Dtos/{n.Entity}Dto.cs", Templates.Dto(spec));
        Add($"{server}/Dtos/{n.Entity}ForCreationDto.cs", Templates.ForCreationDto(spec));
        Add($"{server}/Dtos/{n.Entity}ForUpdateDto.cs", Templates.ForUpdateDto(spec));
        Add($"{server}/Dtos/{n.Entity}ParametersDto.cs", Templates.ParametersDto(spec));
        Add($"{server}/Mappings/{n.Entity}Mapper.cs", Templates.Mapper(spec));
        Add($"{n.Server}/Databases/EntityConfigurations/{n.Entity}Configuration.cs", Templates.Configuration(spec));

        var features = $"{server}/Features";
        Add($"{features}/Add{n.Entity}/Add{n.Entity}.cs", Templates.AddFeature(spec));
        Add($"{features}/Get{n.Entity}/Get{n.Entity}.cs", Templates.GetFeature(spec));
        Add($"{features}/Get{n.Entity}List/Get{n.Entity}List.cs", Templates.ListFeature(spec));
        Add($"{features}/Update{n.Entity}/Update{n.Entity}.cs", Templates.UpdateFeature(spec));
        Add($"{features}/Delete{n.Entity}/Delete{n.Entity}.cs", Templates.DeleteFeature(spec));

        if (spec.Has(Entrypoints.Http))
        {
            Add($"{features}/Add{n.Entity}/Add{n.Entity}.Http.cs", Templates.AddHttp(spec));
            Add($"{features}/Get{n.Entity}/Get{n.Entity}.Http.cs", Templates.GetHttp(spec));
            Add($"{features}/Get{n.Entity}List/Get{n.Entity}List.Http.cs", Templates.ListHttp(spec));
            Add($"{features}/Update{n.Entity}/Update{n.Entity}.Http.cs", Templates.UpdateHttp(spec));
            Add($"{features}/Delete{n.Entity}/Delete{n.Entity}.Http.cs", Templates.DeleteHttp(spec));
        }

        if (spec.Has(Entrypoints.Mcp))
        {
            Add($"{features}/Add{n.Entity}/Add{n.Entity}.Mcp.cs", Templates.AddMcp(spec));
            Add($"{features}/Get{n.Entity}/Get{n.Entity}.Mcp.cs", Templates.GetMcp(spec));
            Add($"{features}/Get{n.Entity}List/Get{n.Entity}List.Mcp.cs", Templates.ListMcp(spec));
            Add($"{features}/Update{n.Entity}/Update{n.Entity}.Mcp.cs", Templates.UpdateMcp(spec));
        }

        if (spec.Has(Entrypoints.Grpc))
        {
            var grpc = $"{server}/Grpc/v1";
            Add($"{grpc}/{n.SnakePlural}.proto", Templates.Proto(spec));
            Add($"{grpc}/{n.Plural}GrpcService.cs", Templates.GrpcService(spec));
            Add($"{grpc}/{n.Entity}GrpcMappings.cs", Templates.GrpcMappings(spec));
            Add($"{features}/Add{n.Entity}/Add{n.Entity}.Grpc.cs", Templates.AddGrpc(spec));
            Add($"{features}/Get{n.Entity}/Get{n.Entity}.Grpc.cs", Templates.GetGrpc(spec));
            Add($"{features}/Get{n.Entity}List/Get{n.Entity}List.Grpc.cs", Templates.ListGrpc(spec));
            Add($"{features}/Update{n.Entity}/Update{n.Entity}.Grpc.cs", Templates.UpdateGrpc(spec));
            Add($"{features}/Delete{n.Entity}/Delete{n.Entity}.Grpc.cs", Templates.DeleteGrpc(spec));
        }

        var helpers = $"tests/{n.App}.SharedTestHelpers";
        Add($"{helpers}/EntityGraphs/{n.Entity}Input.cs", Templates.GraphInput(spec));
        Add($"{helpers}/EntityGraphs/{n.Entity}Blueprints.cs", Templates.Blueprint(spec));
        Add($"{helpers}/Fakes/{n.Plural}/{n.Entity}Rules.cs", Templates.Rules(spec));
        Add($"{helpers}/Fakes/{n.Plural}/Fake{n.Entity}ForCreationDto.cs", Templates.FakeForCreationDto(spec));

        Add($"tests/{n.App}.UnitTests/Domain/{n.Plural}/{n.Entity}Tests.cs", Templates.UnitTests(spec));
        Add($"tests/{n.App}.UnitTests/Domain/{n.Plural}/{n.Entity}ActionTests.cs", Templates.ActionTests(spec));
        var integration = $"tests/{n.App}.IntegrationTests/FeatureTests/{n.Plural}";
        Add($"{integration}/{n.Entity}CommandTests.cs", Templates.CommandTests(spec));
        Add($"{integration}/{n.Entity}ListQueryTests.cs", Templates.ListQueryTests(spec));
        Add($"{integration}/{n.Entity}TenantDeleteRaceTests.cs", Templates.TenantDeleteRaceTests(spec));
        var functional = $"tests/{n.App}.FunctionalTests/FunctionalTests/{n.Plural}";
        if (spec.Has(Entrypoints.Http))
            Add($"{functional}/{n.Entity}HttpTests.cs", Templates.HttpTests(spec));
        if (spec.Has(Entrypoints.Mcp))
            Add($"{functional}/{n.Entity}McpToolTests.cs", Templates.McpTests(spec));
        if (spec.Has(Entrypoints.Grpc))
            Add($"{functional}/{n.Entity}GrpcTests.cs", Templates.GrpcTests(spec));

        return new Plan(files, InsertionsFor(spec, repo));
    }

    private static List<Insertion> InsertionsFor(Spec spec, Repo repo)
    {
        var n = spec.Names;
        var permission = $"tests/{n.App}.UnitTests/Domain/Users/PermissionTests.cs";
        var sweep = $"tests/{n.App}.FunctionalTests/FunctionalTests/Access/EndpointAccessSweepTests.cs";
        var permissionFile = $"{n.Server}/Domain/Users/Permission.cs";
        var value = repo.NextPermissionValue(permissionFile, n.Permission);
        var step = spec.ParentGraphStep;
        var sweepParent = spec.Parent is not null ? $"parentOf{n.Entity}" : null;
        var columnsTest = $"tests/{n.App}.UnitTests/Databases/StringColumnLengthTests.cs";

        var list = new List<Insertion>
        {
            new($"{n.Server}/Databases/AppDbContext.cs", "db-usings", $"using Domain.{n.Plural};", [$"using Domain.{n.Plural};"]),
            new($"{n.Server}/Databases/AppDbContext.cs", "db-sets", $"DbSet<{n.Entity}>",
                [$"public DbSet<{n.Entity}> {n.Plural} => Set<{n.Entity}>();"]),
            new(permissionFile, "permission-factories", $"Permission {n.Permission}()",
                [$"public static Permission {n.Permission}() => new(PermissionEnum.{n.Permission}.Name);"]),
            new(permissionFile, "permission-names", $"const string {n.Permission} =",
                [$"""public const string {n.Permission} = "{n.PermissionName}";"""]),
            new(permissionFile, "permission-values", $"PermissionEnum {n.Permission} =",
                [$"""public static readonly PermissionEnum {n.Permission} = new(Names.{n.Permission}, {value}, "{n.PermissionWords}");"""]),
            new("frontend/src/domain/users/components/permission-overrides.ts", "permission-labels", $"{n.PermissionName}:",
                [$"{n.PermissionName}: '{char.ToUpperInvariant(n.PermissionWords[0])}{n.PermissionWords[1..]}',"]),
            new(permission, "permission-names", $"""
                "{n.PermissionName}",
                """, [$"""
                "{n.PermissionName}",
                """]),
            new($"tests/{n.App}.IntegrationTests/FeatureTests/Tenancy/TenantDeleteOwnedRowsTests.cs", "tenant-owned-rows",
                $".Add{n.Entity}(out _)", [$".Under(tenant){step}.Add{n.Entity}(out _)"]),
            new(sweep, "sweep-graph", $".Add{n.Entity}(out var {n.Var})",
                [.. spec.Parent is { } owner ? [$".Add{owner.Entity}(out var {sweepParent})"] : Array.Empty<string>(),
                    $".Add{n.Entity}(out var {n.Var})", ".Under(tenant)"]),
            new(sweep, "sweep-inserts", $"InsertAsync({n.Var})",
                [.. sweepParent is null ? [] : new[] { $"await InsertAsync({sweepParent});" }, $"await InsertAsync({n.Var});"]),
            new(sweep, "sweep-ids", $"""["{n.KebabPlural}"] =""", [$"""["{n.KebabPlural}"] = {n.Var}.Id,"""]),
        };

        var columns = spec.Fields.Where(f => f.Kind == Kind.Text).Select(f =>
            $"""["{n.SnakePlural}.{f.Snake}"] = new("{f.Json}", Text, v => TestGraph.Start(out _){step}.Add{n.Entity}(out _, x => x.{f.Name} = v)),""").ToList();
        list.Add(new(columnsTest, "caller-columns", $"""["{n.SnakePlural}.{spec.Title.Snake}"]""", columns));
        if (spec.Fields.FirstOrDefault(f => f.Kind == Kind.TimeZone) is { } zone)
            list.Add(new(columnsTest, "fixed-option-columns", $"""["{n.SnakePlural}.{zone.Snake}"]""",
                [$"""["{n.SnakePlural}.{zone.Snake}"] = TimeZoneIds(),"""]));

        var open = new List<string>();
        if (spec.Has(Entrypoints.Http))
        {
            open.Add($"""["Get{n.Entity}"] = new("Each member reads the {n.WordsPlural} of the own tenant. The tenant filter hides each other tenant."),""");
            open.Add($"""["Get{n.Entity}List"] = new("Each member lists the {n.WordsPlural} of the own tenant. The tenant filter hides each other tenant."),""");
        }
        if (spec.Has(Entrypoints.Grpc))
        {
            open.Add($"""["/{n.GrpcPackage}.{n.GrpcService}/Get{n.Entity}"] = new("The gRPC method of Get{n.Entity}."),""");
            open.Add($"""["/{n.GrpcPackage}.{n.GrpcService}/List{n.Plural}"] = new("The gRPC method of Get{n.Entity}List."),""");
        }
        if (spec.Has(Entrypoints.Mcp))
        {
            list.Add(new($"tests/{n.App}.FunctionalTests/FunctionalTests/Tenants/TenantMcpToolTests.cs", "mcp-tools",
                $"""
                    "get_{n.Snake}",
                    """, [$"""
                    "add_{n.Snake}", "get_{n.Snake}", "list_{n.SnakePlural}", "update_{n.Snake}",
                    """]));
            open.Add($"""["get_{n.Snake}"] = new("ToolAccessKind.Read. Each member reads the {n.WordsPlural} of the own tenant, and the tenant filter hides the others."),""");
            open.Add($"""["list_{n.SnakePlural}"] = new("ToolAccessKind.Read. Each member lists the {n.WordsPlural} of the own tenant, and the tenant filter hides the others."),""");
        }
        list.AddRange(open.Select(line => new Insertion(sweep, "open-to-each-member", line[..line.IndexOf('=')], [line])));

        if (spec.Has(Entrypoints.Grpc))
        {
            var registration = $"{n.Server}/Resources/Entrypoints/EntrypointRegistration.cs";
            list.Add(new(registration, "grpc-usings", $"using Domain.{n.Plural}.Grpc.V1;", [$"using Domain.{n.Plural}.Grpc.V1;"]));
            list.Add(new(registration, "grpc-services", $"MapGrpcService<{n.Plural}GrpcService>",
                [$"app.MapGrpcService<{n.Plural}GrpcService>();"]));
        }
        return list;
    }
}

internal sealed record ApplyResult(IReadOnlyList<string> Written);

internal sealed partial class Repo(string root, string app, string protoPackage)
{
    public string App => app;
    public string ProtoPackage => protoPackage;

    public static Repo Load(string root)
    {
        var app = Directory.GetFiles(root, "*.slnx") is [var solution]
            ? Path.GetFileNameWithoutExtension(solution)
            : throw new FeatureException($"The folder {root} must hold exactly one .slnx file.");
        var tenants = Path.Combine(root, $"{app}.Server", "Domain", "Tenants", "Grpc", "v1", "tenants.proto");
        var package = File.Exists(tenants) && TenantsPackage().Match(File.ReadAllText(tenants)) is { Success: true } match
            ? match.Groups[1].Value
            : app.ToLowerInvariant();
        return new Repo(root, app, package);
    }

    /// <summary>The file that declares the prefix, other than <paramref name="ownFile"/>, or null.</summary>
    public string? IdPrefixOwner(string prefix, string ownFile)
    {
        var probe = $"""
            IdPrefix = "{prefix}"
            """;
        return ServerFiles()
            .Where(file => file != ownFile)
            .FirstOrDefault(file => File.ReadAllText(Path.Combine(root, file)).Contains(probe, StringComparison.Ordinal));
    }

    private IEnumerable<string> ServerFiles()
        => Directory.EnumerateFiles(Path.Combine(root, $"{app}.Server"), "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/") && !file.Contains("/bin/"));

    public Parent FindParent(string entity)
    {
        var declaration = new Regex($@"\bclass\s+{entity}\s*:[^{{]*\bBaseEntity\b[^{{]*\bITenantable\b");
        var entityText = ServerFiles()
            .Select(file => File.ReadAllText(Path.Combine(root, file)))
            .FirstOrDefault(declaration.IsMatch)
            ?? throw new FeatureException(
                $"{entity}:ref names no entity that a tenant owns in {app}.Server. Give the name of an entity that derives from BaseEntity and is ITenantable"
                + (entity.EndsWith("Id", StringComparison.Ordinal) ? $", with no Id: {entity[..^"Id".Length]}:ref." : "."));

        var contextFile = $"{app}.Server/Databases/AppDbContext.cs";
        var plural = Regex.Match(File.ReadAllText(Path.Combine(root, contextFile)), $@"\bDbSet<{entity}>\s+(\w+)") is { Success: true } set
            ? set.Groups[1].Value
            : throw new FeatureException($"{contextFile} has no DbSet of {entity}, so the add cannot load it.");

        var blueprint = new Regex($@"ChildInputBlueprint<TestSeed,\s*(\w+),\s*{entity}Input,\s*{entity}>");
        var helpers = Path.Combine(root, "tests", $"{app}.SharedTestHelpers");
        var blueprintText = Directory.EnumerateFiles(helpers, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .FirstOrDefault(blueprint.IsMatch)
            ?? throw new FeatureException(
                $"The entity graph has no blueprint of {entity}, so the tests cannot add one. Add {entity} with the script first.");
        if (blueprint.Match(blueprintText).Groups[1].Value is var owner and not "Tenant")
            throw new FeatureException($"A ref can name only an entity that is right under the tenant. {entity} is under {owner}.");

        return new Parent(entity, NamespaceOf(entityText), plural, NamespaceOf(blueprintText));
    }

    private static string NamespaceOf(string text) => FileNamespace().Match(text).Groups[1].Value;

    public bool HidesServerNamespace(string plural)
        => plural == "Domain" || Directory.Exists(Path.Combine(root, $"{app}.Server", plural));

    /// <summary>The file that declares the type, other than <paramref name="ownFile"/>, or null.</summary>
    public string? TypeOwner(string type, string ownFile)
    {
        var declaration = new Regex($@"\b(?:class|record|struct|interface|enum)\s+{type}\b");
        return ServerFiles()
            .Where(file => file != ownFile)
            .FirstOrDefault(file => declaration.IsMatch(File.ReadAllText(Path.Combine(root, file))));
    }

    /// <summary>The value of the permission when it exists, else one more than the highest value.</summary>
    public int NextPermissionValue(string permissionFile, string member)
    {
        var text = File.ReadAllText(Path.Combine(root, permissionFile));
        var values = PermissionValue().Matches(text).ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        if (values.Count == 0)
            throw new FeatureException($"{permissionFile} has no PermissionEnum value that the script can read.");
        return values.TryGetValue(member, out var own) ? own : values.Values.Max() + 1;
    }

    /// <summary>Checks each file before it writes one, so that a refusal changes nothing.</summary>
    public ApplyResult Apply(Plan plan, Spec spec)
    {
        var conflicts = new List<string>();
        var writes = new List<FileWrite>();
        foreach (var file in plan.Files)
        {
            var path = Path.Combine(root, file.Path);
            if (!File.Exists(path))
                writes.Add(file);
            else if (File.ReadAllText(path).ReplaceLineEndings("\n") != file.Text)
                conflicts.Add(file.Path);
        }

        var edits = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var insertion in plan.Insertions)
        {
            var path = Path.Combine(root, insertion.Path);
            if (insertion.WhenFileExists && !File.Exists(path))
                continue;
            if (!edits.TryGetValue(insertion.Path, out var text))
                text = File.Exists(path)
                    ? File.ReadAllText(path)
                    : throw new FeatureException($"The script edits {insertion.Path}, but the file does not exist.");
            if (text.Contains(insertion.Probe, StringComparison.Ordinal))
                continue;

            var marker = $"// new-feature:{insertion.Slot}";
            var markers = Regex.Matches(text, $@"^([ \t]*){Regex.Escape(marker)}[ \t]*\r?$", RegexOptions.Multiline);
            if (markers.Count != 1)
                throw new FeatureException(
                    $"{insertion.Path} must have exactly one line '{marker}'. The script puts the lines of a new feature above it.");
            var indent = markers[0].Groups[1].Value;
            var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var block = string.Concat(insertion.Lines.Select(line => indent + line + newline));
            edits[insertion.Path] = text.Insert(markers[0].Index, block);
        }

        if (conflicts.Count > 0)
            throw new FeatureException(
                "The script changed no files. These files exist and differ from what it writes:\n  "
                + string.Join("\n  ", conflicts)
                + """

                    The script writes only new files. If an older run wrote them, make the change by hand.

                    """
                + UndoAdvice(spec));

        foreach (var file in writes)
        {
            var path = Path.Combine(root, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.Text);
        }
        foreach (var (file, text) in edits)
            File.WriteAllText(Path.Combine(root, file), text);

        return new ApplyResult([.. writes.Select(w => w.Path), .. edits.Keys.Order(StringComparer.Ordinal)]);
    }

    public void RequireModelThatMatches(Spec spec)
    {
        var n = spec.Names;
        if (File.Exists(Path.Combine(root, n.EntityFile)))
            return;

        var context = $"{Server}/Databases/AppDbContext.cs";
        var parts = MigrationFiles(spec);
        if (File.ReadAllText(Path.Combine(root, context)).Contains($"DbSet<{n.Entity}>", StringComparison.Ordinal))
            parts.Add(context);
        if (parts.Count > 0)
            throw new FeatureException($"""
                The script changed no files. {n.EntityFile} is not in the app, but these parts of the feature are:
                  {string.Join("\n  ", parts)}
                A run now would write an entity that the migration and the model snapshot do not match.
                {UndoAdvice(spec)}
                """);

        BuildServer("The script changed no files. The Server does not build, so dotnet-ef cannot check its model. "
            + "Correct the errors above, then run the script again.");
        RunEf(NoChangeFailure, "migrations", "has-pending-model-changes", "--context", "AppDbContext", "--project", Server,
            "--startup-project", Server, "--no-build");
    }

    public static string UndoAdvice(Spec spec) => $"""
        To give the feature other properties, undo the first run, and then run the script again. Restore each file
        that the run changed, the model snapshot too, and delete each file that it added, the migration {spec.Names.Migration} too.
        When the run is not committed, git restore and git clean do this. When it is, git revert of its commit does.
        """;

    public void RequireNoPendingModelChangesAfterWrite(Spec spec, ApplyResult result)
    {
        var written = "\n  " + string.Join("\n  ", result.Written);
        BuildServer("The script wrote the files below, and the Server does not build. Correct the errors above. To undo the run, "
            + "restore the shared files and delete the new files with git restore and git clean." + written);
        RunEf($"The script wrote the files below, and the migration {spec.Names.Migration} was in the app already. The model of "
            + "the Server has changes that no migration has, from this run or from other work. Add a migration of the changes, "
            + "or undo the run with git restore and git clean." + written,
            "migrations", "has-pending-model-changes", "--context", "AppDbContext", "--project", Server, "--startup-project",
            Server, "--no-build");
    }

    private string Server => $"{app}.Server";

    private const string NoChangeFailure =
        "The script changed no files. The model of the Server has changes that no migration has, or dotnet-ef could not " +
        "check it. See the output above. Add the migration of those changes, then run the script again.";

    private const string MigrationFailure =
        "The script wrote the feature files but no migration, because the Server does not build. A run again refuses a "
        + "changed file, so undo the run with git restore and git clean, and file the build error as an issue of the template.";

    private List<string> MigrationFiles(Spec spec)
        => Directory.EnumerateFiles(Path.Combine(root, Server, "Databases", "Migrations"),
                $"*_{spec.Names.Migration}*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => Regex.IsMatch(Path.GetFileName(file), $@"^\d+_{spec.Names.Migration}(?:\.Designer)?\.cs$"))
            .Order(StringComparer.Ordinal)
            .ToList();

    // dotnet-ef hides the compiler errors of its own build, so the script builds first and gives --no-build
    private void BuildServer(string failure) => Run("dotnet", ["build", Path.Combine(Server, $"{Server}.csproj")], failure);

    /// <summary>Adds the migration once. It gives the new permission to each admin that exists.</summary>
    public IReadOnlyList<string> AddMigration(Spec spec)
    {
        var n = spec.Names;
        var folder = Path.Combine(root, Server, "Databases", "Migrations");
        if (MigrationFiles(spec).Count > 0)
            return [];

        BuildServer(MigrationFailure);
        RunEf(MigrationFailure, "migrations", "add", n.Migration, "--context", "AppDbContext", "--project", Server,
            "--startup-project", Server, "--output-dir", "Databases/Migrations", "--no-build");

        var migration = Directory.GetFiles(folder, $"*_{n.Migration}.cs").Single();
        var text = File.ReadAllText(migration);
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var down = text.IndexOf("protected override void Down(MigrationBuilder migrationBuilder)", StringComparison.Ordinal);
        var upEnd = down < 0 ? -1 : text.LastIndexOf($"{newline}    }}", down, StringComparison.Ordinal);
        if (upEnd < 0)
            throw new FeatureException($"The script could not find Up and Down in {migration}. Add the permission lines by hand.");
        var downStart = text.IndexOf($"{{{newline}", down, StringComparison.Ordinal) + 1 + newline.Length;

        text = text.Insert(downStart, $"""        migrationBuilder.DeletePermission("{n.PermissionName}");{newline}{newline}""");
        text = text.Insert(upEnd, $"""{newline}{newline}        migrationBuilder.GrantPermissionToManagers("{n.PermissionName}");""");
        File.WriteAllText(migration, text);

        return Directory.GetFiles(folder, $"*_{n.Migration}*.cs")
            .Append(Directory.GetFiles(folder, "*ModelSnapshot.cs").Single())
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    // Not a local tool: on Linux, a manifest with dotnet-ef and another tool fails dotnet tool restore (SDK 10.0.403)
    private void RunEf(string failure, params string[] arguments)
    {
        var efVersion = XDocument.Load(Path.Combine(root, "Directory.Packages.props"))
            .Descendants("PackageVersion")
            .Single(p => (string?)p.Attribute("Include") == "Microsoft.EntityFrameworkCore.Design")
            .Attribute("Version")!.Value;
        Run("dotnet", ["tool", "exec", $"dotnet-ef@{efVersion}", "--yes", "--", .. arguments], failure);
    }

    private void Run(string command, string[] arguments, string failure)
    {
        var line = $"{command} {string.Join(' ', arguments)}";
        Console.WriteLine($"> {line}");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(command, arguments) { WorkingDirectory = root })
                ?? throw new FeatureException($"The script could not start {command}.");
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new FeatureException($"'{line}' failed. {failure}");
        }
        catch (Win32Exception exception)
        {
            throw new FeatureException($"The script could not start {command}: {exception.Message}");
        }
    }

    [GeneratedRegex(@"^namespace\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex FileNamespace();

    [GeneratedRegex(@"^package\s+([a-z0-9_]+)\.tenants\.v1\s*;", RegexOptions.Multiline)]
    private static partial Regex TenantsPackage();

    [GeneratedRegex(@"PermissionEnum\s+(\w+)\s*=\s*\r?\n?\s*new\(Names\.\w+,\s*(\d+)\s*,")]
    private static partial Regex PermissionValue();
}

internal static class Texts
{
    private static string QuotedLabel(Field f) => $"""
        "{f.Label}" value
        """;

    public static string Missing(Spec s, Field f) => $"""Please give the {s.Names.Words} a value for "{f.Label}".""";

    public static string TooLong(Spec s, Field f, string limit)
        => $"The {QuotedLabel(f)} of {s.Names.A} {s.Names.Words} can have no more than {limit} characters.";

    public static string BadCharacter(Spec s, Field f) => $"The {QuotedLabel(f)} of {s.Names.A} {s.Names.Words} has a character that is not allowed.";

    public static string OutOfRange(Spec s, Field f, string minimum, string maximum)
        => $"The {QuotedLabel(f)} of {s.Names.A} {s.Names.Words} is from {minimum} to {maximum}.";

    public static string AddToOtherTenant(Spec s) => $"You can add {s.Names.A} {s.Names.Words} only to your own tenant.";

    public static string ParentMissing(Field f) => $"The {f.Words} does not exist. Choose another {f.Words}.";

    public static string ToolParameter(Spec s, Field f) => f.Kind switch
    {
        Kind.Date => $"The {QuotedLabel(f)} of the {s.Names.Words}, a date such as 2026-01-02.",
        Kind.ZonedDate => $"The {QuotedLabel(f)} of the {s.Names.Words}, a date such as 2026-01-02 in the time zone of the {s.Names.Words}.",
        Kind.TimeZone => $"The time zone of the {s.Names.Words}, an IANA ID such as America/Chicago. An update does not change it.",
        Kind.ParentId => $"The ID of the {f.Words} of the {s.Names.Words}. An ID that the caller cannot see gives the invalid_argument error. An update does not change it.",
        Kind.Instant => $"The {QuotedLabel(f)} of the {s.Names.Words}, an ISO 8601 instant such as 2026-01-02T10:00:00Z.",
        Kind.Int => $"The {QuotedLabel(f)} of the {s.Names.Words}, a whole number. A value out of range gives the invalid_argument error.",
        Kind.Bool => $"The {QuotedLabel(f)} of the {s.Names.Words}: true or false.",
        Kind.Text when f.Optional => $"The {QuotedLabel(f)} of the {s.Names.Words}. Leave it out for none.",
        _ => $"The {QuotedLabel(f)} of the {s.Names.Words}.",
    };

    public static string AddTool(Spec s)
        => $"Adds {s.Names.A} {s.Names.Words} to the caller's tenant. The caller needs the {s.Names.PermissionName} permission in the tenant.";

    public static string GetTool(Spec s) => $"Gets one {s.Names.Words} of the caller's tenant by its ID.";

    public static string ListTool(Spec s) => $"Gets one page of the {s.Names.WordsPlural} of the caller's tenant, with the page data.";

    public static string Filters(Spec s)
        => $"""A QueryKit filter on the fields of {s.Names.A} {s.Names.Words}, for example: {s.Title.Json} @=* "text". """
            + $""""Put text with a " in a raw string with one space on each side, for example: {s.Title.Json} @=* """ say "hi" """. """"
            + "Its delimiter is one quote more than the longest run of quotes in the text, and at least three quotes.";

    public static string UpdateTool(Spec s)
        => $"Updates {s.Names.A} {s.Names.Words} of the caller's tenant. The caller needs the {s.Names.PermissionName} permission in the tenant.";

    public static IEnumerable<string> All(Spec s)
    {
        yield return $"add to other tenant: {AddToOtherTenant(s)}";
        foreach (var f in s.Fields)
        {
            switch (f.Kind)
            {
                case Kind.Text:
                    if (!f.Optional)
                        yield return $"{f.Name} missing: {Missing(s, f)}";
                    yield return $"{f.Name} too long: {TooLong(s, f, $"{{{f.Name}MaxLength}}")}";
                    yield return $"{f.Name} bad character: {BadCharacter(s, f)}";
                    break;
                case Kind.Int:
                    yield return $"{f.Name} out of range: {OutOfRange(s, f, $"{{{f.Name}Minimum}}", $"{{{f.Name}Maximum}}")}";
                    break;
                case Kind.Date or Kind.ZonedDate or Kind.Instant:
                    yield return $"{f.Name} missing: {Missing(s, f)}";
                    break;
                case Kind.ParentId:
                    yield return $"{f.Name} not found: {ParentMissing(f)}";
                    break;
            }
            yield return $"{f.Name} tool parameter: {ToolParameter(s, f)}";
        }
        yield return $"add tool: {AddTool(s)}";
        yield return $"get tool: {GetTool(s)}";
        yield return $"list tool: {ListTool(s)}";
        yield return $"list filters: {Filters(s)}";
        yield return $"update tool: {UpdateTool(s)}";
    }
}
