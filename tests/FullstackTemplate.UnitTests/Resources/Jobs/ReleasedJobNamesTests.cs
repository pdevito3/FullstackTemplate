namespace FullstackTemplate.UnitTests.Resources.Jobs;

using System.Reflection;
using BackWave.Jobs;
using FullstackTemplate.Server.Resources.Entrypoints;
using FullstackTemplate.SharedTestHelpers.Utilities;
using Shouldly;

/// <summary>
/// BackWave stores the wire name with each job, so a deploy that drops a released name quarantines the stored jobs.
/// The baseline file lists the released names. A removal fails. The test adds the name of a new job to the file and
/// fails, so that CI fails until the file is committed with the job. The test runs only when the contract freeze is on.
/// </summary>
public class ReleasedJobNamesTests
{
    private const string JobNamesFile = "tests/FullstackTemplate.UnitTests/Resources/Jobs/released-job-names.txt";

    private static readonly string[] Header =
    [
        "The wire name of each released job, one on each line. BackWave stores the name with each job, so a released",
        "name does not change. See ReleasedJobNamesTests.",
    ];

    [Test]
    [FrozenContract]
    public void no_released_job_wire_name_goes_away()
    {
        // Arrange
        // Reflection, a test: it reads the wire name of each job of the Server
        var current = typeof(EntrypointRegistration).Assembly.GetTypes()
            .Select(type => type.GetCustomAttribute<JobAttribute>()?.WireName)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        if (ContractFreeze.WritesBaselines)
            ContractFreeze.WriteBaseline(JobNamesFile, Header, current.Order(StringComparer.Ordinal));
        var released = ContractFreeze.ReadBaseline(JobNamesFile).ToHashSet(StringComparer.Ordinal);

        // Act
        var removed = released.Except(current)
            .Select(name => $"{name}: a released job has this wire name, and BackWave quarantines a stored job with an "
                + "unknown name. Restore the wire name. To change the payload in a way that the stored jobs cannot "
                + "decode, add a job with a new wire name, and keep the old job until no stored job has its name.");
        var gaps = removed.Order(StringComparer.Ordinal).ToList();
        var written = gaps.Count == 0 ? current.Except(released).Order(StringComparer.Ordinal).ToList() : [];
        File.AppendAllLines(ContractFreeze.PathOf(JobNamesFile), written);

        // Assert
        current.ShouldNotBeEmpty();
        gaps.ShouldBeEmpty();
        written.Select(name => $"{name}: the test wrote this wire name into {JobNamesFile}. Commit the file with the job.")
            .ShouldBeEmpty();
    }
}
