namespace FullstackTemplate.Server.Resources.Entrypoints.Http;

using System.Diagnostics.CodeAnalysis;
using Asp.Versioning;

/// <summary>
/// The versions of the HTTP API. An endpoint maps to one of these with <c>MapToApiVersion</c>, so that each version
/// has one definition. To add a version, add it here and to <see cref="ApiVersioningExtension.SupportedVersions"/>.
/// </summary>
[SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs",
    Justification = "The one definition of each API version. Other code takes a version from here.")]
public static class ApiVersions
{
    public static readonly ApiVersion V1 = new(1, 0);
}
