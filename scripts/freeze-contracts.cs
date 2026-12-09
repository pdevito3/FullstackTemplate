// Writes the baseline of each released contract from the code: the job wire names and the MCP tool arguments. Run it
// after you set FreezeContracts to true in Directory.Build.props, and commit the files that it writes. Run it again
// only to accept a change that breaks a released contract. See docs/backend.md#freeze-the-released-contracts.
//
//   dotnet run scripts/freeze-contracts.cs

// Nothing publishes this script, so it needs no native AOT packages.
#:property PublishAot=false

using System.Diagnostics;
using System.Xml.Linq;

if (args.Length > 0)
{
    Console.Error.WriteLine("Usage: dotnet run scripts/freeze-contracts.cs");
    return 1;
}

// A CI run that writes the baselines from the code cannot fail, so it would turn the freeze off. A developer shell that
// sets CI looks the same as a CI pipeline, so the script refuses both.
if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
{
    Console.Error.WriteLine("""
        The CI variable is set, so the script writes no baseline: in a CI pipeline, it would write the baselines from the
        code, and the freeze could not fail. If your shell sets CI by accident, run the script without it:
          env -u CI dotnet run scripts/freeze-contracts.cs
        In PowerShell, run Remove-Item Env:CI first.
        """);
    return 1;
}

// SAFETY: dotnet run sets EntryPointFileDirectoryPath for a file-based script.
var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
var freeze = XDocument.Load(Path.Combine(root, "Directory.Build.props")).Descendants("FreezeContracts").FirstOrDefault()?.Value.Trim();
if (!string.Equals(freeze, "true", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("The contract freeze is off. Set FreezeContracts to true in Directory.Build.props, then run this script again.");
    return 1;
}

// Only the freeze tests run. A test project with no freeze test runs no test, and exit code 8 says so.
var startInfo = new ProcessStartInfo("dotnet",
[
    "test", "--solution", "FullstackTemplate.slnx",
    "--treenode-filter", "/*/*/*/*[Category=ContractFreeze]",
    "--ignore-exit-code", "8",
])
{
    WorkingDirectory = root,
};
startInfo.Environment["FREEZE_CONTRACTS_WRITE"] = "1";
using var test = Process.Start(startInfo);
if (test is null)
{
    Console.Error.WriteLine("The script could not start dotnet test.");
    return 1;
}

await test.WaitForExitAsync();
if (test.ExitCode != 0)
{
    Console.Error.WriteLine("dotnet test failed, so the baselines may be incomplete. Correct the failure and run the script again.");
    return test.ExitCode;
}

Console.WriteLine("The baselines are written. Commit the files that git status shows.");
return 0;
