namespace FullstackTemplate.UnitTests.Resources.Jobs;

using System.Reflection;
using BackWave.Jobs;
using FullstackTemplate.Server.Resources.Entrypoints;
using Shouldly;

/// <summary>
/// BackWave stores the wire name with each job, so a deploy that drops a released name quarantines the stored jobs.
/// The snapshot file lists the released names. A removal fails. The test adds the name of a new job to the file, so
/// commit the file with the job.
/// </summary>
public class ReleasedJobNamesTests
{
    private const string JobNamesFile = "tests/FullstackTemplate.UnitTests/Resources/Jobs/released-job-names.txt";

    [Test]
    public void no_released_job_wire_name_goes_away()
    {
        // Arrange
        var released = SnapshotLines(JobNamesFile).ToHashSet(StringComparer.Ordinal);
        // Reflection, a test: it reads the wire name of each job of the Server
        var current = typeof(EntrypointRegistration).Assembly.GetTypes()
            .Select(type => type.GetCustomAttribute<JobAttribute>()?.WireName)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        // Act
        var removed = released.Except(current)
            .Select(name => $"{name}: a released job has this wire name, and BackWave quarantines a stored job with an "
                + "unknown name. Restore the wire name. To change the payload in a way that the stored jobs cannot "
                + "decode, add a job with a new wire name, and keep the old job until no stored job has its name.");
        var gaps = removed.Order(StringComparer.Ordinal).ToList();
        if (gaps.Count == 0)
            AppendLines(JobNamesFile, current.Except(released).Order(StringComparer.Ordinal));

        // Assert
        current.ShouldNotBeEmpty();
        gaps.ShouldBeEmpty();
    }

    private static void AppendLines(string file, IEnumerable<string> lines)
    {
        var added = lines.ToList();
        if (added.Count > 0)
            File.AppendAllLines(Path.Combine(RepositoryRoot(), file), added);
    }

    private static IEnumerable<string> SnapshotLines(string file)
        => File.ReadAllLines(Path.Combine(RepositoryRoot(), file))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory.GetFiles("*.slnx").Length == 0)
            directory = directory.Parent ?? throw new InvalidOperationException("The test found no .slnx file above its folder.");

        return directory.FullName;
    }
}
