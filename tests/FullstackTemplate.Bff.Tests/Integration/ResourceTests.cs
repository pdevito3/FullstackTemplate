namespace FullstackTemplate.Bff.Tests.Integration;

using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Shouldly;

public class ResourceTests
{
    [Test]
    public void service_version_is_the_informational_version_of_the_build()
    {
        // Act
        var version = BffApp.Instance.Services.GetRequiredService<TracerProvider>().GetResource().Attributes
            .Single(attribute => attribute.Key == "service.version").Value;

        // Assert
        var assembly = typeof(Telemetry).Assembly;
        version.ShouldBe(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().ShouldNotBeNull().InformationalVersion);
        version.ShouldNotBe(assembly.GetName().Version?.ToString());
    }
}
