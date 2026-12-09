namespace FullstackTemplate.Bff.Tests.Unit;

using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FullstackTemplate.Bff.Proxy;
using Microsoft.Extensions.Configuration;
using Shouldly;

public partial class BffContractTests
{
    // The BFF is home rolled (docs/specs/home-rolled-bff.md). Duende.AccessTokenManagement.OpenIdConnect is free to use.
    private static readonly string[] CommercialDuendePackages = ["Duende.BFF", "Duende.AspNetCore.Authentication.JwtBearer"];

    [Test]
    public void no_project_uses_a_commercial_duende_package()
    {
        // Arrange
        // A project can pin a package that Directory.Packages.props does not list, with VersionOverride
        var packages = MsBuildFiles(RepositoryRoot())
            .SelectMany(file => XDocument.Load(file).Descendants()
                .Where(e => e.Name.LocalName is "PackageVersion" or "PackageReference")
                .Select(e => (File: Path.GetFileName(file), Package: (string?)e.Attribute("Include") ?? (string?)e.Attribute("Update") ?? "")));

        // Act
        var commercial = packages
            .Where(p => CommercialDuendePackages.Any(prefix => p.Package.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .Select(p => $"{p.Package} in {p.File}: it needs a Duende license. The BFF is home rolled, so keep the session, "
                + "the token refresh, and the proxy in FullstackTemplate.Bff, and remove the package.")
            .ToList();

        // Assert
        commercial.ShouldBeEmpty();
    }

    [Test]
    public void the_spa_timeouts_are_longer_than_the_bff_proxy_timeouts()
    {
        // Arrange
        var apiClient = File.ReadAllText(Path.Combine(RepositoryRoot(), "frontend", "src", "lib", "api-client.ts"));
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(RepositoryRoot(), "FullstackTemplate.Bff", "appsettings.json"))
            .Build();
        var options = new ProxyOptions();
        configuration.GetSection("Bff:Proxy").Bind(options);
        var defaults = new ProxyOptions();

        // Act
        var requestTimeout = TimeSpan.FromMilliseconds(SpaConstant(apiClient, "requestTimeoutMs"));
        var uploadTimeout = TimeSpan.FromMilliseconds(SpaConstant(apiClient, "uploadTimeoutMs"));

        // Assert
        requestTimeout.ShouldBeGreaterThan(Max(options.ActivityTimeout, defaults.ActivityTimeout),
            "requestTimeoutMs of frontend/src/lib/api-client.ts must be over Bff:Proxy:ActivityTimeout, so that the "
            + "504 of the BFF comes first. Raise requestTimeoutMs, or lower the BFF timeout.");
        uploadTimeout.ShouldBeGreaterThan(Max(options.UploadActivityTimeout, defaults.UploadActivityTimeout),
            "uploadTimeoutMs of frontend/src/lib/api-client.ts must be over Bff:Proxy:UploadActivityTimeout, so that "
            + "the 504 of the BFF comes first. Raise uploadTimeoutMs, or lower the BFF timeout.");
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    // Reads a constant such as `const uploadTimeoutMs = 10 * 60_000`
    private static double SpaConstant(string source, string name)
    {
        var match = SpaConstantPattern().Matches(source).SingleOrDefault(m => m.Groups["name"].Value == name)
            ?? throw new InvalidOperationException(
                $"frontend/src/lib/api-client.ts has no `const {name} = <number>`. Keep the constant, or change this test.");
        return match.Groups["value"].Value
            .Split('*', StringSplitOptions.TrimEntries)
            .Select(factor => double.Parse(factor.Replace("_", "", StringComparison.Ordinal), CultureInfo.InvariantCulture))
            .Aggregate(1d, (product, factor) => product * factor);
    }

    [GeneratedRegex(@"^const (?<name>\w+) = (?<value>[\d_]+(?: \* [\d_]+)*)$", RegexOptions.Multiline)]
    private static partial Regex SpaConstantPattern();

    private static IEnumerable<string> MsBuildFiles(string directory)
        => Directory.EnumerateFiles(directory)
            .Where(file => Path.GetExtension(file) is ".csproj" or ".props" or ".targets")
            .Concat(Directory.EnumerateDirectories(directory)
                .Where(child => Path.GetFileName(child) is not ("bin" or "obj" or "node_modules" or ".git"))
                .SelectMany(MsBuildFiles));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory.GetFiles("*.slnx").Length == 0)
            directory = directory.Parent ?? throw new InvalidOperationException("The test found no .slnx file above its folder.");

        return directory.FullName;
    }
}
