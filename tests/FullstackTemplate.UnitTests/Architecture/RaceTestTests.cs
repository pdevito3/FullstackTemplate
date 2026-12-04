namespace FullstackTemplate.UnitTests.Architecture;

using System.Text.RegularExpressions;
using FullstackTemplate.Server.Databases;
using FullstackTemplate.Server.Resources;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Shouldly;

/// <summary>
/// A command that runs again when raced, or that takes the exclusive lock of a root, exists because of a race. Only a
/// test that holds one request at a query with <c>PauseAtQuery</c> while a rival request runs proves that it wins the
/// race. Two requests that start at the same time almost never meet at the step that matters, so such a test passes
/// with the fix and without it. See <c>docs/backend/concurrency.md</c>.
/// </summary>
public partial class RaceTestTests
{
    private static readonly string[] TestProjects = ["tests/FullstackTemplate.IntegrationTests", "tests/FullstackTemplate.FunctionalTests"];

    [Test]
    public void each_command_that_runs_again_or_takes_the_exclusive_lock_has_a_race_test()
    {
        // Arrange
        var tests = TestSources().Where(file => file.Text.Contains("PauseAtQuery", StringComparison.Ordinal)).ToList();

        // Act
        var untested = RaceFeatures()
            .Where(feature => !tests.Any(file => Regex.IsMatch(file.Text, $@"\b{feature}\b")))
            .ToList();

        // Assert
        untested.ShouldBeEmpty(
            "Add a race test for each feature in tests/FullstackTemplate.IntegrationTests that names the feature and " +
            "holds one request with PauseAtQuery.Before or PauseAtQuery.After at the query tag of the step that races, " +
            "while the rival request runs. See RunAgainWhenRacedTests.");
    }

    [Test]
    public void no_test_races_two_requests_without_a_pause()
    {
        // Act
        var unpaused = TestSources()
            .Where(file => !file.Text.Contains("PauseAtQuery", StringComparison.Ordinal)
                && WhenAllOfSend().IsMatch(file.Text))
            .Select(file => file.Path)
            .ToList();

        // Assert
        unpaused.ShouldBeEmpty(
            "Task.WhenAll of two SendAsync calls almost never meets at the step that races, so the test passes without " +
            "the fix. Hold one request with PauseAtQuery at the query tag of the step, and run the rival while it waits.");
    }

    [Test]
    public void the_scan_finds_the_race_features()
    {
        // Act
        var features = RaceFeatures();

        // Assert
        features.ShouldContain("AddUserPermission");
        features.ShouldContain("DeleteTenant");
    }

    private static string[] RaceFeatures()
    {
        var assembly = typeof(PagedList).Assembly;
        var runsAgain = assembly.GetTypes()
            .Where(type => !type.IsInterface && typeof(IRunsAgainWhenRaced).IsAssignableFrom(type))
            .Select(type => type.DeclaringType?.Name ?? type.Name);

        var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(assembly.Location)));
        var exclusive = module.GetTypes()
            .Where(type => type.DeclaringType is not null
                && type.Methods.Any(method => method.HasBody && method.Body.Instructions.Any(TakesTheExclusiveLock)))
            .Select(type => Outermost(type).Name);

        return runsAgain.Concat(exclusive).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private static bool TakesTheExclusiveLock(Instruction instruction)
        => instruction is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference method }
           && method.Name == nameof(RootLock.RunExclusiveAsync)
           && method.DeclaringType.FullName == typeof(RootLock).FullName;

    private static TypeDefinition Outermost(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
            type = type.DeclaringType;
        return type;
    }

    private static List<(string Path, string Text)> TestSources()
    {
        var root = FindRepositoryRoot();
        return TestProjects
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Split('/').Intersect(["bin", "obj"]).Any())
            .Select(file => (file, File.ReadAllText(Path.Combine(root, file))))
            .ToList();
    }

    // A Task.WhenAll whose arguments, up to its closing statement, send a MediatR request
    [GeneratedRegex(@"Task\.WhenAll\((?:[^;]*?)\bSendAsync\b", RegexOptions.Singleline)]
    private static partial Regex WhenAllOfSend();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FullstackTemplate.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Could not find FullstackTemplate.slnx above the test output directory.");
    }
}
