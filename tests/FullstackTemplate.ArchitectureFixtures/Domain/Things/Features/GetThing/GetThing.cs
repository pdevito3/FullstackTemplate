// A clean feature for the adapter rules of EntrypointBoundaryTests: GetThing.Http.cs and GetThing.Mcp.cs break no rule.

namespace FullstackTemplate.ArchitectureFixtures.Domain.Things.Features;

using MediatR;

public static class GetThing
{
    public sealed record Query(string Id) : IRequest<ThingDto>;

    public sealed class Handler : IRequestHandler<Query, ThingDto>
    {
        public Task<ThingDto> Handle(Query request, CancellationToken cancellationToken)
            => Task.FromResult(new ThingDto { Id = request.Id });
    }
}

public sealed record ThingDto
{
    public string Id { get; init; } = default!;
}
