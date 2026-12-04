namespace FullstackTemplate.Bff.Management;

/// <summary>
/// Marks a response of the SPA: a file of <c>wwwroot</c>, the <c>index.html</c> of a page, or the redirect of a page
/// to the Vite dev server. A page load asks for each script and style, and the request log and the span of each say no
/// more than the browser knows. So a response of the SPA that succeeded logs at <c>Verbose</c>, and its span goes to no
/// exporter. The mark is set where the BFF serves the SPA, not read from the path, so a proxied <c>/api</c> call, an
/// endpoint of the BFF, and an OIDC callback are never quiet.
/// </summary>
public static class SpaResponse
{
    private static readonly object Key = new();

    public static void Mark(HttpContext context) => context.Items[Key] = true;

    /// <summary>
    /// True for a marked response with a status under 400. A missing file and a failure keep their log and span.
    /// </summary>
    public static bool Succeeded(HttpContext context) => context.Items.ContainsKey(Key) && context.Response.StatusCode < 400;
}
