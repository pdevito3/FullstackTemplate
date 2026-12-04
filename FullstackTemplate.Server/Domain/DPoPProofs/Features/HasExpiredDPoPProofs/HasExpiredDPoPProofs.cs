namespace FullstackTemplate.Server.Domain.DPoPProofs.Features;

using Databases;
using MediatR;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// True when a row of the replay cache expired at or before <c>Now</c>, so that <see cref="DeleteExpiredDPoPProofs"/>
/// has a row to delete.
/// </summary>
public static class HasExpiredDPoPProofs
{
    public sealed record Query(DateTimeOffset Now) : IRequest<bool>;

    public sealed class Handler(AppDbContext dbContext) : IRequestHandler<Query, bool>
    {
        public Task<bool> Handle(Query request, CancellationToken cancellationToken) =>
            dbContext.Set<UsedDPoPProof>()
                .AsNoTracking()
                .TagWithOperationCallSite("dpop_used_proofs.has_expired")
                .AnyAsync(p => p.Expires <= request.Now, cancellationToken);
    }
}
