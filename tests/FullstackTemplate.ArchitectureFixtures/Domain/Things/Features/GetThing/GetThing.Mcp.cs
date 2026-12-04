namespace FullstackTemplate.ArchitectureFixtures.Domain.Things.Features;

using System.ComponentModel;
using MediatR;
using ModelContextProtocol.Server;

[McpServerToolType]
public static class GetThingTool
{
    [McpServerTool(Name = "get_thing", UseStructuredContent = true)]
    [Description("Gets a thing.")]
    public static Task<ThingDto> Handle(
        IMediator mediator,
        [Description("The ID of the thing.")] string id,
        CancellationToken cancellationToken)
        => mediator.Send(new GetThing.Query(id), cancellationToken);
}
