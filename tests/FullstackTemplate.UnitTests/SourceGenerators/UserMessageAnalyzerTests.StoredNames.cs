namespace FullstackTemplate.UnitTests.SourceGenerators;

using System.Globalization;
using Microsoft.CodeAnalysis;
using Shouldly;

public partial class UserMessageAnalyzerTests
{
    [Test]
    public async Task a_list_of_enum_values_or_names_in_a_message_gets_fstmsg001()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System;
                using System.Collections.Generic;

                public static class Modes
                {
                    public static void Values() => throw new ValidationException("mode", $"Use {string.Join(", ", Enum.GetValues<Mode>())}.");

                    public static void Names() => throw new ValidationException("mode", $"Use {string.Join(", ", Enum.GetNames<Mode>())}.");

                    public static void Grants(IReadOnlyList<Permission> grants)
                        => throw new ForbiddenAccessException($"You hold {string.Join(", ", grants)}.");
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the enum value 'Enum.GetValues<Mode>()'. " + Fix,
            "A user message shows the enum value 'Enum.GetNames<Mode>()'. " + Fix,
            "A user message shows the stored name 'grants'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_list_of_stored_names_from_list_names_or_a_select_gets_fstmsg001()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System.Collections.Generic;
                using System.Linq;

                // The shape of WorkOrderStatus in Fleet and ChargeKind in CarePoint
                public class Grade : IFixedNames
                {
                    public static List<string> ListNames() => GradeEnum.List.OrderBy(x => x.Value).Select(x => x.Name).ToList();

                    public static void Pick() => throw new ValidationException("grade", $"Use one of {string.Join(", ", ListNames())}.");

                    public static void PickName() => throw new ValidationException("grade", $"Use one of {string.Join(", ", GradeEnum.List.Select(k => k.Name))}.");

                    public static void PickValue() => throw new ValidationException("grade", $"Use one of {string.Join(", ", GradeEnum.List.Select(k => k.Value))}.");

                    public static void PickFromHelper() => throw new ValidationException("grade", $"Use one of {string.Join(", ", Names())}.");

                    public static void PickWords()
                        => throw new ValidationException("grade", $"Use one of {string.Join(", ", GradeEnum.List.Where(k => k.Name != "").Select(k => k.Label))}. There are {GradeEnum.List.Count()}.");

                    private static IEnumerable<string> Names() => GradeEnum.List.Select(x => x.Name);

                    private sealed class GradeEnum(string name, int value, string label) : Ardalis.SmartEnum.SmartEnum<GradeEnum>(name, value)
                    {
                        public static readonly GradeEnum FirstGrade = new("FirstGrade", 0, "first grade");

                        public string Label { get; } = label;
                    }
                }

                // A ListNames that a loop builds
                public class Level : IFixedNames
                {
                    public static List<string> ListNames()
                    {
                        var names = new List<string>();
                        foreach (var level in LevelEnum.List)
                            names.Add(level.Name);
                        return names;
                    }

                    public static void Pick() => throw new ValidationException("level", $"Use one of {string.Join(", ", Level.ListNames())}.");

