using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;

namespace FullstackTemplate.Bff.Management;

/// <summary>
/// A request for a file of the built SPA, such as a script or a style, that the static file middleware of a published
/// BFF serves from the web root before authentication. Such a request has no span, and its request log is
/// <c>Verbose</c> when it succeeds. A page, its <c>index.html</c>, a proxied <c>/api</c> call, and an endpoint of the
/// BFF keep their span and log.
/// </summary>
public static class SpaFile
{
    private static readonly FileExtensionContentTypeProvider DefaultContentTypes = new();

    /// <summary>
    /// Whether the static file middleware serves this request: a GET or a HEAD of a path that names a file with a
    /// known content type. It reads the same file provider and content types as that middleware. A dev BFF has no web
    /// root, so it serves no such file.
    /// </summary>
    public static bool IsRequested(HttpContext context)
    {
        var request = context.Request;
        if ((!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) || request.Path.Value is not { } path)
            return false;

        var options = context.RequestServices.GetRequiredService<IOptions<StaticFileOptions>>().Value;
        var files = options.FileProvider ?? context.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider;
        return (options.ContentTypeProvider ?? DefaultContentTypes).TryGetContentType(path, out _)
            && files.GetFileInfo(path).Exists;
    }
}
