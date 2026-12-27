namespace FullstackTemplate.IntegrationTests.FeatureTests.Tenancy;

using FullstackTemplate.Server.Domain.Tenants.Features;
using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Domain.Users.Features;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Internal;
using Shouldly;
using ZiggyCreatures.Caching.Fusion;

public class TenantIdProviderTests : TestBase
{
    [Test]
    public async Task missing_user_is_cached()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        // An invalidation in a parallel test can share a bucket with this identifier, so this test has its own provider
        using var cache = new FusionCache(new FusionCacheOptions());
        var provider = new TenantIdProvider(cache, TestFixture.BaseScopeFactory);
        var identifier = $"later-{Guid.NewGuid()}";
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var user)
            .BuildAsync();
        (await provider.FindLiveUserAsync(identifier)).ShouldBeNull();

        await TestFixture.ExecuteOutOfBandAsync("UPDATE users SET identifier = @identifier WHERE id = @id",
            ("identifier", identifier), ("id", user.Id));

        // Act
        var cached = await provider.FindLiveUserAsync(identifier);
        await provider.InvalidateCacheAsync(identifier);
        var fresh = await provider.FindLiveUserAsync(identifier);

        // Assert
        cached.ShouldBeNull();
        fresh.ShouldBe(new LiveUser(user.Id, user.TenantId));
    }

    [Test]
    public async Task finds_the_live_user_when_a_deleted_user_has_the_identifier()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var provider = testingServiceScope.GetService<ITenantIdProvider>();
        var identifier = $"signed-up-again-{Guid.NewGuid()}";
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var deleted, u => u.Identifier = identifier)
            .BuildAsync();
        await testingServiceScope.SendAsync(new DeleteUser.Command(deleted.Id));
        await testingServiceScope.StartGraph(out _)
            .AddTenant(out var tenant)
            .AddUser(out var live, u => u.Identifier = identifier)
            .BuildAsync();

        // Act
        var found = await provider.FindLiveUserAsync(identifier);

        // Assert
        found.ShouldBe(new LiveUser(live.Id, tenant.Id));
    }

    [Test]
    public async Task missing_user_expires_after_30_seconds_with_no_fail_safe()
    {
        // Arrange
        // The memory cache removes an entry at the end of its physical duration. With fail-safe on, that is
        // the 2 hour fail-safe maximum. With fail-safe off, it is the entry duration. A manual clock makes the
        // memory cache see the time pass.
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        using var memoryCache = new MemoryCache(new MemoryCacheOptions { Clock = clock });
        using var cache = new FusionCache(new FusionCacheOptions(), memoryCache);
        var provider = new TenantIdProvider(cache, TestFixture.BaseScopeFactory);
        var testingServiceScope = new TestingServiceScope();
        var identifier = $"later-{Guid.NewGuid()}";
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var user)
            .BuildAsync();
        (await provider.FindLiveUserAsync(identifier)).ShouldBeNull();
        // FusionCache sets the absolute expiration from the real clock, so the manual clock starts from the time of the miss.
        clock.SetToNow();

        await TestFixture.ExecuteOutOfBandAsync("UPDATE users SET identifier = @identifier WHERE id = @id",
            ("identifier", identifier), ("id", user.Id));

        // Act
        clock.Advance(TimeSpan.FromSeconds(29));
        var beforeExpiry = await provider.FindLiveUserAsync(identifier);
        clock.Advance(TimeSpan.FromSeconds(2));
        var afterExpiry = await provider.FindLiveUserAsync(identifier);

        // Assert
        beforeExpiry.ShouldBeNull();
        afterExpiry.ShouldBe(new LiveUser(user.Id, user.TenantId));
    }

    [Test]
    public async Task adding_a_user_removes_the_cached_miss()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var provider = testingServiceScope.GetService<ITenantIdProvider>();
        var identifier = $"new-{Guid.NewGuid()}";
        (await provider.FindLiveUserAsync(identifier)).ShouldBeNull();

        // Act
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var user, u => u.Identifier = identifier)
            .BuildAsync();

        // Assert
        (await provider.FindLiveUserAsync(identifier)).ShouldBe(new LiveUser(user.Id, user.TenantId));
    }

    [Test]
    public async Task deleting_a_user_removes_the_cached_tenant()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var provider = testingServiceScope.GetService<ITenantIdProvider>();
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var user)
            .BuildAsync();
        (await provider.FindLiveUserAsync(user.Identifier)).ShouldBe(new LiveUser(user.Id, user.TenantId));

        // Act
        await testingServiceScope.SendAsync(new DeleteUser.Command(user.Id));

        // Assert
        (await provider.FindLiveUserAsync(user.Identifier)).ShouldBeNull();
    }

    [Test]
    public async Task deleting_a_tenant_removes_the_cached_tenant_of_each_user()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var provider = testingServiceScope.GetService<ITenantIdProvider>();
        await testingServiceScope.StartGraph(out _)
            .AddTenant(out var tenant)
            .AddUsers(out var users, u => u.Role = "Admin", _ => { })
            .BuildAsync();
        foreach (var user in users)
            (await provider.FindLiveUserAsync(user.Identifier)).ShouldBe(new LiveUser(user.Id, tenant.Id));
        testingServiceScope.SetUserWithDefaults(identifier: users[0].Identifier);

        // Act
        await testingServiceScope.SendAsync(new DeleteTenant.Command(tenant.Id));

        // Assert
        foreach (var user in users)
            (await provider.FindLiveUserAsync(user.Identifier)).ShouldBeNull();
    }

    [Test]
    public async Task lookup_that_finishes_after_an_invalidation_does_not_cache_its_stale_result()
    {
        // Arrange
        var testingServiceScope = new TestingServiceScope();
        var scopeFactory = new HoldAfterReadScopeFactory(TestFixture.BaseScopeFactory);
        using var cache = new FusionCache(new FusionCacheOptions());
        var provider = new TenantIdProvider(cache, scopeFactory);
        await testingServiceScope.StartGraph(out _)
            .AddUser(out var user)
            .BuildAsync();

        // The lookup reads the user, then waits before it can write its result to the cache.
        var inFlight = Task.Run(() => provider.FindLiveUserAsync(user.Identifier));
        await scopeFactory.ReadDone.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await testingServiceScope.SendAsync(new DeleteUser.Command(user.Id));
        await provider.InvalidateCacheAsync(user.Identifier);

        // Act
        scopeFactory.Release.SetResult();
        (await inFlight).ShouldBe(new LiveUser(user.Id, user.TenantId));
        var afterDelete = await provider.FindLiveUserAsync(user.Identifier);

        // Assert
        afterDelete.ShouldBeNull();
    }

    /// <summary>
    /// The lookup disposes its scope after the read and before the cache write. This factory holds the
    /// first dispose until the test releases it.
    /// </summary>
    private sealed class HoldAfterReadScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public TaskCompletionSource ReadDone { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IServiceScope CreateScope() => new HeldScope(inner.CreateScope(), this);

        private sealed class HeldScope(IServiceScope scope, HoldAfterReadScopeFactory factory)
            : IServiceScope, IAsyncDisposable
        {
            public IServiceProvider ServiceProvider => scope.ServiceProvider;

            public void Dispose() => scope.Dispose();

            public async ValueTask DisposeAsync()
            {
                factory.ReadDone.TrySetResult();
                await factory.Release.Task;
                scope.Dispose();
            }
        }
    }

    private sealed class ManualClock(DateTimeOffset now) : ISystemClock
    {
        public DateTimeOffset UtcNow { get; private set; } = now;

        public void Advance(TimeSpan time) => UtcNow += time;

        public void SetToNow() => UtcNow = DateTimeOffset.UtcNow;
    }
}
