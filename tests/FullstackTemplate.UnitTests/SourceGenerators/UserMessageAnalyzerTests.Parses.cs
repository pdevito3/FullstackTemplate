namespace FullstackTemplate.UnitTests.SourceGenerators;

using System.Globalization;
using Microsoft.CodeAnalysis;
using Shouldly;

public partial class UserMessageAnalyzerTests
{
    [Test]
    public async Task the_value_that_a_parse_rejects_is_not_traced_to_the_values_that_it_accepts()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System;

                public class Grant : IFixedNames
                {
                    private const string RequestField = "grant";

                    private GrantEnum _grant;

                    public Grant(string value)
                    {
                        _grant = Parse(value, RequestField);
                    }

                    public string Value => _grant.Name;

                    public static Grant ManageUsers() => new(GrantEnum.ManageUsers.Name);

                    public static Grant ReadUsers() => new(Names.ReadUsers);

                    private static GrantEnum Parse(string value, string requestField)
                        => GrantEnum.TryFromName(value, true, out var parsed)
                            ? parsed
                            : throw new ValidationException(requestField, $"Invalid permission: {value}");

                    public static class Names
                    {
                        public const string ReadUsers = "read_users";
                    }

                    private sealed class GrantEnum(string name, int value) : Ardalis.SmartEnum.SmartEnum<GrantEnum>(name, value)
                    {
                        public static readonly GrantEnum ManageUsers = new("manage_users", 0);
                        public static readonly GrantEnum ReadUsers = new(Names.ReadUsers, 1);
                    }
                }

                // The shape of DefectSeverity in Fleet
                public sealed class DefectSeverity
                {
                    public const string DefaultRequestField = "severity";

                    private SeverityEnum _severity;

                    public DefectSeverity(string? value, string requestField = DefaultRequestField)
                    {
                        _severity = Parse(value!, requestField);
                    }

                    public static DefectSeverity Critical() => new(SeverityEnum.Critical.Name);

                    public static DefectSeverity Minor() => new(SeverityEnum.Minor.Name);

                    private static SeverityEnum Parse(string value, string requestField) =>
                        SeverityEnum.TryFromName(value, true, out var parsed)
                            ? parsed
                            : throw new ValidationException(requestField, $"Invalid defect severity: {value}. Use Critical or Minor.");

                    private sealed class SeverityEnum(string name, int value) : Ardalis.SmartEnum.SmartEnum<SeverityEnum>(name, value)
                    {
                        public static readonly SeverityEnum Critical = new("Critical", 0);
                        public static readonly SeverityEnum Minor = new("Minor", 1);
                    }
                }

                public static class Modes
                {
                    public static Mode Machine() => Parse(nameof(Mode.Machine));

                    private static Mode Parse(string value)
                    {
                        if (!Enum.TryParse<Mode>(value, out var mode))
                            throw new ValidationException("mode", $"Invalid mode: {value}");

                        return mode;
                    }
                }
            }
            """);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    [Test]
    public async Task a_parse_message_still_fails_on_its_own_text_and_a_check_that_is_not_a_parse_is_traced()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System.Collections.Generic;

                public class Result
                {
                    public Result(string value, Mode mode)
                    {
                        _ = Parse(value, mode);
                    }

                    public static Result Pass() => new("Pass", Mode.Machine);

                    private static Mode Parse(string value, Mode mode)
                        => System.Enum.TryParse<Mode>(value, out var parsed)
                            ? parsed
                            : throw new ValidationException("result", $"Invalid result for {mode}: {value}. Use Pass or NotApplicable.");
                }

                public class Caller(HashSet<string> codes)
                {
                    public const string ManageUsers = "manage_users";

                    public void Manage() => Require(ManageUsers);

                    private void Require(string code)
                    {
                        if (!codes.Contains(code))
                            throw new ForbiddenAccessException($"You need {code}.");
                    }
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the enum value 'mode'. " + Fix,
            "A user message shows the code name 'NotApplicable'. " + Fix,
            "A user message shows the code name 'manage_users'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_value_that_a_parse_accepted_is_traced()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                public class Visit
                {
                    public static void Start() => MoveTo(StatusEnum.CheckedIn.Name);

                    private static void MoveTo(string status)
                    {
                        if (StatusEnum.TryFromName(status, true, out var parsed) && parsed == StatusEnum.CheckedIn)
                            throw new ValidationException("status", $"The visit is already {status}.");
                    }

                    private sealed class StatusEnum(string name, int value) : Ardalis.SmartEnum.SmartEnum<StatusEnum>(name, value)
                    {
                        public static readonly StatusEnum CheckedIn = new("CheckedIn", 0);
                    }
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the stored name 'StatusEnum.CheckedIn.Name'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_try_method_that_is_not_a_parse_is_traced()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                public class Stage : IFixedNames
                {
                    public static void Start() => new Stage().MoveTo("CheckedIn");

                    public bool TryMoveTo(string target) => target.Length > 0;

                    public void MoveTo(string target)
                    {
                        if (!TryMoveTo(target))
                            throw new ValidationException("stage", $"Cannot move to {target}.");
                    }
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the code name 'CheckedIn'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_guard_clause_parse_and_an_is_false_parse_are_not_traced()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System;

                public static class Modes
                {
                    public static Mode Machine() => Parse(nameof(Mode.Machine));

                    public static Mode Delegated() => ParseOrFail(nameof(Mode.Delegated));

                    public static void Log() => Check(nameof(Mode.Machine));

                    private static Mode Parse(string value)
                    {
                        if (Enum.TryParse<Mode>(value, out var mode))
                            return mode;

                        throw new ValidationException("mode", $"Invalid mode: {value}");
                    }

                    private static Mode ParseOrFail(string value)
                    {
                        if (Enum.TryParse<Mode>(value, out var mode) is false)
                            throw new ValidationException("mode", $"Invalid mode: {value}");

                        return mode;
                    }

                    // The if does not leave the method, so the throw also runs after a parse that accepts the value
                    private static void Check(string value)
                    {
                        if (Enum.TryParse<Mode>(value, out _))
                            Console.WriteLine(value);

                        throw new ValidationException("mode", $"Invalid mode: {value}");
                    }
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the code name 'nameof(Mode.Machine)'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_yield_return_guard_and_a_throw_in_a_local_function_are_not_parses()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System;
                using System.Collections.Generic;

                public static class Modes
                {
                    public static void Machine() => _ = Parse(nameof(Mode.Machine));

                    public static void Delegated() => _ = Check(nameof(Mode.Delegated), true);

                    private static IEnumerable<Mode> Parse(string value)
                    {
                        if (Enum.TryParse<Mode>(value, out var mode))
                            yield return mode;

                        throw new ValidationException("mode", $"Invalid mode: {value}");
                    }

                    private static string Check(string value, bool strict)
                    {
                        if (strict)
                            Fail();
                        if (Enum.TryParse<Mode>(value, out _))
                            return "ok";
                        void Fail() => throw new ValidationException("mode", $"Unknown mode {value}");
                        return "";
                    }
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the code name 'nameof(Mode.Machine)'. " + Fix,
            "A user message shows the code name 'nameof(Mode.Delegated)'. " + Fix,
        ]);
    }
}
