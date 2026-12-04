namespace FullstackTemplate.Bff.Management;

/// <summary>
/// Marks a response of the SPA: a file of <c>wwwroot</c>, the <c>index.html</c> of a page, or the redirect of a page
/// to the Vite dev server. A response of the SPA that succeeded logs at <c>Verbose</c>, and its span goes to no
/// exporter. A proxied <c>/api</c> call, an endpoint of the BFF, and an OIDC callback are never marked.
/// </summary>
public static class SpaResponse
{
    private static readonly object Key = new();

    public static void Mark(HttpContext context) => context.Items[Key] = true;

    /// <summary>
    /// True for a marked response with a status under 400.
    /// </summary>
    public static bool Succeeded(HttpContext context) => context.Items.ContainsKey(Key) && context.Response.StatusCode < 400;
}
