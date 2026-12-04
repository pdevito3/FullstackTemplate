namespace FullstackTemplate.FunctionalTests.FunctionalTests.Telemetry;

using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Shouldly;
using Telemetry = FullstackTemplate.Server.Resources.Telemetry;

public class ResourceTests : TestBase
{
    [Test]
    public void service_version_is_the_informational_version_of_the_build()
    {
        // Act
        var version = TestingWebApplicationFactory.Instance.Services.GetRequiredService<TracerProvider>().GetResource().Attributes
            .Single(attribute => attribute.Key == "service.version").Value;

        // Assert
        var assembly = typeof(Telemetry).Assembly;
        version.ShouldBe(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().ShouldNotBeNull().InformationalVersion);
        version.ShouldNotBe(assembly.GetName().Version?.ToString());
    }
}
