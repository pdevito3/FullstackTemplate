namespace FullstackTemplate.UnitTests.SourceGenerators;

using System.Collections.Immutable;
using System.Globalization;
using FullstackTemplate.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Shouldly;

public class PersonalDataTelemetryAnalyzerTests
{
    [Test]
    public async Task a_dto_text_in_a_tag_of_the_past_mistake_gets_fsttel006()
    {
        // Act
        var diagnostics = await RunInMethod("""Activity.Current?.SetTag("app.user_email", dto.Email);""");

        // Assert
        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("FSTTEL006");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.GetMessage(CultureInfo.InvariantCulture).ShouldBe(
            "The tag value 'dto.Email' reads AddThingDto.Email, which is text that the caller sent or that the API shows. "
            + "Telemetry carries ids, names of operations, counts, and values from a fixed set. Tag or log the id of the entity, "
            + "or the value object of a fixed set, such as UserRole, after the handler parses the text. See the privacy rule in docs/telemetry.md.");
    }

    [Test]
    public async Task a_sensitive_member_in_a_log_property_gets_fsttel006()
    {
        // Act
        var diagnostics = await RunInMethod("""_logger.Here().Information("Added invite for {Email}", invite.Email);""");

        // Assert
        diagnostics.ShouldHaveSingleItem().GetMessage(CultureInfo.InvariantCulture).ShouldBe(
            "The log property 'invite.Email' reads Invite.Email, which is marked [Sensitive]. "
            + "Telemetry carries ids, names of operations, counts, and values from a fixed set. "
            + """Log the id of the entity in its place, for example _logger.Here().Information("Updated user {UserId}", user.Id). """
            + "See the privacy rule in docs/telemetry.md.");
    }

    [Test]
    [Arguments("""Activity.Current?.SetTag("app.user.email", user.Email);""", "user.Email")]
    [Arguments("""Activity.Current?.SetTag("app.user.email", user.Email.Value);""", "user.Email.Value")]
    [Arguments("""Activity.Current?.SetTag("app.user.name", user.FirstName.ToUpperInvariant());""", "user.FirstName.ToUpperInvariant()")]
    [Arguments("""Activity.Current?.SetTag("app.user.name", $"{user.FirstName} {user.LastName}");""", """
        $"{user.FirstName} {user.LastName}"
        """)]
    [Arguments("""Activity.Current?.AddTag("app.user.name", user.Username);""", "user.Username")]
    [Arguments("""Activity.Current?.SetTag("app.user.identifier", user?.Identifier);""", "user?.Identifier")]
    [Arguments("""Activity.Current?.SetTag("app.invite.token", invite.TokenHash);""", "invite.TokenHash")]
    [Arguments("""Activity.Current?.SetTag("app.file", file.File);""", "file.File")]
    [Arguments("""Activity.Current?.SetTag("app.file.name", file.File.Name);""", "file.File.Name")]
    [Arguments("""Activity.Current?.SetTag("app.file.storage_key", file.File.StorageKey);""", "file.File.StorageKey")]
    [Arguments("""Activity.Current?.SetTag("app.thing", dto);""", "dto")]
    [Arguments("""Activity.Current?.SetTag("app.user", user);""", "user")]
    [Arguments("""Activity.Current?.SetBaggage("app.user.email", user.Email.Value);""", "user.Email.Value")]
    [Arguments("""System.Diagnostics.Metrics.Counter<int> counter = null!; counter.Add(1, new KeyValuePair<string, object?>("app.user.name", user.FirstName));""", "user.FirstName")]
    [Arguments("""using var activity = Telemetry.Trace([("app.user.name", user.FirstName)], "users.update");""", "user.FirstName")]
    [Arguments("""Telemetry.AddEvent([("app.thing.name", dto.Name)], "things.added");""", "dto.Name")]
    [Arguments("""Activity.Current?.SetTag("app.users", string.Join(",", users.Select(u => u.Email.Value)));""", """
        string.Join(",", users.Select(u => u.Email.Value))
        """)]
    [Arguments("""var tags = new TagList(); tags.Add("app.thing.role", dto.Role);""", "dto.Role")]
    [Arguments("""var tags = new TagList { new KeyValuePair<string, object?>("app.thing.name", dto.Name) };""", "dto.Name")]
    public async Task a_tag_value_with_personal_data_gets_fsttel006(string statement, string value)
    {
        // Act
        var diagnostics = await RunInMethod(statement);

        // Assert
        diagnostics.ShouldHaveSingleItem().GetMessage(CultureInfo.InvariantCulture).ShouldStartWith($"The tag value '{value}' reads ");
    }

