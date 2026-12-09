namespace FullstackTemplate.UnitTests.AppHost;

using System.Text.RegularExpressions;
using System.Xml.Linq;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using FullstackTemplate.AppHost;
using FullstackTemplate.AppHost.AuthProviders;
using Shouldly;

[NotInParallel(TestConstraints.HostEnvironment)]
public partial class AppHostPinTests
{
    public static IEnumerable<string> ProviderNames => AuthProviderCatalog.All.Select(provider => provider.Name);

    [Test]
    public void each_aspire_package_has_the_version_of_the_apphost_sdk()
    {
        // Arrange
        var root = FindRepositoryRoot();
        var sdk = XDocument.Load(Path.Combine(root, "FullstackTemplate.AppHost", "FullstackTemplate.AppHost.csproj"))
            .Root!.Attribute("Sdk")!.Value;
        var sdkVersion = sdk.Split('/')[1];

        // Act
        var otherVersions = XDocument.Load(Path.Combine(root, "Directory.Packages.props"))
            .Descendants("PackageVersion")
            .Where(package => package.Attribute("Include")!.Value.StartsWith("Aspire.", StringComparison.Ordinal))
            .Where(package => !HasSdkVersion(package.Attribute("Version")!.Value, sdkVersion))
            .Select(package => $"{package.Attribute("Include")!.Value} {package.Attribute("Version")!.Value}");

        // Assert
        otherVersions.ShouldBeEmpty(
            $"Each Aspire.* package in Directory.Packages.props must have the version of {sdk} in FullstackTemplate.AppHost.csproj, or its -preview. " +
            "Run `aspire update`, or set these packages to the SDK version");
    }

    [Test]
    [Arguments("13.6.5", true)]
    [Arguments("13.6.5-preview.1.26123.4", true)]
    [Arguments("13.6.4", false)]
    [Arguments("13.6.50", false)]
    [Arguments("13.6.5-rc.1", false)]
    [Arguments("13.6.4-preview.1.26123.4", false)]
    public void an_aspire_package_has_the_sdk_version_or_its_preview(string version, bool expected)
    {
        // Act
        var result = HasSdkVersion(version, "13.6.5");

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    [MethodDataSource(nameof(ProviderNames))]
    public async Task no_resource_of_a_run_has_a_persistent_container(string provider)
    {
        // Act
        await using var builder = await CreateRunAsync(provider);

        // Assert
        builder.Resources
            .Where(resource => resource.Annotations.OfType<ContainerLifetimeAnnotation>()
                .Any(lifetime => lifetime.Lifetime == ContainerLifetime.Persistent))
            .Select(resource => resource.Name)
            .ShouldBeEmpty("A persistent container keeps its state between restarts of the AppHost. Remove WithLifetime(ContainerLifetime.Persistent)");
    }

    [Test]
    [MethodDataSource(nameof(ProviderNames))]
    public async Task each_added_container_has_an_exact_patch_tag(string provider)
    {
        // Act
        await using var builder = await CreateRunAsync(provider);

        // Assert
        // An integration such as AddPostgres pins its own image scheme. AddContainer gives a plain ContainerResource.
        builder.Resources
            .Where(resource => resource.GetType() == typeof(ContainerResource))
            .SelectMany(resource => resource.Annotations.OfType<ContainerImageAnnotation>()
                .Where(image => image.Tag is null || !ExactPatchTag().IsMatch(image.Tag))
                .Select(image => $"{resource.Name}: {image.Image}:{image.Tag}"))
            .ShouldBeEmpty("Give each AddContainer image an exact x.y.z tag in its provider class, as the ZeroFactor class does. A tag such as latest or 26.0 floats");
    }

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[\w.]+)?$")]
    private static partial Regex ExactPatchTag();

    // An integration such as Aspire.Hosting.Keycloak ships only as a preview of the SDK version.
    private static bool HasSdkVersion(string version, string sdkVersion) =>
        version == sdkVersion || version.StartsWith($"{sdkVersion}-preview.", StringComparison.Ordinal);

    private static Task<IDistributedApplicationTestingBuilder> CreateRunAsync(string provider) =>
        DistributedApplicationTestingBuilder.CreateAsync(
            typeof(Isolation), [$"--AuthProvider={provider}"], (options, _) => options.DisableDashboard = true);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FullstackTemplate.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Could not find FullstackTemplate.slnx above the test output directory.");
    }
}
