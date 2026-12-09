namespace FullstackTemplate.SharedTestHelpers.Utilities;

using TUnit.Core;
using TUnit.Core.Interfaces;

/// <summary>
/// The switch and the baseline files of the tests that freeze a released contract. The <c>FreezeContracts</c> property
/// in Directory.Build.props turns the freeze on. See docs/backend.md#freeze-the-released-contracts.
/// </summary>
public static class ContractFreeze
{
    /// <summary>The category of each freeze test. scripts/freeze-contracts.cs runs this category.</summary>
    public const string Category = "ContractFreeze";

    /// <summary>scripts/freeze-contracts.cs sets this variable to 1, so that each freeze test writes its baseline.</summary>
    public const string WriteVariable = "FREEZE_CONTRACTS_WRITE";

    public const string OffReason = "The contract freeze is off. To turn it on, set FreezeContracts to true in "
        + "Directory.Build.props, then run `dotnet run scripts/freeze-contracts.cs` to write the baselines. See "
        + "docs/backend.md#freeze-the-released-contracts.";

#if FREEZE_CONTRACTS
    public static bool IsOn => true;
#else
    public static bool IsOn => false;
#endif

    /// <summary>
    /// True when the write command runs. CI never writes a baseline, because a run that writes the baseline from the
    /// code cannot fail.
    /// </summary>
    public static bool WritesBaselines => Environment.GetEnvironmentVariable(WriteVariable) == "1" && !InCi;

    /// <summary>
    /// True when a freeze test writes the addition that it finds into its baseline. CI writes no file, because a second
    /// run in the same checkout would then pass with nothing committed.
    /// </summary>
    public static bool WritesAdditions => !InCi;

    private static bool InCi => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"));

    /// <summary>The full path of a baseline file, from its path under the repository root.</summary>
    public static string PathOf(string file) => Path.Combine(RepositoryRoot(), file);

    /// <summary>
    /// The lines of a baseline file, with no comment and no empty line. A missing or empty file fails, so that a deleted
    /// or emptied file cannot turn the freeze off. Pass <paramref name="mayBeEmpty"/> true only when the code has no
    /// item of the contract, such as an app with no audit action.
    /// </summary>
    public static IReadOnlyList<string> ReadBaseline(string file, bool mayBeEmpty = false)
    {
        var path = PathOf(file);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"The contract freeze is on, and the baseline {file} is missing. Run "
                + "`dotnet run scripts/freeze-contracts.cs` to write it, or set FreezeContracts to false in "
                + "Directory.Build.props.");
        }

        var lines = File.ReadAllLines(path)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToList();
        if (lines.Count == 0 && !mayBeEmpty)
        {
            throw new InvalidOperationException($"The contract freeze is on, and the baseline {file} has no entry. Run "
                + "`dotnet run scripts/freeze-contracts.cs` to write it.");
        }

        return lines;
    }

    /// <summary>
    /// The failure for a line that the baseline does not have yet. It says that the test wrote the line, or in CI, which
    /// line to put in the file.
    /// </summary>
    public static string AdditionFailure(string file, string name, string line) => WritesAdditions
        ? $"""{name}: the test wrote the line "{line}" into {file}. Commit the file with the change."""
        : $"""{name}: {file} has no line "{line}". Put the line in the file, in place of the line of {name} if it has """
            + "one, and commit the file with the change.";

    /// <summary>Writes a baseline file from the contract of the code: the header as comments, then one line for each item.</summary>
    public static void WriteBaseline(string file, IEnumerable<string> header, IEnumerable<string> lines)
        => File.WriteAllLines(PathOf(file), [.. header.Select(line => $"# {line}"), .. lines]);

    /// <summary>Adds the lines to the end of a baseline file. See <see cref="AppendLines"/>.</summary>
    public static void AppendToBaseline(string file, IReadOnlyCollection<string> lines) => AppendLines(PathOf(file), lines);

    /// <summary>
    /// Adds each line to the end of the file on a line of its own. <see cref="File.AppendAllLines(string, IEnumerable{string})"/>
    /// joins the first line to the last line of a file that has no final newline.
    /// </summary>
    public static void AppendLines(string path, IReadOnlyCollection<string> lines)
    {
        if (lines.Count > 0)
            File.WriteAllLines(path, [.. File.ReadAllLines(path), .. lines]);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory.GetFiles("*.slnx").Length == 0)
            directory = directory.Parent ?? throw new InvalidOperationException("The test found no .slnx file above its folder.");

        return directory.FullName;
    }
}

/// <summary>
/// Marks a test that freezes a released contract. The test runs only when the contract freeze is on, and it has the
/// category that scripts/freeze-contracts.cs runs.
/// </summary>
public sealed class FrozenContractAttribute() : CategoryAttribute(ContractFreeze.Category), ITestRegisteredEventReceiver
{
    public ValueTask OnTestRegistered(TestRegisteredContext context)
    {
        if (!ContractFreeze.IsOn)
            context.SetSkipped(ContractFreeze.OffReason);

        return ValueTask.CompletedTask;
    }
}
