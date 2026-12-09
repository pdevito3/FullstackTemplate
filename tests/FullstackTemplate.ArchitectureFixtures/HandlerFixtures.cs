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

// Rule 11: a command that runs again when raced, and saves two times
public static class SaveTwice
{
    public sealed record Command(string Id) : IRequest<int>, FullstackTemplate.Server.Resources.IRunsAgainWhenRaced;

    public sealed class Handler(AppDbContext dbContext) : IRequestHandler<Command, int>
    {
        public async Task<int> Handle(Command request, CancellationToken cancellationToken)
        {
            var first = await dbContext.SaveChangesAsync(cancellationToken);
            return first + await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}

// Not rule 11: a command that runs again saves one time, in the work of the lock
public static class CleanSaveOnceInTheLock
{
    public sealed record Command(string TenantId) : IRequest<int>, FullstackTemplate.Server.Resources.IRunsAgainWhenRaced;

    public sealed class Handler(AppDbContext dbContext) : IRequestHandler<Command, int>
    {
        public Task<int> Handle(Command request, CancellationToken cancellationToken)
            => RootLock.Tenant.RunExclusiveAsync(dbContext, request.TenantId, ct => dbContext.SaveChangesAsync(ct), cancellationToken);
    }
}

// Rule 12: a handler that takes the lock two times
public static class TwoLocks
{
    public sealed record Command(string TenantId) : IRequest<int>;

    public sealed class Handler(AppDbContext dbContext) : IRequestHandler<Command, int>
    {
        public async Task<int> Handle(Command request, CancellationToken cancellationToken)
        {
            var first = await RootLock.Tenant.RunSharedAsync(dbContext, request.TenantId, _ => Task.FromResult(1), cancellationToken);
            return first + await RootLock.Tenant.RunSharedAsync(dbContext, request.TenantId, _ => Task.FromResult(1), cancellationToken);
        }
    }
}

// Rule 13: core creates a command whose handler takes a lock
public static class CoreWithLockingCommand
{
    public static object Create() => new TwoLocks.Command("ten_fixture");
}
