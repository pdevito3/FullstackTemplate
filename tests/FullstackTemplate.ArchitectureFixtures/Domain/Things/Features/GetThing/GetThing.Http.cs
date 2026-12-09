namespace FullstackTemplate.ArchitectureFixtures.Domain.Things.Features;

using FullstackTemplate.Server.Resources.Entrypoints.Http;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

public sealed class GetThingEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder versionedGroup) => versionedGroup.MapGet("/things/{id}", Handle);

    public static async Task<Ok<ThingDto>> Handle(string id, IMediator mediator, CancellationToken cancellationToken)
        => TypedResults.Ok(await mediator.Send(new GetThing.Query(id), cancellationToken));
}
