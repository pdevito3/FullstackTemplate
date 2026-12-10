// Each type in this file is a fixture for the adapter shape rules of EntrypointBoundaryTests. Each one breaks the place
// rule, because this file is not in a feature folder, and some break one more rule. Do not fix the violations.

namespace FullstackTemplate.ArchitectureFixtures.Domain.Things.Features;

using System.ComponentModel;
using FullstackTemplate.Server.Resources.Entrypoints.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ModelContextProtocol.Server;

// Rule 5: not sealed, and Handle and the mapped Accept return IResult. The filter lambdas are not route handlers. Rule 7: a
// constraint on the ID
public class LooseThingEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder versionedGroup)
    {
        Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> filter = async (context, next) => await next(context);
        versionedGroup.MapGet("/things/{id:int}/loose", Handle).AddEndpointFilter(async (context, next) => await next(context)).AddEndpointFilter(filter);
        versionedGroup.MapPost("/things/{id}/accept", Accept);
    }

    public static Task<IResult> Handle(int id) => Task.FromResult(Results.Ok(id));

    public static Task<IResult> Accept(string id) => Task.FromResult(Results.Ok(id));
}

// Rule 5: the name does not end in Endpoint, and the lambda and the local function Count of the explicit Map return
// IResult. Results.NoContent of another assembly is not read. Rule 7: a constraint on a child ID
public sealed class ThingRoutes : IEndpoint
{
    void IEndpoint.Map(IEndpointRouteBuilder versionedGroup)
    {
        versionedGroup.MapGet("/things/{id}/parts/{partId:guid}", (string id, Guid partId) => Results.Ok(id + partId));
        versionedGroup.Map("/things/count", Count);
        versionedGroup.Map("/things/none", Results.NoContent);

        static IResult Count() => Results.Ok(0);
    }
}

// Rule 6: no structured content, no description of the tool or of its parameter, and a list result
[McpServerToolType]
public static class ShapelessThingTool
{
    [McpServerTool(Name = "list_things")]
    public static List<ThingDto> Handle(string filter, IReadOnlyList<string> ids, CancellationToken cancellationToken)
        => [new ThingDto { Id = filter }, .. ids.Select(id => new ThingDto { Id = id })];
}

// Rule 6: the name does not end in Tool
[McpServerToolType]
public static class ThingTools
{
    [McpServerTool(Name = "count_things", UseStructuredContent = true)]
    [Description("Counts the things.")]
    public static ThingDto Handle() => new() { Id = "count" };
}
