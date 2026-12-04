// Fixtures for DomainEventShapeTests: an event and a handler outside a DomainEvents namespace. Do not fix the violations.

namespace FullstackTemplate.ArchitectureFixtures.Core.Events;

using FullstackTemplate.Server.Databases;
using FullstackTemplate.Server.Domain;

public sealed record EventOutsideDomainEvents(string UserId) : DomainEvent;

public sealed class HandlerOutsideDomainEvents : IDomainEventHandler<EventOutsideDomainEvents>
{
    public Task Handle(EventOutsideDomainEvents domainEvent, AppDbContext dbContext, CancellationToken cancellationToken)
        => Task.CompletedTask;
}
