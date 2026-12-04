using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FullstackTemplate.Bff.Management;

/// <summary>
/// The refusal of the management endpoints: a 400 <c>application/problem+json</c> body with a title and one field
/// error. A browser navigation goes to the <see cref="AuthFailurePage"/> instead.
/// </summary>
public static class ManagementProblem
{
    public const string ContentType = "application/problem+json";

    public static Task RefuseAsync(HttpContext context, AuthFailurePage page, string title, string field, string error)
    {
        if (AuthFailurePage.IsNavigation(context.Request))
        {
            page.Redirect(context);
            return Task.CompletedTask;
        }

        var problem = new HttpValidationProblemDetails(new Dictionary<string, string[]> { [field] = [error] })
        {
            Status = StatusCodes.Status400BadRequest,
            Title = title,
        };

        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return context.Response.WriteAsJsonAsync(problem, ManagementProblemJson.Relaxed.HttpValidationProblemDetails, ContentType, context.RequestAborted);
    }
}

/// <summary>
/// The JSON metadata of the refusal body. <see cref="Relaxed"/> uses the encoder of the ASP.NET Core HTTP JSON
/// options, so the body stays the same as a write with those options.
/// </summary>
[JsonSerializable(typeof(HttpValidationProblemDetails))]
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
internal sealed partial class ManagementProblemJson : JsonSerializerContext
{
    public static ManagementProblemJson Relaxed { get; } = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
