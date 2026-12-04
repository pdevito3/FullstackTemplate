namespace FullstackTemplate.UnitTests.Architecture;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Shouldly;

/// <summary>
/// <c>TestBase.AllExportedSpans()</c> gives the spans of each test of the run. A test that counts or picks from them
/// while another test runs sees the spans of that test too, so it fails at random. Each caller is a test that runs
/// alone: <c>[NotInParallel]</c> with no key, on the test or on its class. A key only keeps out the tests with the same
/// key. See <c>docs/backend/feature-telemetry.md</c>.
/// </summary>
public class ExportedSpanReaderTests
{
    private const string FunctionalTests = "tests/FullstackTemplate.FunctionalTests";

    [Test]
    public void each_reader_of_all_exported_spans_runs_alone()
    {
        // Act
        var parallel = ReadersThatRunInParallel(FunctionalTests).ToList();

        // Assert
        parallel.ShouldBeEmpty(
            "Add [NotInParallel] with no key to the test or to its class, or read ExportedSpans() and filter it by the " +
            "trace ID of the test or by an ID that only the test owns.");
    }

    [Test]
    public void the_scan_finds_the_readers()
    {
        // Act
        var readers = Readers(FunctionalTests).Select(r => r.Path).Distinct().ToList();

        // Assert
        readers.ShouldContain($"{FunctionalTests}/FunctionalTests/Telemetry/TracingTests.cs");
    }

    private static IEnumerable<string> ReadersThatRunInParallel(string project)
        => Readers(project)
            .Where(reader => !reader.Call.Ancestors().OfType<MemberDeclarationSyntax>().Any(RunsAlone))
            .Select(reader => $"{reader.Path}:{reader.Call.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");

    private static IEnumerable<(string Path, InvocationExpressionSyntax Call)> Readers(string project)
    {
        var root = FindRepositoryRoot();
        return Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Split('/').Intersect(["bin", "obj"]).Any())
            .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file)))
                .GetRoot()
                .DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(call => call.Expression is IdentifierNameSyntax { Identifier.Text: "AllExportedSpans" }
                    or MemberAccessExpressionSyntax { Name.Identifier.Text: "AllExportedSpans" })
                .Select(call => (file, call)));
    }

    private static bool RunsAlone(MemberDeclarationSyntax member)
        => member.AttributeLists
            .SelectMany(list => list.Attributes)
            .Any(attribute => attribute.Name.ToString() is "NotInParallel" or "NotInParallelAttribute"
                && attribute.ArgumentList is null or { Arguments.Count: 0 });

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FullstackTemplate.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Could not find FullstackTemplate.slnx above the test output directory.");
    }
}
