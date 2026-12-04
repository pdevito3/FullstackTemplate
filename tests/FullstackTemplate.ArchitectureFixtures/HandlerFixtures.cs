// Each type in this file is a fixture for the handler rules of EntrypointBoundaryTests. A type named "Clean..." breaks
// no rule. Each other type breaks one rule in one way. Do not fix the violations.

namespace FullstackTemplate.ArchitectureFixtures.Core.Handlers;

using FullstackTemplate.Server.Databases;
using FullstackTemplate.Server.Domain.Users;
using MediatR;
using Microsoft.EntityFrameworkCore;

public static class CleanCheckThenLoad
{
    public sealed record Query(string Id) : IRequest<int>;

    public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard) : IRequestHandler<Query, int>
    {
        public async Task<int> Handle(Query request, CancellationToken cancellationToken)
        {
            await permissionGuard.RequireAsync(Permission.ReadUsers(), cancellationToken);
            return await dbContext.Users.CountAsync(u => u.Id == request.Id, cancellationToken);
        }
    }
}

public static class CleanLoadWithNoCheck
{
    public sealed record Query(string Id) : IRequest<int>;

    public sealed class Handler(AppDbContext dbContext) : IRequestHandler<Query, int>
    {
        public Task<int> Handle(Query request, CancellationToken cancellationToken)
            => dbContext.Users.CountAsync(u => u.Id == request.Id, cancellationToken);
    }
}

// Rule 8: the handler loads a DbSet, then requires the permission
public static class LoadBeforeTheCheck
{
    public sealed record Query(string Id) : IRequest<int>;

    public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard) : IRequestHandler<Query, int>
    {
        public async Task<int> Handle(Query request, CancellationToken cancellationToken)
        {
            var count = await dbContext.Users.CountAsync(u => u.Id == request.Id, cancellationToken);
            var caller = await permissionGuard.GetCallerAsync(cancellationToken);
            caller.Require(Permission.ReadUsers());
            return count;
        }
    }
}

// Rule 8: the handler loads through Set<T>(), then checks through a method that calls Require
public static class SetBeforeAGuardMethod
{
    public sealed record Query(string Id) : IRequest<int>;

    public static void Guard(Caller caller) => caller.RequireRecognized();

    public sealed class Handler(AppDbContext dbContext, IPermissionGuard permissionGuard) : IRequestHandler<Query, int>
    {
        public async Task<int> Handle(Query request, CancellationToken cancellationToken)
        {
            var count = await dbContext.Set<User>().CountAsync(u => u.Id == request.Id, cancellationToken);
            Guard(await permissionGuard.GetCallerAsync(cancellationToken));
            return count;
        }
    }
}

// StaleVersionCatchTests: a catch of StaleVersionException in an async method
public static class CatchOfAStaleVersion
{
    public static async Task<int> Save(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        try
        {
            return await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (FullstackTemplate.Server.Exceptions.StaleVersionException)
        {
            return 0;
        }
    }
}

// StaleVersionCatchTests: a filter that picks StaleVersionException
public static class FilterOfAStaleVersion
{
    public static int Save(AppDbContext dbContext)
    {
        try
        {
            return dbContext.SaveChanges();
        }
        catch (Exception exception) when (exception is FullstackTemplate.Server.Exceptions.StaleVersionException)
        {
            return 0;
        }
    }
}