    [Test]
    [Arguments("""_logger.Here().Information("Renamed {Name}", user.FirstName);""", "user.FirstName")]
    [Arguments("""_logger.Here().Error(exception, "Could not invite {Email}", dto.Email);""", "dto.Email")]
    [Arguments("""_logger.Here().Information("Read {A} {B} {C} {Name}", 1, 2, 3, user.LastName);""", "user.LastName")]
    [Arguments("""_logger.Here().Write(Serilog.Events.LogEventLevel.Warning, "Skipped {Name}", dto.Name);""", "dto.Name")]
    [Arguments("""_ = _logger.ForContext("Email", user.Email);""", "user.Email")]
    [Arguments("""Log.Information("Renamed {Name}", user.FirstName);""", "user.FirstName")]
    [Arguments("""_logger.Here().Information("Added {@Thing}", dto);""", "dto")]
    [Arguments("""_logger.Here().Information("Updated {@User}", user);""", "user")]
    [Arguments("""_logger.Here().Information("Added {@Upload}", file);""", "file")]
    [Arguments("""_logger.Here().Information("Read {@Users}", users);""", "users")]
    [Arguments("""using var pushed = Serilog.Context.LogContext.PushProperty("Email", user.Email.Value);""", "user.Email.Value")]
    public async Task a_log_property_with_personal_data_gets_fsttel006(string statement, string value)
    {
        // Act
        var diagnostics = await RunInMethod(statement);

        // Assert
        diagnostics.ShouldHaveSingleItem().GetMessage(CultureInfo.InvariantCulture).ShouldStartWith($"The log property '{value}' reads ");
    }

    [Test]
    [Arguments("""Activity.Current?.SetTag("app.user_id", user.Id);""")]
    [Arguments("""Activity.Current?.SetTag("app.tenant_id", dto.TenantId);""")]
    [Arguments("""Activity.Current?.SetTag("app.user.role", user.UserRoles.First().Role.Value);""")]
    [Arguments("""Activity.Current?.SetTag("app.thing.role", UserRole.Of(dto.Role).Value);""")]
    [Arguments("""Activity.Current?.SetTag("app.user.name_length", user.FirstName.Length);""")]
    [Arguments("""Activity.Current?.SetTag("app.thing.name_length", $"{dto.Name.Length}");""")]
    [Arguments("""Activity.Current?.SetTag("app.user.has_email", user.Email is not null);""")]
    [Arguments("""Activity.Current?.SetTag("app.thing.count", dto.Count);""")]
    [Arguments("""Activity.Current?.SetTag("app.file.size", file.File.SizeBytes);""")]
    [Arguments("""Activity.Current?.SetTag(dto.Name, user.Id);""")]
    [Arguments("""using var activity = Telemetry.Trace([("app.user_id", user.Id)], "users.update");""")]
    [Arguments("""_logger.Here().Information("Updated user {UserId} with {Count} names", user.Id, users.Count(u => u.FirstName == dto.Name));""")]
    [Arguments("""_logger.Here().Information("Updated user {UserId}", user.Id);""")]
    [Arguments("""_logger.Here().Information("Read {A} {B} {C} {HasEmail}", 1, 2, 3, user.Email is not null);""")]
    [Arguments("""Activity.Current?.SetTag("app.user.kind", user.Email is null ? "anonymous" : "known");""")]
    [Arguments("""Activity.Current?.SetTag("app.user_id", users.First(u => u.FirstName == dto.Name).Id);""")]
    [Arguments("""_logger.Here().Information("Found {UserId}", users.Single(u => u.Email.Value == dto.Email).Id);""")]
    [Arguments("""Activity.Current?.SetTag("app.thing.status", dto.Role == "admin" ? "admin" : "member");""")]
    [Arguments("""var payload = new KeyValuePair<string, object?>("email", user.Email.Value);""")]
    [Arguments("""System.Console.WriteLine(user.FirstName + dto.Name);""")]
    [Arguments("""var pairs = new Dictionary<string, string> { [dto.Name] = user.LastName };""")]
    public async Task a_tag_or_log_property_with_ids_counts_and_fixed_values_has_no_diagnostics(string statement)
    {
        // Act
        var diagnostics = await RunInMethod(statement);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    private static Task<ImmutableArray<Diagnostic>> RunInMethod(string statement)
        => Run($$"""
            namespace App;

            using System;
            using System.Collections.Generic;
            using System.Diagnostics;
            using System.Linq;
            using FullstackTemplate.Server.Domain;
            using FullstackTemplate.Server.Domain.Attachments;
            using FullstackTemplate.Server.Domain.Invites;
            using FullstackTemplate.Server.Domain.Users;
            using FullstackTemplate.Server.Resources;
            using Serilog;

            public sealed record AddThingDto
            {
                public required string Name { get; init; }
                public required string Email { get; init; }
                public required string Role { get; init; }
                public required string TenantId { get; init; }
                public required int Count { get; init; }
            }

            public sealed record Upload([property: Sensitive] StoredFile File);

            public class Sample
            {
                private readonly ILogger _logger = Log.ForContext<Sample>();

                public void Run(AddThingDto dto, User user, List<User> users, Invite invite, Upload file, Exception exception)
                {
                    {{statement}}
                }
            }
            """);

    private static async Task<ImmutableArray<Diagnostic>> Run(string source)
    {
        var compilation = CSharpCompilation.Create(
            "Features",
            [CSharpSyntaxTree.ParseText(source, path: "Source.cs")],
            PlatformReferences.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();

        var exceptions = new List<Exception>();
        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]),
            onAnalyzerException: (exception, _, _) => exceptions.Add(exception),
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: false);
        var diagnostics = await compilation
            .WithAnalyzers([new PersonalDataTelemetryAnalyzer()], options)
            .GetAnalyzerDiagnosticsAsync(TestContext.Current!.Execution.CancellationToken);

        exceptions.ShouldBeEmpty();
        return [.. diagnostics.OrderBy(d => d.Location.SourceSpan.Start)];
    }
}
