// Each type in this file is a fixture for FeatureShapeTests. Each one breaks a rule of the feature shape. The clean
// feature is Features/GetThing/GetThing.cs. Do not fix the violations.

namespace FullstackTemplate.ArchitectureFixtures.Domain.Things.Features
{
    using FullstackTemplate.Server.Domain.Users;
    using MediatR;

    // Not in Features/ListThings/ListThings.cs, the request is not Command or Query, and the handler is not sealed
    public static class ListThings
    {
        public sealed record Request : IRequest<int>;

        public class Handler : IRequestHandler<Request, int>
        {
            public Task<int> Handle(Request request, CancellationToken cancellationToken) => Task.FromResult(0);
        }
    }

    // Not in Features/LoadThing/LoadThing.cs, the request returns an entity, and the handler is not named Handler
    public static class LoadThing
    {
        public sealed record Query(string Id) : IRequest<User>;

        public sealed class LoadThingHandler : IRequestHandler<Query, User>
        {
            public Task<User> Handle(Query request, CancellationToken cancellationToken) => throw new NotSupportedException();
        }
    }
}

namespace FullstackTemplate.ArchitectureFixtures.Domain.Things
{
    using FluentValidation;
    using MediatR;

    public sealed record LooseRequest : IRequest<int>;

    // A handler with no feature class
    public sealed class HandlerOutsideAFeature : IRequestHandler<LooseRequest, int>
    {
        public Task<int> Handle(LooseRequest request, CancellationToken cancellationToken) => Task.FromResult(0);
    }

    // A validator outside a value object
    public sealed class ThingValidator : AbstractValidator<string>;

    // Rule objects
    public interface IRule;

    public sealed class ThingRuleRegistry;
}