                    private sealed class LevelEnum(string name, int value) : Ardalis.SmartEnum.SmartEnum<LevelEnum>(name, value);
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the stored name 'ListNames()'. " + Fix,
            "A user message shows the stored name 'GradeEnum.List.Select(k => k.Name)'. " + Fix,
            "A user message shows the stored name 'GradeEnum.List.Select(k => k.Value)'. " + Fix,
            "A user message shows the stored name 'Names()'. " + Fix,
            "A user message shows the stored name 'Level.ListNames()'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_generic_list_names_a_chain_over_a_local_and_a_coalesce_assignment_are_checked()
    {
        // Act
        var diagnostics = await Run("""
            namespace Other
            {
                using System.Collections.Generic;

                public interface IFixedNames
                {
                    static abstract List<string> ListNames();
                }

                public static class Choices
                {
                    public static string Of<T>() where T : IFixedNames => string.Join(", ", T.ListNames());
                }
            }

            namespace App
            {
                using System.Linq;

                public class Kind : Other.IFixedNames
                {
                    private static readonly string[] Names = KindEnum.List.Select(x => x.Name).ToArray();

                    public static System.Collections.Generic.List<string> ListNames() => [.. Names];

                    public static void Generic() => throw new ValidationException("kind", $"Use one of {Other.Choices.Of<Kind>()}.");

                    public static void Ordered() => throw new ValidationException("kind", $"Use one of {string.Join(", ", Names.Order())}.");

                    public static void Trimmed() => throw new ValidationException("kind", $"Use one of {string.Join(", ", KindEnum.List.Select(x => x.Name).Select(n => n.Trim()))}.");

                    public static void Longest() => throw new ValidationException("kind", $"The longest is {KindEnum.List.Max(k => k.Label)}.");

                    public static void Deny(Permission permission, string? message = null)
                    {
                        message ??= $"You cannot {permission.Value}.";
                        throw new ForbiddenAccessException(message);
                    }

                    private sealed class KindEnum(string name, int value, string label) : Ardalis.SmartEnum.SmartEnum<KindEnum>(name, value)
                    {
                        public static readonly KindEnum LateCancellation = new("LateCancellation", 0, "late cancellation");

                        public string Label { get; } = label;
                    }
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the stored name 'T.ListNames()'. " + Fix,
            "A user message shows the stored name 'KindEnum.List.Select(x => x.Name).ToArray()'. " + Fix,
            "A user message shows the stored name 'KindEnum.List.Select(x => x.Name).Select(n => n.Trim())'. " + Fix,
            "A user message shows the stored name 'permission.Value'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_list_of_stored_names_copied_with_to_array_gets_fstmsg001()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System.Collections.Generic;
                using System.Collections.Immutable;

                public class Grade : IFixedNames
                {
                    private static readonly string[] Allowed = ListNames().ToArray();

                    private static readonly ImmutableArray<string> Fixed = ListNames().ToImmutableArray();

                    public static List<string> ListNames() => ["FirstGrade"];

                    public static void Inline() => throw new ValidationException("grade", $"Use {string.Join(", ", Grade.ListNames().ToArray())}.");

                    public static void Field() => throw new ValidationException("grade", $"Use {string.Join(", ", Allowed)}.");

                    public static void Immutable() => throw new ValidationException("grade", $"Use {string.Join(", ", Fixed)}.");

                    public static void Local()
                    {
                        var names = Grade.ListNames().ToArray();
                        throw new ValidationException("grade", $"Use {string.Join(", ", names)}.");
                    }
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            "A user message shows the stored name 'ListNames().ToArray()'. " + Fix,
            "A user message shows the stored name 'ListNames().ToImmutableArray()'. " + Fix,
            "A user message shows the stored name 'Grade.ListNames().ToArray()'. " + Fix,
            "A user message shows the stored name 'Grade.ListNames().ToArray()'. " + Fix,
        ]);
    }

    [Test]
    public async Task a_stored_name_in_the_text_that_a_select_lambda_returns_gets_fstmsg001()
    {
        // Act
        var diagnostics = await Run("""
            namespace App
            {
                using System.Collections.Generic;
                using System.Linq;

                // The shape of the RequireAny denial of Caller in CarePoint
                public static class Denials
                {
                    public static void Quoted(IReadOnlyList<Permission> permissions)
                        => throw new ForbiddenAccessException($"You need {string.Join(", ", permissions.Select(p => $"'{p.Value}'"))}.");

                    public static void Cases(IReadOnlyList<(Permission Permission, string Case)> options)
                        => throw new ForbiddenAccessException($"You need {string.Join(", or ", options.Select(o => $"the {o.Permission.Value} permission {o.Case}"))}.");

                    public static void Joined(IReadOnlyList<Permission> permissions)
                        => throw new ForbiddenAccessException($"You need {string.Join(", ", permissions.Select(p => "'" + p.Value + "'"))}.");

                    public static void Words(IReadOnlyList<(Permission Permission, string Case)> options)
                        => throw new ForbiddenAccessException($"You need {string.Join(", or ", options.Select(o => $"the {o.Permission.Words} permission {o.Case}"))}.");
                }
            }
            """);

        // Assert
        diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)).ShouldBe([
            """A user message shows the stored name 'permissions.Select(p => $"'{p.Value}'")'. """ + Fix,
            """A user message shows the stored name 'options.Select(o => $"the {o.Permission.Value} permission {o.Case}")'. """ + Fix,
            """A user message shows the stored name 'permissions.Select(p => "'" + p.Value + "'")'. """ + Fix,
        ]);
    }
}
