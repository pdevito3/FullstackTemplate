namespace FullstackTemplate.UnitTests.Architecture;

using System.Reflection;
using FullstackTemplate.ArchitectureFixtures;
using FullstackTemplate.Server.Exceptions;
using FullstackTemplate.Server.Resources;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Shouldly;

/// <summary>
/// <see cref="RaceRetryBehavior{TRequest, TResponse}"/> runs an <see cref="IRunsAgainWhenRaced"/> command again on a
/// <see cref="StaleVersionException"/>, and the exception handler of each entrypoint turns the last one into a 409. A
/// catch in other code hides the lost race, or runs a part of the command again with the tracked changes of the lost
/// run. The rule reads each catch block and each exception filter of the IL. See <c>docs/backend/concurrency.md</c>.
/// </summary>
public class StaleVersionCatchTests
{
    /// <summary>The types that may catch a stale version, each with the reason.</summary>
    private static readonly string[] AllowedCatchers =
    [
        // It runs the command again, and gives the last stale version to the caller
        typeof(RaceRetryBehavior<,>).FullName!,
    ];

    [Test]
    public void only_the_race_retry_behavior_catches_a_stale_version()
    {
        // Act & Assert
        TypesThatCatchAStaleVersion(typeof(PagedList).Assembly).Except(AllowedCatchers).ShouldBeEmpty(
            "Let RaceRetryBehavior run the command again: mark the command IRunsAgainWhenRaced and remove the catch. " +
            "A command with a version lets the stale version go to the caller, which gets a 409.");
    }

    [Test]
    public void the_rule_finds_a_catch_and_a_filter()
    {
        // Act & Assert
        TypesThatCatchAStaleVersion(typeof(FixtureMarker).Assembly).ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Core.Handlers.CatchOfAStaleVersion",
            "FullstackTemplate.ArchitectureFixtures.Core.Handlers.FilterOfAStaleVersion",
        ]);
        AllowedCatchers.Except(TypesThatCatchAStaleVersion(typeof(PagedList).Assembly))
            .ShouldBeEmpty("The type no longer catches a stale version. Remove it from AllowedCatchers.");
    }

    private static string[] TypesThatCatchAStaleVersion(Assembly assembly)
    {
        var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(assembly.Location)));
        return module.GetTypes()
            .Where(type => type.Methods.Any(method => method.HasBody && method.Body.ExceptionHandlers.Any(CatchesAStaleVersion)))
            .Select(type => Outermost(type).FullName)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    // A catch of the type, or a filter that tests for it
    private static bool CatchesAStaleVersion(ExceptionHandler handler)
    {
        if (handler.HandlerType == ExceptionHandlerType.Catch)
            return IsStaleVersion(handler.CatchType);
        if (handler.HandlerType != ExceptionHandlerType.Filter)
            return false;
        for (var instruction = handler.FilterStart; instruction is not null && instruction != handler.HandlerStart; instruction = instruction.Next)
            if (instruction.Operand is TypeReference type && IsStaleVersion(type))
                return true;
        return false;
    }

    private static bool IsStaleVersion(TypeReference? type) => type?.FullName == typeof(StaleVersionException).FullName;

    private static TypeDefinition Outermost(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
            type = type.DeclaringType;
        return type;
    }
}
