namespace FullstackTemplate.UnitTests.Architecture;

using System.Diagnostics;
using Shouldly;

/// <summary>
/// A C# file above <see cref="MaxLines"/> lines holds more than one idea, and an agent reads only a part of it. The
/// frontend has the same limit in <c>frontend/eslint.config.js</c> (<c>max-lines</c>). EF writes the migrations, and a
/// generator writes <c>*.g.cs</c> and <c>*.Designer.cs</c>, so the rule skips them.
/// </summary>
public class SourceFileLengthTests
{
    private const int MaxLines = 1000;

    [Test]
    public void no_csharp_file_is_above_the_line_limit()
    {
        // Act
        var tooLong = CSharpFiles()
            .Where(file => file.Lines > MaxLines)
            .Select(file => $"{file.Path}: {file.Lines} lines")
            .ToList();

        // Assert
        tooLong.ShouldBeEmpty(
            $"Split the file along a seam: move a type, or a group of tests on one topic, to its own file of at most {MaxLines} lines.");
    }

    private static IEnumerable<(string Path, int Lines)> CSharpFiles()
    {
        var root = FindRepositoryRoot();
        return GitFiles(root, "*.cs")
            .Where(path => !path.Contains("/Migrations/", StringComparison.Ordinal)
                && !path.EndsWith(".g.cs", StringComparison.Ordinal)
                && !path.EndsWith(".Designer.cs", StringComparison.Ordinal))
            .Where(path => File.Exists(Path.Combine(root, path)))
            .Select(path => (path, File.ReadLines(Path.Combine(root, path)).Count()));
    }

    private static List<string> GitFiles(string root, string pattern)
    {
        using var git = Process.Start(new ProcessStartInfo("git", ["ls-files", "--cached", "--others", "--exclude-standard", pattern])
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("Could not start git.");
        var files = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        git.WaitForExit();
        git.ExitCode.ShouldBe(0, "git ls-files failed.");
        return files;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FullstackTemplate.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Could not find FullstackTemplate.slnx above the test output directory.");
    }
}
